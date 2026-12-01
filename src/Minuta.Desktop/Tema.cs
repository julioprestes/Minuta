using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Minuta.Desktop;

public enum ModoTema
{
    /// <summary>Segue o Windows (Configurações › Personalização › Cores › modo do aplicativo).</summary>
    Automatico,
    Claro,
    Escuro,
}

/// <summary>
/// Tema claro (as cores do App.xaml) ou escuro (TemaEscuro.xaml). As telas pegam as cores com DynamicResource,
/// então trocar o tema muda tudo na hora, sem reabrir. A barra de título acompanha (Windows 10 20H1 ou mais novo).
/// </summary>
public static class Tema
{
    private static ResourceDictionary? claro;
    private static ResourceDictionary? escuro;

    public static ModoTema Modo { get; private set; } = ModoTema.Automatico;

    /// <summary>O tema em uso é o escuro (escolhido ou vindo do Windows).</summary>
    public static bool EmUsoEscuro { get; private set; }

    static Tema()
    {
        // No automático, acompanha quando a pessoa troca o modo do Windows com o Minuta aberto.
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (Modo == ModoTema.Automatico && e.Category == UserPreferenceCategory.General)
                Application.Current?.Dispatcher.BeginInvoke(() => Aplicar(ModoTema.Automatico));
        };
    }

    public static ModoTema Ler(string? texto) => texto?.Trim().ToLowerInvariant() switch
    {
        "claro" => ModoTema.Claro,
        "escuro" => ModoTema.Escuro,
        _ => ModoTema.Automatico,
    };

    public static string Gravar(ModoTema modo) => modo switch
    {
        ModoTema.Claro => "claro",
        ModoTema.Escuro => "escuro",
        _ => "automatico",
    };

    public static void Aplicar(ModoTema modo)
    {
        Modo = modo;
        var recursos = Application.Current.Resources;
        escuro ??= (ResourceDictionary)Application.LoadComponent(new Uri("/Minuta.Desktop;component/TemaEscuro.xaml", UriKind.Relative));
        if (claro is null)
        {
            // Na primeira vez, guarda as cores do App.xaml (o tema claro) antes de trocar alguma.
            claro = [];
            foreach (var chave in escuro.Keys)
                claro[chave] = recursos[chave];
        }

        EmUsoEscuro = modo == ModoTema.Escuro || (modo == ModoTema.Automatico && WindowsEscuro());
        var origem = EmUsoEscuro ? escuro : claro;
        foreach (var chave in origem.Keys)
            recursos[chave] = origem[chave];

        foreach (Window janela in Application.Current.Windows)
            AjustarBarraDeTitulo(janela);
        Mudou?.Invoke();
    }

    /// <summary>Depois de cada troca (botão do topo, configurações ou o Windows no automático).</summary>
    public static event Action? Mudou;

    /// <summary>Barra de título clara ou escura, como o tema. Chamar também quando a janela é criada (SourceInitialized).</summary>
    public static void AjustarBarraDeTitulo(Window janela)
    {
        var handle = new WindowInteropHelper(janela).Handle;
        if (handle == IntPtr.Zero)
            return;
        var escura = EmUsoEscuro ? 1 : 0;
        // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE. Em Windows antigo a chamada só falha, sem efeito.
        _ = DwmSetWindowAttribute(handle, 20, ref escura, sizeof(int));
    }

    private static bool WindowsEscuro()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is int valor && valor == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int atributo, ref int valor, int tamanho);
}
