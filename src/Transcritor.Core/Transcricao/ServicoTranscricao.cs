using System.Diagnostics;
using Transcritor.Core.Configuracao;
using Transcritor.Core.Motor;
using Transcritor.Core.Texto;

namespace Transcritor.Core.Transcricao;

public sealed record PedidoTranscricao(
    string ArquivoOrigem,
    string Modelo,
    int? Threads = null,                 // null = metade dos núcleos lógicos (PC continua usável)
    Glossario? Glossario = null,
    OpcoesPos? OpcoesPos = null,
    int? DuracaoParteS = null,           // null = automático (ver ParteEfetivaS); 0 = arquivo inteiro
    bool RepetirPrompt = true)          // repete a dica ao longo do áudio (docs/05 e docs/06)
{
    public const int ParteComCheckpointS = 300;

    /// <summary>
    /// Texto já pontuado dado como "dica" ao modelo: sem ela, a pontuação sumiu quase toda numa reunião real (docs/06).
    /// Não é instrução nem aparece na transcrição. Mudar a frase exige medir de novo.
    /// </summary>
    public const string DicaPontuacao =
        "Oi, pessoal, tudo bem? Vamos falar do projeto. Primeiro eu falo e, depois, cada um conta o que fez, certo?";

    /// <summary>
    /// Tamanho de parte realmente usado. Automático: SEM glossário o arquivo vai inteiro, porque dividir piorou a
    /// precisão nas medições (docs/05); COM glossário usa partes de ~5 min, para os termos-dica serem escolhidos pelo
    /// que foi ouvido em cada trecho (o prompt comporta poucos termos).
    /// </summary>
    public int ParteEfetivaS => DuracaoParteS ?? (Glossario is { Termos.Count: > 0 } ? ParteComCheckpointS : 0);
}

public sealed record ResultadoTranscricao(
    string Texto,
    IReadOnlyList<string> Registro,
    IReadOnlyList<string> TermosUsados,
    int PalavrasMarcadas,
    TimeSpan DuracaoAudio,
    TimeSpan TempoProcessamento,
    string Modelo);

/// <summary>
/// Fluxo: preparar áudio → (se pedido, dividir em partes nos silêncios) → 1ª passada → (glossário: termos por parte →
/// 2ª passada) → pós-processamento do conjunto.
/// Cada etapa pronta (parte × passada) é salva em disco: se o app fechar, o PC desligar ou o usuário cancelar, o mesmo
/// pedido continua de onde parou. Sem nenhuma etapa pronta não há o que retomar, e nada fica guardado.
/// A pasta do trabalho é apagada quando a transcrição conclui.
/// </summary>
public sealed class ServicoTranscricao(Caminhos caminhos, IMotorTranscricao? motor = null)
{
    private readonly IMotorTranscricao _motor = motor ?? new MotorWhisperCli(caminhos.WhisperCli);

    public static int ThreadsPadrao => Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>Há progresso salvo exatamente para este pedido?</summary>
    public TrabalhoSalvo? ConsultarRetomada(PedidoTranscricao pedido)
    {
        var pasta = PastaDoTrabalho(pedido, ResolverOrigens(pedido.ArquivoOrigem));
        var t = TrabalhoSalvo.Carregar(pasta);
        return t is { AudioPronto: true } && !TrabalhoSalvo.EmUso(pasta) && t.Andamento().Prontas > 0 ? t : null;
    }

    private string PastaDoTrabalho(PedidoTranscricao pedido, IReadOnlyList<string> origens) =>
        Path.Combine(caminhos.PastaTrabalho, TrabalhoSalvo.Identificar(pedido, origens));

