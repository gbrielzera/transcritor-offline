using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Transcritor.Core.Motor;

/// <summary>
/// O whisper-cli lê os argumentos na página de código do Windows (1252 no Brasil), mas o modelo espera UTF-8:
/// um termo como "Jéssica" chegava com os acentos corrompidos. Aqui o texto é preparado para que os BYTES
/// recebidos pelo motor sejam exatamente o UTF-8 do original.
/// </summary>
public static class ArgumentoUtf8
{
    private const uint PaginaAnsi = 0;          // CP_ACP
    private const uint PaginaUtf8 = 65001;

    public static string Preparar(string texto)
    {
        if (Ascii.IsValid(texto) || !OperatingSystem.IsWindows() || GetACP() == PaginaUtf8) return texto;

        var utf8 = Encoding.UTF8.GetBytes(texto);
        var letras = new char[utf8.Length];
        var n = MultiByteToWideChar(PaginaAnsi, 0, utf8, utf8.Length, letras, letras.Length);
        var preparado = new string(letras, 0, n);

        // confere a volta; em páginas de código onde ela não é exata, é melhor mandar sem acentos do que corrompido
        var volta = new byte[utf8.Length * 2];
        var m = WideCharToMultiByte(PaginaAnsi, 0, preparado, preparado.Length, volta, volta.Length, 0, 0);
        return volta.AsSpan(0, m).SequenceEqual(utf8) ? preparado : SemAcentos(texto);
    }

    public static string SemAcentos(string texto) => new(texto.Normalize(NormalizationForm.FormD)
        .Where(c => char.IsAscii(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    [DllImport("kernel32.dll")]
    private static extern uint GetACP();

    [DllImport("kernel32.dll")]
    private static extern int MultiByteToWideChar(uint pagina, uint flags, byte[] origem, int bytes,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] destino, int letras);

    [DllImport("kernel32.dll")]
    private static extern int WideCharToMultiByte(uint pagina, uint flags,
        [MarshalAs(UnmanagedType.LPWStr)] string origem, int letras, [Out] byte[] destino, int bytes,
        nint padrao, nint usouPadrao);
}
