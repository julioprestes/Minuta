using System.Net;
using Minuta.Core.Configuracao;
using Minuta.Core.Midia;
using Minuta.Core.Transcricoes;

namespace Minuta.Core.Tests;

/// <summary>Transcrições fictícias de uma reunião inventada (loja de bicicletas).</summary>
public class LeitorTranscricaoTests
{
    private static TranscricaoImportada Ler(string conteudo, string extensao) => LeitorTranscricao.Ler(conteudo, extensao, "pt");

    private static IReadOnlyList<string> Textos(TranscricaoImportada t) => t.Transcricao.Segmentos.Select(s => s.Texto).ToList();

    [Fact]
    public void Le_vtt_com_falante_e_cada_fala_com_o_proprio_tempo()
    {
        var t = Ler("""
            WEBVTT

            NOTE gerado por uma ferramenta de reunião

            a1b2/1-0
            00:00:01.000 --> 00:00:03.500
            <v Ana Souza>Bom dia, vamos falar do cadastro de bicicletas.</v>

            a1b2/1-1
            00:00:03.600 --> 00:00:06.000
            <v Ana Souza>O campo aro tem que aceitar 29.</v>

            c3d4/2-0
            00:00:07.000 --> 00:00:09.250
            <v Bruno Lima>Combinado, e o &amp; no nome?</v>
            """, ".vtt");

        // Falas seguidas da mesma pessoa não são juntadas: cada uma mantém o tempo do arquivo, para achar o trecho nele.
        Assert.Equal(
            ["Ana Souza: Bom dia, vamos falar do cadastro de bicicletas.",
             "Ana Souza: O campo aro tem que aceitar 29.",
             "Bruno Lima: Combinado, e o & no nome?"],
            Textos(t));
        Assert.Equal(["Ana Souza", "Bruno Lima"], t.Falantes);
        var segundo = t.Transcricao.Segmentos[1];
        Assert.Equal(TimeSpan.FromSeconds(3.6), segundo.Inicio);
        Assert.Equal(TimeSpan.FromSeconds(6), segundo.Fim);
        Assert.Equal(TimeSpan.FromSeconds(9.25), t.Transcricao.Duracao);
        Assert.Equal("importada (.vtt)", t.Transcricao.Modelo);
    }

    [Fact]
    public void Le_srt_com_tags_e_linha_em_branco_com_espacos()
    {
        var t = Ler("1\r\n00:00:02,000 --> 00:00:04,000\r\n<i>Primeira fala</i>\r\n  \r\n2\r\n00:01:05,500 --> 00:01:08,000\r\nSegunda fala,\r\nem duas linhas.\r\n", ".srt");

        Assert.Equal(["Primeira fala", "Segunda fala, em duas linhas."], Textos(t));
        Assert.Equal(TimeSpan.FromSeconds(65.5), t.Transcricao.Segmentos[1].Inicio);
    }

    [Fact]
    public void Le_txt_com_tempo_no_comeco_e_conta_os_falantes()
    {
        var t = Ler("""
            Reunião de 10/03 - cadastro de bicicletas
            [00:00:05] Ana: Precisamos do campo cor no cadastro.
            [00:00:12] Bruno: Pode ser uma lista fixa?
            essa linha continua a fala do Bruno.
            01:30 - Ana: Sim, com azul, preto e vermelho.
            """, ".txt");

        Assert.Equal(
            ["Ana: Precisamos do campo cor no cadastro.",
             "Bruno: Pode ser uma lista fixa? essa linha continua a fala do Bruno.",
             "Ana: Sim, com azul, preto e vermelho."],
            Textos(t));
        Assert.Equal(["Ana", "Bruno"], t.Falantes);
        Assert.Equal(1, t.LinhasIgnoradas);
        Assert.Equal(TimeSpan.FromSeconds(12), t.Transcricao.Segmentos[0].Fim); // até a próxima fala
        Assert.Equal(TimeSpan.FromSeconds(95), t.Transcricao.Duracao); // última fala: 5 s
    }

