using System.Text;

namespace Transcritor.Core.Exportacao;

public static class ExportadorTxt
{
    /// <summary>Nome padrão: AAAA-MM-DD_HHMM_&lt;nome do arquivo original&gt;.txt, sem caracteres inválidos.</summary>
    public static string NomePadrao(string arquivoOrigem, DateTime quando)
    {
        var baseNome = Path.GetFileNameWithoutExtension(arquivoOrigem);
        var invalidos = Path.GetInvalidFileNameChars();
        var limpo = new string(baseNome.Select(c => invalidos.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (limpo.Length == 0) limpo = "transcricao";
        if (limpo.Length > 80) limpo = limpo[..80].TrimEnd(' ', '.');
        return $"{quando:yyyy-MM-dd_HHmm}_{limpo}.txt";
    }

    /// <summary>
    /// Grava em UTF-8 (com BOM, para o Bloco de Notas/Word antigos reconhecerem os acentos).
    /// Escreve primeiro num arquivo temporário e só então substitui: uma queda no meio não corrompe o destino.
    /// A confirmação de sobrescrita é responsabilidade da interface.
    /// </summary>
    public static void Salvar(string caminho, string texto, string? cabecalho = null)
    {
        var conteudo = (cabecalho is null ? "" : cabecalho + Environment.NewLine + Environment.NewLine)
                       + texto.ReplaceLineEndings(Environment.NewLine);
        var tmp = caminho + ".tmp";
        File.WriteAllText(tmp, conteudo, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        File.Move(tmp, caminho, overwrite: true);
    }
}
