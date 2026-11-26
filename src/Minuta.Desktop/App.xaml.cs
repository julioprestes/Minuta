using System.Windows;
using System.Windows.Threading;

namespace Minuta.Desktop;

public partial class App : Application
{
    public App()
    {
        // Rede de segurança: um erro não previsto na tela vira mensagem, em vez de fechar o programa sem aviso.
        DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show(e.Exception.ToString(), "Minuta: erro inesperado", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }
}
