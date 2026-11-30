using System.Net;
using Minuta.Core.Configuracao;

namespace Minuta.Core.Tests;

public class ArquivoEnvAtualizarTests
{
    [Fact]
    public void Troca_so_os_valores_e_mantem_comentarios_e_ordem()
    {
        var antes = "# chaves\nGROQ_API_KEY=antiga\n\n# outra coisa\nMINUTA_IDIOMA=pt\nOUTRA=1\n";

        var depois = ArquivoEnv.Atualizar(antes, new Dictionary<string, string?> { ["GROQ_API_KEY"] = "nova", ["MINUTA_IDIOMA"] = "en" });

        Assert.Equal("# chaves\nGROQ_API_KEY=nova\n\n# outra coisa\nMINUTA_IDIOMA=en\nOUTRA=1\n", depois);
    }

    [Fact]
    public void Chave_nova_vai_para_o_fim_e_vazio_grava_sem_valor()
    {
        var depois = ArquivoEnv.Atualizar("A=1\n", new Dictionary<string, string?> { ["B"] = "2", ["C"] = null });

        Assert.Equal("A=1\nB=2\nC=\n", depois);
    }

    [Fact]
    public void Mantem_quebra_de_linha_do_Windows_e_prefixo_export()
    {
        var depois = ArquivoEnv.Atualizar("export A=1\r\nB=2\r\n", new Dictionary<string, string?> { ["A"] = "x" });

        Assert.Equal("export A=x\r\nB=2\r\n", depois);
    }

    [Fact]
    public void Valor_gravado_e_lido_igual()
    {
        var valores = new Dictionary<string, string?>
        {
            ["CAMINHO"] = @"C:\Pasta com espaço\ffmpeg",
            ["ASPAS"] = "\"entre aspas\"",
            ["QUEBRA"] = "linha1\nlinha2",
        };

        var lido = ArquivoEnv.Interpretar(ArquivoEnv.Atualizar("", valores));

        Assert.Equal(@"C:\Pasta com espaço\ffmpeg", lido["CAMINHO"]);
        Assert.Equal("\"entre aspas\"", lido["ASPAS"]);
        Assert.Equal("linha1 linha2", lido["QUEBRA"]);
    }

    [Fact]
    public void Gravar_cria_o_arquivo_e_depois_so_atualiza()
    {
        using var temp = new PastaTemporaria();
        var caminho = Path.Combine(temp.Caminho, ".env");

        ArquivoEnv.Gravar(caminho, new Dictionary<string, string?> { ["A"] = "1" });
        File.AppendAllText(caminho, "# meu comentário\n");
        ArquivoEnv.Gravar(caminho, new Dictionary<string, string?> { ["A"] = "2" });

        var texto = File.ReadAllText(caminho);
        Assert.Contains("A=2", texto);
        Assert.Contains("# meu comentário", texto);
        Assert.False(File.Exists(caminho + ".tmp"));
    }
}

public class VerificadorConfiguracaoTests
{
    private const string ModelosOpenRouter = """
        {"data":[
          {"id":"teste/texto:free","architecture":{"input_modalities":["text"]},"supported_parameters":["response_format","tools"]},
          {"id":"teste/visao:free","architecture":{"input_modalities":["text","image"]},"supported_parameters":["structured_outputs"]},
          {"id":"teste/sem-json","architecture":{"input_modalities":["text","image"]},"supported_parameters":["tools"]}
        ]}
        """;

    private static VerificadorConfiguracao Com(HandlerFalso handler) => new(new HttpClient(handler));

    [Fact]
    public async Task Groq_aceita_chave_e_confere_o_modelo()
    {
        var handler = new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, """{"data":[{"id":"whisper-large-v3"}]}"""));

        var item = await Com(handler).GroqAsync("gsk_teste", "whisper-large-v3");

        Assert.True(item.Ok);
        Assert.Equal("Bearer gsk_teste", handler.UltimaRequisicao!.Headers.Authorization!.ToString());
        Assert.Equal(VerificadorConfiguracao.EnderecoModelosGroq, handler.UltimaRequisicao.RequestUri!.ToString());
    }

    [Fact]
    public async Task Groq_chave_recusada_e_modelo_inexistente()
    {
        var recusada = await Com(new HandlerFalso(() => new HttpResponseMessage(HttpStatusCode.Unauthorized)))
            .GroqAsync("x", "whisper-large-v3");
        var semModelo = await Com(new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, """{"data":[{"id":"outro"}]}""")))
            .GroqAsync("x", "whisper-large-v3");

        Assert.False(recusada.Ok);
        Assert.Contains("recusada", recusada.Mensagem);
        Assert.False(semModelo.Ok);
        Assert.Contains("whisper-large-v3", semModelo.Mensagem);
    }

    [Fact]
    public async Task Sem_chave_nao_chama_o_servico()
    {
        var handler = new HandlerFalso();

        var item = await Com(handler).OpenRouterAsync("  ");

        Assert.False(item.Ok);
        Assert.Equal(0, handler.Chamadas);
    }

    [Fact]
    public async Task OpenRouter_chave_aceita_ou_recusada()
    {
        var ok = await Com(new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, """{"data":{"label":"x"}}""")))
            .OpenRouterAsync("sk-or-teste");
        var recusada = await Com(new HandlerFalso(() => new HttpResponseMessage(HttpStatusCode.Unauthorized)))
            .OpenRouterAsync("sk-or-teste");

        Assert.True(ok.Ok);
        Assert.False(recusada.Ok);
    }

    [Fact]
    public async Task Modelos_conferem_existencia_json_e_imagem()
    {
        var itens = await Com(new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, ModelosOpenRouter)))
            .ModelosAsync("teste/texto:free", "teste/visao:free");

        Assert.All(itens, i => Assert.True(i.Ok, i.Mensagem));
    }

    [Theory]
    [InlineData("teste/texto:free", "", "não aceita imagem")]       // visão vazia = a da análise, que não lê imagem
    [InlineData("teste/sem-json", "teste/visao:free", "JSON")]
    [InlineData("teste/nao-existe", "teste/visao:free", "não existe")]
    public async Task Modelos_apontam_o_problema(string analise, string visao, string trecho)
    {
        var itens = await Com(new HandlerFalso(() => HandlerFalso.Json(HttpStatusCode.OK, ModelosOpenRouter)))
            .ModelosAsync(analise, visao);

        Assert.Contains(itens, i => !i.Ok && i.Mensagem.Contains(trecho));
    }

    [Fact]
    public async Task Falha_de_rede_vira_mensagem()
    {
        var item = await Com(new HandlerFalso(() => throw new HttpRequestException("sem rede"))).OpenRouterAsync("x");

        Assert.False(item.Ok);
        Assert.Contains("Sem conexão", item.Mensagem);
    }
}
