using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Transcritor.App;

/// <summary>
/// Uma só instância por pasta do programa. Como o "X" deixa o app na bandeja, abrir o .exe de novo
/// deve trazer a janela que já existe (e entregar a ela o arquivo, se houver), não criar outra.
/// </summary>
public sealed class InstanciaUnica : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _nome;
    private readonly CancellationTokenSource _parar = new();

    public bool Primeira { get; }

    public InstanciaUnica(string pastaDoPrograma)
    {
        _nome = "Transcritor_" + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(pastaDoPrograma.ToLowerInvariant() + "|" + Environment.UserName)))[..16];
        _mutex = new Mutex(initiallyOwned: true, @"Local\" + _nome, out var criada);
        Primeira = criada;
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processo);

    /// <summary>Chamado pela segunda instância: pede à primeira que apareça.</summary>
    public void AvisarPrimeira(string argumento)
    {
        AllowSetForegroundWindow(-1);   // quem acabou de ser aberto pode ceder o primeiro plano
        try
        {
            using var cano = new NamedPipeClientStream(".", _nome, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            cano.Connect(3000);
            using var w = new StreamWriter(cano, Encoding.UTF8);
            w.WriteLine(argumento);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Na primeira instância: escuta pedidos. <paramref name="aoPedir"/> roda fora da thread da interface.</summary>
    public void Escutar(Action<string> aoPedir) => _ = Task.Run(async () =>
    {
        while (!_parar.IsCancellationRequested)
        {
            try
            {
                using var cano = new NamedPipeServerStream(_nome, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                                                           PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await cano.WaitForConnectionAsync(_parar.Token);
                using var r = new StreamReader(cano, Encoding.UTF8);
                aoPedir(await r.ReadLineAsync(_parar.Token) ?? "");
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { await Task.Delay(500); }
        }
    });

    public void Dispose()
    {
        _parar.Cancel();
        _mutex.Dispose();
    }
}
