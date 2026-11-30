using System.Diagnostics;
using System.Text;

namespace Transcritor.Core.Motor;

/// <summary>Executa um .exe externo com prioridade baixa, leitura de saída linha a linha e cancelamento real.</summary>
internal static class ProcessoExterno
{
    public sealed record Resultado(int CodigoSaida, string UltimasLinhas, long PicoMemoriaBytes);

    public static async Task<Resultado> ExecutarAsync(
        string exe, IEnumerable<string> argumentos, Action<string>? aoLerLinha,
        bool prioridadeBaixa, CancellationToken ct, string? diretorio = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = diretorio ?? Path.GetDirectoryName(exe)!,
        };
        foreach (var a in argumentos) psi.ArgumentList.Add(a);   // sem montar string: caminhos com espaço/acentos são seguros

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var cauda = new Queue<string>();
        void Ler(string? linha)
        {
            if (linha is null) return;
            lock (cauda)
            {
                cauda.Enqueue(linha);
                if (cauda.Count > 40) cauda.Dequeue();
            }
            aoLerLinha?.Invoke(linha);
        }
        p.OutputDataReceived += (_, e) => Ler(e.Data);
        p.ErrorDataReceived += (_, e) => Ler(e.Data);

        if (!p.Start()) throw new InvalidOperationException($"Não foi possível iniciar {exe}");
        if (prioridadeBaixa)
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { /* já terminou */ }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        long pico = 0;
        using var reg = ct.Register(() => { try { p.Kill(entireProcessTree: true); } catch { /* já saiu */ } });
        while (!p.HasExited)
        {
            try { p.Refresh(); pico = Math.Max(pico, p.PeakWorkingSet64); } catch { /* corrida com o término */ }
            try { await Task.Delay(500, ct); } catch (TaskCanceledException) { break; }
        }
        await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        string ultimas;
        lock (cauda) ultimas = string.Join(Environment.NewLine, cauda);
        return new Resultado(p.ExitCode, ultimas, pico);
    }
}
