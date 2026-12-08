using System.Runtime.InteropServices;
using Transcritor.Core.Configuracao;
using Transcritor.Core.Gravacao;
using Transcritor.Core.Motor;
using Transcritor.Core.Texto;
using Transcritor.Core.Transcricao;

namespace Transcritor.Core.Tests;

/// <summary>Divisão em partes e retomada. Usa um motor falso (rápido) e o FFmpeg real do ambiente de desenvolvimento.</summary>
public class RetomadaTests : IDisposable
{
    private const string Modelo = "large-v3-turbo-q5_0";
    private readonly string _pasta = Path.Combine(@"D:\TranscritorDev\tmp", "retomada_" + Guid.NewGuid().ToString("N")[..8]);

    public RetomadaTests() { if (Directory.Exists(@"D:\TranscritorDev")) Directory.CreateDirectory(_pasta); }
    public void Dispose() { try { Directory.Delete(_pasta, true); } catch { } }

    /// <summary>Ruído contínuo com silêncio nos intervalos informados (segundos).</summary>
    private static string CriarAudio(string caminho, int segundos, params (double De, double Ate)[] silencios)
    {
        using var w = new EscritorWav(caminho, 16000);
        var r = new Random(1);
        var bloco = new float[1600];
        for (int i = 0; i < segundos * 10; i++)
        {
            var t = i / 10.0;
            var mudo = silencios.Any(s => t >= s.De && t < s.Ate);
            for (int j = 0; j < bloco.Length; j++) bloco[j] = mudo ? 0 : (float)(r.NextDouble() - 0.5) * 0.5f;
            w.Escrever(bloco);
        }
        return caminho;
    }

    private static short[] Amostras(string wav)
    {
        var b = File.ReadAllBytes(wav);
        using var s = new MemoryStream(b);
        var (pos, n) = DivisorAudio.LocalizarDados(s);
        return MemoryMarshal.Cast<byte, short>(b.AsSpan((int)pos, (int)n * 2)).ToArray();
    }

    [Fact]
    public void Divisao_CortaNosSilencios_SemPerderNemRepetirAmostras()
    {
        if (!Directory.Exists(_pasta)) return;
        var wav = CriarAudio(Path.Combine(_pasta, "a.wav"), 100, (27, 28), (63, 64), (88, 89));
        var partes = DivisorAudio.Planejar(wav, 30);

        Assert.Equal(4, partes.Count);
        var cortes = partes.Skip(1).Select(p => p.Inicio / 16000.0).ToList();
        Assert.InRange(cortes[0], 27, 28);
        Assert.InRange(cortes[1], 63, 64);
        Assert.InRange(cortes[2], 88, 89);

        var juntas = new List<short>();
        foreach (var (p, i) in partes.Select((p, i) => (p, i)))
        {
            var destino = Path.Combine(_pasta, $"p{i}.wav");
            DivisorAudio.Extrair(wav, p, destino);
            juntas.AddRange(Amostras(destino));
        }
        Assert.Equal(Amostras(wav), juntas);
    }

    [Theory]
    [InlineData(20, 30)]    // curto: uma parte só
    [InlineData(35, 30)]    // sobra pequena não vira parte separada
    [InlineData(100, 0)]    // divisão desligada
    public void Divisao_NaoDivideQuandoNaoPrecisa(int segundos, int parte)
    {
        if (!Directory.Exists(_pasta)) return;
        var wav = CriarAudio(Path.Combine(_pasta, "b.wav"), segundos);
        var p = Assert.Single(DivisorAudio.Planejar(wav, parte));
        Assert.Equal(segundos * 16000, p.Amostras);
    }

    /// <summary>Motor falso: cada chamada "ouve" a palavra seguinte; pode falhar numa chamada específica.</summary>
    private sealed class MotorFalso(int falharNaChamada = int.MaxValue) : IMotorTranscricao
    {
        public List<OpcoesMotor> Chamadas { get; } = [];

        public Task<string> TranscreverAsync(string wav16k, string baseSaida, OpcoesMotor op, IProgress<double>? progresso, CancellationToken ct)
        {
            if (Chamadas.Count + 1 == falharNaChamada) throw new ErroTranscricao("queda simulada");
            Chamadas.Add(op);
            var palavra = op.Prompt == PedidoTranscricao.DicaPontuacao ? "Tainara" : "corrigida";   // 1ª × 2ª passada
            var unica = "n" + Guid.NewGuid().ToString("N")[..8];   // frases iguais seriam removidas como repetição
            var json = baseSaida + ".json";
            File.WriteAllText(json, $$"""
                {"transcription":[{"offsets":{"from":1000,"to":2000},"text":" {{palavra}} {{unica}}",
                 "tokens":[{"text":" {{palavra}}","offsets":{"from":1000,"to":1500},"p":0.9},
                           {"text":" {{unica}}","offsets":{"from":1500,"to":2000},"p":0.9}]}]}
                """);
            return Task.FromResult(json);
        }
    }

