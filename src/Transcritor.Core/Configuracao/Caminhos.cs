using System.Text.Json;

namespace Transcritor.Core.Configuracao;

/// <summary>
/// Layout portátil (nada é instalado):
///   Transcritor.exe
///   motor\whisper\whisper-cli.exe (+ DLLs)
///   motor\ffmpeg\ffmpeg.exe (+ DLLs)
///   modelos\ggml-*.bin
///   trabalho\  (arquivos temporários; apagados ao final)
/// Um arquivo opcional caminhos.json ao lado do .exe pode sobrescrever qualquer pasta (usado no desenvolvimento).
/// </summary>
public sealed record Caminhos(string WhisperCli, string Ffmpeg, string PastaModelos, string PastaTrabalho)
{
    public string Modelo(string nome) => Path.Combine(PastaModelos, $"ggml-{nome}.bin");
    public string ModeloVad => Path.Combine(PastaModelos, "ggml-silero-v6.2.0.bin");

    public static Caminhos Padrao(string? baseDir = null)
    {
        baseDir ??= AppContext.BaseDirectory;
        var c = new Caminhos(
            Path.Combine(baseDir, "motor", "whisper", "whisper-cli.exe"),
            Path.Combine(baseDir, "motor", "ffmpeg", "ffmpeg.exe"),
            Path.Combine(baseDir, "modelos"),
            Path.Combine(baseDir, "trabalho"));

        var json = Path.Combine(baseDir, "caminhos.json");
        if (File.Exists(json))
        {
            var o = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(json)) ?? [];
            c = new Caminhos(
                o.GetValueOrDefault("whisperCli", c.WhisperCli),
                o.GetValueOrDefault("ffmpeg", c.Ffmpeg),
                o.GetValueOrDefault("modelos", c.PastaModelos),
                o.GetValueOrDefault("trabalho", c.PastaTrabalho));
        }
        return c;
    }

    /// <summary>Lista o que está faltando, com mensagem clara para o usuário.</summary>
    public IReadOnlyList<string> Verificar(string modelo)
    {
        var faltas = new List<string>();
        if (!File.Exists(WhisperCli)) faltas.Add($"Motor de transcrição não encontrado: {WhisperCli}");
        if (!File.Exists(Ffmpeg)) faltas.Add($"Conversor de áudio (FFmpeg) não encontrado: {Ffmpeg}");
        if (!File.Exists(Modelo(modelo))) faltas.Add($"Modelo '{modelo}' não encontrado em {PastaModelos}");
        if (!File.Exists(ModeloVad)) faltas.Add($"Modelo de detecção de voz (VAD) não encontrado: {ModeloVad}");
        return faltas;
    }
}
