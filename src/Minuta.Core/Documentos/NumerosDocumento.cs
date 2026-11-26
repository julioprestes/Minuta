using System.Globalization;
using System.Text.RegularExpressions;
using Minuta.Core.Analises;

namespace Minuta.Core.Documentos;

/// <summary>
/// Números do documento gerado, para a interface mostrar o resultado sem abrir o arquivo:
/// palavras, itens de cada seção do perfil e citações conferidas.
/// </summary>
public sealed record NumerosDocumento(
    int Palavras,
    IReadOnlyList<(TipoSecao Tipo, int Quantidade)> Secoes,
    int Citacoes,
    int CitacoesConferidas)
{
    private static readonly Regex Palavra = new(@"[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*");
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public int CitacoesNaoConferidas => Citacoes - CitacoesConferidas;

    public static NumerosDocumento Calcular(AnaliseVideo analise, PerfilDocumento perfil, string textoDocumento)
    {
        var secoes = perfil.Secoes
            .Where(s => s.Tipo != TipoSecao.Resumo)
            .Select(s => (s.Tipo, Quantidade(analise, s.Tipo)))
            .Where(s => s.Item2 > 0)
            .ToList();
        var citacoes = analise.TodasAsCitacoes.ToList();
        return new NumerosDocumento(
            Palavra.Matches(textoDocumento).Count, secoes, citacoes.Count, citacoes.Count(c => c.Conferida));
    }

    /// <summary>"1.214 palavras · 3 cards · 2 dúvidas" (só as seções com itens, na ordem do perfil).</summary>
    public string Linha() =>
        string.Join(" · ", new[] { Contar(Palavras, "palavra", "palavras") }
            .Concat(Secoes.Select(s => Contar(s.Quantidade, Rotulo(s.Tipo)))));

    /// <summary>"21 s", "1 min 48 s", "1 h 02 min".</summary>
    public static string DuracaoCurta(TimeSpan d)
    {
        if (d.TotalHours >= 1)
            return $"{(int)d.TotalHours} h {d.Minutes:00} min";
        if (d.TotalMinutes >= 1)
            return $"{(int)d.TotalMinutes} min {d.Seconds:00} s";
        return $"{Math.Max(0, (int)Math.Round(d.TotalSeconds))} s";
    }

    private static int Quantidade(AnaliseVideo a, TipoSecao tipo) => tipo switch
    {
        TipoSecao.PassosParaReproduzir => a.PassosParaReproduzir.Count,
        TipoSecao.RegrasNegocio => a.RegrasNegocio.Count,
        TipoSecao.Decisoes => a.Decisoes.Count,
        TipoSecao.DuvidasEmAberto => a.DuvidasEmAberto.Count,
        TipoSecao.ProximosPassos => a.ProximosPassos.Count,
        TipoSecao.Cards => a.Cards.Count,
        TipoSecao.Pedidos => GeradorDocumento.Pedidos(a).Count,
        _ => 0,
    };

    private static (string Singular, string Plural) Rotulo(TipoSecao tipo) => tipo switch
    {
        TipoSecao.PassosParaReproduzir => ("passo", "passos"),
        TipoSecao.RegrasNegocio => ("regra", "regras"),
        TipoSecao.Decisoes => ("decisão", "decisões"),
        TipoSecao.DuvidasEmAberto => ("dúvida", "dúvidas"),
        TipoSecao.ProximosPassos => ("próximo passo", "próximos passos"),
        TipoSecao.Cards => ("card", "cards"),
        TipoSecao.Pedidos => ("pedido", "pedidos"),
        _ => ("item", "itens"),
    };

    private static string Contar(int n, (string Singular, string Plural) rotulo) => Contar(n, rotulo.Singular, rotulo.Plural);

    private static string Contar(int n, string singular, string plural) =>
        $"{n.ToString("N0", PtBr)} {(n == 1 ? singular : plural)}";
}