    private sealed class Coletor(Action<Etapa> acao) : IProgress<Etapa>
    {
        public void Report(Etapa value) => acao(value);
    }

    private (ServicoTranscricao Servico, PedidoTranscricao Pedido, Caminhos Caminhos)? Montar(IMotorTranscricao motor, Glossario? gl = null)
    {
        var ff = Directory.Exists(@"D:\TranscritorDev\tools\ffmpeg")
            ? Directory.GetFiles(@"D:\TranscritorDev\tools\ffmpeg", "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault() : null;
        if (ff is null) return null;
        var c = new Caminhos(@"D:\TranscritorDev\tools\whisper\Release\whisper-cli.exe", ff, @"D:\TranscritorDev\models",
                             Path.Combine(_pasta, "trabalho"));
        if (c.Verificar(Modelo).Count > 0) return null;
        var entrada = Path.Combine(_pasta, "entrada.wav");
        if (!File.Exists(entrada)) CriarAudio(entrada, 100, (29, 30), (59, 60), (89, 90));
        return (new ServicoTranscricao(c, motor), new PedidoTranscricao(entrada, Modelo, Glossario: gl, DuracaoParteS: 30), c);
    }

    [Fact]
    public async Task Interrompida_ContinuaDeOndeParou_ComTemposCorretos()
    {
        var primeiro = new MotorFalso(falharNaChamada: 3);
        if (Montar(primeiro) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));

        var salvo = m.Servico.ConsultarRetomada(m.Pedido);
        Assert.NotNull(salvo);
        Assert.Equal((2, 4), salvo.Andamento());
        Assert.Empty(Directory.GetFiles(salvo.Pasta, "parte_*"));          // não acumula áudio temporário

        var segundo = new MotorFalso();
        var etapas = new List<Etapa>();
        var r = await new ServicoTranscricao(m.Caminhos, segundo)
            .TranscreverAsync(m.Pedido, new Coletor(etapas.Add), default);

        Assert.Equal(2, segundo.Chamadas.Count);                            // só as 2 partes que faltavam
        // andamento: retoma já na metade, na parte 3, sem contar o que estava pronto no ritmo desta execução
        var primeira = etapas.First(e => e.Detalhe is not null);
        Assert.Equal((3, 4), (primeira.Detalhe!.Parte, primeira.Detalhe.Partes));
        Assert.Equal(0, primeira.Detalhe.AudioFeitoNestaSessaoS);
        Assert.InRange(primeira.Detalhe.AudioRestanteS, 35, 45);            // ~40 s dos 100 s
        Assert.InRange(primeira.Fracao, 0.5, 0.7);
        Assert.Equal(etapas.Select(e => e.Fracao).OrderBy(f => f), etapas.Select(e => e.Fracao));   // nunca volta
        var tempos = r.Texto.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l[..10]).ToList();
        Assert.Equal(4, tempos.Count);
        Assert.Equal("[00:00:01]", tempos[0]);
        Assert.Matches(@"\[00:00:(29|30|31)\]", tempos[1]);                  // deslocamento da 2ª parte
        Assert.Matches(@"\[00:01:(29|30|31)\]", tempos[3]);
        Assert.False(Directory.Exists(salvo.Pasta));                        // concluiu: apagou o progresso
    }

    [Fact]
    public async Task Glossario_InterrompidoNa2aPassada_NaoRefazA1a()
    {
        var gl = new Glossario(["Thaynara"]);
        var primeiro = new MotorFalso(falharNaChamada: 6);                  // 4 da 1ª passada + 1 da 2ª
        if (Montar(primeiro, gl) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
        Assert.Equal((5, 8), m.Servico.ConsultarRetomada(m.Pedido)!.Andamento());

        var segundo = new MotorFalso();
        var r = await new ServicoTranscricao(m.Caminhos, segundo).TranscreverAsync(m.Pedido, null, default);

        Assert.Equal(3, segundo.Chamadas.Count);
        Assert.All(segundo.Chamadas, op => Assert.Equal(PedidoTranscricao.DicaPontuacao + " Thaynara.", op.Prompt));
        Assert.All(segundo.Chamadas, op => Assert.True(op.RepetirPrompt));   // padrão medido em docs/05
        Assert.Contains("Thaynara", r.TermosUsados);
        Assert.Equal(4, r.Texto.Split("corrigida").Length - 1);             // texto final vem da 2ª passada
    }

    [Fact]
    public async Task OutroModeloOuArquivoAlterado_NaoReaproveitaProgresso()
    {
        if (Montar(new MotorFalso(falharNaChamada: 2)) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
        Assert.NotNull(m.Servico.ConsultarRetomada(m.Pedido));
        Assert.Null(m.Servico.ConsultarRetomada(m.Pedido with { Glossario = new Glossario(["SAP"]) }));

        File.SetLastWriteTimeUtc(m.Pedido.ArquivoOrigem, DateTime.UtcNow.AddMinutes(1));
        Assert.Null(m.Servico.ConsultarRetomada(m.Pedido));
    }

    [Fact]
    public async Task ParteDanificada_EhRefeita()
    {
        if (Montar(new MotorFalso(falharNaChamada: 3)) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
        var pasta = m.Servico.ConsultarRetomada(m.Pedido)!.Pasta;
        File.WriteAllText(TrabalhoSalvo.ArquivoParte(pasta, 1, 0), "{\"transcription\":[{\"offs");   // gravação cortada

        var motor = new MotorFalso();
        await new ServicoTranscricao(m.Caminhos, motor).TranscreverAsync(m.Pedido, null, default);
        Assert.Equal(3, motor.Chamadas.Count);
    }

    [Theory]
    [InlineData(false, null, 0)]      // padrão sem glossário: arquivo inteiro (dividir piorou a precisão)
    [InlineData(true, null, 300)]     // com glossário: partes, para escolher os termos por trecho
    [InlineData(false, 300, 300)]     // opção "salvar o andamento"
    [InlineData(true, 0, 0)]          // valor explícito sempre vale
    public void TamanhoDaParte_Automatico(bool comGlossario, int? pedido, int esperado)
    {
        var p = new PedidoTranscricao("a.wav", Modelo, Glossario: comGlossario ? new Glossario(["SAP"]) : null,
                                      DuracaoParteS: pedido);
        Assert.Equal(esperado, p.ParteEfetivaS);
    }

    [Fact]
    public async Task ParouSemNadaPronto_NaoOfereceRetomadaNemGuardaAudio()
    {
        if (Montar(new MotorFalso(falharNaChamada: 1)) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
        Assert.Null(m.Servico.ConsultarRetomada(m.Pedido));
        Assert.Empty(Directory.GetDirectories(m.Caminhos.PastaTrabalho));
    }

    [Fact]
    public async Task SobraDeQuedaDeEnergiaSemEtapaPronta_NaoEhListada_EEhApagada()
    {
        if (Montar(new MotorFalso(falharNaChamada: 2)) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
        var pasta = m.Servico.ConsultarRetomada(m.Pedido)!.Pasta;
        File.Delete(TrabalhoSalvo.ArquivoParte(pasta, 1, 0));   // como se a luz caísse antes da 1ª parte terminar

        Assert.Null(m.Servico.ConsultarRetomada(m.Pedido));
        Assert.Empty(TrabalhoSalvo.Pendentes(m.Caminhos.PastaTrabalho));
        TrabalhoSalvo.LimparAntigos(m.Caminhos.PastaTrabalho, TimeSpan.FromDays(30));
        Assert.False(Directory.Exists(pasta));
    }

    [Fact]
    public async Task TrabalhoEmUso_NaoEhListadoNemAceitoDuasVezes()
    {
        if (Montar(new MotorFalso(falharNaChamada: 2)) is not { } m) return;
        await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
        var pasta = Assert.Single(TrabalhoSalvo.Pendentes(m.Caminhos.PastaTrabalho)).Pasta;

        using (new FileStream(Path.Combine(pasta, TrabalhoSalvo.NomeTrava), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(TrabalhoSalvo.Pendentes(m.Caminhos.PastaTrabalho));
            var ex = await Assert.ThrowsAsync<ErroTranscricao>(() => m.Servico.TranscreverAsync(m.Pedido, null, default));
            Assert.Contains("outra janela", ex.Message);
        }
        Assert.True(Directory.Exists(pasta));                               // a recusa não apaga o progresso alheio
    }
}
