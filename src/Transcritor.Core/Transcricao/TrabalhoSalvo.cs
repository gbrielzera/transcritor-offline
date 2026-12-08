using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Transcritor.Core.Transcricao;

/// <summary>
/// Progresso salvo de uma transcrição (trabalho\job_xxxx\trabalho.json + um JSON por parte pronta).
/// Existe enquanto a transcrição não termina; é apagado quando ela conclui ou quando o usuário manda recomeçar.
/// Contém o áudio preparado e o texto parcial, só neste computador.
/// </summary>
public sealed class TrabalhoSalvo
{
    public const string NomeManifesto = "trabalho.json";
    public const string NomeTrava = "em_uso.lock";
    private const int VersaoFormato = 2;   // 2: com a dica de pontuação (partes antigas não são misturadas)

    public int Versao { get; set; } = VersaoFormato;
    public string Origem { get; set; } = "";
    public string Modelo { get; set; } = "";
    public List<string> Glossario { get; set; } = [];
    public int DuracaoParteS { get; set; }
    public bool AudioPronto { get; set; }
    public double DuracaoAudioS { get; set; }
    public List<Parte> Partes { get; set; } = [];
    public double TempoAcumuladoS { get; set; }
    public DateTime Atualizado { get; set; }

    /// <summary>Pasta onde este trabalho está salvo (preenchida ao carregar).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Pasta { get; set; } = "";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string ArquivoParte(string pasta, int passada, int indice) =>
        Path.Combine(pasta, $"p{passada}_{indice:000}.json");

    /// <summary>
    /// Identifica o trabalho pelo conteúdo do pedido. Se o arquivo de origem, o modelo ou o glossário mudarem,
    /// o identificador muda e o progresso antigo NÃO é misturado com o novo.
    /// </summary>
    public static string Identificar(PedidoTranscricao p, IEnumerable<string> arquivos)
    {
        var sb = new StringBuilder($"v{VersaoFormato}|{p.Modelo}|{p.ParteEfetivaS}|{p.RepetirPrompt}|");
        sb.Append(Path.GetFullPath(p.ArquivoOrigem).ToLowerInvariant());
        foreach (var a in arquivos)
        {
            var f = new FileInfo(a);
            sb.Append($"|{f.Name}:{f.Length}:{f.LastWriteTimeUtc.Ticks}");
        }
        foreach (var t in p.Glossario?.Termos ?? []) sb.Append('|').Append(t);
        return "job_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    public static TrabalhoSalvo? Carregar(string pasta)
    {
        var c = Path.Combine(pasta, NomeManifesto);
        try
        {
            if (!File.Exists(c)) return null;
            var t = JsonSerializer.Deserialize<TrabalhoSalvo>(File.ReadAllText(c));
            if (t is null || t.Versao != VersaoFormato) return null;
            t.Pasta = pasta;
            return t;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Salvar(string pasta)
    {
        Pasta = pasta;
        Atualizado = DateTime.Now;
        var tmp = Path.Combine(pasta, NomeManifesto + ".tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, Path.Combine(pasta, NomeManifesto), overwrite: true);
    }

    /// <summary>Etapas prontas e total (cada parte conta uma vez por passada).</summary>
    public (int Prontas, int Total) Andamento()
    {
        var passadas = Glossario.Count > 0 ? 2 : 1;
        int prontas = 0;
        for (int p = 1; p <= passadas; p++)
            for (int i = 0; i < Partes.Count; i++)
                if (File.Exists(ArquivoParte(Pasta, p, i))) prontas++;
        return (prontas, Partes.Count * passadas);
    }

    public static bool EmUso(string pasta)
    {
        var trava = Path.Combine(pasta, NomeTrava);
        if (!File.Exists(trava)) return false;
        try { using var _ = new FileStream(trava, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (IOException) { return true; }
    }

    /// <summary>Trabalhos interrompidos (não em uso), do mais recente para o mais antigo.</summary>
    public static List<TrabalhoSalvo> Pendentes(string pastaTrabalho)
    {
        if (!Directory.Exists(pastaTrabalho)) return [];
        return Directory.GetDirectories(pastaTrabalho, "job_*")
            .Where(d => !EmUso(d))
            .Select(Carregar).OfType<TrabalhoSalvo>()
            .Where(t => t.AudioPronto && t.Andamento().Prontas > 0)
            .OrderByDescending(t => t.Atualizado).ToList();
    }

    public static void Apagar(string pasta)
    {
        try { Directory.Delete(pasta, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* em uso: fica para a limpeza futura */ }
    }

    /// <summary>
    /// Libera espaço: remove progresso abandonado há muito tempo e sobras sem nenhuma etapa pronta
    /// (ex.: queda de energia antes de a primeira parte terminar).
    /// </summary>
    public static void LimparAntigos(string pastaTrabalho, TimeSpan idade)
    {
        if (!Directory.Exists(pastaTrabalho)) return;
        foreach (var d in Directory.GetDirectories(pastaTrabalho, "job_*"))
        {
            if (EmUso(d)) continue;
            var t = Carregar(d);
            if (t is null || t.Andamento().Prontas == 0 || DateTime.Now - t.Atualizado > idade)
                Apagar(d);
        }
    }
}
