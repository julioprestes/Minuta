namespace Minuta.Core.Configuracao;

/// <summary>
/// Leitor mínimo de arquivo .env (CHAVE=valor por linha). Evita depender de pacote externo.
/// Suporta comentários (#), linhas em branco, prefixo "export " e valores entre aspas simples ou duplas.
/// </summary>
public static class ArquivoEnv
{
    public const string NomeArquivo = ".env";

    public static Dictionary<string, string> Interpretar(string conteudo)
    {
        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var linhaBruta in conteudo.Split('\n'))
        {
            var linha = linhaBruta.Trim();
            if (linha.Length == 0 || linha.StartsWith('#'))
                continue;

            if (linha.StartsWith("export ", StringComparison.Ordinal))
                linha = linha["export ".Length..].TrimStart();

            var igual = linha.IndexOf('=');
            if (igual <= 0)
                continue;

            var chave = linha[..igual].Trim();
            var valor = linha[(igual + 1)..].Trim();

            if (valor.Length >= 2 && (valor[0] == '"' || valor[0] == '\'') && valor[^1] == valor[0])
                valor = valor[1..^1];

            valores[chave] = valor;
        }

        return valores;
    }

    /// <summary>
    /// Troca os valores das chaves informadas e devolve o novo conteúdo. Comentários, linhas em branco, outras chaves
    /// e a ordem ficam como estavam; chave que não existia vai para o fim. Valor null ou vazio grava <c>CHAVE=</c>.
    /// Se a chave aparece mais de uma vez, todas recebem o novo valor (vale a última, como no <see cref="Interpretar"/>).
    /// </summary>
    public static string Atualizar(string conteudo, IReadOnlyDictionary<string, string?> valores)
    {
        var quebra = conteudo.Contains("\r\n") ? "\r\n" : "\n";
        var linhas = conteudo.Length == 0 ? [] : conteudo.Replace("\r\n", "\n").Split('\n').ToList();
        if (linhas.Count > 0 && linhas[^1].Length == 0)
            linhas.RemoveAt(linhas.Count - 1); // o "\n" final volta no fim

        var gravadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < linhas.Count; i++)
        {
            var linha = linhas[i].Trim();
            if (linha.Length == 0 || linha.StartsWith('#'))
                continue;
            var prefixo = linha.StartsWith("export ", StringComparison.Ordinal) ? "export " : "";
            var semPrefixo = linha[prefixo.Length..].TrimStart();
            var igual = semPrefixo.IndexOf('=');
            if (igual <= 0)
                continue;
            var chave = semPrefixo[..igual].Trim();
            if (!valores.TryGetValue(chave, out var valor))
                continue;
            linhas[i] = $"{prefixo}{chave}={Formatar(valor)}";
            gravadas.Add(chave);
        }

        foreach (var (chave, valor) in valores)
            if (!gravadas.Contains(chave))
                linhas.Add($"{chave}={Formatar(valor)}");

        return string.Join(quebra, linhas) + quebra;
    }

    /// <summary>Grava no .env (cria se não existir) trocando só os valores informados. Escreve num temporário e troca.</summary>
    public static void Gravar(string caminho, IReadOnlyDictionary<string, string?> valores)
    {
        var atual = File.Exists(caminho) ? File.ReadAllText(caminho) : CabecalhoNovo;
        var temporario = caminho + ".tmp";
        File.WriteAllText(temporario, Atualizar(atual, valores), new System.Text.UTF8Encoding(false));
        File.Move(temporario, caminho, overwrite: true);
    }

    private const string CabecalhoNovo =
        "# Configuração do Minuta (criado pela tela de configurações). Não vai para o git.\n";

    /// <summary>
    /// Valor numa linha só, sem espaços nas pontas. Aspas só se ele começar ou terminar com aspas
    /// (o <see cref="Interpretar"/> tiraria as de dentro).
    /// </summary>
    private static string Formatar(string? valor)
    {
        var v = (valor ?? "").Replace("\r", "").Replace("\n", " ").Trim();
        return v.Length > 0 && (v[0] is '"' or '\'' || v[^1] is '"' or '\'') ? $"\"{v}\"" : v;
    }

    /// <summary>
    /// Procura o .env no diretório informado e nos diretórios acima dele. Retorna null se não achar.
    /// </summary>
    public static string? Localizar(string diretorioInicial)
    {
        for (var dir = new DirectoryInfo(diretorioInicial); dir is not null; dir = dir.Parent)
        {
            var caminho = Path.Combine(dir.FullName, NomeArquivo);
            if (File.Exists(caminho))
                return caminho;
        }

        return null;
    }
}
