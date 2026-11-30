using System.Buffers.Binary;

namespace Transcritor.Core.Gravacao;

/// <summary>
/// WAV PCM 16-bit mono gravado de forma incremental e resistente a quedas:
/// o cabeçalho é atualizado a cada <see cref="Descarregar"/> (chamado a cada ~2 s), então um travamento
/// perde no máximo os últimos segundos. Arquivos interrompidos podem ser consertados com <see cref="Reparar"/>.
/// </summary>
public sealed class EscritorWav : IDisposable
{
    private const int TamanhoCabecalho = 44;
    private readonly FileStream _fs;
    private readonly byte[] _buf = new byte[64 * 1024];
    public int TaxaAmostragem { get; }
    public long AmostrasEscritas { get; private set; }

    public EscritorWav(string caminho, int taxaAmostragem)
    {
        TaxaAmostragem = taxaAmostragem;
        _fs = new FileStream(caminho, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
        _fs.Write(Cabecalho(taxaAmostragem, 0));
    }

    public TimeSpan Duracao => TimeSpan.FromSeconds((double)AmostrasEscritas / TaxaAmostragem);

    /// <summary>Amostras mono em float [-1, 1] → PCM 16-bit (com saturação, sem estourar).</summary>
    public void Escrever(ReadOnlySpan<float> amostras)
    {
        while (amostras.Length > 0)
        {
            var n = Math.Min(amostras.Length, _buf.Length / 2);
            for (int i = 0; i < n; i++)
            {
                var v = (int)MathF.Round(Math.Clamp(amostras[i], -1f, 1f) * short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(_buf.AsSpan(i * 2), (short)v);
            }
            _fs.Write(_buf, 0, n * 2);
            AmostrasEscritas += n;
            amostras = amostras[n..];
        }
    }

    /// <summary>Copia amostras que já estão em PCM 16-bit, sem conversão.</summary>
    public void EscreverPcm16(ReadOnlySpan<byte> pcm)
    {
        _fs.Write(pcm);
        AmostrasEscritas += pcm.Length / 2;
    }

    public void EscreverSilencio(long amostras)
    {
        Array.Clear(_buf);
        while (amostras > 0)
        {
            var n = (int)Math.Min(amostras, _buf.Length / 2);
            _fs.Write(_buf, 0, n * 2);
            AmostrasEscritas += n;
            amostras -= n;
        }
    }

    /// <summary>Atualiza o cabeçalho com o tamanho atual e força a gravação no disco.</summary>
    public void Descarregar()
    {
        var pos = _fs.Position;
        _fs.Position = 0;
        _fs.Write(Cabecalho(TaxaAmostragem, AmostrasEscritas * 2));
        _fs.Position = pos;
        _fs.Flush(flushToDisk: true);
    }

    public void Dispose()
    {
        Descarregar();
        _fs.Dispose();
    }

    private static byte[] Cabecalho(int taxa, long bytesDados)
    {
        var h = new byte[TamanhoCabecalho];
        var dados = (uint)Math.Min(bytesDados, uint.MaxValue - 36);
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), 36 + dados);
        "WAVEfmt "u8.CopyTo(h.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(16), 16);          // tamanho do bloco fmt
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(20), 1);           // PCM
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(22), 1);           // mono
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(24), taxa);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(28), taxa * 2);    // bytes/s
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(32), 2);           // bloco
        BinaryPrimitives.WriteInt16LittleEndian(h.AsSpan(34), 16);          // bits
        "data"u8.CopyTo(h.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(40), dados);
        return h;
    }

    /// <summary>Conserta o cabeçalho de um WAV deste formato cuja gravação foi interrompida (queda, travamento).</summary>
    /// <returns>Duração recuperada.</returns>
    public static TimeSpan Reparar(string caminho)
    {
        using var fs = new FileStream(caminho, FileMode.Open, FileAccess.ReadWrite);
        if (fs.Length < TamanhoCabecalho) throw new InvalidDataException("Arquivo menor que o cabeçalho WAV.");
        var h = new byte[TamanhoCabecalho];
        fs.ReadExactly(h);
        var taxa = BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(24));
        var dados = (fs.Length - TamanhoCabecalho) & ~1L;   // número par de bytes (amostras inteiras)
        fs.Position = 0;
        fs.Write(Cabecalho(taxa, dados));
        fs.SetLength(TamanhoCabecalho + dados);
        return TimeSpan.FromSeconds(dados / 2.0 / taxa);
    }
}
