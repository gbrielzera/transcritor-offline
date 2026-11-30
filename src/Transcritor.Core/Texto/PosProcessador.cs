using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Transcritor.Core.Texto;

public sealed class Palavra(string texto, int iniMs, int fimMs, double prob)
{
    public string Texto { get; set; } = texto;
    public int IniMs { get; } = iniMs;
    public int FimMs { get; set; } = fimMs;
    public double Prob { get; set; } = prob;
}

public sealed class Segmento(int iniMs, int fimMs, List<Palavra> palavras)
{
    public int IniMs { get; } = iniMs;
    public int FimMs { get; } = fimMs;
    public List<Palavra> Palavras { get; set; } = palavras;
    public string Texto => string.Concat(Palavras.Select(p => p.Texto)).Trim();
}

public sealed record OpcoesPos(
    double LimiarConfianca = 0.40,   // abaixo disso a palavra vira [palavra?]
    double PausaParagrafoS = 2.0,    // pausa que abre novo parágrafo
    double MaxParagrafoS = 60.0,     // quebra no fim de frase após esse tempo (força em 1,5×)
    int MaxRepeticoes = 2,
    double MaxPalavrasPorS = 8.0);   // fala humana ~2–4 palavras/s

public sealed record ResultadoPos(string Texto, IReadOnlyList<string> Registro, int PalavrasMarcadas);

/// <summary>
/// Pós-processamento do JSON completo do whisper-cli (-ojf). Só faz operações verificáveis e registradas:
/// remove texto sem áudio (densidade impossível), frases-fantasma, repetições em loop; ajusta a grafia
/// de termos do glossário com pronúncia idêntica; marca baixa confiança; monta parágrafos com [hh:mm:ss].
/// Nada é reescrito por modelo generativo. Porte fiel de bench/pos_processar.py.
/// </summary>
public static class PosProcessador
{
    private static readonly string[] Fantasmas =
    [
        @"legenda(s|do|da)? (por|pela|de)\b.*",
        @".*amara\.org.*",
        @"legendas? pela comunidade.*",
        @"(transcri[çc][ãa]o|tradu[çc][ãa]o|revis[ãa]o) (e|por|de)\b.*(legenda|amara).*",
        @"inscreva-se no canal.*",
        @"(obrigad[oa] )?por assistir[.!]*",
        @"subt[íi]tulos? (por|realizados).*",
    ];

    private static readonly Regex[] FantasmasRe =
        Fantasmas.Select(p => new Regex($@"^\s*{p}\s*$", RegexOptions.IgnoreCase)).ToArray();

    private static readonly Regex TemLetra = new(@"\w");
    private static readonly Regex NaoPalavra = new(@"[^\w\s]");
    private static readonly Regex Espacos = new(@"\s+");
    private static readonly Regex FimDeFrase = new(@"[.!?]$");
    private static readonly Regex NucleoPontuacao = new(@"^(.*?)([.,;:!?]*)$");
    private static readonly Regex NucleoMarcacao = new(@"^(.*?\w)(\W*)$");

    public static string Norm(string t)
    {
        t = t.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        return Espacos.Replace(NaoPalavra.Replace(t, " "), " ").Trim();
    }

    public static string Ts(int ms)
    {
        var s = ms / 1000;
        return $"{s / 3600:00}:{s % 3600 / 60:00}:{s % 60:00}";
    }

