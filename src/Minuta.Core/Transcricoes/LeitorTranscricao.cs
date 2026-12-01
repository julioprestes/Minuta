using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Minuta.Core.Transcricoes;

/// <param name="Falantes">Nomes de quem falou, na ordem em que aparecem (vazio se o arquivo não traz nomes).</param>
/// <param name="LinhasIgnoradas">Linhas com texto antes da primeira marcação de tempo, que não entraram em nenhuma fala.</param>
public sealed record TranscricaoImportada(Transcricao Transcricao, IReadOnlyList<string> Falantes, int LinhasIgnoradas);

/// <summary>
/// Lê uma transcrição pronta (de reunião, de outra ferramenta) e a converte na mesma <see cref="Transcricao"/> que o
/// Whisper gera, para o resto do Minuta (linha do tempo, análise, conferência e documento) não mudar.
/// <list type="bullet">
/// <item><c>.vtt</c> (Teams, Zoom, Meet): blocos com <c>00:00:01.000 --&gt; 00:00:04.000</c>; o falante vem de <c>&lt;v Nome&gt;</c>.</item>
/// <item><c>.srt</c>: blocos numerados com <c>00:00:01,000 --&gt; 00:00:04,000</c>.</item>
/// <item><c>.txt</c>: o tempo de cada fala no começo da linha (<c>[00:01:23] Nome: texto</c>, <c>01:23 - texto</c>) ou
/// depois do nome (<c>Nome (00:01:23): texto</c>, <c>Nome [01:23]</c> ou <c>Nome 01:23</c> sozinho na linha, com o
/// texto nas linhas seguintes). Linha sem tempo continua a fala anterior.</item>
/// </list>
/// Os tempos ficam como estão no arquivo, para quem for conferir achar o trecho nele.
/// </summary>
public static partial class LeitorTranscricao
{
    public static readonly IReadOnlySet<string> Extensoes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".vtt", ".srt", ".txt",
    };

    public static bool Aceita(FileInfo arquivo) => Extensoes.Contains(arquivo.Extension);

    /// <summary>Começo de <see cref="Transcricao.Modelo"/> nas transcrições lidas daqui: "importada (.vtt)".</summary>
    public const string PrefixoModelo = "importada";

    /// <summary>Quanto dura a última fala quando o arquivo não diz (no .txt só há o início).</summary>
    private static readonly TimeSpan DuracaoUltimaFala = TimeSpan.FromSeconds(5);

    private sealed record Fala(TimeSpan Inicio, TimeSpan? Fim, string? Falante, string Texto);

    public static TranscricaoImportada Ler(FileInfo arquivo, string idioma)
    {
        var lida = Ler(LerTexto(arquivo), arquivo.Extension, idioma);
        return lida with { Transcricao = lida.Transcricao with { Origem = OrigemTranscricao.De(arquivo) } };
    }

    public static TranscricaoImportada Ler(string conteudo, string extensao, string idioma)
    {
        var texto = conteudo.Replace("\r\n", "\n").Replace('\r', '\n');
        var tipo = extensao.TrimStart('.').ToLowerInvariant();
        var (falas, ignoradas) = tipo switch
        {
            "vtt" or "srt" => LerLegenda(texto),
            _ => LerTextoComTempos(texto),
        };

        falas = falas.Where(f => f.Texto.Length > 0).OrderBy(f => f.Inicio).ToList(); // OrderBy é estável
        if (falas.Count == 0)
            throw new MinutaException(
                tipo is "vtt" or "srt"
                    ? $"A transcrição não tem nenhuma fala com tempo (.{tipo})."
                    : "A transcrição não tem o tempo das falas.",
                "Use um .vtt ou .srt, ou um .txt com o tempo de cada fala, como \"[00:01:23] Nome: texto\".");

        var segmentos = new List<SegmentoTranscricao>(falas.Count);
        for (var i = 0; i < falas.Count; i++)
        {
            var f = falas[i];
            var proxima = i + 1 < falas.Count ? falas[i + 1].Inicio : (TimeSpan?)null;
            var fim = f.Fim is { } dado && dado >= f.Inicio ? dado
                : proxima is { } p && p > f.Inicio ? p
                : f.Inicio + DuracaoUltimaFala;
            segmentos.Add(new SegmentoTranscricao(f.Inicio, fim, ComFalante(f)));
        }

        var falantes = falas.Select(f => f.Falante).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var transcricao = new Transcricao($"{PrefixoModelo} (.{tipo})", idioma, segmentos.Max(s => s.Fim), segmentos);
        return new TranscricaoImportada(transcricao, falantes, ignoradas);
    }

    // ───────────────────────── .vtt e .srt ─────────────────────────

    [GeneratedRegex(@"^\s*(?<i>[\d:.,]+)\s*-->\s*(?<f>[\d:.,]+)")]
    private static partial Regex LinhaDeTempoLegenda();

    [GeneratedRegex(@"<v(?:\.[^\s>]*)?\s+(?<nome>[^>]+)>")]
    private static partial Regex Voz();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Marcacao();

    [GeneratedRegex(@"\n[ \t]+(?=\n)")]
    private static partial Regex LinhaSoComEspacos();

    private static (List<Fala>, int) LerLegenda(string texto)
    {
        var falas = new List<Fala>();
        texto = LinhaSoComEspacos().Replace(texto, "\n"); // linha "em branco" com espaços também separa blocos
        foreach (var bloco in texto.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var linhas = bloco.Split('\n');
            // A linha de tempo pode vir depois de um número (.srt) ou de um identificador (.vtt).
            var k = Array.FindIndex(linhas, l => l.Contains("-->", StringComparison.Ordinal));
            if (k < 0)
                continue; // cabeçalho WEBVTT, NOTE, STYLE ou bloco quebrado
            var tempo = LinhaDeTempoLegenda().Match(linhas[k]);
            if (!tempo.Success || LerTempo(tempo.Groups["i"].Value) is not { } inicio)
                continue;

            var bruto = string.Join(" ", linhas.Skip(k + 1));
            var voz = Voz().Match(bruto);
            var falante = voz.Success ? Limpar(voz.Groups["nome"].Value) : null;
            var fala = Limpar(WebUtility.HtmlDecode(Marcacao().Replace(bruto, " ")));
            falante ??= FalanteNoComeco(fala);
            falas.Add(new Fala(inicio, LerTempo(tempo.Groups["f"].Value), falante, fala));
        }

        return (falas, 0);
    }

    // ───────────────────────── .txt ─────────────────────────

    private const string Tempo = @"(?:\d{1,2}:)?\d{1,2}:\d{2}(?:[.,]\d{1,3})?";

    /// <summary>"[00:01:23] Nome: texto", "01:23 - texto", "(1:02:03) texto" ou o tempo sozinho na linha.</summary>
    [GeneratedRegex(@"^\s*[\[\(]?(?<t>" + Tempo + @")[\]\)]?(?:\s*[-–—|:]\s*|\s+|$)(?<resto>.*)$")]
    private static partial Regex TempoNoComeco();

    /// <summary>"Nome (00:01:23): texto", "Nome [01:23] texto" ou "Nome 01:23" sozinho na linha (texto nas seguintes).</summary>
    [GeneratedRegex(@"^\s*(?<nome>[^\s\d\[\(][^\[\(\]\)\d:.,!?]{0,59}?)\s*(?:[\[\(](?<t>" + Tempo + @")[\]\)]\s*:?\s*(?<resto>.*)|\s(?<t>" + Tempo + @")\s*)$")]
    private static partial Regex NomeETempo();

    private static (List<Fala>, int) LerTextoComTempos(string texto)
    {
        var falas = new List<Fala>();
        var ignoradas = 0;
        foreach (var linhaBruta in texto.Split('\n'))
        {
            var linha = linhaBruta.Trim();
            if (linha.Length == 0)
                continue;

            if (TempoNoComeco().Match(linha) is { Success: true } m1 && LerTempo(m1.Groups["t"].Value) is { } t1)
            {
                var resto = Limpar(m1.Groups["resto"].Value);
                falas.Add(new Fala(t1, null, FalanteNoComeco(resto), resto));
            }
            else if (NomeETempo().Match(linha) is { Success: true } m2 && LerTempo(m2.Groups["t"].Value) is { } t2
                     && Palavras(m2.Groups["nome"].Value) <= 5)
            {
                falas.Add(new Fala(t2, null, Limpar(m2.Groups["nome"].Value), Limpar(m2.Groups["resto"].Value)));
            }
            else if (falas.Count > 0)
            {
                var anterior = falas[^1];
                var junto = anterior.Texto.Length == 0 ? linha : anterior.Texto + " " + linha;
                falas[^1] = anterior with
                {
                    Texto = Limpar(junto),
                    // "00:05:00" sozinho e, na linha seguinte, "Ana: texto": o nome vem da primeira linha de texto.
                    Falante = anterior.Falante ?? (anterior.Texto.Length == 0 ? FalanteNoComeco(linha) : null),
                };
            }
            else
            {
                ignoradas++; // título, data ou participantes antes da primeira fala
            }
        }

        return (falas, ignoradas);
    }

    // ───────────────────────── Ajudantes ─────────────────────────

    /// <summary>"Nome: texto" com um nome curto, começando por maiúscula (para contar falantes, não muda o texto).</summary>
    [GeneratedRegex(@"^(?<nome>\p{Lu}[\p{L}'.\-]*(?:\s+[\p{L}'.\-]+){0,3}):\s")]
    private static partial Regex NomeNoComeco();

    private static string? FalanteNoComeco(string texto) =>
        NomeNoComeco().Match(texto) is { Success: true } m ? m.Groups["nome"].Value : null;

    /// <summary>"Ana: texto" quando o falante não está escrito no próprio texto.</summary>
    private static string ComFalante(Fala f) =>
        f.Falante is null || f.Texto.StartsWith(f.Falante + ":", StringComparison.OrdinalIgnoreCase)
            ? f.Texto
            : $"{f.Falante}: {f.Texto}";

    /// <summary>"1:23", "01:02:03", "00:00:01.500" ou "00:00:01,500".</summary>
    internal static TimeSpan? LerTempo(string texto)
    {
        var partes = texto.Trim().Replace(',', '.').Split(':');
        if (partes.Length is < 2 or > 3)
            return null;
        var segundosTexto = partes[^1];
        if (!double.TryParse(segundosTexto, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var segundos) || segundos >= 60)
            return null;
        if (!int.TryParse(partes[^2], out var minutos) || minutos < 0 || (partes.Length == 3 && minutos >= 60))
            return null;
        var horas = 0;
        if (partes.Length == 3 && (!int.TryParse(partes[0], out horas) || horas < 0))
            return null;
        return TimeSpan.FromHours(horas) + TimeSpan.FromMinutes(minutos) + TimeSpan.FromSeconds(Math.Round(segundos, 3));
    }

    private static int Palavras(string texto) => texto.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Limpar(string texto) => EspacosRegex().Replace(texto, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex EspacosRegex();

    /// <summary>UTF-8 (com ou sem BOM) ou UTF-16 com BOM; se não for UTF-8 válido, lê como Latin-1 (Bloco de Notas antigo).</summary>
    private static string LerTexto(FileInfo arquivo)
    {
        var bytes = File.ReadAllBytes(arquivo.FullName);
        if (bytes.Length >= 2 && (bytes[0], bytes[1]) is (0xFF, 0xFE) or (0xFE, 0xFF))
            return new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true).ReadToEnd();
        try
        {
            var texto = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return texto.TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
