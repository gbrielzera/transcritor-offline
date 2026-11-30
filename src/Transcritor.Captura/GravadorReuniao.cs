using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Transcritor.Core.Gravacao;

namespace Transcritor.Captura;

/// <summary>
/// Grava a reunião em DUAS faixas separadas via WASAPI (modo compartilhado, sem administrador):
///   microfone.wav — o dispositivo de captura padrão (a sua voz)
///   sistema.wav   — loopback do dispositivo de saída padrão (o que os participantes falam)
/// Não transcreve nada durante a gravação: a prioridade é capturar com estabilidade.
/// </summary>
// WasapiCapture/WasapiLoopbackCapture estão marcadas obsoletas no NAudio 3 (substitutas: WasapiRecorderBuilder,
// que também faz captura por processo). Funcionam; a migração está registrada em docs/04-implementacao.md.
#pragma warning disable CS0618
public sealed class GravadorReuniao : IDisposable
{
    /// <summary>KSDATAFORMAT_SUBTYPE_IEEE_FLOAT</summary>
    private static readonly Guid SubtipoFloat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly object _trava = new();
    private readonly Stopwatch _relogio = new();   // conta só o tempo ATIVO (para nas pausas)
    private WasapiCapture? _mic;
    private WasapiLoopbackCapture? _sis;
    private FaixaGravacao? _faixaMic, _faixaSis;
    private InfoGravacao? _info;
    private int _parados;
    private TaskCompletionSource? _fimCapturas;

    public string? Pasta { get; private set; }
    public bool Gravando { get; private set; }
    public bool Pausado { get; private set; }
    public TimeSpan Tempo => _relogio.Elapsed;
    public float NivelMicrofone => Pausado ? 0 : _faixaMic?.UltimoPico ?? 0;
    public float NivelSistema => Pausado ? 0 : _faixaSis?.UltimoPico ?? 0;
    public string? NomeMicrofone { get; private set; }
    public string? NomeSaida { get; private set; }

    /// <summary>Erro de dispositivo durante a gravação (ex.: headset desconectado). O que já foi gravado é preservado.</summary>
    public event Action<string>? Erro;

    public sealed record Dispositivos(string? Microfone, string? Saida);

    public static Dispositivos DispositivosPadrao()
    {
        using var en = new MMDeviceEnumerator();
        string? Nome(DataFlow f)
        {
            try { return en.HasDefaultAudioEndpoint(f, Role.Communications) ? en.GetDefaultAudioEndpoint(f, Role.Communications).FriendlyName : null; }
            catch (Exception) { return null; }
        }
        return new(Nome(DataFlow.Capture), Nome(DataFlow.Render));
    }

