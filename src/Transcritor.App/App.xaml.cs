using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Transcritor.App;

public partial class App : Application
{
    /// <summary>
    /// Erros inesperados são mostrados ao usuário e anotados em erros.log (ao lado do programa),
    /// para diagnóstico em PCs onde não há ferramentas de desenvolvimento. O log não contém áudio nem texto.
    /// </summary>
    private InstanciaUnica? _instancia;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += Erro;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Registrar(a.ExceptionObject?.ToString() ?? "erro desconhecido");
        base.OnStartup(e);

        var arquivo = e.Args.Length > 0 ? Path.GetFullPath(e.Args[0]) : "";
        _instancia = new InstanciaUnica(AppContext.BaseDirectory);
        if (!_instancia.Primeira)       // já está aberto (talvez só na bandeja): mostra aquele
        {
            _instancia.AvisarPrimeira(arquivo);
            Shutdown();
            return;
        }
        var janela = new MainWindow();
        MainWindow = janela;
        _instancia.Escutar(pedido => Dispatcher.BeginInvoke(() => janela.AtenderNovaAbertura(pedido)));
        janela.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instancia?.Dispose();
        base.OnExit(e);
    }

    private void Erro(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Registrar(e.Exception.ToString());
        MessageBox.Show("Ocorreu um erro inesperado:\n\n" + e.Exception.Message +
                        "\n\nOs detalhes foram anotados em erros.log, na pasta do programa. Gravações em andamento continuam no disco.",
                        "Transcritor", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;   // não fecha o app: uma gravação em andamento não pode ser perdida por um erro de tela
    }

    private static void Registrar(string texto)
    {
        var linha = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {texto}{Environment.NewLine}";
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "erros.log"), linha); }
        catch (Exception) { /* pasta sem permissão de escrita */ }
    }
}