    public async Task<ResultadoTranscricao> TranscreverAsync(PedidoTranscricao pedido, IProgress<Etapa>? progresso, CancellationToken ct)
    {
        var faltas = caminhos.Verificar(pedido.Modelo);
        if (faltas.Count > 0) throw new ErroTranscricao(string.Join(Environment.NewLine, faltas));

        var relogio = Stopwatch.StartNew();
        var origens = ResolverOrigens(pedido.ArquivoOrigem);
        foreach (var o in origens)
            if (!File.Exists(o)) throw new ErroTranscricao($"Arquivo não encontrado: {o}");
        var pasta = PastaDoTrabalho(pedido, origens);
        Directory.CreateDirectory(pasta);

        FileStream trava;
        try { trava = new FileStream(Path.Combine(pasta, TrabalhoSalvo.NomeTrava), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new ErroTranscricao("Este arquivo já está sendo transcrito em outra janela do Transcritor.", ex.Message); }

        TrabalhoSalvo? t = null;
        bool concluido = false;
        try
        {
            t = TrabalhoSalvo.Carregar(pasta);
            var wav = Path.Combine(pasta, "audio_16k.wav");
            if (t is not { AudioPronto: true } || !File.Exists(wav) || t.Partes.Count == 0)
            {
                progresso?.Report(new("Preparando o áudio…", 0.01));
                var audio = await new PreparadorAudio(caminhos.Ffmpeg).PrepararAsync(origens, wav, ct);
                t = new TrabalhoSalvo
                {
                    Origem = Path.GetFullPath(pedido.ArquivoOrigem), Modelo = pedido.Modelo,
                    Glossario = [.. pedido.Glossario?.Termos ?? []], DuracaoParteS = pedido.ParteEfetivaS,
                    AudioPronto = true, DuracaoAudioS = audio.Duracao.TotalSeconds,
                    Partes = DivisorAudio.Planejar(wav, pedido.ParteEfetivaS),
                };
                t.Salvar(pasta);
            }

            var usaGlossario = pedido.Glossario is { Termos.Count: > 0 };
            var passadas = usaGlossario ? 2 : 1;
            var op = new OpcoesMotor(caminhos.Modelo(pedido.Modelo), caminhos.ModeloVad, pedido.Threads ?? ThreadsPadrao,
                                     Prompt: PedidoTranscricao.DicaPontuacao, RepetirPrompt: pedido.RepetirPrompt);
            double total = t.Partes.Sum(p => p.Amostras) * (double)passadas, feito = 0, feitoAgora = 0;
            var termosUsados = new List<string>();
            var jsons = new List<(string Json, int DeslocamentoMs)>();
            var tempoAnterior = t.TempoAcumuladoS;

            for (int passada = 1; passada <= passadas; passada++)
                for (int i = 0; i < t.Partes.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var parte = t.Partes[i];
                    var destino = TrabalhoSalvo.ArquivoParte(pasta, passada, i);
                    var opParte = op;
                    var usarPrimeira = false;
                    if (passada == 2)
                    {
                        // termos escolhidos pelo que foi ouvido NESTA parte
                        var ouvido = Texto(TrabalhoSalvo.ArquivoParte(pasta, 1, i));
                        var termos = pedido.Glossario!.Selecionar(ouvido).Select(s => s.Termo).ToList();
                        if (termos.Count == 0) usarPrimeira = true;
                        else
                        {
                            termosUsados.AddRange(termos);
                            // os termos vêm depois da frase pontuada: os dois usam o mesmo campo do motor
                            opParte = op with { Prompt = $"{PedidoTranscricao.DicaPontuacao} {Glossario.MontarPrompt(termos)}." };
                        }
                    }

                    if (!usarPrimeira && !ParteValida(destino))
                    {
                        void Avisar(double f)
                        {
                            var agora = feito + f * parte.Amostras;
                            var detalhe = new Andamento(passada, passadas, i + 1, t.Partes.Count, f,
                                (feitoAgora + f * parte.Amostras) / DivisorAudio.Taxa, (total - agora) / DivisorAudio.Taxa);
                            // a fração geral e a porcentagem do texto são o MESMO número (a interface mostra um só)
                            var geral = 0.03 + 0.94 * agora / total;
                            progresso?.Report(new(Rotulo(passadas, passada, i, t.Partes.Count, geral), geral, detalhe));
                        }
                        Avisar(0);
                        await TranscreverParteAsync(wav, parte, t.Partes.Count, destino, opParte, new Sincrono(Avisar), ct);
                        feitoAgora += parte.Amostras;
                        t.TempoAcumuladoS = tempoAnterior + relogio.Elapsed.TotalSeconds;
                        t.Salvar(pasta);
                    }
                    feito += parte.Amostras;
                    if (passada == passadas)
                        jsons.Add((usarPrimeira ? TrabalhoSalvo.ArquivoParte(pasta, 1, i) : destino,
                                   (int)(parte.Inicio * 1000 / DivisorAudio.Taxa)));
                }

            progresso?.Report(new("Organizando o texto…", 0.98));
            var pos = PosProcessador.Processar(jsons, pedido.OpcoesPos, pedido.Glossario);
            concluido = true;
            progresso?.Report(new("Concluído", 1.0));
            return new ResultadoTranscricao(pos.Texto, pos.Registro, termosUsados.Distinct().ToList(), pos.PalavrasMarcadas,
                                            TimeSpan.FromSeconds(t.DuracaoAudioS),
                                            TimeSpan.FromSeconds(tempoAnterior + relogio.Elapsed.TotalSeconds), pedido.Modelo);
        }
        finally
        {
            trava.Dispose();
            // concluiu: apaga tudo. Parou sem nenhuma etapa pronta: não há o que retomar.
            if (concluido || t is not { AudioPronto: true } || t.Andamento().Prontas == 0) TrabalhoSalvo.Apagar(pasta);
        }
    }

    private async Task TranscreverParteAsync(string wav, Parte parte, int totalPartes, string destino, OpcoesMotor op,
                                             IProgress<double> progresso, CancellationToken ct)
    {
        var pasta = Path.GetDirectoryName(destino)!;
        // nome único: um motor "órfão" de uma execução interrompida não escreve por cima desta
        var sufixo = Environment.ProcessId.ToString() + "_" + Guid.NewGuid().ToString("N")[..6];
        var wavParte = totalPartes == 1 ? wav : Path.Combine(pasta, $"parte_{sufixo}.wav");
        try
        {
            if (totalPartes > 1) DivisorAudio.Extrair(wav, parte, wavParte);
            var json = await _motor.TranscreverAsync(wavParte, Path.Combine(pasta, $"tmp_{sufixo}"), op, progresso, ct);
            File.Move(json, destino, overwrite: true);   // só um resultado COMPLETO recebe o nome definitivo
        }
        finally
        {
            if (totalPartes > 1) try { File.Delete(wavParte); } catch (IOException) { }
        }
    }

    private static string Texto(string json) => string.Join(" ", PosProcessador.LerJson(json).Select(s => s.Texto));

    private static bool ParteValida(string json)
    {
        if (!File.Exists(json)) return false;
        try { PosProcessador.LerJson(json); return true; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            File.Delete(json);   // arquivo danificado (queda de energia): refaz a parte
            return false;
        }
    }

    /// <summary>Arquivo de áudio/vídeo, ou a PASTA de uma gravação do app (faixas microfone + sistema).</summary>
    public static IReadOnlyList<string> ResolverOrigens(string origem)
    {
        if (!Directory.Exists(origem)) return [origem];
        var info = Gravacao.InfoGravacao.Carregar(origem)
                   ?? throw new ErroTranscricao("Esta pasta não é uma gravação do Transcritor (falta gravacao.json).");
        var faixas = info.CaminhosFaixas(origem).Where(f => new FileInfo(f).Length > 44).ToList();
        return faixas.Count > 0 ? faixas : throw new ErroTranscricao("A gravação não contém áudio.");
    }

    private static string Rotulo(int passadas, int passada, int parte, int partes, double geral)
    {
        var t = "Transcrevendo";
        if (passadas == 2) t += $" (passada {passada} de 2{(passada == 2 ? ", com glossário" : "")})";
        if (partes > 1) t += $" · parte {parte + 1} de {partes}";
        return $"{t}… {(int)Math.Floor(geral * 100)}%";   // mesmo arredondamento da interface
    }

    /// <summary>IProgress síncrono: mantém a ordem dos avisos (Progress&lt;T&gt; sem contexto de UI os embaralha).</summary>
    private sealed class Sincrono(Action<double> acao) : IProgress<double>
    {
        public void Report(double value) => acao(value);
    }
}
