using System.IO;
using System.Text.Json;
using System.Windows;

namespace Minuta.Desktop;

/// <summary>
/// Últimas escolhas da janela, em <c>%APPDATA%\Minuta\preferencias.json</c>: formato, "Não enviar as telas",
/// pasta de "Salvar em", tema e posição da janela. Não guarda contexto nem opções de refazer (são de um vídeo só).
/// Arquivo ausente, corrompido ou sem permissão não impede o app de abrir: vale o padrão.
/// </summary>
public sealed class Preferencias
{
    public string Formato { get; set; } = "analise";
    public bool SemTelas { get; set; }

    /// <summary>"automatico" (segue o Windows), "claro" ou "escuro"; ver <see cref="Desktop.Tema"/>.</summary>
    public string Tema { get; set; } = "automatico";

    /// <summary>Pasta escolhida em "Salvar em"; null = a pasta de cada vídeo.</summary>
    public string? PastaSalvar { get; set; }

    public double? Esquerda { get; set; }
    public double? Topo { get; set; }
    public double? Largura { get; set; }
    public double? Altura { get; set; }
    public bool Maximizada { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Caminho =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Minuta", "preferencias.json");

    public static Preferencias Carregar()
    {
        try
        {
            return File.Exists(Caminho)
                ? JsonSerializer.Deserialize<Preferencias>(File.ReadAllText(Caminho), Json) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Salvar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Caminho)!);
            File.WriteAllText(Caminho, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Não lembrar as escolhas não é motivo para atrapalhar quem está usando.
        }
    }

    /// <summary>Guarda tamanho e posição (os de antes de maximizar, se estiver maximizada).</summary>
    public void GuardarJanela(Window janela)
    {
        var area = janela.WindowState == WindowState.Normal
            ? new Rect(janela.Left, janela.Top, janela.ActualWidth, janela.ActualHeight)
            : janela.RestoreBounds;
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
            return;
        (Esquerda, Topo, Largura, Altura) = (area.Left, area.Top, area.Width, area.Height);
        Maximizada = janela.WindowState == WindowState.Maximized;
    }

    /// <summary>Repõe tamanho e posição, se ainda couberem na área de trabalho (um monitor pode ter sido desligado).</summary>
    public void AplicarJanela(Window janela)
    {
        if (Largura is { } l && Altura is { } a)
        {
            janela.Width = Math.Max(l, janela.MinWidth);
            janela.Height = Math.Max(a, janela.MinHeight);
        }

        if (Esquerda is { } x && Topo is { } y)
        {
            var tela = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            // Exige que a barra de título esteja visível em algum monitor.
            if (tela.Contains(new Point(x + 80, y + 10)))
            {
                janela.WindowStartupLocation = WindowStartupLocation.Manual;
                janela.Left = x;
                janela.Top = y;
            }
        }

        if (Maximizada)
            janela.WindowState = WindowState.Maximized;
    }
}