    [Theory]
    [InlineData("Ana Souza (00:01:23): O estoque precisa baixar na venda.")]
    [InlineData("Ana Souza [01:23] O estoque precisa baixar na venda.")]
    [InlineData("Ana Souza   1:23\nO estoque precisa baixar na venda.")]
    [InlineData("00:01:23\nAna Souza: O estoque precisa baixar na venda.")]
    public void Le_txt_com_nome_e_tempo_em_formatos_comuns(string conteudo)
    {
        var t = Ler(conteudo, ".txt");

        var s = Assert.Single(t.Transcricao.Segmentos);
        Assert.Equal(TimeSpan.FromSeconds(83), s.Inicio);
        Assert.Equal("Ana Souza: O estoque precisa baixar na venda.", s.Texto);
        Assert.Equal(["Ana Souza"], t.Falantes);
    }

    [Fact]
    public void Hora_no_meio_da_frase_nao_vira_nova_fala()
    {
        var t = Ler("[00:10] Ana: a entrega sai às 14:30 de amanhã\ne o boleto vence dia 5.", ".txt");

        Assert.Equal(["Ana: a entrega sai às 14:30 de amanhã e o boleto vence dia 5."], Textos(t));
    }

    [Fact]
    public void Tempos_fora_de_ordem_sao_ordenados()
    {
        var t = Ler("[00:20] segunda\n[00:05] primeira\n[00:40] terceira", ".txt");

        Assert.Equal(["primeira", "segunda", "terceira"], Textos(t));
    }

    [Theory]
    [InlineData("", ".txt")]
    [InlineData("Só texto, sem nenhum tempo.\nOutra linha.", ".txt")]
    [InlineData("WEBVTT\n\nNOTE nada aqui", ".vtt")]
    [InlineData("1\nsem tempo\n", ".srt")]
    public void Sem_fala_com_tempo_falha_com_dica(string conteudo, string extensao)
    {
        var ex = Assert.Throws<MinutaException>(() => Ler(conteudo, extensao));

        Assert.Contains("[00:01:23] Nome: texto", ex.Dica);
    }

    [Theory]
    [InlineData("1:23", 83)]
    [InlineData("01:02:03", 3723)]
    [InlineData("00:00:01.500", 1.5)]
    [InlineData("00:00:01,250", 1.25)]
    public void Le_tempos(string texto, double segundos) =>
        Assert.Equal(TimeSpan.FromSeconds(segundos), LeitorTranscricao.LerTempo(texto));

    [Theory]
    [InlineData("1:75")]
    [InlineData("abc")]
    [InlineData("1:02:03:04")]
    public void Recusa_tempos_invalidos(string texto) => Assert.Null(LeitorTranscricao.LerTempo(texto));

    [Fact]
    public void Arquivo_em_Latin1_e_com_BOM()
    {
        using var pasta = new PastaTemporaria();
        var latin1 = Path.Combine(pasta.Caminho, "reuniao.txt");
        File.WriteAllBytes(latin1, System.Text.Encoding.Latin1.GetBytes("[00:01] Ana: Atenção ao preço."));
        var comBom = Path.Combine(pasta.Caminho, "reuniao.srt");
        File.WriteAllText(comBom, "1\n00:00:01,000 --> 00:00:02,000\nCoração\n", new System.Text.UTF8Encoding(true));

        Assert.Equal("Ana: Atenção ao preço.", LeitorTranscricao.Ler(new FileInfo(latin1), "pt").Transcricao.Segmentos[0].Texto);
        var srt = LeitorTranscricao.Ler(new FileInfo(comBom), "pt").Transcricao;
        Assert.Equal("Coração", srt.Segmentos[0].Texto);
        Assert.Equal("reuniao.srt", srt.Origem!.Arquivo);
    }

    [Fact]
    public void Arquivo_de_entrada_aceita_transcricoes()
    {
        using var pasta = new PastaTemporaria();
        foreach (var ext in new[] { ".vtt", ".srt", ".txt" })
            Assert.True(LeitorTranscricao.Aceita(ArquivoDeEntrada.Validar(pasta.CriarArquivo("reuniao" + ext))));
        Assert.False(LeitorTranscricao.Aceita(ArquivoDeEntrada.Validar(pasta.CriarArquivo("video.mp4"))));
    }
}

public class ProcessadorTranscricaoTests
{
    private const string Reuniao = """
        WEBVTT

        00:00:02.000 --> 00:00:06.000
        <v Ana>O cadastro de bicicletas precisa do campo aro.</v>

        00:00:08.000 --> 00:00:12.000
        <v Bruno>Fechado, o aro fica obrigatório a partir de agora.</v>
        """;

