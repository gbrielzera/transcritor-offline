using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Transcritor.Core.Texto;

/// <summary>
/// Chave aproximada de pronúncia em PT-BR. Usada para (1) escolher termos do glossário parecidos
/// com o que foi ouvido e (2) corrigir só a GRAFIA quando a pronúncia é idêntica.
/// Porte fiel de bench/selecionar_termos.py (testes de paridade garantem a equivalência).
/// </summary>
public static class Fonetica
{
    private static readonly (Regex De, string Para)[] Regras =
    [
        (new(@"ph"), "f"), (new(@"th"), "t"), (new(@"sch"), "x"), (new(@"sh"), "x"), (new(@"ch"), "x"),
        (new(@"lh"), "li"), (new(@"nh"), "ni"), (new(@"qu([ei])"), "k$1"), (new(@"gu([ei])"), "g$1"),
        (new(@"c([ei])"), "s$1"), (new(@"ç"), "s"), (new(@"ss"), "s"), (new(@"z"), "s"), (new(@"c"), "k"), (new(@"q"), "k"),
        (new(@"w"), "u"), (new(@"y"), "i"), (new(@"x"), "s"), (new(@"^h"), ""), (new(@" h"), " "), (new(@"j"), "g"),
        (new(@"(.)\1+"), "$1"),
        (new(@"e\b"), "i"), (new(@"o\b"), "u"),
    ];

    private static readonly Regex NaoAlfanum = new(@"[^a-z0-9 ]", RegexOptions.CultureInvariant);

    public static string Chave(string texto)
    {
        var t = texto.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(t.Length);
        foreach (var c in t)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        t = NaoAlfanum.Replace(sb.ToString(), "");
        foreach (var (de, para) in Regras)
            t = de.Replace(t, para);
        return t.Replace(" ", "");
    }

    /// <summary>Similaridade no estilo difflib.SequenceMatcher.ratio() (Ratcliff/Obershelp).</summary>
    public static double Similaridade(string a, string b)
    {
        if (a.Length + b.Length == 0) return 1.0;
        return 2.0 * Coincidencias(a, 0, a.Length, b, 0, b.Length) / (a.Length + b.Length);
    }

    private static int Coincidencias(string a, int a0, int a1, string b, int b0, int b1)
    {
        // maior bloco comum (o mais à esquerda em 'a', depois em 'b', como no difflib)
        int melhorI = a0, melhorJ = b0, melhorK = 0;
        for (int i = a0; i < a1; i++)
        for (int j = b0; j < b1; j++)
        {
            int k = 0;
            while (i + k < a1 && j + k < b1 && a[i + k] == b[j + k]) k++;
            if (k > melhorK) { melhorI = i; melhorJ = j; melhorK = k; }
        }
        if (melhorK == 0) return 0;
        return melhorK
               + Coincidencias(a, a0, melhorI, b, b0, melhorJ)
               + Coincidencias(a, melhorI + melhorK, a1, b, melhorJ + melhorK, b1);
    }
}
