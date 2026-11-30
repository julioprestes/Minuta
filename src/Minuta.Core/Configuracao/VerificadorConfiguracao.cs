using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Minuta.Core.Configuracao;

/// <summary>Resultado de uma conferência da tela de configurações.</summary>
public sealed record ItemVerificado(string Nome, bool Ok, string Mensagem);

/// <summary>
/// Confere se as chaves e os modelos funcionam, sem gastar crédito: só consultas de listagem e de dados da chave
/// (Groq: lista de modelos; OpenRouter: dados da chave e lista de modelos). Nenhuma transcrição nem análise.
/// </summary>
public sealed class VerificadorConfiguracao(HttpClient http)
{
    public const string EnderecoModelosGroq = "https://api.groq.com/openai/v1/models";
    public const string EnderecoChaveOpenRouter = "https://openrouter.ai/api/v1/key";
    public const string EnderecoModelosOpenRouter = "https://openrouter.ai/api/v1/models";

    /// <summary>Chave do Groq aceita e modelo de transcrição disponível para ela.</summary>
    public async Task<ItemVerificado> GroqAsync(string? chave, string modelo, CancellationToken cancelamento = default)
    {
        const string nome = "Groq (transcrição)";
        if (string.IsNullOrWhiteSpace(chave))
            return new(nome, false, "Falta a chave.");

        var (status, json, erro) = await ObterAsync(EnderecoModelosGroq, chave, cancelamento);
        if (erro is not null)
            return new(nome, false, erro);
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new(nome, false, "Chave recusada. Confira se foi copiada inteira ou gere outra em console.groq.com/keys.");
        if (status != HttpStatusCode.OK || json is null)
            return new(nome, false, $"O Groq respondeu {(int)status}. Tente de novo em instantes.");

        var ids = Ids(json);
        return ids.Contains(modelo)
            ? new(nome, true, $"Chave aceita; modelo {modelo} disponível.")
            : new(nome, false, $"Chave aceita, mas o modelo \"{modelo}\" não aparece na lista do Groq.");
    }

    /// <summary>Chave do OpenRouter aceita (consulta os dados da chave, sem custo).</summary>
    public async Task<ItemVerificado> OpenRouterAsync(string? chave, CancellationToken cancelamento = default)
    {
        const string nome = "OpenRouter (chave)";
        if (string.IsNullOrWhiteSpace(chave))
            return new(nome, false, "Falta a chave.");

        var (status, _, erro) = await ObterAsync(EnderecoChaveOpenRouter, chave, cancelamento);
        if (erro is not null)
            return new(nome, false, erro);
        return status switch
        {
            HttpStatusCode.OK => new(nome, true, "Chave aceita."),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new(nome, false, "Chave recusada. Confira se foi copiada inteira ou gere outra em openrouter.ai/settings/keys."),
            _ => new(nome, false, $"O OpenRouter respondeu {(int)status}. Tente de novo em instantes."),
        };
    }

    /// <summary>
    /// Modelos da análise e da visão existem no OpenRouter, aceitam saída em JSON Schema e, o da visão, imagem.
    /// Modelo da visão vazio = o mesmo da análise (então ele também precisa aceitar imagem).
    /// </summary>
    public async Task<IReadOnlyList<ItemVerificado>> ModelosAsync(string? modeloAnalise, string? modeloVisao,
        CancellationToken cancelamento = default)
    {
        if (string.IsNullOrWhiteSpace(modeloAnalise))
            return [new("Modelo da análise", false, "Falta o modelo (ex.: nvidia/nemotron-3.5-super-vl:free).")];

        var (status, json, erro) = await ObterAsync(EnderecoModelosOpenRouter, chave: null, cancelamento);
        if (erro is not null || status != HttpStatusCode.OK || json is null)
            return [new("Modelos", false, erro ?? $"Não deu para ler a lista de modelos do OpenRouter ({(int)status}).")];

        var modelos = Modelos(json);
        var visao = string.IsNullOrWhiteSpace(modeloVisao) ? modeloAnalise : modeloVisao;
        var itens = new List<ItemVerificado> { Conferir("Modelo da análise", modeloAnalise, modelos, precisaImagem: false) };
        itens.Add(string.IsNullOrWhiteSpace(modeloVisao)
            ? Conferir("Modelo da visão (o mesmo da análise)", visao, modelos, precisaImagem: true)
            : Conferir("Modelo da visão", visao, modelos, precisaImagem: true));
        return itens;
    }

    private static ItemVerificado Conferir(string nome, string id, Dictionary<string, (bool Imagem, bool Json)> modelos,
        bool precisaImagem)
    {
        if (!modelos.TryGetValue(id, out var m))
            return new(nome, false, $"\"{id}\" não existe no OpenRouter (ou saiu do ar). Confira o nome em openrouter.ai/models.");
        if (!m.Json)
            return new(nome, false, $"{id} não aceita resposta em JSON Schema, que o Minuta exige.");
        if (precisaImagem && !m.Imagem)
            return new(nome, false, $"{id} não aceita imagem: escolha outro para a visão ou marque \"Não enviar as telas\".");
        return new(nome, true, precisaImagem ? $"{id}: aceita imagem e JSON." : $"{id}: aceita JSON.");
    }

    private async Task<(HttpStatusCode Status, JsonDocument? Json, string? Erro)> ObterAsync(string endereco, string? chave,
        CancellationToken cancelamento)
    {
        try
        {
            using var requisicao = new HttpRequestMessage(HttpMethod.Get, endereco);
            if (chave is not null)
                requisicao.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chave.Trim());
            using var resposta = await http.SendAsync(requisicao, cancelamento);
            if (!resposta.IsSuccessStatusCode)
                return (resposta.StatusCode, null, null);
            var texto = await resposta.Content.ReadAsStringAsync(cancelamento);
            return (resposta.StatusCode, JsonDocument.Parse(texto), null);
        }
        catch (HttpRequestException ex)
        {
            return (0, null, $"Sem conexão com o serviço ({ex.Message}).");
        }
        catch (TaskCanceledException) when (!cancelamento.IsCancellationRequested)
        {
            return (0, null, "O serviço demorou demais para responder.");
        }
        catch (JsonException)
        {
            return (0, null, "Resposta inesperada do serviço.");
        }
    }

    private static HashSet<string> Ids(JsonDocument json) =>
        json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
            ? data.EnumerateArray()
                .Select(m => m.TryGetProperty("id", out var id) ? id.GetString() : null)
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal)
            : [];

    /// <summary>id → (aceita imagem, aceita JSON Schema), pela lista pública de modelos do OpenRouter.</summary>
    private static Dictionary<string, (bool Imagem, bool Json)> Modelos(JsonDocument json)
    {
        var modelos = new Dictionary<string, (bool, bool)>(StringComparer.Ordinal);
        if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return modelos;
        foreach (var m in data.EnumerateArray())
        {
            if (!m.TryGetProperty("id", out var idJson) || idJson.GetString() is not { } id)
                continue;
            var imagem = m.TryGetProperty("architecture", out var arq)
                         && arq.TryGetProperty("input_modalities", out var entradas)
                         && entradas.ValueKind == JsonValueKind.Array
                         && entradas.EnumerateArray().Any(e => e.GetString() == "image");
            var jsonSchema = m.TryGetProperty("supported_parameters", out var parametros)
                             && parametros.ValueKind == JsonValueKind.Array
                             && parametros.EnumerateArray().Any(p => p.GetString() is "response_format" or "structured_outputs");
            modelos[id] = (imagem, jsonSchema);
        }
        return modelos;
    }
}
