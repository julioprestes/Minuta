using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Minuta.Core;
using Minuta.Core.Configuracao;
using Minuta.Core.Midia;
using Minuta.Core.Transcricoes;

namespace Minuta.Desktop;

/// <summary>
/// Tela de configurações: edita o mesmo .env que o console usa (só os valores; comentários e outras linhas ficam)
/// e o glossario.txt. "Testar" confere chaves, modelos e FFmpeg com o que está nos campos, sem gastar crédito.
/// As chaves aparecem mascaradas; o olho mostra enquanto se digita.
/// </summary>
public partial class JanelaConfiguracoes : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly string caminhoEnv;
    private readonly string caminhoGlossario;
    private readonly string glossarioOriginal;

    private readonly Preferencias preferencias;
    private readonly ModoTema temaAoAbrir;

    /// <summary>Se o .env foi gravado (a janela principal relê a configuração).</summary>
    public bool Salvou { get; private set; }

    /// <param name="preferencias">As da janela principal (o tema é guardado nelas, não no .env).</param>
    /// <param name="introducao">Texto no topo (ex.: na primeira vez, o que falta preencher).</param>
    public JanelaConfiguracoes(Preferencias preferencias, string? introducao = null)
    {
        this.preferencias = preferencias;
        temaAoAbrir = Tema.Modo;
        InitializeComponent();
        SourceInitialized += (_, _) => Tema.AjustarBarraDeTitulo(this);
        // Fechar sem salvar (Cancelar, X, abrir o .env) desfaz a prévia do tema.
        Closed += (_, _) =>
        {
            if (!Salvou && Tema.Modo != temaAoAbrir)
                Tema.Aplicar(temaAoAbrir);
        };
        (temaAoAbrir switch { ModoTema.Claro => rbTemaClaro, ModoTema.Escuro => rbTemaEscuro, _ => rbTemaAutomatico })
            .IsChecked = true;

        if (introducao is not null)
        {
            txtIntroducao.Text = introducao;
            txtIntroducao.SetResourceReference(TextBlock.ForegroundProperty, "DestaqueTexto");
        }

        // O mesmo .env que a configuração lê (da pasta do programa para cima); sem nenhum, cria na pasta do programa.
        caminhoEnv = ArquivoEnv.Localizar(AppContext.BaseDirectory) ?? Path.Combine(AppContext.BaseDirectory, ArquivoEnv.NomeArquivo);
        var valores = File.Exists(caminhoEnv)
            ? ArquivoEnv.Interpretar(File.ReadAllText(caminhoEnv))
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Valor(string chave) => valores.TryGetValue(chave, out var v) ? v : "";

        pwdGroq.Password = Valor(ConfiguracaoMinuta.VarGroqApiKey);
        pwdOpenRouter.Password = Valor(ConfiguracaoMinuta.VarOpenRouterApiKey);
        txtModeloTranscricao.Text = Valor(ConfiguracaoMinuta.VarModeloTranscricao) is { Length: > 0 } m ? m : ConfiguracaoMinuta.ModeloTranscricaoPadrao;
        txtModeloAnalise.Text = Valor(ConfiguracaoMinuta.VarModeloAnalise);
        txtModeloVisao.Text = Valor(ConfiguracaoMinuta.VarModeloVisao);
        txtIdioma.Text = Valor(ConfiguracaoMinuta.VarIdioma) is { Length: > 0 } i ? i : ConfiguracaoMinuta.IdiomaPadrao;
        txtPastaTrabalho.Text = Valor(ConfiguracaoMinuta.VarPastaTrabalho);
        txtFfmpeg.Text = Valor(ConfiguracaoMinuta.VarFfmpegPath);

        var pastaEnv = Path.GetDirectoryName(caminhoEnv)!;
        caminhoGlossario = Valor(ConfiguracaoMinuta.VarGlossario) is { Length: > 0 } g
            ? Path.GetFullPath(g.Trim('"'), pastaEnv)
            : Path.Combine(pastaEnv, Glossario.NomeArquivoPadrao);
        glossarioOriginal = File.Exists(caminhoGlossario) ? File.ReadAllText(caminhoGlossario) : "";
        txtGlossario.Text = glossarioOriginal;
        AtualizarInfoGlossario();

        txtArquivoEnv.Text = (File.Exists(caminhoEnv) ? "Arquivo: " : "Será criado: ") + caminhoEnv;
        txtArquivoEnv.ToolTip = caminhoEnv;
        AvisarVariaveisDoWindows();
    }

    // ───────── Chaves ─────────

    private void Olho_Mudou(object sender, RoutedEventArgs e)
    {
        var (senha, texto) = sender == tglGroq ? (pwdGroq, txtGroq) : (pwdOpenRouter, txtOpenRouter);
        var mostrar = ((System.Windows.Controls.Primitives.ToggleButton)sender).IsChecked == true;
        if (mostrar)
            texto.Text = senha.Password;
        else
            senha.Password = texto.Text;
        texto.Visibility = mostrar ? Visibility.Visible : Visibility.Collapsed;
        senha.Visibility = mostrar ? Visibility.Collapsed : Visibility.Visible;
        ((Control)(mostrar ? texto : senha)).Focus();
    }

    private string ChaveGroq => (tglGroq.IsChecked == true ? txtGroq.Text : pwdGroq.Password).Trim();
    private string ChaveOpenRouter => (tglOpenRouter.IsChecked == true ? txtOpenRouter.Text : pwdOpenRouter.Password).Trim();

    /// <summary>Variável definida no Windows ganha do .env: avisa, senão a mudança aqui parece não funcionar.</summary>
    private void AvisarVariaveisDoWindows()
    {
        var definidas = new[]
        {
            ConfiguracaoMinuta.VarGroqApiKey, ConfiguracaoMinuta.VarModeloTranscricao, ConfiguracaoMinuta.VarOpenRouterApiKey,
            ConfiguracaoMinuta.VarModeloAnalise, ConfiguracaoMinuta.VarModeloVisao, ConfiguracaoMinuta.VarIdioma,
            ConfiguracaoMinuta.VarFfmpegPath, ConfiguracaoMinuta.VarGlossario, ConfiguracaoMinuta.VarPastaTrabalho,
        }.Where(v => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(v))).ToList();
        if (definidas.Count == 0)
            return;
        txtAvisoAmbiente.Text = $"Definida(s) nas variáveis de ambiente do Windows, que valem mais que este arquivo: {string.Join(", ", definidas)}. "
            + "Mudar aqui não terá efeito enquanto elas existirem.";
        caixaAvisoAmbiente.Visibility = Visibility.Visible;
    }

    // ───────── Pastas e glossário ─────────

    private void EscolherPastaTrabalho_Click(object sender, RoutedEventArgs e)
    {
        if (EscolherPasta("Pasta de trabalho do Minuta", txtPastaTrabalho.Text) is { } pasta)
            txtPastaTrabalho.Text = pasta;
    }

    private void EscolherFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        if (EscolherPasta("Pasta com ffmpeg.exe e ffprobe.exe", txtFfmpeg.Text) is { } pasta)
            txtFfmpeg.Text = pasta;
    }

    private string? EscolherPasta(string titulo, string atual)
    {
        var dialogo = new OpenFolderDialog { Title = titulo };
        var expandida = Environment.ExpandEnvironmentVariables(atual.Trim('"'));
        if (expandida.Length > 0 && Directory.Exists(expandida))
            dialogo.InitialDirectory = expandida;
        return dialogo.ShowDialog(this) == true ? dialogo.FolderName : null;
    }

    private void Glossario_TextChanged(object sender, TextChangedEventArgs e) => AtualizarInfoGlossario();

    private void AtualizarInfoGlossario()
    {
        if (txtGlossarioInfo is null)
            return;
        var g = Glossario.Interpretar(txtGlossario.Text);
        txtGlossarioInfo.Text = g.Termos.Count == 0
            ? $"Arquivo: {caminhoGlossario}"
            : $"{g.Termos.Count} termo(s)"
              + (g.TermosIgnorados.Count > 0 ? $"; {g.TermosIgnorados.Count} fora do limite de {Glossario.LimiteCaracteres} caracteres (ficam de fora)" : "")
              + $" · {caminhoGlossario}";
    }

    // ───────── Testar ─────────

    private async void Testar_Click(object sender, RoutedEventArgs e)
    {
        btnTestar.IsEnabled = false;
        txtTestar.Text = "Testando…";
        caixaResultados.Visibility = Visibility.Visible;
        txtResultadosTitulo.Text = "TESTANDO…";
        listaResultados.ItemsSource = null;
        try
        {
            var verificador = new VerificadorConfiguracao(Http);
            var groq = verificador.GroqAsync(ChaveGroq, ValorOuPadrao(txtModeloTranscricao, ConfiguracaoMinuta.ModeloTranscricaoPadrao));
            var openRouter = verificador.OpenRouterAsync(ChaveOpenRouter);
            var modelos = verificador.ModelosAsync(txtModeloAnalise.Text.Trim(), txtModeloVisao.Text.Trim());
            await Task.WhenAll(groq, openRouter, modelos);

            var itens = new List<ItemVerificado> { await groq, await openRouter };
            itens.AddRange(await modelos);
            itens.Add(TestarFfmpeg());
            listaResultados.ItemsSource = itens;
            txtResultadosTitulo.Text = itens.All(i => i.Ok) ? "TUDO CERTO" : "O QUE PRECISA DE ATENÇÃO";
            _ = Dispatcher.BeginInvoke(() => caixaResultados.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        finally
        {
            btnTestar.IsEnabled = true;
            txtTestar.Text = "Testar";
        }
    }

    private ItemVerificado TestarFfmpeg()
    {
        try
        {
            var pasta = txtFfmpeg.Text.Trim().Trim('"');
            var f = LocalizadorFfmpeg.Localizar(pasta.Length == 0 ? null : Environment.ExpandEnvironmentVariables(pasta));
            return new("FFmpeg", true, Path.GetDirectoryName(f.Ffmpeg) ?? f.Ffmpeg);
        }
        catch (MinutaException ex)
        {
            return new("FFmpeg", false, ex.Message);
        }
    }

    private static string ValorOuPadrao(TextBox caixa, string padrao) => caixa.Text.Trim() is { Length: > 0 } v ? v : padrao;

    // ───────── Salvar ─────────

    private void Salvar_Click(object sender, RoutedEventArgs e)
    {
        var valores = new Dictionary<string, string?>
        {
            [ConfiguracaoMinuta.VarGroqApiKey] = ChaveGroq,
            [ConfiguracaoMinuta.VarModeloTranscricao] = ValorOuPadrao(txtModeloTranscricao, ConfiguracaoMinuta.ModeloTranscricaoPadrao),
            [ConfiguracaoMinuta.VarOpenRouterApiKey] = ChaveOpenRouter,
            [ConfiguracaoMinuta.VarModeloAnalise] = txtModeloAnalise.Text.Trim(),
            [ConfiguracaoMinuta.VarModeloVisao] = txtModeloVisao.Text.Trim(),
            [ConfiguracaoMinuta.VarIdioma] = ValorOuPadrao(txtIdioma, ConfiguracaoMinuta.IdiomaPadrao).ToLowerInvariant(),
            [ConfiguracaoMinuta.VarPastaTrabalho] = txtPastaTrabalho.Text.Trim(),
            [ConfiguracaoMinuta.VarFfmpegPath] = txtFfmpeg.Text.Trim(),
        };

        try
        {
            ArquivoEnv.Gravar(caminhoEnv, valores);
            // Glossário: só grava se mudou (mudar refaz a transcrição); vazio sem arquivo continua sem arquivo.
            if (txtGlossario.Text != glossarioOriginal && (txtGlossario.Text.Trim().Length > 0 || File.Exists(caminhoGlossario)))
                File.WriteAllText(caminhoGlossario, txtGlossario.Text, new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Não deu para gravar as configurações.\n\n{ex.Message}\n\nConfira se a pasta permite gravar: {caminhoEnv}",
                "Configurações", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        preferencias.Tema = Tema.Gravar(Tema.Modo);
        preferencias.Salvar();
        Salvou = true;
        DialogResult = true;
    }

    /// <summary>Prévia: o tema muda na hora; só fica guardado ao salvar.</summary>
    private void Tema_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && sender is RadioButton { Tag: string id })
            Tema.Aplicar(Tema.Ler(id));
    }

    // ───────── Links ─────────

    private void AbrirLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string endereco })
            Abrir(endereco);
    }

    private void AbrirEnv_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(caminhoEnv))
        {
            MessageBox.Show(this, "O .env ainda não existe: ele é criado ao salvar.", "Configurações",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Abrir("notepad.exe", $"\"{caminhoEnv}\"");
        // O que for editado lá vale quando a tela for aberta de novo.
        DialogResult = false;
    }

    private static void Abrir(string arquivo, string? argumentos = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(arquivo) { UseShellExecute = true, Arguments = argumentos ?? "" });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Sem navegador ou Bloco de Notas: não há o que fazer além de não travar.
        }
    }
}
