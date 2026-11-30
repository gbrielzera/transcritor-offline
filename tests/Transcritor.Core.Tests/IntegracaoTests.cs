using Transcritor.Core.Configuracao;
using Transcritor.Core.Exportacao;
using Transcritor.Core.Gravacao;
using Transcritor.Core.Motor;
using Transcritor.Core.Texto;
using Transcritor.Core.Transcricao;

namespace Transcritor.Core.Tests;

/// <summary>
/// Testes com o motor REAL (whisper-cli + ffmpeg + modelo) do ambiente de desenvolvimento em D:\TranscritorDev.
/// Se o ambiente não existir (outra máquina), os testes apenas retornam.
/// </summary>
public class IntegracaoTests
{
    private const string Dev = @"D:\TranscritorDev";
    private static readonly string Ffmpeg = Directory.Exists(Path.Combine(Dev, "tools", "ffmpeg"))
        ? Directory.GetFiles(Path.Combine(Dev, "tools", "ffmpeg"), "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault() ?? ""
        : "";

    private static Caminhos? CaminhosDev()
    {
        var c = new Caminhos(Path.Combine(Dev, "tools", "whisper", "Release", "whisper-cli.exe"), Ffmpeg,
                             Path.Combine(Dev, "models"), Path.Combine(Dev, "tmp", "testes", Guid.NewGuid().ToString("N")[..8]));
        return c.Verificar("large-v3-turbo-q5_0").Count == 0 ? c : null;
    }

    [Fact]
    public async Task FluxoCompleto_TtsCurto_ComGlossario()
    {
        if (CaminhosDev() is not { } c) return;
        var origem = Path.Combine(Dev, "amostras", "tts_teste.wav");
        var tamanhoAntes = new FileInfo(origem).Length;
        var etapas = new List<Etapa>();

        var r = await new ServicoTranscricao(c).TranscreverAsync(
            new PedidoTranscricao(origem, "large-v3-turbo-q5_0", Threads: 6, Glossario: new Glossario(["Jéssica", "Rodrigo", "SAP", "Power BI"])),
            new SyncProgress<Etapa>(etapas.Add), CancellationToken.None);

        Assert.Contains("Jéssica", r.Texto);
        Assert.Contains("Power BI", r.Texto);
        Assert.StartsWith("[00:00:00]", r.Texto);
        Assert.Equal(tamanhoAntes, new FileInfo(origem).Length);          // original intocado
        Assert.Equal(1.0, etapas[^1].Fracao);
        Assert.Contains(etapas, e => e.Descricao.Contains("passada 2"));
        Assert.Empty(Directory.GetDirectories(c.PastaTrabalho));            // pasta temporária limpa
    }

    [Fact]
    public async Task Cancelamento_InterrompeOMotor_ERetomaDeOndeParou()
    {
        if (CaminhosDev() is not { } c) return;
        using var cts = new CancellationTokenSource();
        var servico = new ServicoTranscricao(c);
        var pedido = new PedidoTranscricao(Path.Combine(Dev, "amostras", "fala_3min.wav"), "large-v3-turbo-q5_0",
                                           Threads: 6, DuracaoParteS: 60);
        // cancela já dentro da 2ª parte (o motor está rodando)
        var tarefa = servico.TranscreverAsync(pedido,
            new SyncProgress<Etapa>(e => { if (e.Descricao.Contains("parte 2 de")) cts.CancelAfter(1500); }), cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);

        var salvo = servico.ConsultarRetomada(pedido);
        Assert.NotNull(salvo);
        Assert.Equal(1, salvo.Andamento().Prontas);
        Assert.Empty(Directory.GetFiles(salvo.Pasta, "parte_*"));

        var etapas = new List<Etapa>();
        var r = await servico.TranscreverAsync(pedido, new SyncProgress<Etapa>(etapas.Add), CancellationToken.None);

        Assert.DoesNotContain(etapas, e => e.Descricao.Contains("parte 1 de"));   // não refaz a parte pronta
        Assert.Contains("Power BI", r.Texto);
        Assert.Contains("[00:02:", r.Texto);                                       // tempos seguem pelo áudio inteiro
        Assert.Empty(Directory.GetDirectories(c.PastaTrabalho));
    }

    [Fact]
    public async Task PartesSoComSilencio_NaoQuebramNemInventamTexto()
    {
        if (CaminhosDev() is not { } c) return;
        // 3,8 min com blocos de 60 s de silêncio/ruído: com partes de 30 s, várias não têm fala nenhuma
        var r = await new ServicoTranscricao(c).TranscreverAsync(
            new PedidoTranscricao(Path.Combine(Dev, "amostras", "alucinacao", "teste_alucinacao.wav"), "large-v3-turbo-q5_0",
                                  Threads: 6, DuracaoParteS: 30), null, CancellationToken.None);
        var palavras = PosProcessador.Norm(System.Text.RegularExpressions.Regex.Replace(r.Texto, @"\[\d\d:\d\d:\d\d\]", " "));
        Assert.Contains("alinhamento", palavras);
        Assert.Contains("módulo financeiro", palavras);
        Assert.Contains("encerrar", palavras);
        Assert.InRange(palavras.Split(' ').Length, 25, 36);                        // 30 palavras faladas: sem invenções
    }

    [Fact]
    public async Task ArquivoCorrompido_DaMensagemClara()
    {
        if (CaminhosDev() is not { } c) return;
        var falso = Path.Combine(Path.GetTempPath(), "nao_e_audio.mp3");
        await File.WriteAllTextAsync(falso, "isto não é um arquivo de áudio");
        var ex = await Assert.ThrowsAsync<ErroTranscricao>(() =>
            new ServicoTranscricao(c).TranscreverAsync(new PedidoTranscricao(falso, "large-v3-turbo-q5_0"), null, CancellationToken.None));
        Assert.Contains("Não foi possível ler o áudio", ex.Message);
        File.Delete(falso);
    }

    [Fact]
    public async Task Gravacao_DuasFaixas_MisturaETranscreveNaOrdem()
    {
        if (CaminhosDev() is not { } c) return;
        var pasta = Path.Combine(Path.GetTempPath(), "rec_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(pasta);
        try
        {
            var a = Path.Combine(Dev, "amostras", "alucinacao");
            // microfone: frase 0 no início; sistema: frase 1 começando em 4 s (formato do gravador: 48 kHz mono 16-bit)
            await Ffmpeg_("-i", Path.Combine(a, "fala0.wav"), "-af", "apad=whole_dur=9", "-ar", "48000", "-ac", "1", "-c:a", "pcm_s16le",
                          Path.Combine(pasta, InfoGravacao.Microfone));
            await Ffmpeg_("-i", Path.Combine(a, "fala1.wav"), "-af", "adelay=4000,apad=whole_dur=9", "-ar", "48000", "-ac", "1", "-c:a", "pcm_s16le",
                          Path.Combine(pasta, InfoGravacao.Sistema));
            new InfoGravacao { Status = "concluida", Faixas = [InfoGravacao.Microfone, InfoGravacao.Sistema] }.Salvar(pasta);

            var r = await new ServicoTranscricao(c).TranscreverAsync(
                new PedidoTranscricao(pasta, "large-v3-turbo-q5_0", Threads: 6), null, CancellationToken.None);

            var t = r.Texto.ToLowerInvariant();
            var i0 = t.IndexOf("alinhamento", StringComparison.Ordinal);
            var i1 = t.IndexOf("módulo financeiro", StringComparison.Ordinal);
            Assert.True(i0 >= 0 && i1 > i0, $"esperava as duas frases em ordem; texto: {r.Texto}");
        }
        finally { Directory.Delete(pasta, true); }
    }

    private static async Task Ffmpeg_(params string[] a)
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", .. a])
                                                 { RedirectStandardError = true })!;
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
    }