    public static List<Segmento> LerJson(string caminhoJson)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(caminhoJson));
        var segs = new List<Segmento>();
        foreach (var s in doc.RootElement.GetProperty("transcription").EnumerateArray())
        {
            var palavras = new List<Palavra>();
            if (s.TryGetProperty("tokens", out var tokens))
                foreach (var tk in tokens.EnumerateArray())
                {
                    var txt = tk.GetProperty("text").GetString() ?? "";
                    if (txt.Length == 0 || txt.StartsWith("[_")) continue;
                    var off = tk.GetProperty("offsets");
                    int ini = off.GetProperty("from").GetInt32(), fim = off.GetProperty("to").GetInt32();
                    var p = tk.GetProperty("p").GetDouble();
                    var pontuacao = !TemLetra.IsMatch(txt);
                    if (palavras.Count > 0 && (!txt.StartsWith(' ') || pontuacao))
                    {
                        var w = palavras[^1];   // continuação (sub-token) ou pontuação colada
                        w.Texto += txt;
                        w.FimMs = fim;
                        if (!pontuacao) w.Prob = Math.Min(w.Prob, p);
                    }
                    else palavras.Add(new Palavra(txt, ini, fim, pontuacao ? 1.0 : p));
                }
            if (palavras.Count > 0)
            {
                var o = s.GetProperty("offsets");
                segs.Add(new Segmento(o.GetProperty("from").GetInt32(), o.GetProperty("to").GetInt32(), palavras));
            }
        }
        return segs;
    }

    private static IEnumerable<Segmento> Deslocar(List<Segmento> segs, int ms) =>
        ms == 0 ? segs : segs.Select(s => new Segmento(s.IniMs + ms, s.FimMs + ms,
            s.Palavras.Select(w => new Palavra(w.Texto, w.IniMs + ms, w.FimMs + ms, w.Prob)).ToList()));

    public static (List<Segmento> Mantidos, List<string> Removidos) Filtrar(List<Segmento> segs, OpcoesPos op)
    {
        var mantidos = new List<Segmento>();
        var removidos = new List<string>();
        string? ultimo = null;
        int rep = 0;
        foreach (var s in segs)
        {
            var t = s.Texto;
            var nPal = Norm(t).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            var durS = Math.Max((s.FimMs - s.IniMs) / 1000.0, 0.1);
            if (nPal >= 4 && nPal / durS > op.MaxPalavrasPorS)
            {
                removidos.Add(FormattableString.Invariant($"[{Ts(s.IniMs)}] DENSIDADE ({nPal} palavras em {durS:0.0} s): {t}"));
                continue;
            }
            if (FantasmasRe.Any(r => r.IsMatch(t)))
            {
                removidos.Add($"[{Ts(s.IniMs)}] FANTASMA: {t}");
                continue;
            }
            var n = Norm(t);
            rep = n.Length > 0 && n == ultimo ? rep + 1 : 1;
            ultimo = n;
            // frase longa (≥5 palavras) idêntica em sequência quase nunca é fala real: tolera só 1 cópia
            var limite = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 5 ? 1 : op.MaxRepeticoes;
            if (rep > limite)
            {
                removidos.Add($"[{Ts(s.IniMs)}] REPETIÇÃO #{rep}: {t}");
                continue;
            }
            s.Palavras = RemoverLoops(s.Palavras, removidos);
            mantidos.Add(s);
        }
        return (mantidos, removidos);
    }

    /// <summary>Mesmo n-grama (3–8 palavras) repetido 4+ vezes seguidas dentro do segmento.</summary>
    private static List<Palavra> RemoverLoops(List<Palavra> ws, List<string> removidos)
    {
        for (int k = 3; k <= 8; k++)
        {
            int i = 0;
            while (i + k * 4 <= ws.Count)
            {
                var bloco = ws.Skip(i).Take(k).Select(w => Norm(w.Texto)).ToArray();
                int j = i + k;
                while (j + k <= ws.Count && ws.Skip(j).Take(k).Select(w => Norm(w.Texto)).SequenceEqual(bloco))
                    j += k;
                if ((j - i) / k >= 4)
                {
                    var cortado = string.Concat(ws.Skip(i + k).Take(j - i - k).Select(w => w.Texto)).Trim();
                    removidos.Add($"[{Ts(ws[i].IniMs)}] LOOP ({(j - i) / k}× '{string.Join(' ', bloco)}'): {cortado}");
                    ws = ws.Take(i + k).Concat(ws.Skip(j)).ToList();
                }
                i++;
            }
        }
        return ws;
    }

    /// <summary>
    /// Troca a GRAFIA pela do glossário somente quando a chave fonética é IDÊNTICA e tem ≥ 5 caracteres
    /// (ex.: 'Tainara' → 'Thaynara'). Nada é trocado por semelhança parcial. Cada troca é registrada.
    /// </summary>
    public static List<string> AplicarGrafia(List<Segmento> segs, Glossario glossario)
    {
        var mapa = new Dictionary<string, string>();
        foreach (var t in glossario.Termos)
        {
            var k = Fonetica.Chave(t);
            if (k.Length >= 5) mapa.TryAdd(k, t);
        }
        var log = new List<string>();
        foreach (var s in segs)
        {
            var ws = s.Palavras;
            int i = 0;
            while (i < ws.Count)
            {
                foreach (var n in new[] { 2, 1 })   // pares primeiro ("Power BI", "E Social")
                {
                    if (i + n > ws.Count) continue;
                    var bruto = string.Concat(ws.Skip(i).Take(n).Select(w => w.Texto)).Trim();
                    var m = NucleoPontuacao.Match(bruto);
                    string nucleo = m.Groups[1].Value, pont = m.Groups[2].Value;
                    if (mapa.TryGetValue(Fonetica.Chave(nucleo), out var alvo) && nucleo != alvo)
                    {
                        log.Add($"[{Ts(ws[i].IniMs)}] GRAFIA: '{nucleo}' → '{alvo}'");
                        var novo = new Palavra(" " + alvo + pont, ws[i].IniMs, ws[i + n - 1].FimMs,
                                               ws.Skip(i).Take(n).Min(w => w.Prob));
                        ws.RemoveRange(i, n);
                        ws.Insert(i, novo);
                        break;
                    }
                }
                i++;
            }
        }
        return log;
    }

    public static string Renderizar(List<Segmento> segs, OpcoesPos op)
    {
        var paragrafos = new List<string>();
        var atual = new List<string>();
        int? iniPar = null;
        int fimAnt = 0;
        foreach (var s in segs)
        {
            bool nova = iniPar is null
                        || (s.IniMs - fimAnt) / 1000.0 >= op.PausaParagrafoS
                        || ((s.IniMs - iniPar.Value) / 1000.0 >= op.MaxParagrafoS && atual.Count > 0 && FimDeFrase.IsMatch(atual[^1]))
                        // modelos que pontuam pouco (Large-v3): força quebra em 1,5× o máximo
                        || ((s.IniMs - iniPar.Value) / 1000.0 >= op.MaxParagrafoS * 1.5 && atual.Count > 0);
            if (nova && atual.Count > 0)
            {
                paragrafos.Add($"[{Ts(iniPar!.Value)}] " + string.Join(' ', atual));
                atual.Clear();
            }
            if (nova) iniPar = s.IniMs;
            var palavras = new List<string>();
            foreach (var w in s.Palavras)
            {
                var t = w.Texto.Trim();
                if (w.Prob < op.LimiarConfianca && TemLetra.IsMatch(t))
                {
                    var m = NucleoMarcacao.Match(t);   // pontuação fica fora do colchete
                    t = m.Success ? $"[{m.Groups[1].Value}?]{m.Groups[2].Value}" : $"[{t}?]";
                }
                palavras.Add(t);
            }
            atual.Add(string.Join(' ', palavras));
            fimAnt = s.FimMs;
        }
        if (atual.Count > 0)
            paragrafos.Add($"[{Ts(iniPar!.Value)}] " + string.Join(' ', atual));
        return string.Join("\n\n", paragrafos) + "\n";
    }

    public static ResultadoPos Processar(string caminhoJson, OpcoesPos? opcoes = null, Glossario? glossario = null) =>
        Processar([(caminhoJson, 0)], opcoes, glossario);

    /// <summary>Várias partes do mesmo áudio, cada uma com seu deslocamento, tratadas como um texto só.</summary>
    public static ResultadoPos Processar(IReadOnlyList<(string Json, int DeslocamentoMs)> partes,
                                         OpcoesPos? opcoes = null, Glossario? glossario = null)
    {
        var op = opcoes ?? new OpcoesPos();
        var todos = partes.SelectMany(p => Deslocar(LerJson(p.Json), p.DeslocamentoMs)).ToList();
        var (segs, registro) = Filtrar(todos, op);
        if (glossario is { Termos.Count: > 0 })
            registro.AddRange(AplicarGrafia(segs, glossario));
        var texto = Renderizar(segs, op);
        return new ResultadoPos(texto, registro, CountOcorrencias(texto, "?]"));
    }

    private static int CountOcorrencias(string s, string sub)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
        return n;
    }
}
