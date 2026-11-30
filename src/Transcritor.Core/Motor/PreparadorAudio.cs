namespace Transcritor.Core.Motor;

/// <summary>
/// Converte qualquer áudio/vídeo para WAV PCM 16 kHz mono (formato do Whisper) usando o FFmpeg.
/// O arquivo original é só LIDO; a saída é um arquivo novo na pasta de trabalho.
/// </summary>
public sealed class PreparadorAudio(string ffmpeg)
{
    public static readonly string[] ExtensoesSuportadas =
        [".wav", ".mp3", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma", ".mp4", ".mkv", ".mov", ".webm", ".avi", ".m4v"];

    public sealed record AudioPreparado(string CaminhoWav, TimeSpan Duracao);

    public Task<AudioPreparado> PrepararAsync(string origem, string destinoWav, CancellationToken ct) =>
        PrepararAsync([origem], destinoWav, ct);

    /// <summary>
    /// Várias origens (faixas de uma gravação: microfone + sistema) são misturadas numa só.
    /// Soma sem reduzir o volume (normalize=0) + limitador, para não distorcer quando os dois falam juntos.
    /// </summary>
    public async Task<AudioPreparado> PrepararAsync(IReadOnlyList<string> origens, string destinoWav, CancellationToken ct)
    {
        if (origens.Count == 0) throw new ArgumentException("Nenhuma origem.", nameof(origens));
        foreach (var o in origens)
        {
            if (!File.Exists(o)) throw new FileNotFoundException("Arquivo não encontrado.", o);
            if (Path.GetFullPath(o).Equals(Path.GetFullPath(destinoWav), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("O destino não pode ser o próprio arquivo original.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destinoWav)!);

        var args = new List<string> { "-hide_banner", "-nostdin", "-y" };
        foreach (var o in origens) { args.Add("-i"); args.Add(o); }
        if (origens.Count > 1)
        {
            var entradas = string.Concat(Enumerable.Range(0, origens.Count).Select(i => $"[{i}:a]"));
            args.AddRange(["-filter_complex", $"{entradas}amix=inputs={origens.Count}:duration=longest:normalize=0,alimiter=limit=0.95[m]", "-map", "[m]"]);
        }
        else args.Add("-vn");
        args.AddRange(["-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", destinoWav]);

        var r = await ProcessoExterno.ExecutarAsync(ffmpeg, args, null, prioridadeBaixa: true, ct);

        if (r.CodigoSaida != 0 || !File.Exists(destinoWav))
            throw new ErroTranscricao(
                "Não foi possível ler o áudio deste arquivo. Ele pode estar corrompido, protegido ou não ter faixa de áudio.",
                r.UltimasLinhas);

        var bytes = new FileInfo(destinoWav).Length - 44;
        if (bytes <= 0) throw new ErroTranscricao("O arquivo não contém áudio.", r.UltimasLinhas);
        return new AudioPreparado(destinoWav, TimeSpan.FromSeconds(bytes / (16000.0 * 2)));
    }
}

/// <summary>Erro com mensagem amigável para o usuário + detalhe técnico para diagnóstico.</summary>
public sealed class ErroTranscricao(string mensagem, string detalhe = "") : Exception(mensagem)
{
    public string Detalhe { get; } = detalhe;
}
