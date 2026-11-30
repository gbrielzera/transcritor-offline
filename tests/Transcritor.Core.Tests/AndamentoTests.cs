using Transcritor.Core.Transcricao;

namespace Transcritor.Core.Tests;

public class AndamentoTests
{
    private static Andamento A(double feito, double restante) => new(1, 1, 1, 1, 0, feito, restante);

    [Fact]
    public void NaoEstima_SemTrabalhoSuficiente()
    {
        Assert.Null(EstimadorTempo.Restante(TimeSpan.FromSeconds(10), A(100, 500)));   // pouco tempo
        Assert.Null(EstimadorTempo.Restante(TimeSpan.FromSeconds(60), A(5, 500)));     // pouco áudio
        Assert.Null(EstimadorTempo.Restante(TimeSpan.FromSeconds(60), A(0, 500)));     // nada ainda
    }

    [Fact]
    public void Estima_PeloRitmoDestaExecucao()
    {
        // 150 s de áudio em 237 s de relógio (1,58×) → faltam 300 s de áudio ≈ 474 s
        var r = EstimadorTempo.Restante(TimeSpan.FromSeconds(237), A(150, 300));
        Assert.Equal(474, r!.Value.TotalSeconds, 1);
    }

    [Theory]
    [InlineData(30, "menos de 1 min")]
    [InlineData(61, "cerca de 2 min")]
    [InlineData(19 * 60, "cerca de 19 min")]
    [InlineData(21 * 60, "cerca de 25 min")]
    [InlineData(58 * 60, "cerca de 1h00")]
    [InlineData(95 * 60, "cerca de 1h35")]
    [InlineData(182 * 60, "cerca de 3h05")]
    public void Descreve_ComArredondamento(int segundos, string esperado) =>
        Assert.Equal(esperado, EstimadorTempo.Descrever(TimeSpan.FromSeconds(segundos)));
}
