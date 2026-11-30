using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using Desenho = System.Drawing;
using Forms = System.Windows.Forms;

namespace Transcritor.App;

/// <summary>
/// Ícone na área de notificação (perto do relógio). O "X" só ESCONDE a janela: gravação e transcrição
/// continuam. Para fechar de verdade: botão direito no ícone › Sair.
/// O ícone fica vermelho enquanto grava, para a gravação ser sempre visível.
/// </summary>
public partial class MainWindow
{
    private Forms.NotifyIcon? _bandeja;
    private Desenho.Icon? _iconeNormal, _iconeGravando;
    private bool _saindo;              // "Sair" escolhido (ou Windows desligando): fechar de verdade
    private Action? _aoClicarAviso;

    private void CriarBandeja()
    {
        _iconeNormal = DesenharIcone(Desenho.Color.FromArgb(0x1F, 0x5F, 0xBF), gravando: false);
        _iconeGravando = DesenharIcone(Desenho.Color.FromArgb(0xC6, 0x28, 0x20), gravando: true);

        var menu = new Forms.ContextMenuStrip();
        var abrir = new Forms.ToolStripMenuItem("Abrir o Transcritor", null, (_, _) => Mostrar());
        abrir.Font = new Desenho.Font(abrir.Font, Desenho.FontStyle.Bold);
        menu.Items.Add(abrir);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => Sair());

        _bandeja = new Forms.NotifyIcon { Icon = _iconeNormal, Text = TituloPadrao, ContextMenuStrip = menu, Visible = true };
        _bandeja.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Mostrar(); };
        _bandeja.BalloonTipClicked += (_, _) => (_aoClicarAviso ?? Mostrar)();

        // Desligar o Windows ou sair da conta fecha o programa normalmente (não pode ficar segurando).
        Application.Current.SessionEnding += (_, _) =>
        {
            _saindo = true;
            _cts?.Cancel();            // as partes prontas da transcrição ficam salvas
            _gravador?.EncerrarAgora(); // fecha os arquivos da gravação em andamento
        };
        Closed += (_, _) => RemoverBandeja();
    }

    private void RemoverBandeja()
    {
        if (_bandeja is null) return;
        _bandeja.Visible = false;      // sem isto o ícone "fantasma" fica até passar o mouse
        _bandeja.Dispose();
        _bandeja = null;
    }

    /// <summary>Traz a janela de volta (clique no ícone, aviso ou nova abertura do programa).</summary>
    public void Mostrar()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;                // garante que venha para a frente
        Topmost = false;
        Focus();
    }

    private void Sair()
    {
        Mostrar();                     // as confirmações precisam aparecer
        _saindo = true;
        Close();
    }

    /// <summary>O "X": esconde em vez de fechar. Retorna true se o fechamento foi tratado aqui.</summary>
    private bool EsconderNaBandeja(CancelEventArgs e)
    {
        if (_saindo || _bandeja is null) return false;
        e.Cancel = true;
        Hide();
        if (_gravador is not null)
            Avisar("A gravação continua", "O ícone vermelho perto do relógio indica que está gravando. Clique nele para voltar.");
        else if (!_cfg.AvisoBandejaVisto || _cts is not null)
        {
            Avisar("O Transcritor continua aberto",
                   "Ele está perto do relógio (às vezes dentro da setinha ^). Para fechar: botão direito no ícone › Sair.");
            _cfg.AvisoBandejaVisto = true;
            _cfg.Salvar();
        }
        return true;
    }

    private void Avisar(string titulo, string texto, bool erro = false)
    {
        _aoClicarAviso = null;
        _bandeja?.ShowBalloonTip(8000, titulo, texto, erro ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    /// <summary>Texto ao passar o mouse e cor do ícone.</summary>
    private void AtualizarBandeja(string? situacao = null)
    {
        if (_bandeja is null) return;
        var icone = _gravador is not null ? _iconeGravando : _iconeNormal;
        if (!ReferenceEquals(_bandeja.Icon, icone)) _bandeja.Icon = icone;
        var texto = situacao is null ? TituloPadrao : $"{TituloPadrao} — {situacao}";
        if (texto.Length > 120) texto = texto[..120];
        if (_bandeja.Text != texto) _bandeja.Text = texto;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icone);

    /// <summary>Ícone desenhado em código: barras de áudio (normal) ou ponto de gravação (gravando).</summary>
    private static Desenho.Icon DesenharIcone(Desenho.Color cor, bool gravando)
    {
        using var bmp = new Desenho.Bitmap(32, 32);
        using (var g = Desenho.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Desenho.Drawing2D.SmoothingMode.AntiAlias;
            using var fundo = new Desenho.SolidBrush(cor);
            g.FillEllipse(fundo, 1, 1, 30, 30);
            if (gravando) g.FillEllipse(Desenho.Brushes.White, 10, 10, 12, 12);
            else
                foreach (var (x, altura) in new[] { (8, 8), (13, 18), (18, 12), (23, 6) })
                    g.FillRectangle(Desenho.Brushes.White, x, 16 - altura / 2, 3, altura);
        }
        var h = bmp.GetHicon();
        using var temporario = Desenho.Icon.FromHandle(h);
        var icone = (Desenho.Icon)temporario.Clone();
        DestroyIcon(h);
        return icone;
    }
}
