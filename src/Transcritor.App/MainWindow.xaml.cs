using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Transcritor.Captura;
using Transcritor.Core.Configuracao;
using Transcritor.Core.Gravacao;
using Transcritor.Core.Exportacao;
using Transcritor.Core.Motor;
using Transcritor.Core.Texto;
using Transcritor.Core.Transcricao;

namespace Transcritor.App;

public partial class MainWindow : Window
{
    private readonly Configuracoes _cfg = Configuracoes.Carregar();
    private readonly Caminhos _caminhos = Caminhos.Padrao();
    private string? _arquivo;
    private ResultadoTranscricao? _resultado;
    private CancellationTokenSource? _cts;
    private GravadorReuniao? _gravador;
    private bool _confirmouNuvem;   // pergunta uma vez por execução
    private readonly DispatcherTimer _relogioTela = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private const long EspacoMinimoInicioBytes = 1L << 30;      // 1 GB para começar
    private const long EspacoMinimoGravandoBytes = 300L << 20;  // abaixo de 300 MB, finaliza sozinho

    public MainWindow()
    {
        InitializeComponent();
        CarregarModelos();
        AtualizarGlossario();
        AtualizarPastaGravacoes();
        (_cfg.UsarTodoProcessador ? RbTodo : RbMetade).IsChecked = true;
        ChkSalvarPartes.IsChecked = _cfg.SalvarPorPartes;
        _relogioTela.Tick += RelogioTela_Tick;
        PrepararAndamento();
        CriarBandeja();

        // "Abrir com…" no Explorer / arrastar para o .exe: o arquivo chega como argumento
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && (File.Exists(args[1]) || Directory.Exists(args[1]))) SelecionarArquivo(args[1]);

