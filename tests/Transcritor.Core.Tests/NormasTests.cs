using Transcritor.Core.Texto;

namespace Transcritor.Core.Tests;

/// <summary>Comportamentos que NÃO podem regredir (regras de fidelidade do produto).</summary>
public class NormasTests
{
    [Fact]
    public void Grafia_NaoTrocaPorSemelhancaParcial()
    {
        // 'Datasol' ≠ 'Datasul' foneticamente (só parecido) → não pode ser trocado no texto
        var seg = new Segmento(0, 2000, [new Palavra(" contrato", 0, 500, 0.9), new Palavra(" Datasol", 500, 1000, 0.9)]);
        var log = PosProcessador.AplicarGrafia([seg], new Glossario(["Datasul"]));
        Assert.Empty(log);
        Assert.Equal("contrato Datasol", seg.Texto);
    }

    [Fact]
    public void Grafia_TrocaQuandoPronunciaIdentica()
    {
        var seg = new Segmento(0, 2000, [new Palavra(" a", 0, 200, 0.9), new Palavra(" Tainara.", 200, 900, 0.8)]);
        var log = PosProcessador.AplicarGrafia([seg], new Glossario(["Thaynara"]));
        Assert.Single(log);
        Assert.Equal("a Thaynara.", seg.Texto);
    }

    [Fact]
    public void Densidade_RemoveTextoSemAudio_MantemFalaNormal()
    {
        List<Segmento> segs =
        [
            new(0, 3000, "eu vou mostrar o sistema agora".Split(' ').Select((w, i) => new Palavra(" " + w, i * 500, i * 500 + 400, 0.9)).ToList()),
            new(3000, 3100, "eu vou mostrar o sistema agora".Split(' ').Select(w => new Palavra(" " + w, 3000, 3100, 0.9)).ToList()),
        ];
        var (mantidos, removidos) = PosProcessador.Filtrar(segs, new OpcoesPos());
        Assert.Single(mantidos);
        Assert.Single(removidos);
        Assert.StartsWith("[00:00:03] DENSIDADE", removidos[0]);
    }

    [Fact]
    public void Marcacao_MantemPontuacaoForaDoColchete()
    {
        var seg = new Segmento(0, 1000, [new Palavra(" Thaynara,", 0, 500, 0.2), new Palavra(" disse", 500, 900, 0.95)]);
        Assert.Equal("[00:00:00] [Thaynara?], disse\n", PosProcessador.Renderizar([seg], new OpcoesPos()));
    }

    [Fact]
    public void Ts_FormataHorasMinutosSegundos() => Assert.Equal("01:02:03", PosProcessador.Ts(3_723_999));
}
