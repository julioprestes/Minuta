using Minuta.Core.Analises;
using Minuta.Core.Documentos;

namespace Minuta.Core.Tests;

/// <summary>O que o Core oferece para a interface: números do documento e troca de formato sem API.</summary>
public class InterfaceCoreTests
{
    private static Citacao Ok(int segundos, string trecho) => new(trecho, TimeSpan.FromSeconds(segundos), true);

    /// <summary>Análise fictícia (sistema de pedidos inventado): 2 cards, 3 regras (1 sem card), 2 dúvidas, 1 citação não conferida.</summary>
    private static AnaliseVideo Analise() => new(
        Resumo: "O vídeo mostra a tela 'Novo pedido'.",
        Decisoes: [],
        RegrasNegocio:
        [
            new("O total deve considerar o desconto.", [Ok(20, "o total com desconto")]),
            new("A transportadora deve ser escolhida no pedido.", [Ok(50, "escolher a transportadora")]),
            new("O frete deve aparecer separado.", [Ok(70, "o frete separado")]),
        ],
        DuvidasEmAberto: [new("Como arredondar?", []), new("Vale para todos os clientes?", [])],
        PassosParaReproduzir: [],
        ProximosPassos: [],
        Cards:
        [
            new("Mostrar total com desconto", "d", ["c"], [Ok(20, "o total com desconto")]),
            new("Escolher transportadora no pedido", "d", ["c"],
                [Ok(50, "escolher a transportadora"), new("frase que não existe", TimeSpan.FromSeconds(55), false)]),
        ])
    { Modelo = "modelo/teste:free" };

    [Fact]
    public void Numeros_contam_as_secoes_do_perfil_e_as_citacoes()
    {
        var n = NumerosDocumento.Calcular(Analise(), PerfisDocumento.Analise, "Um documento com cinco palavras.");

        Assert.Equal(5, n.Palavras);
        Assert.Equal(6, n.Citacoes); // 3 das regras + 3 dos cards
        Assert.Equal(5, n.CitacoesConferidas);
        Assert.Equal(1, n.CitacoesNaoConferidas);
        Assert.Equal("5 palavras · 3 regras · 2 dúvidas · 2 cards", n.Linha());
    }

    [Fact]
    public void No_resumo_conta_os_pedidos_com_as_regras_sem_card()
    {
        var n = NumerosDocumento.Calcular(Analise(), PerfisDocumento.Resumo, "palavra");

        Assert.Equal("1 palavra · 3 pedidos · 2 dúvidas", n.Linha()); // 2 cards + a regra do frete
    }

    [Fact]
    public void Milhar_com_ponto_e_secao_vazia_nao_aparece()
    {
        var texto = string.Join(' ', Enumerable.Repeat("palavra", 1214));
        var n = NumerosDocumento.Calcular(Analise() with { DuvidasEmAberto = [] }, PerfisDocumento.Ata, texto);

        Assert.Equal("1.214 palavras", n.Linha()); // a ata não tem decisões nem próximos passos aqui
    }

    [Theory]
    [InlineData(21, "21 s")]
    [InlineData(108, "1 min 48 s")]
    [InlineData(3720, "1 h 02 min")]
    public void Duracao_curta(int segundos, string esperado) =>
        Assert.Equal(esperado, NumerosDocumento.DuracaoCurta(TimeSpan.FromSeconds(segundos)));

    [Fact]
    public void Trocar_o_formato_grava_outro_documento_com_links_relativos()
    {
        using var temp = new PastaTemporaria();
        var trabalho = PastaTrabalho.Caminho(temp.Caminho, "pedidos");
        var resultado = new ResultadoProcessamento(
            Exemplos.Transcricao(), Path.Combine(trabalho, "pedidos.transcricao.txt"), true,
            Analise(), Path.Combine(trabalho, "pedidos.analise.json"), true,
            Path.Combine(temp.Caminho, "pedidos.resumo.md"),
            Frames: null, Visao: null, CaminhoVisao: null, CaminhoTelas: null, trabalho);

        var caminho = ProcessadorMinuta.GravarDocumento(resultado, "pedidos.mp4", PerfisDocumento.Ata, "Chamado fictício");

        Assert.Equal(Path.Combine(temp.Caminho, "pedidos.ata.md"), caminho);
        var md = File.ReadAllText(caminho);
        Assert.StartsWith("# pedidos — Ata de reunião", md);
        Assert.Contains("Transcrição completa: `pedidos.minuta/pedidos.transcricao.txt`.", md);
        Assert.Contains("Chamado fictício", md);
    }

    [Fact]
    public void Etapas_que_chamam_api()
    {
        Assert.Equal(
            [EtapaMinuta.LerTelas, EtapaMinuta.Transcrever, EtapaMinuta.Analisar],
            Enum.GetValues<EtapaMinuta>().Where(ProgressoEtapa.ChamaApi));
    }
}