        Loaded += (_, _) =>
        {
            RecuperarGravacoesInterrompidas();
            if (args.Length <= 1) OferecerRetomada();
        };
    }

    /// <summary>O programa foi aberto de novo (atalho ou arquivo) enquanto este já estava rodando.</summary>
    public void AtenderNovaAbertura(string arquivo)
    {
        Mostrar();
        if (!Ocupado && (File.Exists(arquivo) || Directory.Exists(arquivo))) SelecionarArquivo(arquivo);
    }

    // ---------- transcrições interrompidas ----------
    private void OferecerRetomada()
    {
        TrabalhoSalvo.LimparAntigos(_caminhos.PastaTrabalho, TimeSpan.FromDays(30));
        var t = TrabalhoSalvo.Pendentes(_caminhos.PastaTrabalho)
                             .FirstOrDefault(x => File.Exists(x.Origem) || Directory.Exists(x.Origem));
        if (t is null) return;
        var (prontas, total) = t.Andamento();
        var resposta = MessageBox.Show(this,
            $"Há uma transcrição interrompida:\n\n{Path.GetFileName(t.Origem)} — {prontas} de {total} etapas prontas.\n\n" +
            "Sim: abrir para continuar\nNão: apagar o progresso salvo\nCancelar: decidir depois",
            "Continuar transcrição", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (resposta == MessageBoxResult.No) { TrabalhoSalvo.Apagar(t.Pasta); return; }
        if (resposta != MessageBoxResult.Yes) return;
        SelecionarArquivo(t.Origem);
        if (CmbModelo.ItemsSource is IEnumerable<InfoModelo> modelos && modelos.FirstOrDefault(m => m.Nome == t.Modelo) is { } salvo)
            CmbModelo.SelectedItem = salvo;
        TxtStatus.Text = "Clique em Transcrever para continuar de onde parou.";
    }

    /// <summary>Se houver progresso salvo, pergunta se continua. Retorna null se o usuário desistir.</summary>
    private PedidoTranscricao? DecidirRetomada(ServicoTranscricao servico, PedidoTranscricao pedido)
    {
        var origem = Path.GetFullPath(pedido.ArquivoOrigem);
        var salvos = TrabalhoSalvo.Pendentes(_caminhos.PastaTrabalho)
                                  .Where(x => x.Origem.Equals(origem, StringComparison.OrdinalIgnoreCase)).ToList();
        if (salvos.Count == 0) return pedido;
        void ApagarSalvos() => salvos.ForEach(x => TrabalhoSalvo.Apagar(x.Pasta));

        var igual = servico.ConsultarRetomada(pedido);
        var t = igual ?? salvos[0];
        var anterior = igual is not null ? pedido : pedido with
        {
            Modelo = t.Modelo,
            Glossario = t.Glossario.Count > 0 ? new Glossario(t.Glossario) : null,
            DuracaoParteS = t.DuracaoParteS,
        };
        // arquivo de origem alterado depois da interrupção: o progresso antigo não vale mais
        if (servico.ConsultarRetomada(anterior) is null) { ApagarSalvos(); return pedido; }

        var (prontas, total) = t.Andamento();
        var texto = $"Já existe progresso salvo deste arquivo: {prontas} de {total} etapas prontas.\n\n";
        if (igual is null)
            texto += $"Atenção: ele foi feito com outras configurações (modelo {t.Modelo}, " +
                     $"{(t.Glossario.Count > 0 ? $"glossário com {t.Glossario.Count} termos" : "sem glossário")}).\n\n";
        texto += "Sim: continuar de onde parou" + (igual is null ? " (com as configurações salvas)" : "") +
                 "\nNão: apagar e começar do zero" + (igual is null ? " (com as configurações atuais)" : "");
        switch (MessageBox.Show(this, texto, "Continuar transcrição", MessageBoxButton.YesNoCancel, MessageBoxImage.Question))
        {
            case MessageBoxResult.Yes: return anterior;
            case MessageBoxResult.No: ApagarSalvos(); return pedido;
            default: return null;
        }
    }

    // ---------- gravação ----------
    private void RecuperarGravacoesInterrompidas()
    {
        var recuperadas = InfoGravacao.RecuperarInterrompidas(_cfg.PastaGravacoesEfetiva);
        if (recuperadas.Count == 0) return;
        var ultima = recuperadas.OrderBy(p => p).Last();
        MessageBox.Show(this,
            $"{recuperadas.Count} gravação(ões) foram interrompidas inesperadamente (queda de energia, travamento?).\n\n" +
            "O áudio gravado até a interrupção foi recuperado. A mais recente foi aberta para você transcrever.",
            "Gravação recuperada", MessageBoxButton.OK, MessageBoxImage.Information);
        SelecionarArquivo(ultima);
    }

    private void BtnGravar_Click(object sender, RoutedEventArgs e)
    {
        if (!_cfg.AvisoConsentimentoVisto)
        {
            var ok = MessageBox.Show(this,
                "Antes de gravar:\n\n" +
                "• Avise todos os participantes de que a reunião será gravada.\n" +
                "• Siga as regras da sua empresa e a legislação aplicável (LGPD).\n" +
                "• A gravação fica só neste computador, na pasta de gravações.\n\n" +
                "O Transcritor grava o seu microfone e o áudio do computador (o que os participantes falam).\n" +
                "Dica: com caixas de som, os sons do Windows e de outros programas também entram na gravação.\n\n" +
                "Continuar?",
                "Gravar reunião", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (ok != MessageBoxResult.OK) return;
            _cfg.AvisoConsentimentoVisto = true;
            _cfg.Salvar();
        }

        var raiz = _cfg.PastaGravacoesEfetiva;
        if (!_confirmouNuvem && EstaNoOneDrive(raiz))
        {
            if (MessageBox.Show(this,
                    $"A pasta de gravações é sincronizada pelo OneDrive:\n{raiz}\n\nA gravação será enviada para a nuvem. " +
                    "Para evitar isso, mude a pasta em Avançado › Gravações.\n\nGravar assim mesmo?",
                    "Pasta sincronizada", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _confirmouNuvem = true;
        }
        try
        {
            Directory.CreateDirectory(raiz);
            if (EspacoLivre(raiz) < EspacoMinimoInicioBytes)
            {
                MostrarErro($"Pouco espaço em disco em {raiz}. Libere pelo menos 1 GB (1 hora de reunião ocupa ~0,7 GB).", "");
                return;
            }
            var nome = $"{DateTime.Now:yyyy-MM-dd_HHmmss}_reuniao";
            _gravador = new GravadorReuniao();
            _gravador.Erro += msg => Dispatcher.BeginInvoke(() => MostrarErro(msg, ""));
            _gravador.Iniciar(raiz, nome);
        }
        catch (Exception ex)
        {
            _gravador?.Dispose();
            _gravador = null;
            MostrarErro("Não foi possível começar a gravação (microfone bloqueado pela política do Windows ou dispositivo indisponível?).",
                        ex.Message);
            return;
        }

        TxtNomeMic.Text = _gravador.NomeMicrofone is { } m ? $"Microfone: {m}" : "Microfone: nenhum encontrado — só o áudio do computador será gravado";
        TxtNomeSaida.Text = _gravador.NomeSaida is { } s ? $"Áudio do computador: {s}" : "Áudio do computador: nenhuma saída encontrada";
        BtnPausar.Content = "Pausar";
        TxtGravando.Text = "● GRAVANDO";
        PainelGravacao.Visibility = Visibility.Visible;
        _relogioTela.Start();
        EnergiaPc.ImpedirSuspensao();
        AtualizarBandeja("gravando");
        AtualizarBotoes();
    }

    private void BtnPausar_Click(object sender, RoutedEventArgs e)
    {
        if (_gravador is null) return;
        if (_gravador.Pausado)
        {
            _gravador.Retomar();
            BtnPausar.Content = "Pausar";
            TxtGravando.Text = "● GRAVANDO";
        }
        else
        {
            _gravador.Pausar();
            BtnPausar.Content = "Retomar";
            TxtGravando.Text = "❚❚ PAUSADO";
        }
    }

    private async void BtnFinalizar_Click(object sender, RoutedEventArgs e) => await FinalizarGravacaoAsync();

    private bool _finalizando;   // botão, disco cheio e fechar a janela podem pedir ao mesmo tempo

    private async Task FinalizarGravacaoAsync(string? motivo = null)
    {
        if (_gravador is null || _finalizando) return;
        _finalizando = true;
        _relogioTela.Stop();
        BtnPausar.IsEnabled = BtnFinalizar.IsEnabled = false;
        TxtGravando.Text = "Finalizando…";
        string? pasta = null;
        try { pasta = await _gravador.FinalizarAsync(); }
        catch (Exception ex) { MostrarErro("Erro ao finalizar a gravação. O áudio gravado até aqui foi preservado.", ex.Message); }
        finally
        {
            pasta ??= _gravador.Pasta;
            _gravador.Dispose();
            _gravador = null;
            _finalizando = false;
            EnergiaPc.Liberar();
            PainelGravacao.Visibility = Visibility.Collapsed;
            BtnPausar.IsEnabled = BtnFinalizar.IsEnabled = true;
            AtualizarBandeja();
            AtualizarBotoes();
        }
        if (pasta is not null) SelecionarArquivo(pasta);
        if (motivo is not null)
        {
            if (!IsVisible) Mostrar();
            MessageBox.Show(this, motivo, "Gravação finalizada", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void RelogioTela_Tick(object? sender, EventArgs e)
    {
        if (_gravador is null) return;
        var t = _gravador.Tempo;
        TxtTempoGravacao.Text = $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        AtualizarBandeja($"{(_gravador.Pausado ? "gravação pausada" : "gravando")} {TxtTempoGravacao.Text}");
        NivelMic.Value = Math.Sqrt(_gravador.NivelMicrofone);     // escala mais legível para voz
        NivelSaida.Value = Math.Sqrt(_gravador.NivelSistema);
        if (_gravador.Pasta is { } p && EspacoLivre(p) < EspacoMinimoGravandoBytes)
            await FinalizarGravacaoAsync("O disco está quase cheio: a gravação foi finalizada automaticamente para não perder o que já foi gravado.");
    }

    private static long EspacoLivre(string pasta)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(pasta))!).AvailableFreeSpace; }
        catch (Exception) { return long.MaxValue; }   // unidade de rede etc.: não bloqueia
    }

    private void AtualizarPastaGravacoes()
    {
        var p = _cfg.PastaGravacoesEfetiva;
        TxtPastaGravacoes.Text = p + (EstaNoOneDrive(p) ? "  ⚠ sincronizada pelo OneDrive" : "");
    }

    private void BtnPastaGravacoes_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Pasta onde as gravações serão guardadas" };
        if (dlg.ShowDialog(this) != true) return;
        if (EstaNoOneDrive(dlg.FolderName) &&
            MessageBox.Show(this, "Esta pasta é sincronizada pelo OneDrive: as gravações irão para a nuvem.\n\nUsar mesmo assim?",
                "Pasta sincronizada", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        _cfg.PastaGravacoes = dlg.FolderName;
        _cfg.Salvar();
        AtualizarPastaGravacoes();
    }

    private void BtnAbrirPastaGravacoes_Click(object sender, RoutedEventArgs e)
    {
        var p = _cfg.PastaGravacoesEfetiva;
        Directory.CreateDirectory(p);
        System.Diagnostics.Process.Start("explorer.exe", p);
    }

    // ---------- modelos / avançado ----------
    private void CarregarModelos()
    {
        var instalados = InfoModelo.Instalados(_caminhos.PastaModelos);
        CmbModelo.ItemsSource = instalados;
        CmbModelo.SelectedItem = instalados.FirstOrDefault(m => m.Nome == _cfg.Modelo) ?? instalados.FirstOrDefault();
        if (instalados.Count == 0)
            TxtNotaModelo.Text = $"Nenhum modelo encontrado em {_caminhos.PastaModelos}. Copie um arquivo ggml-*.bin para essa pasta.";
    }

    private void CmbModelo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbModelo.SelectedItem is not InfoModelo m) return;
        TxtNotaModelo.Text = m.Nota;
        _cfg.Modelo = m.Nome;
        _cfg.Salvar();
    }

    private void RbProcessador_Checked(object sender, RoutedEventArgs e)
    {
        _cfg.UsarTodoProcessador = RbTodo.IsChecked == true;
        _cfg.Salvar();
    }

    private void ChkSalvarPartes_Click(object sender, RoutedEventArgs e)
    {
        _cfg.SalvarPorPartes = ChkSalvarPartes.IsChecked == true;
        _cfg.Salvar();
    }

    private void AtualizarGlossario()
    {
        if (_cfg.ArquivoGlossario is { } g && File.Exists(g))
        {
            var n = Glossario.Carregar(g).Termos.Count;
            TxtGlossario.Text = $"{Path.GetFileName(g)} ({n} termos) — usa 2 passadas, ~2× o tempo";
            BtnSemGlossario.IsEnabled = true;
        }
        else
        {
            TxtGlossario.Text = "Nenhum (opcional: .txt com nomes, siglas e termos, um por linha)";
            BtnSemGlossario.IsEnabled = false;
        }
    }

    private void BtnGlossario_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Lista de termos (*.txt)|*.txt", Title = "Escolher glossário" };
        if (dlg.ShowDialog(this) != true) return;
        _cfg.ArquivoGlossario = dlg.FileName;
        _cfg.Salvar();
        AtualizarGlossario();
    }

    private void BtnSemGlossario_Click(object sender, RoutedEventArgs e)
    {
        _cfg.ArquivoGlossario = null;
        _cfg.Salvar();
        AtualizarGlossario();
    }

    // ---------- arquivo ----------
    private void BtnAbrir_Click(object sender, RoutedEventArgs e)
    {
        var exts = string.Join(";", PreparadorAudio.ExtensoesSuportadas.Select(x => "*" + x));
        var dlg = new OpenFileDialog
        {
            Title = "Escolher gravação",
            Filter = $"Áudio, vídeo ou gravação|{exts};{InfoGravacao.NomeArquivo}|Todos os arquivos|*.*",
            InitialDirectory = Directory.Exists(_cfg.UltimaPastaAbrir) ? _cfg.UltimaPastaAbrir : null,
        };
        if (dlg.ShowDialog(this) == true) SelecionarArquivo(dlg.FileName);
    }

    private bool Ocupado => _cts is not null || _gravador is not null;

    private void Janela_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !Ocupado && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Janela_Drop(object sender, DragEventArgs e)
    {
        if (!Ocupado && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } arquivos)
            SelecionarArquivo(arquivos[0]);
    }

    private void SelecionarArquivo(string caminho)
    {
        // gravação do app: aceita a pasta ou o gravacao.json / uma das faixas dentro dela
        if (File.Exists(caminho) && Path.GetDirectoryName(caminho) is { } dir && InfoGravacao.Carregar(dir) is not null
            && (Path.GetFileName(caminho).Equals(InfoGravacao.NomeArquivo, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(caminho) is InfoGravacao.Microfone or InfoGravacao.Sistema))
            caminho = dir;

        _arquivo = caminho;
        _resultado = null;
        _cfg.UltimaPastaAbrir = Path.GetDirectoryName(caminho);
        _cfg.Salvar();
        if (Directory.Exists(caminho))
        {
            var g = InfoGravacao.Carregar(caminho);
            var dur = TimeSpan.FromSeconds(g?.DuracaoS ?? 0);
            TxtArquivo.Text = $"Gravação: {Path.GetFileName(caminho)}";
            TxtArquivoInfo.Text = $"{Fmt(dur)} · {g?.Faixas.Count ?? 0} faixa(s): {string.Join(" + ", g?.Faixas ?? [])}"
                                  + (g?.Status == "recuperada" ? " · recuperada após interrupção" : "");
        }
        else
        {
            var info = new FileInfo(caminho);
            TxtArquivo.Text = info.Name;
            var aviso = PreparadorAudio.ExtensoesSuportadas.Contains(info.Extension.ToLowerInvariant())
                ? "" : " · formato não reconhecido pela extensão — vamos tentar mesmo assim";
            TxtArquivoInfo.Text = $"{info.DirectoryName} · {info.Length / 1048576.0:0.0} MB{aviso}";
        }
        TxtResultado.Text = "";
        TxtResumo.Text = "";
        Progresso.Value = 0;
        TxtStatus.Text = "Pronto para transcrever. O arquivo original não é modificado.";
        AtualizarBotoes();
    }

    // ---------- transcrição ----------
    private async void BtnTranscrever_Click(object sender, RoutedEventArgs e)
    {
        if (_arquivo is null || CmbModelo.SelectedItem is not InfoModelo modelo) return;
        var glossario = _cfg.ArquivoGlossario is { } g && File.Exists(g) ? Glossario.Carregar(g) : null;
        var servico = new ServicoTranscricao(_caminhos);
        PedidoTranscricao? decidido;
        try
        {
            decidido = DecidirRetomada(servico, new PedidoTranscricao(_arquivo, modelo.Nome,
                Threads: _cfg.UsarTodoProcessador ? Environment.ProcessorCount : null, Glossario: glossario,
                DuracaoParteS: _cfg.SalvarPorPartes ? PedidoTranscricao.ParteComCheckpointS : null));
        }
        catch (Exception ex) when (ex is ErroTranscricao or IOException)
        {
            MostrarErro(ex.Message, "");
            return;
        }
        if (decidido is not { } pedido) return;

        _cts = new CancellationTokenSource();
        _resultado = null;
        TxtResultado.Text = "";
        TxtResumo.Text = "";
        AtualizarBotoes();
        var progresso = new Progress<Etapa>(et =>
        {
            if (_cts is null) return;   // aviso atrasado, depois de terminar
            MostrarAndamento(et);
        });
        EnergiaPc.ImpedirSuspensao();
        IniciarAndamento();
        var desfecho = Desfecho.Erro;

        try
        {
            _resultado = await Task.Run(() => servico.TranscreverAsync(pedido, progresso, _cts.Token));
            desfecho = Desfecho.Concluido;
            TxtResultado.Text = _resultado.Texto;
            var r = _resultado;
            TxtStatus.Text = $"Concluído: {Fmt(r.DuracaoAudio)} de áudio em {Fmt(r.TempoProcessamento)}.";
            TxtResumo.Text = (r.PalavrasMarcadas > 0
                                 ? $"{r.PalavrasMarcadas} palavra(s) marcadas como [palavra?] — baixa confiança, vale conferir no áudio. "
                                 : "")
                             + (r.Registro.Count > 0 ? $"{r.Registro.Count} ajuste(s) automático(s)." : "");
        }
        catch (OperationCanceledException)
        {
            desfecho = Desfecho.Interrompido;
            TxtStatus.Text = servico.ConsultarRetomada(pedido) is not null
                ? "Transcrição interrompida. O que ficou pronto foi salvo: clique em Transcrever para continuar."
                : "Transcrição interrompida. Nenhuma etapa tinha terminado: será preciso começar de novo.";
        }
        catch (ErroTranscricao ex)
        {
            TxtStatus.Text = "Erro: " + ex.Message;
            Progresso.Value = 0;
            MostrarErro(ex.Message + "\n\nSe parte do áudio já tinha sido processada, ela ficou salva: tente Transcrever de novo.",
                        ex.Detalhe);
        }
        catch (Exception ex)
        {
            TxtStatus.Text = "Erro inesperado.";
            Progresso.Value = 0;
            MostrarErro("Ocorreu um erro inesperado.", ex.ToString());
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _etapasSalvaveis = false;
            EnergiaPc.Liberar();
            EncerrarAndamento(desfecho);
            AtualizarBotoes();
        }
    }

    private void BtnCancelar_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        TxtStatus.Text = "Cancelando…";
    }

    private async void Janela_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (EsconderNaBandeja(e)) return;   // o "X" só esconde; sair é pelo menu do ícone
        if (_gravador is not null)
        {
            e.Cancel = true;
            if (MessageBox.Show(this, "Uma gravação está em andamento. Finalizar a gravação e sair?", "Transcritor",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                _saindo = false;
                return;
            }
            await FinalizarGravacaoAsync();
            Close();
            return;
        }
        if (_cts is null) return;
        var consequencia = _etapasSalvaveis
            ? "O que já ficou pronto é salvo e você poderá continuar depois; a etapa em andamento será refeita."
            : "Nada será salvo: a transcrição terá de começar de novo.";
        if (MessageBox.Show(this, $"Uma transcrição está em andamento. Sair agora?\n\n{consequencia}", "Transcritor",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _cts.Cancel();
        else
        {
            e.Cancel = true;
            _saindo = false;
        }
    }

    // ---------- salvar ----------
    private void BtnSalvar_Click(object sender, RoutedEventArgs e)
    {
        if (_resultado is null || _arquivo is null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Salvar transcrição",
            Filter = "Texto (*.txt)|*.txt",
            FileName = Directory.Exists(_arquivo)
                ? Path.GetFileName(_arquivo) + ".txt"              // gravação: o nome da pasta já tem data e hora
                : ExportadorTxt.NomePadrao(_arquivo, DateTime.Now),
            InitialDirectory = Directory.Exists(_cfg.UltimaPastaSalvar) ? _cfg.UltimaPastaSalvar
                : Directory.Exists(_arquivo) ? _arquivo : Path.GetDirectoryName(_arquivo),
            OverwritePrompt = true,   // confirmação antes de sobrescrever
        };
        if (dlg.ShowDialog(this) != true) return;

        if (EstaNoOneDrive(dlg.FileName) &&
            MessageBox.Show(this,
                "Esta pasta parece ser sincronizada pelo OneDrive: a transcrição será enviada para a nuvem.\n\nSalvar aqui mesmo assim?",
                "Pasta sincronizada", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            var cab = $"Transcrição de: {Path.GetFileName(_arquivo)} · {DateTime.Now:dd/MM/yyyy HH:mm} · modelo {_resultado.Modelo}";
            ExportadorTxt.Salvar(dlg.FileName, _resultado.Texto, cab);
            _cfg.UltimaPastaSalvar = Path.GetDirectoryName(dlg.FileName);
            _cfg.Salvar();
            TxtStatus.Text = $"Salvo em {dlg.FileName}";
        }
        catch (Exception ex)
        {
            MostrarErro("Não foi possível salvar o arquivo (sem permissão ou sem espaço em disco?).", ex.Message);
        }
    }

    private static bool EstaNoOneDrive(string caminho)
    {
        var completo = Path.GetFullPath(caminho);
        foreach (var v in new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } raiz &&
                completo.StartsWith(Path.GetFullPath(raiz), StringComparison.OrdinalIgnoreCase))
                return true;
        return completo.Contains(@"\OneDrive", StringComparison.OrdinalIgnoreCase);
    }

    private void BtnRegistro_Click(object sender, RoutedEventArgs e)
    {
        if (_resultado is null) return;
        var linhas = new List<string>();
        if (_resultado.TermosUsados.Count > 0)
            linhas.Add("Termos do glossário usados como dica na 2ª passada: " + string.Join(", ", _resultado.TermosUsados) + "\n");
        linhas.AddRange(_resultado.Registro.Count > 0
            ? _resultado.Registro
            : ["Nenhum trecho foi removido ou corrigido."]);
        linhas.Add("\nDENSIDADE = texto sem áudio correspondente (o modelo 'continuou escrevendo'); FANTASMA = frase típica de legenda; " +
                   "REPETIÇÃO/LOOP = repetição em sequência; GRAFIA = escrita ajustada ao glossário (pronúncia idêntica).");
        new Window
        {
            Title = "O que foi ajustado automaticamente", Owner = this, Width = 760, Height = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBox
            {
                Text = string.Join("\n", linhas), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(10), FontSize = 13,
            },
        }.ShowDialog();
    }

    // ---------- utilidades ----------
    private void AtualizarBotoes()
    {
        var ocupado = Ocupado;   // transcrevendo OU gravando (não transcreve durante a reunião)
        BtnAbrir.IsEnabled = !ocupado;
        BtnGravar.IsEnabled = !ocupado;
        BtnPastaGravacoes.IsEnabled = !ocupado;
        BtnTranscrever.IsEnabled = !ocupado && _arquivo is not null && CmbModelo.SelectedItem is not null;
        BtnCancelar.IsEnabled = ocupado;
        BtnSalvar.IsEnabled = !ocupado && _resultado is not null;
        BtnRegistro.IsEnabled = !ocupado && _resultado is not null;
        CmbModelo.IsEnabled = BtnGlossario.IsEnabled = RbMetade.IsEnabled = RbTodo.IsEnabled = !ocupado;
    }

    private void MostrarErro(string mensagem, string detalhe)
    {
        var texto = string.IsNullOrWhiteSpace(detalhe)
            ? mensagem
            : $"{mensagem}\n\nDetalhes técnicos (para diagnóstico):\n{Ultimas(detalhe, 12)}";
        if (!IsVisible) Mostrar();   // um erro não pode ficar escondido na bandeja
        MessageBox.Show(this, texto, "Transcritor", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static string Ultimas(string s, int n) => string.Join("\n", s.Split('\n').TakeLast(n));

    private static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}min" : $"{t.Minutes}min{t.Seconds:00}s";
}
