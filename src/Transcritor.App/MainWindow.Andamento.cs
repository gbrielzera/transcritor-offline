using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Transcritor.Core.Transcricao;

namespace Transcritor.App;

/// <summary>
/// Andamento da transcrição: painel na janela, porcentagem no título e no ícone da barra de tarefas,
/// e o ícone pisca quando termina com a janela em segundo plano.
/// A porcentagem e a parte vêm do motor; o tempo restante é uma estimativa pelo ritmo real.
/// </summary>
public partial class MainWindow
{
    private const string TituloPadrao = "Transcritor";
    private const string AvisoUsoDoPc =
        "Pode minimizar e usar o computador: o andamento também aparece no ícone da barra de tarefas. Mantenha o notebook na tomada.";
    private readonly Stopwatch _cronometro = new();
    private readonly DispatcherTimer _relogioAndamento = new() { Interval = TimeSpan.FromSeconds(1) };
    private TimeSpan? _inicioMotor;      // quando o motor começou (preparar o áudio não entra no ritmo)
    private DateTime? _terminoPrevisto;
    private bool _etapasSalvaveis;       // alguma etapa já terminou e ficou guardada (dá para retomar)

    private void PrepararAndamento()
    {
        _relogioAndamento.Tick += (_, _) => AtualizarRelogios();
        // voltou para a janela depois de terminar: limpa o aviso do ícone e do título
        Activated += (_, _) =>
        {
            if (_cts is not null) return;
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
            Title = TituloPadrao;
        };
    }

    private void IniciarAndamento()
    {
        _inicioMotor = null;
        _terminoPrevisto = null;
        TxtPorcentagem.Text = "0%";
        ProgressoGrande.Value = 0;
        TxtOnde.Text = "Preparando o áudio…";
        TxtRestante.Text = "calculando…";
        TxtTermino.Text = "—";
        TxtAvisoAndamento.Text = AvisoUsoDoPc;
        _etapasSalvaveis = false;
        PainelAndamento.Visibility = Visibility.Visible;
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Indeterminate;
        Title = "Preparando… · " + TituloPadrao;
        _cronometro.Restart();
        _relogioAndamento.Start();
        AtualizarRelogios();
    }

    private void MostrarAndamento(Etapa etapa)
    {
        Progresso.Value = etapa.Fracao;
        TxtStatus.Text = etapa.Descricao;
        if (etapa.Detalhe is not { } d) { TxtOnde.Text = etapa.Descricao; return; }

        var pct = (int)Math.Floor(etapa.Fracao * 100);
        TxtPorcentagem.Text = $"{pct}%";
        ProgressoGrande.Value = etapa.Fracao;
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = etapa.Fracao;
        Title = $"{pct}% · {TituloPadrao}";

        // com uma parte só, uma segunda porcentagem (parecida, mas diferente da geral) só confunde
        var onde = d.Partes > 1 ? $"Parte {d.Parte} de {d.Partes} · {d.FracaoParte:P0} desta parte" : "Ouvindo o áudio";
        if (d.Passadas == 2)
        {
            var fase = d.Passada == 1 ? "Passada 1 de 2: ouvindo o áudio" : "Passada 2 de 2: conferindo nomes e siglas";
            onde = d.Partes > 1 ? fase + "\n" + onde : fase;
        }
        TxtOnde.Text = onde;

        // cada etapa (parte × passada) é guardada ao terminar; a partir da 2ª já existe algo salvo
        var etapas = d.Partes * d.Passadas;
        _etapasSalvaveis = d.Parte > 1 || d.Passada > 1;
        TxtAvisoAndamento.Text = AvisoUsoDoPc + (etapas > 1
            ? " Cada etapa pronta fica salva."
            : " Esta transcrição não pode ser retomada se for interrompida.");

        _inicioMotor ??= _cronometro.Elapsed;
        if (EstimadorTempo.Restante(_cronometro.Elapsed - _inicioMotor.Value, d) is { } resta)
            _terminoPrevisto = DateTime.Now + resta;
        AtualizarRelogios();
    }

    private void AtualizarRelogios()
    {
        var t = _cronometro.Elapsed;
        TxtDecorrido.Text = $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        var porcentagem = $"{(int)Math.Floor(ProgressoGrande.Value * 100)}%";
        if (_terminoPrevisto is not { } fim)
        {
            if (_cts is not null) AtualizarBandeja($"transcrevendo {porcentagem}");
            return;
        }
        TxtRestante.Text = EstimadorTempo.Descrever(fim - DateTime.Now);
        TxtTermino.Text = fim.Date == DateTime.Today ? $"{fim:HH:mm}" : $"{fim:dd/MM HH:mm}";
        if (_cts is not null) AtualizarBandeja($"transcrevendo {porcentagem}, falta {TxtRestante.Text}");
    }

    private enum Desfecho { Concluido, Interrompido, Erro }

    private void EncerrarAndamento(Desfecho desfecho)
    {
        _relogioAndamento.Stop();
        _cronometro.Stop();
        PainelAndamento.Visibility = Visibility.Collapsed;
        (TaskbarItemInfo.ProgressState, Title) = desfecho switch
        {
            Desfecho.Concluido => (TaskbarItemProgressState.Normal, "✔ Concluído · " + TituloPadrao),
            Desfecho.Interrompido => (TaskbarItemProgressState.Paused, "Interrompido · " + TituloPadrao),
            _ => (TaskbarItemProgressState.Error, "Erro · " + TituloPadrao),
        };
        if (desfecho == Desfecho.Concluido) TaskbarItemInfo.ProgressValue = 1;
        AtualizarBandeja(desfecho == Desfecho.Concluido ? "transcrição concluída" : null);
        if (!IsVisible)   // escondido na bandeja: avisa por ali
        {
            if (desfecho == Desfecho.Concluido)
                Avisar("Transcrição concluída", "Clique aqui para ver o texto e salvar.");
            else if (desfecho == Desfecho.Erro)
                Avisar("A transcrição parou com um erro", "Clique no ícone para ver.", erro: true);
        }
        if (!IsActive) { Piscar(); return; }
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
        Title = TituloPadrao;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO info);

    /// <summary>Pisca o botão da barra de tarefas até o usuário abrir a janela (sem roubar o foco).</summary>
    private void Piscar()
    {
        const uint BarraDeTarefas = 2, AteAbrir = 12;
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = new WindowInteropHelper(this).Handle,
            dwFlags = BarraDeTarefas | AteAbrir,
            uCount = uint.MaxValue,
        };
        FlashWindowEx(ref info);
    }
}
