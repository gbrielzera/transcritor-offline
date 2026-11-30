using System.Buffers.Binary;
using Transcritor.Core.Gravacao;

namespace Transcritor.Core.Tests;

public class GravacaoTests : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "gravacao_testes_" + Guid.NewGuid().ToString("N")[..8]);

    public GravacaoTests() => Directory.CreateDirectory(_pasta);
    public void Dispose() { try { Directory.Delete(_pasta, true); } catch { } }

    private const int Taxa = 48000;

    /// <summary>Pacote estéreo float32 de 10 ms com valor constante (L, R).</summary>
    private static byte[] PacoteFloat(int quadros, float l, float r)
    {
        var b = new byte[quadros * 2 * 4];
        for (int i = 0; i < quadros; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(i * 8), l);
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(i * 8 + 4), r);
        }
        return b;
    }

    private static (int Taxa, short[] Amostras) LerWav(string caminho)
    {
        var b = File.ReadAllBytes(caminho);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(b, 0, 4));
        var dados = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(40));
        Assert.Equal(b.Length - 44, dados);                                    // cabeçalho coerente com o arquivo
        Assert.Equal(b.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4)));
        var a = new short[dados / 2];
        for (int i = 0; i < a.Length; i++) a[i] = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(44 + i * 2));
        return (BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(24)), a);
    }

    [Fact]
    public void EstereoFloat_ViraMono16_ComMediaESaturacao()
    {
        var c = Path.Combine(_pasta, "a.wav");
        using (var f = new FaixaGravacao(c, Taxa, preencherLacunas: false))
        {
            f.Receber(PacoteFloat(480, 0.5f, 0.0f), 2, true, TimeSpan.FromMilliseconds(10));   // média 0,25
            f.Receber(PacoteFloat(480, 2.0f, 2.0f), 2, true, TimeSpan.FromMilliseconds(20));   // satura em +1
            Assert.Equal(2.0f, f.UltimoPico);
        }
        var (taxa, a) = LerWav(c);
        Assert.Equal(Taxa, taxa);
        Assert.Equal(960, a.Length);
        Assert.Equal((short)Math.Round(0.25 * short.MaxValue), a[0]);
        Assert.Equal(short.MaxValue, a[^1]);
    }

    [Fact]
    public void Loopback_LacunaSemSom_EhPreenchidaComSilencio_EFaixasFicamAlinhadas()
    {
        var c = Path.Combine(_pasta, "sis.wav");
        using (var f = new FaixaGravacao(c, Taxa, preencherLacunas: true))
        {
            // 1 s de áudio tocando, depois 3 s sem nada (o Windows não entrega pacotes), depois mais 10 ms
            for (int i = 1; i <= 100; i++) f.Receber(PacoteFloat(480, 0.1f, 0.1f), 2, true, TimeSpan.FromMilliseconds(10 * i));
            f.Receber(PacoteFloat(480, 0.2f, 0.2f), 2, true, TimeSpan.FromMilliseconds(4010));
            f.CompletarAte(TimeSpan.FromSeconds(5));
        }
        var (_, a) = LerWav(c);
        Assert.Equal(5 * Taxa, a.Length);                         // alinhada ao relógio: 5 s exatos
        Assert.Equal(0, a[2 * Taxa]);                              // silêncio no meio da lacuna
        Assert.NotEqual(0, a[4 * Taxa]);                           // o pacote de 4,0 s caiu no lugar certo
        Assert.Equal(0, a[4 * Taxa - 10]);
    }

    [Fact]
    public void Microfone_PequenaVariacaoDeRelogio_NaoInsereSilencio()
    {
        var c = Path.Combine(_pasta, "mic.wav");
        using (var f = new FaixaGravacao(c, Taxa, preencherLacunas: true))
            // pacotes chegando com atraso irregular de até 100 ms (abaixo da tolerância de 150 ms)
            for (int i = 1; i <= 200; i++)
                f.Receber(PacoteFloat(480, 0.3f, 0.3f), 2, true, TimeSpan.FromMilliseconds(10 * i + (i % 7 == 0 ? 100 : 0)));
        var (_, a) = LerWav(c);
        Assert.Equal(200 * 480, a.Length);
        Assert.DoesNotContain((short)0, a);
    }

    [Fact]
    public void Pcm16_TambemEhAceito()
    {
        var c = Path.Combine(_pasta, "p.wav");
        var b = new byte[480 * 2];
        for (int i = 0; i < 480; i++) BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(i * 2), 1000);
        using (var f = new FaixaGravacao(c, 16000, false)) f.Receber(b, 1, false, TimeSpan.FromMilliseconds(30));
        var (taxa, a) = LerWav(c);
        Assert.Equal(16000, taxa);
        Assert.All(a, v => Assert.InRange(v, 999, 1001));
    }

    [Fact]
    public void GravacaoInterrompida_EhReparada()
    {
        var sub = Path.Combine(_pasta, "2026-11-29_1500_reuniao");
        Directory.CreateDirectory(sub);
        new InfoGravacao { Inicio = DateTime.Now, Faixas = [InfoGravacao.Microfone] }.Salvar(sub);   // status "gravando"
        var wav = Path.Combine(sub, InfoGravacao.Microfone);
        var w = new EscritorWav(wav, 16000);
        w.Escrever(new float[16000 * 3]);     // 3 s escritos...
        w.Descarregar();                      // ...cabeçalho diz 3 s
        w.Escrever(new float[16000 * 2]);     // +2 s que nunca chegaram ao cabeçalho (queda de energia)
        // simula o travamento: não chama Dispose, só libera o handle via GC do FileStream interno
        typeof(EscritorWav).GetField("_fs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(w).As<FileStream>().Dispose();

        var recuperadas = InfoGravacao.RecuperarInterrompidas(_pasta);

        Assert.Single(recuperadas);
        var info = InfoGravacao.Carregar(sub)!;
        Assert.Equal("recuperada", info.Status);
        Assert.Equal(5.0, info.DuracaoS, 2);
        Assert.Equal(5 * 16000, LerWav(wav).Amostras.Length);
    }

    [Fact]
    public void GravacaoConcluida_NaoEhTocada()
    {
        var sub = Path.Combine(_pasta, "ok");
        Directory.CreateDirectory(sub);
        new InfoGravacao { Status = "concluida" }.Salvar(sub);
        Assert.Empty(InfoGravacao.RecuperarInterrompidas(_pasta));
    }
}

internal static class Ext
{
    public static T As<T>(this object? o) => (T)o!;
}
