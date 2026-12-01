namespace Minuta.Core.Midia;

/// <summary>Caminhos dos executáveis do FFmpeg: ffmpeg extrai o áudio; ffprobe inspeciona o arquivo.</summary>
public sealed record FerramentasFfmpeg(string Ffmpeg, string Ffprobe);

/// <summary>FFmpeg não encontrado: a interface oferece o comando de instalação.</summary>
public sealed class FfmpegNaoEncontradoException(string mensagem, string dica) : MinutaException(mensagem, dica)
{
    /// <summary>Comando de instalação do sistema em uso (no Linux, o do Debian/Ubuntu; ver <see cref="OutrasDistribuicoes"/>).</summary>
    public static string ComandoInstalacao { get; } =
        OperatingSystem.IsWindows() ? "winget install Gyan.FFmpeg"
        : OperatingSystem.IsMacOS() ? "brew install ffmpeg"
        : "sudo apt install ffmpeg";

    /// <summary>No Linux o gerenciador de pacotes muda com a distribuição.</summary>
    internal static string OutrasDistribuicoes =>
        OperatingSystem.IsLinux() ? " (Fedora: \"sudo dnf install ffmpeg\"; Arch: \"sudo pacman -S ffmpeg\")" : "";
}

public static class LocalizadorFfmpeg
{
    private static readonly string Extensao = OperatingSystem.IsWindows() ? ".exe" : "";

    /// <summary>
    /// Procura no FFMPEG_PATH; se vazio, no PATH do programa e em lugares onde o FFmpeg costuma estar mesmo fora dele
    /// (ver <see cref="PastasExtras"/>).
    /// </summary>
    public static FerramentasFfmpeg Localizar(string? caminhoConfigurado) =>
        Localizar(caminhoConfigurado, Environment.GetEnvironmentVariable("PATH"), PastasExtras());

    /// <param name="caminhoConfigurado">FFMPEG_PATH: o ffmpeg.exe ou a pasta dele. Se vazio, procura no PATH.</param>
    /// <param name="variavelPath">Conteúdo da variável PATH (parâmetro para permitir teste).</param>
    /// <param name="pastasExtras">Pastas olhadas depois do PATH.</param>
    public static FerramentasFfmpeg Localizar(string? caminhoConfigurado, string? variavelPath, IEnumerable<string>? pastasExtras = null)
    {
        if (!string.IsNullOrWhiteSpace(caminhoConfigurado))
        {
            var pasta = Directory.Exists(caminhoConfigurado)
                ? caminhoConfigurado
                : Path.GetDirectoryName(caminhoConfigurado);

            var encontrado = pasta is null ? null : NaPasta(pasta);
            return encontrado ?? throw new MinutaException(
                $"FFmpeg não encontrado em \"{caminhoConfigurado}\" (FFMPEG_PATH). É preciso ter ffmpeg{Extensao} e ffprobe{Extensao} na mesma pasta.",
                "Corrija FFMPEG_PATH no .env ou apague a linha para procurar no PATH.");
        }

        var pastas = (variavelPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Concat(pastasExtras ?? []);
        foreach (var pasta in pastas)
        {
            var encontrado = NaPasta(pasta.Trim().Trim('"'));
            if (encontrado is not null)
                return encontrado;
        }

        throw new FfmpegNaoEncontradoException(
            "FFmpeg não encontrado. Ele é usado para ler o vídeo e extrair o áudio.",
            $"Instale com \"{FfmpegNaoEncontradoException.ComandoInstalacao}\"{FfmpegNaoEncontradoException.OutrasDistribuicoes} (num terminal) e tente de novo: não precisa reabrir o Minuta. "
            + $"Outra opção é pôr ffmpeg{Extensao} e ffprobe{Extensao} na pasta do Minuta ou informar a pasta em FFMPEG_PATH no .env.");
    }

    /// <summary>
    /// Lugares fora do PATH do programa:
    /// a pasta do Minuta (e <c>ffmpeg</c> ou <c>ffmpeg\bin</c> dentro dela), para levar o FFmpeg junto;
    /// o PATH do usuário e o do sistema lidos agora, para achar um FFmpeg instalado com o Minuta aberto
    /// (o PATH do programa é o de quando ele abriu);
    /// e as pastas onde o winget instala o FFmpeg.
    /// </summary>
    public static IEnumerable<string> PastasExtras()
    {
        var programa = AppContext.BaseDirectory;
        yield return programa;
        yield return Path.Combine(programa, "ffmpeg");
        yield return Path.Combine(programa, "ffmpeg", "bin");

        if (!OperatingSystem.IsWindows())
            yield break;

        foreach (var alvo in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            string? path;
            try { path = Environment.GetEnvironmentVariable("PATH", alvo); }
            catch (System.Security.SecurityException) { path = null; }
            foreach (var pasta in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                yield return Environment.ExpandEnvironmentVariables(pasta);
        }

        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet");
        yield return Path.Combine(winget, "Links");
        foreach (var bin in PastasBinDoWinget(Path.Combine(winget, "Packages")))
            yield return bin;
    }

    /// <summary><c>Packages\Gyan.FFmpeg_*\ffmpeg-*\bin</c>: onde o pacote do winget fica extraído.</summary>
    private static IEnumerable<string> PastasBinDoWinget(string pacotes)
    {
        if (!Directory.Exists(pacotes))
            return [];
        try
        {
            return Directory.EnumerateDirectories(pacotes, "Gyan.FFmpeg*")
                .SelectMany(p => Directory.EnumerateDirectories(p, "ffmpeg-*"))
                .Select(p => Path.Combine(p, "bin"))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static FerramentasFfmpeg? NaPasta(string pasta)
    {
        if (pasta.Length == 0)
            return null;
        try
        {
            var ffmpeg = Path.Combine(pasta, "ffmpeg" + Extensao);
            var ffprobe = Path.Combine(pasta, "ffprobe" + Extensao);
            return File.Exists(ffmpeg) && File.Exists(ffprobe) ? new FerramentasFfmpeg(ffmpeg, ffprobe) : null;
        }
        catch (ArgumentException)
        {
            return null; // pasta com caractere inválido no PATH
        }
    }
}