    /// <summary>Regressão: o whisper-cli fechava sozinho com acentos no caminho do modelo/VAD.</summary>
    [Fact]
    public async Task PastasComAcentos_Funcionam()
    {
        if (CaminhosDev() is not { } c) return;
        var raiz = Path.Combine(Dev, "tmp", "João da Área " + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(raiz);
        var modelos = Path.Combine(raiz, "modelos");
        try
        {
            // junção (não copia os modelos): a pasta passa a ter um caminho acentuado
            var p = System.Diagnostics.Process.Start("cmd.exe", ["/c", "mklink", "/J", modelos, c.PastaModelos])!;
            await p.WaitForExitAsync();
            Assert.Equal(0, p.ExitCode);
            var entrada = Path.Combine(raiz, "apresentação nº 1.wav");
            File.Copy(Path.Combine(Dev, "amostras", "tts_teste.wav"), entrada);

            var r = await new ServicoTranscricao(c with { PastaModelos = modelos, PastaTrabalho = Path.Combine(raiz, "trabalho") })
                .TranscreverAsync(new PedidoTranscricao(entrada, "large-v3-turbo-q5_0", Threads: 6), null, CancellationToken.None);

            Assert.Contains("Power BI", r.Texto);
        }
        finally
        {
            if (Directory.Exists(modelos)) Directory.Delete(modelos);   // remove só a junção
            Directory.Delete(raiz, recursive: true);
        }
    }

    [Fact]
    public void NomePadrao_RemoveCaracteresInvalidos()
    {
        var nome = ExportadorTxt.NomePadrao(@"C:\x\Reunião: sprint/12?.mp4", new DateTime(2026, 11, 29, 14, 30, 0));
        Assert.Equal("2026-11-29_1430_12_.txt", nome);   // GetFileNameWithoutExtension corta no '/'
        Assert.Equal("2026-11-29_1430_Reunião sprint.txt",
                     ExportadorTxt.NomePadrao("Reunião sprint.mp4", new DateTime(2026, 11, 29, 14, 30, 0)));
    }

    /// <summary>IProgress síncrono (Progress&lt;T&gt; posta no pool e chegaria fora de ordem no teste).</summary>
    private sealed class SyncProgress<T>(Action<T> acao) : IProgress<T>
    {
        public void Report(T value) { lock (this) acao(value); }
    }
}
