using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Transcritor.Core.Gravacao;

namespace Transcritor.Core.Transcricao;

/// <summary>Trecho do áudio preparado, em amostras (16 kHz mono).</summary>
public sealed record Parte(long Inicio, long Amostras);

/// <summary>
/// Divide o áudio preparado (WAV 16 kHz mono 16-bit) em partes, para a transcrição poder ser RETOMADA.
/// O corte é feito no ponto mais SILENCIOSO perto de cada marca, para não partir palavras.
/// As partes são contíguas: nenhuma amostra é perdida nem repetida.
/// </summary>
public static class DivisorAudio
{
    public const int Taxa = 16000;
    private const int Janela = Taxa * 4 / 10;   // 400 ms
    private const int Passo = Taxa / 10;        // 100 ms

    /// <summary>Posição (em bytes) e quantidade de amostras do bloco "data" do WAV.</summary>
    public static (long Posicao, long Amostras) LocalizarDados(Stream wav)
    {
        var h = new byte[12];
        wav.Position = 0;
        wav.ReadExactly(h);
        if (!h.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !h.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Arquivo de áudio preparado inválido.");
        var bloco = new byte[8];
        while (wav.Position + 8 <= wav.Length)
        {
            wav.ReadExactly(bloco);
            long tam = BinaryPrimitives.ReadUInt32LittleEndian(bloco.AsSpan(4));
            if (bloco.AsSpan(0, 4).SequenceEqual("data"u8))
                return (wav.Position, Math.Min(tam, wav.Length - wav.Position) / 2);
            wav.Position += tam + (tam & 1);
        }
        throw new InvalidDataException("Arquivo de áudio preparado sem dados.");
    }

    /// <param name="duracaoParteS">Tamanho desejado de cada parte; 0 = não dividir.</param>
    public static List<Parte> Planejar(string wav16k, int duracaoParteS)
    {
        using var fs = File.OpenRead(wav16k);
        var (pos, total) = LocalizarDados(fs);
        var partes = new List<Parte>();
        long alvo = (long)duracaoParteS * Taxa, inicio = 0;
        if (alvo > 0)
        {
            var margem = Math.Min(30L * Taxa, alvo / 4);          // procura silêncio a ±30 s da marca
            while (total - inicio > alvo + alvo / 5)              // sobra pequena fica na última parte
            {
                var corte = PontoMaisSilencioso(fs, pos, inicio + alvo, margem, total);
                partes.Add(new Parte(inicio, corte - inicio));
                inicio = corte;
            }
        }
        partes.Add(new Parte(inicio, total - inicio));
        return partes;
    }

    private static long PontoMaisSilencioso(FileStream fs, long posDados, long marca, long margem, long total)
    {
        long de = Math.Max(0, marca - margem), ate = Math.Min(total, marca + margem);
        var bytes = new byte[(ate - de) * 2];
        fs.Position = posDados + de * 2;
        fs.ReadExactly(bytes);
        var a = MemoryMarshal.Cast<byte, short>(bytes);

        long melhor = marca;
        double menorEnergia = double.MaxValue;
        for (int i = 0; i + Janela <= a.Length; i += Passo)
        {
            double e = 0;
            for (int j = i; j < i + Janela; j++) e += (double)a[j] * a[j];
            long centro = de + i + Janela / 2;
            // empate (ex.: silêncio digital longo): o ponto mais próximo da marca
            if (e < menorEnergia || (e == menorEnergia && Math.Abs(centro - marca) < Math.Abs(melhor - marca)))
            {
                menorEnergia = e;
                melhor = centro;
            }
        }
        return melhor;
    }

    /// <summary>Grava uma parte como WAV próprio.</summary>
    public static void Extrair(string wav16k, Parte parte, string destino)
    {
        using var fs = File.OpenRead(wav16k);
        var (pos, _) = LocalizarDados(fs);
        fs.Position = pos + parte.Inicio * 2;
        if (File.Exists(destino)) File.Delete(destino);
        using var w = new EscritorWav(destino, Taxa);
        var buf = new byte[64 * 1024];
        var restam = parte.Amostras * 2;
        while (restam > 0)
        {
            var n = (int)Math.Min(buf.Length, restam);
            fs.ReadExactly(buf, 0, n);
            w.EscreverPcm16(buf.AsSpan(0, n));
            restam -= n;
        }
    }
}
