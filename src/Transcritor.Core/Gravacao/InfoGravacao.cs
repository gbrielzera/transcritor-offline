using System.Text.Json;

namespace Transcritor.Core.Gravacao;

/// <summary>
/// gravacao.json dentro da pasta de cada gravação. Enquanto o status for "gravando", a gravação não foi
/// finalizada normalmente — na próxima abertura do app ela é reparada e marcada como "recuperada".
/// </summary>
public sealed class InfoGravacao
{
    public const string NomeArquivo = "gravacao.json";
    public const string Microfone = "microfone.wav";
    public const string Sistema = "sistema.wav";

    public DateTime Inicio { get; set; }
    public string Status { get; set; } = "gravando";   // gravando | concluida | recuperada
    public double DuracaoS { get; set; }
    public List<string> Faixas { get; set; } = [];
    public string? Observacao { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public void Salvar(string pasta)
    {
        var tmp = Path.Combine(pasta, NomeArquivo + ".tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, Path.Combine(pasta, NomeArquivo), overwrite: true);
    }

    public static InfoGravacao? Carregar(string pasta)
    {
        var c = Path.Combine(pasta, NomeArquivo);
        try { return File.Exists(c) ? JsonSerializer.Deserialize<InfoGravacao>(File.ReadAllText(c)) : null; }
        catch (JsonException) { return null; }
    }

    public IEnumerable<string> CaminhosFaixas(string pasta) =>
        Faixas.Select(f => Path.Combine(pasta, f)).Where(File.Exists);

    /// <summary>Repara gravações interrompidas (queda de energia, travamento). Retorna as pastas recuperadas.</summary>
    public static List<string> RecuperarInterrompidas(string pastaRaiz)
    {
        var recuperadas = new List<string>();
        if (!Directory.Exists(pastaRaiz)) return recuperadas;
        foreach (var pasta in Directory.GetDirectories(pastaRaiz))
        {
            var info = Carregar(pasta);
            if (info is not { Status: "gravando" }) continue;
            try
            {
                double dur = 0;
                foreach (var f in info.CaminhosFaixas(pasta))
                    dur = Math.Max(dur, EscritorWav.Reparar(f).TotalSeconds);
                info.Status = "recuperada";
                info.DuracaoS = dur;
                info.Observacao = "A gravação foi interrompida inesperadamente; o áudio até a interrupção foi recuperado.";
                info.Salvar(pasta);
                recuperadas.Add(pasta);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // arquivo em uso (gravação ainda ativa em outra instância?) ou ilegível: não mexe
            }
        }
        return recuperadas;
    }
}