    private static object Analise() => new
    {
        resumo = "Reunião sobre o cadastro de bicicletas.",
        decisoes = new[]
        {
            new { texto = "Aro obrigatório.", citacoes = new[] { new { tempo = "00:08", trecho = "o aro fica obrigatório a partir de agora" } } },
        },
        regras_negocio = Array.Empty<object>(),
        duvidas_em_aberto = Array.Empty<object>(),
        passos_para_reproduzir = Array.Empty<object>(),
        proximos_passos = Array.Empty<object>(),
        cards = new[]
        {
            new
            {
                titulo = "Adicionar o campo aro ao cadastro",
                descricao = "Campo novo no cadastro de bicicletas.",
                criterios_aceite = new[] { "O cadastro exige o aro." },
                citacoes = new[] { new { tempo = "00:02", trecho = "O cadastro de bicicletas precisa do campo aro" } },
            },
        },
    };

    private static ConfiguracaoMinuta Config(string pasta) => ConfiguracaoMinuta.Carregar(pasta, nome => nome switch
    {
        ConfiguracaoMinuta.VarOpenRouterApiKey => "chave-falsa",
        ConfiguracaoMinuta.VarModeloAnalise => "modelo/falso",
        _ => null,
    });

    [Fact]
    public async Task Gera_o_documento_sem_audio_nem_telas_e_reaproveita_a_analise()
    {
        using var pasta = new PastaTemporaria();
        var arquivo = new FileInfo(pasta.CriarArquivo("reuniao.vtt", Reuniao));
        // Uma resposta só: a segunda execução não pode chamar a API (a fila vazia faria o teste falhar).
        var handler = new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, Exemplos.RespostaChat(Analise())));
        using var http = new HttpClient(handler);
        var processador = new ProcessadorMinuta(Config(pasta.Caminho), http);
        var etapas = new List<ProgressoEtapa>();

        var r = await processador.ProcessarAsync(arquivo, pasta.Caminho, new OpcoesProcessamento(),
            etapas: new ListaDeProgresso<ProgressoEtapa>(etapas));

        Assert.True(r.TranscricaoImportada);
        Assert.Null(r.Frames);
        Assert.Null(r.Visao);
        Assert.Equal(1, handler.Chamadas);
        Assert.Equal(2, r.Analise.TodasAsCitacoes.Count(c => c.Conferida));
        Assert.Equal(
            [EtapaMinuta.LerTranscricao, EtapaMinuta.Analisar, EtapaMinuta.MontarDocumento],
            etapas.Select(e => e.Etapa).Distinct());
        Assert.Contains("Bruno: Fechado", handler.UltimoCorpo); // o modelo recebe quem falou
        Assert.Contains("importada de um arquivo", handler.UltimoCorpo); // e sabe que é uma reunião, sem telas

        var md = File.ReadAllText(r.CaminhoDocumento);
        Assert.Contains("- **Transcrição:** reuniao.vtt (00:12)", md);
        Assert.Contains("- **Citações conferidas na transcrição:** 2 de 2", md);
        Assert.Contains("**Origem na transcrição**", md);
        Assert.Contains("transcrição importada (.vtt)", md);
        Assert.DoesNotContain("vídeo", md);
        Assert.True(File.Exists(r.CaminhoTranscricaoTexto));

        var deNovo = await processador.ProcessarAsync(arquivo, pasta.Caminho, new OpcoesProcessamento());
        Assert.True(deNovo.AnaliseReaproveitada);
        Assert.Equal(1, handler.Chamadas);
    }

    [Fact]
    public async Task Perfil_resumo_troca_o_titulo_que_fala_do_video()
    {
        using var pasta = new PastaTemporaria();
        var arquivo = new FileInfo(pasta.CriarArquivo("reuniao.vtt", Reuniao));
        var handler = new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, Exemplos.RespostaChat(Analise())));
        using var http = new HttpClient(handler);

        var r = await new ProcessadorMinuta(Config(pasta.Caminho), http).ProcessarAsync(
            arquivo, pasta.Caminho, new OpcoesProcessamento(Perfil: Documentos.PerfisDocumento.Resumo));

        var md = File.ReadAllText(r.CaminhoDocumento);
        Assert.Contains("## Do que se trata", md);
        Assert.DoesNotContain("O que o vídeo mostra", md);
    }

    /// <summary>Progress que guarda na hora, na mesma thread (o Progress&lt;T&gt; padrão posta para depois).</summary>
    private sealed class ListaDeProgresso<T>(List<T> lista) : IProgress<T>
    {
        public void Report(T valor) => lista.Add(valor);
    }
}
