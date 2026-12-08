using System.Text.RegularExpressions;

namespace Transcritor.Core.Motor;

public sealed record OpcoesMotor(
    string CaminhoModelo,
    string CaminhoVad,
    int Threads,
    int Beam = 5,
    string Idioma = "pt",
    string? Prompt = null,
    int VadPaddingMs = 400,          // escolhido na varredura (Teste 4b)
    bool PrioridadeBaixa = true,
    bool RepetirPrompt = false);     // --carry-initial-prompt: repete o prompt em todas as janelas de 30 s

/// <summary>Contrato do motor: substituível sem mexer no resto do app (ex.: outro ASR no futuro).</summary>
public interface IMotorTranscricao
{
    /// <returns>Caminho do JSON completo (formato whisper.cpp -ojf).</returns>
    Task<string> TranscreverAsync(string wav16k, string baseSaida, OpcoesMotor op, IProgress<double>? progresso, CancellationToken ct);
}

/// <summary>
/// whisper.cpp via whisper-cli.exe em PROCESSO SEPARADO: prioridade baixa, cancelável,
/// e uma falha (ex.: falta de memória) não derruba o aplicativo.
/// </summary>
public sealed partial class MotorWhisperCli(string whisperCli) : IMotorTranscricao
{
    [GeneratedRegex(@"progress\s*=\s*(\d+)%")]
    private static partial Regex ProgressoRe();

    public async Task<string> TranscreverAsync(string wav16k, string baseSaida, OpcoesMotor op,
                                               IProgress<double>? progresso, CancellationToken ct)
    {
        // O whisper-cli FECHA SOZINHO se o caminho do modelo/VAD tiver acentos ("João", "Área de Trabalho").
        // Solução: rodar dentro da pasta dos modelos e passar caminhos relativos (que não contêm a parte acentuada).
        var pastaModelos = Path.GetDirectoryName(Path.GetFullPath(op.CaminhoModelo))!;
        string Rel(string caminho) => Path.GetRelativePath(pastaModelos, Path.GetFullPath(caminho));
        var modelo = Rel(op.CaminhoModelo);
        var vad = Rel(op.CaminhoVad);
        if (!System.Text.Ascii.IsValid(modelo) || !System.Text.Ascii.IsValid(vad))
            throw new ErroTranscricao("O nome do arquivo do modelo não pode ter acentos. Renomeie-o ou mantenha os modelos na pasta 'modelos' do programa.",
                                      $"{modelo} | {vad}");
        var args = new List<string>
        {
            "-m", modelo, "-f", Rel(wav16k), "-l", op.Idioma,
            "-t", op.Threads.ToString(), "-bs", op.Beam.ToString(), "-bo", op.Beam.ToString(),
            "--vad", "-vm", vad, "-vp", op.VadPaddingMs.ToString(),
            "-ojf", "-of", Rel(baseSaida), "-pp",
        };
        if (!string.IsNullOrWhiteSpace(op.Prompt))
        {
            args.Add("--prompt"); args.Add(ArgumentoUtf8.Preparar(op.Prompt));
            if (op.RepetirPrompt) args.Add("--carry-initial-prompt");
        }

        var json = baseSaida + ".json";
        if (File.Exists(json)) File.Delete(json);

        var r = await ProcessoExterno.ExecutarAsync(whisperCli, args, linha =>
        {
            var m = ProgressoRe().Match(linha);
            if (m.Success) progresso?.Report(int.Parse(m.Groups[1].Value) / 100.0);
        }, op.PrioridadeBaixa, ct, diretorio: pastaModelos);

        if (r.CodigoSaida != 0 || !File.Exists(json))
        {
            var msg = r.UltimasLinhas.Contains("failed to allocate", StringComparison.OrdinalIgnoreCase)
                      || r.UltimasLinhas.Contains("out of memory", StringComparison.OrdinalIgnoreCase)
                ? "Memória insuficiente para este modelo. Feche outros programas ou escolha um modelo menor (Avançado)."
                : $"O motor de transcrição falhou (código {r.CodigoSaida}).";
            throw new ErroTranscricao(msg, r.UltimasLinhas);
        }
        progresso?.Report(1.0);
        return json;
    }
}