    /// <summary>Começa a gravar numa nova pasta dentro de <paramref name="pastaRaiz"/>.</summary>
    /// <param name="gravarMicrofone">false = só o áudio do computador (ex.: assistir a uma transmissão sem falar).</param>
    public void Iniciar(string pastaRaiz, string nome, bool gravarMicrofone = true)
    {
        if (Gravando) throw new InvalidOperationException("Já existe uma gravação em andamento.");
        Directory.CreateDirectory(pastaRaiz);
        Pasta = Path.Combine(pastaRaiz, nome);
        Directory.CreateDirectory(Pasta);

        using var en = new MMDeviceEnumerator();
        // Role.Communications = o dispositivo que apps de reunião (Teams) usam por padrão
        var dispMic = gravarMicrofone && en.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
            ? en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications) : null;
        var dispSaida = en.HasDefaultAudioEndpoint(DataFlow.Render, Role.Communications)
            ? en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications) : null;
        if (dispMic is null && dispSaida is null)
            throw new InvalidOperationException("Nenhum microfone nem saída de áudio encontrados.");

        _info = new InfoGravacao { Inicio = DateTime.Now };
        _parados = 0;
        _fimCapturas = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (dispMic is not null)
        {
            NomeMicrofone = dispMic.FriendlyName;
            _mic = new WasapiCapture(dispMic);
            _faixaMic = new FaixaGravacao(Path.Combine(Pasta, InfoGravacao.Microfone), _mic.WaveFormat.SampleRate, preencherLacunas: true);
            Ligar(_mic, _faixaMic, "microfone");
            _info.Faixas.Add(InfoGravacao.Microfone);
        }
        if (dispSaida is not null)
        {
            NomeSaida = dispSaida.FriendlyName;
            _sis = new WasapiLoopbackCapture(dispSaida);
            _faixaSis = new FaixaGravacao(Path.Combine(Pasta, InfoGravacao.Sistema), _sis.WaveFormat.SampleRate, preencherLacunas: true);
            Ligar(_sis, _faixaSis, "áudio do sistema");
            _info.Faixas.Add(InfoGravacao.Sistema);
        }
        _info.Salvar(Pasta);   // status "gravando": se o PC cair, a próxima abertura repara

        _relogio.Restart();
        _mic?.StartRecording();
        _sis?.StartRecording();
        Gravando = true;
        Pausado = false;
    }

    private void Ligar(WasapiCapture cap, FaixaGravacao faixa, string rotulo)
    {
        var fmt = cap.WaveFormat;
        var flutuante = fmt.Encoding == WaveFormatEncoding.IeeeFloat
                        || (fmt is WaveFormatExtensible ext && ext.SubFormat == SubtipoFloat);
        if (!flutuante && fmt.BitsPerSample != 16)
            throw new NotSupportedException($"Formato de {rotulo} não suportado: {fmt}");

        cap.DataAvailable += (_, e) =>
        {
            lock (_trava)
            {
                if (Pausado || !Gravando) return;
                faixa.Receber(e.Buffer.AsSpan(0, e.BytesRecorded), fmt.Channels, flutuante, _relogio.Elapsed);
            }
        };
        cap.RecordingStopped += (_, e) =>
        {
            if (e.Exception is not null && Gravando)
                Erro?.Invoke($"A captura de {rotulo} parou: {e.Exception.Message}. O que foi gravado até aqui está salvo.");
            if (Interlocked.Increment(ref _parados) >= (_mic is null ? 0 : 1) + (_sis is null ? 0 : 1))
                _fimCapturas?.TrySetResult();
        };
    }

    public void Pausar()
    {
        lock (_trava) { if (!Gravando || Pausado) return; Pausado = true; _relogio.Stop(); }
    }

    public void Retomar()
    {
        lock (_trava) { if (!Gravando || !Pausado) return; Pausado = false; _relogio.Start(); }
    }

    /// <summary>Para as capturas, alinha as faixas e fecha os arquivos. Retorna a pasta da gravação.</summary>
    public async Task<string> FinalizarAsync()
    {
        if (!Gravando || Pasta is null || _info is null) throw new InvalidOperationException("Nenhuma gravação em andamento.");
        var total = _relogio.Elapsed;
        _mic?.StopRecording();
        _sis?.StopRecording();
        await Task.WhenAny(_fimCapturas!.Task, Task.Delay(5000));   // não fica preso se um driver não responder
        FecharArquivos(total);
        _mic?.Dispose(); _sis?.Dispose();
        _mic = null; _sis = null;
        return Pasta;
    }

    /// <summary>
    /// Fecha a gravação IMEDIATAMENTE, sem esperar os dispositivos (Windows desligando, programa saindo).
    /// Não bloqueia a thread da interface.
    /// </summary>
    public void EncerrarAgora()
    {
        if (!Gravando) return;
        FecharArquivos(_relogio.Elapsed);
        try { _mic?.StopRecording(); _sis?.StopRecording(); } catch (Exception) { /* o processo está saindo */ }
    }

    private void FecharArquivos(TimeSpan total)
    {
        lock (_trava)
        {
            if (!Gravando) return;
            Gravando = false;
            _relogio.Stop();
            _faixaMic?.CompletarAte(total);
            _faixaSis?.CompletarAte(total);
            _faixaMic?.Dispose();
            _faixaSis?.Dispose();
            _faixaMic = _faixaSis = null;
            _info!.Status = "concluida";
            _info.DuracaoS = total.TotalSeconds;
            _info.Salvar(Pasta!);
        }
    }

    public void Dispose() => EncerrarAgora();
}
