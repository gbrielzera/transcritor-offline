using System.Text.RegularExpressions;

namespace Transcritor.Core.Texto;

/// <summary>
/// Glossário do usuário (nomes, siglas, termos técnicos). Um termo por linha; linhas com '#' são comentários.
/// </summary>
public sealed class Glossario
{
    public IReadOnlyList<string> Termos { get; }

    public Glossario(IEnumerable<string> termos) =>
        Termos = termos.Select(t => t.Trim()).Where(t => t.Length > 0 && !t.StartsWith('#')).Distinct().ToList();

    public static Glossario Carregar(string caminho) => new(File.ReadAllLines(caminho));

    public static Glossario Vazio { get; } = new([]);

    private static readonly Regex PalavraRe = new(@"[\wÀ-ÿ-]+");

    public sealed record TermoSelecionado(string Termo, double Similaridade, string Origem);

    /// <summary>
    /// 2ª passada: escolhe os termos foneticamente parecidos com algo ouvido na 1ª passada.
    /// O prompt do Whisper comporta poucos termos (~224 tokens); a lista inteira PIORA o resultado (Teste 2d).
    /// </summary>
    public IReadOnlyList<TermoSelecionado> Selecionar(string textoOuvido, double limiar = 0.72, int maximo = 25)
    {
        var ouvidas = PalavraRe.Matches(textoOuvido).Select(m => m.Value).ToArray();
        var grams = new List<(string Texto, string Chave)>();
        for (int n = 1; n <= 3; n++)
            for (int i = 0; i + n <= ouvidas.Length; i++)
            {
                var g = string.Join(' ', ouvidas, i, n);
                grams.Add((g, Fonetica.Chave(g)));
            }

        var escolhidos = new List<TermoSelecionado>();
        foreach (var termo in Termos)
        {
            var kt = Fonetica.Chave(termo);
            if (kt.Length < 2) continue;
            double melhor = 0; string origem = "";
            foreach (var (g, kg) in grams)
            {
                if (Math.Abs(kg.Length - kt.Length) > Math.Max(2, kt.Length / 2)) continue;
                var r = Fonetica.Similaridade(kt, kg);
                if (r > melhor) { melhor = r; origem = g; }
            }
            // siglas curtas exigem casamento mais forte
            var lim = kt.Length <= 3 ? Math.Max(limiar, 0.85) : limiar;
            if (melhor >= lim) escolhidos.Add(new(termo, Math.Round(melhor, 2), origem));
        }
        return escolhidos.OrderByDescending(e => e.Similaridade).Take(maximo).ToList();
    }

    /// <summary>Monta o texto do --prompt do whisper.cpp.</summary>
    public static string MontarPrompt(IEnumerable<string> termos) => string.Join(", ", termos);
}
