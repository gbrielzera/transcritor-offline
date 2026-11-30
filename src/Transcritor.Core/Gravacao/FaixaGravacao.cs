namespace Transcritor.Core.Gravacao;

/// <summary>
/// Uma faixa da gravação (microfone ou áudio do sistema). Recebe pacotes do dispositivo no formato dele
/// (float32 ou PCM16, N canais), converte para mono e mantém a faixa ALINHADA ao relógio da gravação.
///
/// Por que alinhar: o loopback do Windows NÃO entrega dados enquanto nada toca. Sem preencher essas lacunas
/// com silêncio, a faixa do sistema "encolhe" e deixa de bater com a do microfone.
/// </summary>
public sealed class FaixaGravacao : IDisposable
{
    private readonly EscritorWav _wav;
    private readonly bool _preencherLacunas;
    private readonly long _toleranciaAmostras;
    private float[] _mono = new float[4096];
    private DateTime _ultimoDescarregar = DateTime.UtcNow;

    public string Caminho { get; }
    public int TaxaAmostragem => _wav.TaxaAmostragem;
    public TimeSpan Duracao => _wav.Duracao;
    /// <summary>Pico do último pacote (0–1), para o medidor de nível da interface.</summary>
    public float UltimoPico { get; private set; }

    public FaixaGravacao(string caminho, int taxaAmostragem, bool preencherLacunas, double toleranciaS = 0.15)
    {
        Caminho = caminho;
        _wav = new EscritorWav(caminho, taxaAmostragem);
        _preencherLacunas = preencherLacunas;
        _toleranciaAmostras = (long)(toleranciaS * taxaAmostragem);
    }

    /// <param name="dados">Pacote bruto do dispositivo (intercalado).</param>
    /// <param name="flutuante">true = IEEE float32; false = PCM 16-bit.</param>
    /// <param name="tempoAtivo">Tempo de gravação ATIVA (sem pausas) no fim deste pacote.</param>
    public void Receber(ReadOnlySpan<byte> dados, int canais, bool flutuante, TimeSpan tempoAtivo)
    {
        var bytesPorAmostra = flutuante ? 4 : 2;
        var quadros = dados.Length / (bytesPorAmostra * canais);
        if (quadros == 0) return;
        if (_mono.Length < quadros) _mono = new float[quadros];

        float pico = 0;
        for (int q = 0; q < quadros; q++)
        {
            float soma = 0;
            for (int c = 0; c < canais; c++)
            {
                var o = (q * canais + c) * bytesPorAmostra;
                soma += flutuante
                    ? BitConverter.ToSingle(dados.Slice(o, 4))
                    : BitConverter.ToInt16(dados.Slice(o, 2)) / 32768f;
            }
            var v = soma / canais;
            _mono[q] = v;
            pico = Math.Max(pico, Math.Abs(v));
        }
        UltimoPico = pico;

        if (_preencherLacunas)
        {
            // onde este pacote DEVERIA começar, pelo relógio
            var inicioEsperado = (long)(tempoAtivo.TotalSeconds * TaxaAmostragem) - quadros;
            var lacuna = inicioEsperado - _wav.AmostrasEscritas;
            if (lacuna > _toleranciaAmostras) _wav.EscreverSilencio(lacuna);
        }
        _wav.Escrever(_mono.AsSpan(0, quadros));

        if ((DateTime.UtcNow - _ultimoDescarregar).TotalSeconds >= 2)
        {
            _wav.Descarregar();
            _ultimoDescarregar = DateTime.UtcNow;
        }
    }

    /// <summary>Completa com silêncio até o tempo total (ex.: nada tocou nos últimos minutos).</summary>
    public void CompletarAte(TimeSpan tempoAtivo)
    {
        var falta = (long)(tempoAtivo.TotalSeconds * TaxaAmostragem) - _wav.AmostrasEscritas;
        if (falta > 0) _wav.EscreverSilencio(falta);
    }

    public void Dispose() => _wav.Dispose();
}
