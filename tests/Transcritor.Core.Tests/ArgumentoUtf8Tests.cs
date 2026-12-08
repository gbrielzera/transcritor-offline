using System.Diagnostics;
using System.Text;
using Transcritor.Core.Motor;

namespace Transcritor.Core.Tests;

public class ArgumentoUtf8Tests
{
    [Fact]
    public void SemAcento_PassaIgual()
    {
        Assert.Equal("Rodrigo, SAP, Power BI.", ArgumentoUtf8.Preparar("Rodrigo, SAP, Power BI."));
    }

    [Fact]
    public void SemAcentos_TiraSoOsAcentos()
    {
        Assert.Equal("Jessica, Avila, acao e coracao", ArgumentoUtf8.SemAcentos("Jéssica, Ávila, ação e coração"));
    }

    /// <summary>
    /// Prova com o motor real: ele repete na mensagem de erro o nome de arquivo recebido; os bytes têm de ser UTF-8.
    /// "Á" cobre o byte 0x81, que não tem letra na página 1252.
    /// </summary>
    [Fact]
    public async Task MotorReal_RecebeOsAcentosEmUtf8()
    {
        const string motor = @"D:\TranscritorDev\tools\whisper\Release\whisper-cli.exe";
        if (!File.Exists(motor)) return;
        const string nome = "inexistente_Ávila_Jéssica_ção.wav";

        var psi = new ProcessStartInfo(motor)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(ArgumentoUtf8.Preparar(nome));
        using var p = Process.Start(psi)!;
        var erro = new MemoryStream();
        var saida = p.StandardOutput.ReadToEndAsync();
        await p.StandardError.BaseStream.CopyToAsync(erro);
        await saida;
        await p.WaitForExitAsync();

        Assert.True(erro.ToArray().AsSpan().IndexOf(Encoding.UTF8.GetBytes(nome)) >= 0,
                    Encoding.UTF8.GetString(erro.ToArray()));
    }
}
