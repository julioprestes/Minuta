using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using Minuta.Core;
using Minuta.Core.Configuracao;
using Minuta.Core.Documentos;
using Minuta.Core.Midia;
using Minuta.Core.Transcricoes;

namespace Minuta.Desktop;

/// <summary>
/// Janela única do Minuta (modelo "F"): opções à esquerda e, à direita, um painel por estado
/// (vazio, vídeo escolhido, processando, concluído, erro). Toda a lógica do pipeline fica no Core;
/// aqui só se monta a chamada e se mostra o resultado.
/// </summary>
public partial class MainWindow : Window
{
    private enum Estado { Vazio, Escolhido, Processando, Concluido, Erro }

    /// <summary>Nome de cada formato na linha de números do concluído (a descrição fica no cartão, no XAML).</summary>
    private static readonly Dictionary<string, string> Formatos = new()
    {
        ["resumo"] = "Resumo",
        ["analise"] = "Análise",
        ["ata"] = "Ata de reunião",
    };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    private readonly ObservableCollection<EtapaTela> etapas = [];
    private readonly DispatcherTimer relogioTela = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch tempoTotal = new();

    private readonly Preferencias preferencias = Preferencias.Carregar();

    private Estado estado;
    private PerfilDocumento perfil = PerfisDocumento.Analise;
    private string formatoId = "analise";
    private FileInfo? video;
    private InfoMidia? infoVideo;
    /// <summary>Onde gravar o documento (e a pasta de trabalho, se o .env não indicar outra). Começa na pasta do vídeo.</summary>
    private string? pastaDestino;
    /// <summary><c>MINUTA_PASTA_TRABALHO</c> do .env, lido ao escolher o vídeo; null = ao lado do documento.</summary>
    private string? baseTrabalhoConfig;
    private CancellationTokenSource? cancelamento;
    private bool algoEnviado;

    private ResultadoProcessamento? ultimoResultado;
    private string? contextoDoResultado;
    private string? caminhoDocumento;
    private TimeSpan? tempoDaGeracao;
    private readonly List<string> avisos = [];

    private Action? acaoTentarDeNovo;
    private string detalhesDoErro = "";

    public MainWindow()
    {
        InitializeComponent();
        listaEtapas.ItemsSource = etapas;
        relogioTela.Tick += (_, _) => AtualizarCabecalhoProcessando();
        txtFormatosAceitos.Text = "MP4, MKV, MOV, AVI, WEBM, WMV ou só áudio";

        // Últimas escolhas (formato, telas, janela); a pasta de "Salvar em" entra ao escolher o vídeo.
        preferencias.AplicarJanela(this);
        (preferencias.Formato switch { "resumo" => rbResumo, "ata" => rbAta, _ => rbAnalise }).IsChecked = true;
        chkSemTelas.IsChecked = preferencias.SemTelas;
        MostrarEstado(Estado.Vazio);

        // Vídeo arrastado sobre o ícone do programa (ou "Abrir com"): já começa com ele escolhido.
        var argumentos = Environment.GetCommandLineArgs();
        Loaded += (_, _) =>
        {
            ConferirPrimeiraVez();
            if (argumentos.Length == 2 && File.Exists(argumentos[1]))
                _ = CarregarVideoAsync(argumentos[1]);
        };
    }

    // ───────────────────────── Estados ─────────────────────────

    private void MostrarEstado(Estado novo)
    {
        estado = novo;
        painelEntrada.Visibility = novo is Estado.Vazio or Estado.Escolhido ? Visibility.Visible : Visibility.Collapsed;
        areaSoltar.Visibility = novo == Estado.Vazio ? Visibility.Visible : Visibility.Collapsed;
        areaVideo.Visibility = novo == Estado.Escolhido ? Visibility.Visible : Visibility.Collapsed;
        painelProcessando.Visibility = novo == Estado.Processando ? Visibility.Visible : Visibility.Collapsed;
        painelConcluido.Visibility = novo == Estado.Concluido ? Visibility.Visible : Visibility.Collapsed;
        painelErro.Visibility = novo == Estado.Erro ? Visibility.Visible : Visibility.Collapsed;

        btnGerar.IsEnabled = novo == Estado.Escolhido;
        colunaOpcoes.IsEnabled = novo != Estado.Processando;
        colunaOpcoes.Opacity = novo == Estado.Processando ? 0.5 : 1;
        seloTrocar.Visibility = novo == Estado.Concluido ? Visibility.Visible : Visibility.Collapsed;
        txtRodapeDireita.Text = "";

        switch (novo)
        {
            case Estado.Vazio:
                txtDicaEntrada.Text = "Escolha um vídeo para começar.";
                Atalhos(("↑↓", "formato"), ("Ctrl+O", "escolher vídeo"));
                break;
            case Estado.Escolhido:
                Atalhos(("↑↓", "formato"), ("Ctrl+O", "trocar vídeo"), ("Enter", "gerar"));
                break;
            case Estado.Processando:
                Atalhos(("Esc", "cancelar"));
                txtRodapeDireita.Text = "";
                AdicionarTextoAtalhos("Se cancelar, as etapas concluídas ficam guardadas.");
                break;
            case Estado.Concluido:
                Atalhos(("↑↓", "trocar formato (sem custo)"), ("Enter", "abrir documento"), ("Ctrl+C", "copiar texto"),
                    ("Ctrl+N", "novo vídeo"));
                break;
            case Estado.Erro:
                Atalhos(("Enter", "tentar de novo"), ("Ctrl+N", "novo vídeo"));
                break;
        }
    }

    private void Atalhos(params (string Tecla, string Acao)[] atalhos)
    {
        painelAtalhos.Children.Clear();
        foreach (var (tecla, acao) in atalhos)
        {
            painelAtalhos.Children.Add(new Border
            {
                Style = (Style)FindResource("Tecla"),
                Child = new TextBlock { Text = tecla, FontSize = 11 },
            });
            painelAtalhos.Children.Add(new TextBlock
            {
                Text = acao,
                FontSize = 12,
                Foreground = (Brush)FindResource("TextoSecundario"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0),
            });
        }
    }

    private void AdicionarTextoAtalhos(string texto) =>
        painelAtalhos.Children.Add(new TextBlock
        {
            Text = texto,
            FontSize = 12,
            Foreground = (Brush)FindResource("TextoSecundario"),
            VerticalAlignment = VerticalAlignment.Center,
        });

    // ───────────────────────── Vídeo ─────────────────────────

    private void EscolherVideo_Click(object sender, RoutedEventArgs e) => EscolherArquivo();

    private void EscolherArquivo()
    {
        if (estado == Estado.Processando)
            return;
        var extensoes = string.Join(";", ArquivoDeEntrada.ExtensoesAceitas.Order().Select(x => "*" + x));
        var dialogo = new OpenFileDialog
        {
            Title = "Escolher vídeo",
            Filter = $"Vídeos e áudios ({extensoes.Replace(";", ", ")})|{extensoes}|Todos os arquivos|*.*",
        };
        if (video?.DirectoryName is { } pasta && Directory.Exists(pasta))
            dialogo.InitialDirectory = pasta;
        if (dialogo.ShowDialog(this) == true)
            _ = CarregarVideoAsync(dialogo.FileName);
    }

    private async Task CarregarVideoAsync(string caminho)
    {
        acaoTentarDeNovo = () => _ = CarregarVideoAsync(caminho);
        try
        {
            var arquivo = ArquivoDeEntrada.Validar(caminho);
            var config = CarregarConfiguracao();
            var ffmpeg = LocalizadorFfmpeg.Localizar(config.FfmpegPath);
            Cursor = Cursors.Wait;
            var info = await new ExtratorAudio(ffmpeg).InspecionarAsync(arquivo.FullName);

            if (video?.FullName != arquivo.FullName)
            {
                txtContexto.Text = ""; // o contexto é do vídeo anterior
                LimparRefazer();
                pastaDestino = preferencias.PastaSalvar is { } fixa && Directory.Exists(fixa) ? fixa : arquivo.DirectoryName;
            }
            baseTrabalhoConfig = config.PastaTrabalho;
            video = arquivo;
            infoVideo = info;
            ultimoResultado = null;
            MostrarVideoEscolhido();
        }
        catch (MinutaException ex)
        {
            MostrarErro(ex.Message, ex.Dica, ex.InnerException?.Message, etapaQueFalhou: null, ex is FfmpegNaoEncontradoException);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarErro("Não deu para ler o arquivo.", "Confira se ele não está aberto em outro programa ou numa pasta sem permissão.",
                ex.Message, etapaQueFalhou: null);
        }
        finally
        {
            Cursor = null;
        }
    }

    private void MostrarVideoEscolhido(string? dica = null)
    {
        if (video is null || infoVideo is null)
        {
            MostrarEstado(Estado.Vazio);
            return;
        }

        txtNomeVideo.Text = video.Name;
        txtNomeVideo.ToolTip = video.FullName;
        var duracao = infoVideo.Duracao is { } d ? Transcricao.FormatarTempo(d) : "?";
        txtDuracaoCartao.Text = duracao;
        runMetaVideo.Text = $"{Megabytes(video.Length)} · {duracao} · ";
        (runAudioVideo.Text, runAudioVideo.Foreground) = (infoVideo.TemAudio, infoVideo.TemVideo) switch
        {
            (true, true) => ("✓ áudio encontrado", (Brush)FindResource("Sucesso")),
            (true, false) => ("só áudio: sem telas", (Brush)FindResource("Aviso")),
            _ => ("sem áudio: o documento sai só das telas", (Brush)FindResource("Aviso")),
        };
        MostrarEstado(Estado.Escolhido);
        var refaz = MostrarDestino();
        txtDicaEntrada.Text = dica
            ?? (!infoVideo.TemAudio && chkSemTelas.IsChecked == true
                ? "Sem áudio, o Minuta precisa das telas: desmarque \"Não enviar as telas\"."
                : refaz
                    ? "Para reaproveitar o que já foi feito, salve na pasta do vídeo."
                    : "O que já foi feito fica guardado na pasta de trabalho e não é refeito.");
    }

    // ───────────────────────── Onde salvar ─────────────────────────

    private void AlterarPasta_Click(object sender, RoutedEventArgs e)
    {
        if (video is null || estado != Estado.Escolhido)
            return;
        var dialogo = new OpenFolderDialog { Title = "Onde salvar o documento e os arquivos de trabalho" };
        if (pastaDestino is not null && Directory.Exists(pastaDestino))
            dialogo.InitialDirectory = pastaDestino;
        if (dialogo.ShowDialog(this) != true)
            return;
        UsarPasta(dialogo.FolderName);
    }

    private void UsarPastaDoVideo_Click(object sender, RoutedEventArgs e)
    {
        if (video?.DirectoryName is { } pasta && estado == Estado.Escolhido)
            UsarPasta(pasta);
    }

    /// <summary>Troca a pasta e lembra a escolha para os próximos vídeos (a pasta do vídeo fica como "sem pasta fixa").</summary>
    private void UsarPasta(string pasta)
    {
        pastaDestino = pasta;
        preferencias.PastaSalvar = video?.DirectoryName is { } doVideo && MesmaPasta(pasta, doVideo) ? null : pasta;
        MostrarVideoEscolhido();
    }

    /// <summary>
    /// Mostra onde o documento e a pasta de trabalho serão gravados e avisa quando o trabalho já feito para o vídeo
    /// está na pasta dele e não na escolhida: aí a transcrição, as telas e a análise são feitas de novo.
    /// </summary>
    /// <returns>Se a pasta escolhida obriga a refazer o que já estava guardado.</returns>
    private bool MostrarDestino()
    {
        if (video is null || pastaDestino is null)
            return false;
        var nome = Path.GetFileNameWithoutExtension(video.Name);
        var trabalho = PastaTrabalho.Caminho(baseTrabalhoConfig ?? pastaDestino, nome);

        runPastaDestino.Text = Abreviar(pastaDestino);
        ((TextBlock)runPastaDestino.Parent).ToolTip = pastaDestino;
        txtArquivosDestino.Text = baseTrabalhoConfig is null
            ? $"{perfil.NomeArquivo(nome)}  +  {Path.GetFileName(trabalho)}\\ (transcrição, telas e caches)"
            : $"{perfil.NomeArquivo(nome)}  ·  transcrição, telas e caches em {trabalho} (definido no .env)";
        txtArquivosDestino.ToolTip = trabalho;

        btnPastaDoVideo.Visibility = MesmaPasta(pastaDestino, video.DirectoryName!) ? Visibility.Collapsed : Visibility.Visible;

        var trabalhoNaPastaDoVideo = PastaTrabalho.Caminho(video.DirectoryName!, nome);
        var refaz = baseTrabalhoConfig is null
                    && !MesmaPasta(trabalho, trabalhoNaPastaDoVideo)
                    && TemTrabalhoGuardado(trabalhoNaPastaDoVideo)
                    && !TemTrabalhoGuardado(trabalho);
        txtAvisoDestino.Text = refaz
            ? $"Este vídeo já tem transcrição e análise guardadas na pasta dele ({Abreviar(video.DirectoryName!, 40)}). "
              + "Salvando aqui, tudo é feito de novo e gasta API."
            : "";
        txtAvisoDestino.ToolTip = refaz ? trabalhoNaPastaDoVideo : null;
        txtAvisoDestino.Visibility = refaz ? Visibility.Visible : Visibility.Collapsed;
        return refaz;
    }

    /// <summary>Caminho longo com o meio trocado por "…", para o fim (a pasta que importa) continuar visível.</summary>
    private static string Abreviar(string caminho, int maximo = 55)
    {
        if (caminho.Length <= maximo)
            return caminho;
        var partes = caminho.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length <= 3)
            return caminho;
        var fim = $"{partes[^2]}{Path.DirectorySeparatorChar}{partes[^1]}";
        if (Path.GetPathRoot(caminho) is not { Length: > 0 } raiz || raiz.Length + fim.Length + 2 > maximo)
            fim = partes[^1];
        return $"{Path.GetPathRoot(caminho)}…{Path.DirectorySeparatorChar}{fim}";
    }

    private static bool TemTrabalhoGuardado(string pasta) =>
        Directory.Exists(pasta) && Directory.EnumerateFileSystemEntries(pasta).Any();

    private static bool MesmaPasta(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private void TirarVideo_Click(object sender, RoutedEventArgs e) => NovoVideo();

    private void NovoVideo_Click(object sender, RoutedEventArgs e) => NovoVideo();

    private void NovoVideo()
    {
        if (estado == Estado.Processando)
            return;
        video = null;
        infoVideo = null;
        pastaDestino = null;
        ultimoResultado = null;
        txtContexto.Text = "";
        LimparRefazer();
        MostrarEstado(Estado.Vazio);
    }

    private void AbrirVideo_Click(object sender, RoutedEventArgs e)
    {
        if (video is not null)
            AbrirComOWindows(video.FullName);
    }

    // ───────────────────────── Gerar ─────────────────────────

    private void Gerar_Click(object sender, RoutedEventArgs e) => _ = GerarAsync();

    private async Task GerarAsync()
    {
        if (video is null || estado == Estado.Processando)
            return;

        acaoTentarDeNovo = () => _ = GerarAsync();
        var arquivo = video;
        var pastaSaida = pastaDestino ?? arquivo.DirectoryName!;
        var opcoes = new OpcoesProcessamento(
            Retranscrever: chkRetranscrever.IsChecked == true,
            Reanalisar: chkReanalisar.IsChecked == true,
            Perfil: perfil,
            RefazerFrames: chkRefazerFrames.IsChecked == true,
            Redescrever: chkRedescrever.IsChecked == true,
            SemVisao: chkSemTelas.IsChecked == true,
            Contexto: string.IsNullOrWhiteSpace(txtContexto.Text) ? null : txtContexto.Text.Trim());

        etapas.Clear();
        foreach (var etapa in EtapaTela.Todas())
            etapas.Add(etapa);
        avisos.Clear();
        algoEnviado = false;
        cancelamento = new CancellationTokenSource();
        MostrarEstado(Estado.Processando);
        btnCancelar.IsEnabled = true;
        tempoTotal.Restart();
        relogioTela.Start();
        AtualizarProcessando();
        barraTarefas.ProgressState = TaskbarItemProgressState.Normal;

        var progressoEtapas = new Progress<ProgressoEtapa>(AoProgresso);
        var progressoTexto = new Progress<string>(AoMensagem);
        var token = cancelamento.Token;
        try
        {
            var config = CarregarConfiguracao();
            opcoes = opcoes with { BasePastaTrabalho = config.PastaTrabalho };
            // Fora da thread da tela: a escolha dos quadros lê o vídeo inteiro e não pode travar a janela.
            var resultado = await Task.Run(() => new ProcessadorMinuta(config, Http)
                .ProcessarAsync(arquivo, pastaSaida, opcoes, progressoTexto, token, progressoEtapas), token);

            ultimoResultado = resultado;
            contextoDoResultado = opcoes.Contexto;
            caminhoDocumento = resultado.CaminhoDocumento;
            tempoDaGeracao = tempoTotal.Elapsed;
            LimparRefazer(); // refazer gasta API: vale só para esta geração
            MostrarConcluido();
            PiscarSeEmSegundoPlano();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            MostrarVideoEscolhido("Cancelado. As etapas concluídas ficam guardadas e não são refeitas na próxima vez.");
        }
        catch (MinutaException ex)
        {
            MostrarErro(ex.Message, ex.Dica, ex.InnerException?.Message, EtapaAtual(), ex is FfmpegNaoEncontradoException);
        }
        catch (OperationCanceledException ex)
        {
            MostrarErro("O serviço demorou demais para responder.", "Confira a internet e tente de novo; o que já foi feito fica guardado.",
                ex.Message, EtapaAtual());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarErro("Não deu para gravar ou ler um arquivo.",
                "Confira se a pasta escolhida em \"Salvar em\" permite gravar e se o documento não está aberto em outro programa.",
                ex.Message, EtapaAtual());
        }
        catch (Exception ex)
        {
            MostrarErro("Aconteceu um erro inesperado.", "Copie os detalhes e guarde para investigar.", ex.ToString(), EtapaAtual());
        }
        finally
        {
            relogioTela.Stop();
            tempoTotal.Stop();
            cancelamento?.Dispose();
            cancelamento = null;
            barraTarefas.ProgressState = TaskbarItemProgressState.None;
        }
    }

    private void AoProgresso(ProgressoEtapa p)
    {
        var etapa = etapas.FirstOrDefault(x => x.Etapa == p.Etapa);
        if (etapa is null)
            return;
        etapa.Aplicar(p);
        if (p.Situacao == SituacaoEtapa.Iniciada && ProgressoEtapa.ChamaApi(p.Etapa))
            algoEnviado = true;
        AtualizarProcessando();
    }

    /// <summary>Das frases do Core, guarda só o que merece aparecer no fim (avisos).</summary>
    private void AoMensagem(string mensagem)
    {
        if (mensagem.StartsWith("Aviso:", StringComparison.Ordinal)
            || mensagem.Contains("só as telas", StringComparison.Ordinal))
            avisos.Add(mensagem.Replace(" (use --redescrever para refazer)", ""));
    }

    private EtapaTela? EtapaAtual() => etapas.FirstOrDefault(e => e.Estado == EstadoEtapa.Atual);

    private void AtualizarProcessando()
    {
        var terminadas = etapas.Count(e => e.Terminada);
        var fracao = etapas.Count == 0 ? 0 : (double)terminadas / etapas.Count;
        barraProgresso.Value = fracao;
        barraTarefas.ProgressValue = fracao;
        txtProgresso.Text = $"{terminadas} de {etapas.Count}";
        AtualizarCabecalhoProcessando();
    }

    private void AtualizarCabecalhoProcessando()
    {
        var atual = EtapaAtual();
        txtTituloEtapa.Text = atual is null ? "Preparando…" : atual.Nome + "…";
        var tempo = NumerosDocumento.DuracaoCurta(tempoTotal.Elapsed);
        txtSubtituloEtapa.Text = atual is null
            ? tempo
            : $"{tempo} · etapa {etapas.IndexOf(atual) + 1} de {etapas.Count}";
    }

    private void Cancelar_Click(object sender, RoutedEventArgs e) => Cancelar();

    private void Cancelar()
    {
        if (cancelamento is null)
            return;
        btnCancelar.IsEnabled = false;
        txtTituloEtapa.Text = "Cancelando…";
        cancelamento.Cancel();
    }

    // ───────────────────────── Concluído ─────────────────────────

    private void MostrarConcluido(string? aviso = null)
    {
        if (ultimoResultado is null || caminhoDocumento is null)
            return;

        var texto = File.ReadAllText(caminhoDocumento);
        var numeros = NumerosDocumento.Calcular(ultimoResultado.Analise, perfil, texto);
        var partes = new List<string> { Formatos[perfil.Id], numeros.Linha() };
        if (tempoDaGeracao is { } t)
            partes.Add(NumerosDocumento.DuracaoCurta(t));
        txtLinhaNumeros.Text = string.Join(" · ", partes);

        MostrarCitacoes(numeros);

        runSalvoPasta.Text = Abreviar(Path.GetDirectoryName(caminhoDocumento)!);
        runSalvoArquivo.Text = Path.GetFileName(caminhoDocumento);
        txtSalvo.ToolTip = caminhoDocumento;

        var linhas = new List<string>(avisos);
        if (aviso is not null)
            linhas.Add(aviso);
        txtAvisoConcluido.Text = string.Join("\n", linhas);
        txtAvisoConcluido.Visibility = linhas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        MostrarEstado(Estado.Concluido);
    }

    private void MostrarCitacoes(NumerosDocumento n)
    {
        runCitacoesTotal.Text = $"/ {n.Citacoes}";
        runCitacoesConferidas.Text = n.CitacoesConferidas.ToString();
        var tudoCerto = n.Citacoes > 0 && n.CitacoesNaoConferidas == 0;
        var cor = (Brush)FindResource(tudoCerto ? "Sucesso" : "Aviso");
        runCitacoesConferidas.Foreground = cor;
        txtCitacoesTitulo.Foreground = cor;
        seloContorno.Stroke = cor;
        seloCirculo.Stroke = cor;
        seloIcone.Foreground = cor;
        seloIcone.Text = tudoCerto ? "" : "";

        if (n.Citacoes == 0)
        {
            txtCitacoesTitulo.Text = "nenhuma citação no documento";
            txtCitacoesExplicacao.Text = "Sem trechos citados não há o que conferir: leia com mais cuidado.";
        }
        else if (tudoCerto)
        {
            txtCitacoesTitulo.Text = "citações conferidas no vídeo";
            txtCitacoesExplicacao.Text = "Cada trecho citado foi achado na fala ou nas telas, com o minuto ao lado. "
                + "Isso confirma que ele existe; o sentido, confira no vídeo se tiver dúvida.";
        }
        else
        {
            txtCitacoesTitulo.Text = n.CitacoesNaoConferidas == 1
                ? "citações conferidas — 1 não foi achada no vídeo"
                : $"citações conferidas — {n.CitacoesNaoConferidas} não foram achadas no vídeo";
            txtCitacoesExplicacao.Text = "As não achadas estão marcadas com ⚠ no documento: confira no vídeo antes de usar.";
        }
    }

    private void Formato_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string id })
            return;
        perfil = PerfisDocumento.Obter(id);
        formatoId = id;
        if (estado == Estado.Escolhido)
            MostrarDestino(); // o nome do documento muda com o formato

        // Depois de gerar, trocar o formato só remonta o documento a partir do que já foi feito: nenhuma API.
        if (estado == Estado.Concluido && ultimoResultado is not null && video is not null)
        {
            try
            {
                caminhoDocumento = ProcessadorMinuta.GravarDocumento(ultimoResultado, video.Name, perfil, contextoDoResultado);
                tempoDaGeracao = null;
                MostrarConcluido();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MostrarErro("Não deu para gravar o documento.", "Confira se ele não está aberto em outro programa.", ex.Message, null);
            }
        }
    }

    private void AbrirDocumento_Click(object sender, RoutedEventArgs e)
    {
        if (caminhoDocumento is not null)
            AbrirComOWindows(caminhoDocumento, alternativa: "notepad.exe");
    }

    private void AbrirPasta_Click(object sender, RoutedEventArgs e)
    {
        if (caminhoDocumento is not null)
            Process.Start("explorer.exe", $"/select,\"{caminhoDocumento}\"");
    }

    private async void CopiarTexto_Click(object sender, RoutedEventArgs e) => await CopiarTextoAsync();

    private async Task CopiarTextoAsync()
    {
        if (caminhoDocumento is null)
            return;
        if (!CopiarParaAreaDeTransferencia(File.ReadAllText(caminhoDocumento)))
        {
            txtCopiar.Text = "Não deu para copiar";
            await Task.Delay(2000);
            txtCopiar.Text = "Copiar texto";
            return;
        }
        txtCopiar.Text = "Copiado";
        icoCopiar.Text = "";
        await Task.Delay(2000);
        txtCopiar.Text = "Copiar texto";
        icoCopiar.Text = "";
    }

    private void SalvarCopia_Click(object sender, RoutedEventArgs e)
    {
        if (caminhoDocumento is null)
            return;
        var dialogo = new SaveFileDialog
        {
            Title = "Salvar cópia do documento",
            FileName = Path.GetFileName(caminhoDocumento),
            Filter = "Markdown (*.md)|*.md|Todos os arquivos|*.*",
            DefaultExt = ".md",
        };
        if (dialogo.ShowDialog(this) != true)
            return;
        if (string.Equals(Path.GetFullPath(dialogo.FileName), Path.GetFullPath(caminhoDocumento), StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            File.Copy(caminhoDocumento, dialogo.FileName, overwrite: true);
            MostrarConcluido($"Cópia salva em {dialogo.FileName}. Nela, os links para as telas e a transcrição só funcionam "
                + "se a pasta do vídeo continuar no mesmo lugar em relação à cópia.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarConcluido($"Não deu para salvar a cópia: {ex.Message}");
        }
    }

    private void AnalisarDeNovo_Click(object sender, RoutedEventArgs e)
    {
        chkReanalisar.IsChecked = true;
        _ = GerarAsync();
    }

    // ───────────────────────── Erro ─────────────────────────

    /// <param name="faltaFfmpeg">Mostra o botão que copia o comando de instalação do FFmpeg.</param>
    private void MostrarErro(string mensagem, string? dica, string? detalheTecnico, EtapaTela? etapaQueFalhou, bool faltaFfmpeg = false)
    {
        btnCopiarComando.Visibility = faltaFfmpeg ? Visibility.Visible : Visibility.Collapsed;
        // As dicas do Core terminam com "Detalhe do ffmpeg: ..." (útil no console): aqui isso vai para o rodapé.
        if (dica?.IndexOf("Detalhe do ", StringComparison.Ordinal) is int i and >= 0)
        {
            detalheTecnico = dica[i..].Trim() + (detalheTecnico is null ? "" : Environment.NewLine + detalheTecnico);
            dica = i == 0 ? null : dica[..i].Trim();
        }

        etapaQueFalhou?.MarcarFalha();
        txtErroTitulo.Text = etapaQueFalhou is null
            ? "Não deu para continuar."
            : $"Parou em: {etapaQueFalhou.Nome.ToLowerInvariant()}.";
        txtErroMensagem.Text = mensagem;
        txtErroDica.Text = dica ?? "";
        caixaDica.Visibility = dica is null ? Visibility.Collapsed : Visibility.Visible;

        trilhaErro.Children.Clear();
        if (etapaQueFalhou is not null)
        {
            foreach (var e in etapas)
            {
                var falhou = e == etapaQueFalhou;
                trilhaErro.Children.Add(new TextBlock
                {
                    Text = (falhou ? "✕ " : "") + e.Nome,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 12, 2),
                    Foreground = (Brush)FindResource(falhou ? "Erro" : e.Terminada ? "TextoSecundario" : "TextoFraco"),
                    TextDecorations = falhou ? TextDecorations.Underline : null,
                });
            }
        }

        var nadaEnviado = !algoEnviado || etapaQueFalhou is null;
        txtErroCusto.Text = nadaEnviado
            ? "\U0001F512 Nada foi enviado · nenhum crédito gasto"
            : "Algumas etapas já chamaram a API; as concluídas ficam guardadas.";
        txtErroCusto.Foreground = (Brush)FindResource(nadaEnviado ? "Sucesso" : "TextoSecundario");

        detalhesDoErro = string.Join(Environment.NewLine, new[]
        {
            txtErroTitulo.Text,
            mensagem,
            dica is null ? null : "O que fazer: " + dica,
            video is null ? null : "Vídeo: " + video.FullName,
            detalheTecnico is null ? null : "Detalhe: " + detalheTecnico,
        }.Where(l => l is not null));

        MostrarEstado(Estado.Erro);
        txtRodapeDireita.Text = detalheTecnico?.Split('\n')[0] ?? "";
        txtRodapeDireita.ToolTip = detalheTecnico;
    }

    private void TentarDeNovo_Click(object sender, RoutedEventArgs e) => TentarDeNovo();

    private void TentarDeNovo()
    {
        if (acaoTentarDeNovo is not null)
            acaoTentarDeNovo();
        else
            MostrarVideoEscolhido();
    }

    private async void CopiarComando_Click(object sender, RoutedEventArgs e)
    {
        txtCopiarComando.Text = CopiarParaAreaDeTransferencia(FfmpegNaoEncontradoException.ComandoInstalacao)
            ? "Copiado: cole num terminal" : "Não deu para copiar";
        await Task.Delay(2500);
        txtCopiarComando.Text = "Copiar comando de instalação";
    }

    private async void CopiarDetalhes_Click(object sender, RoutedEventArgs e)
    {
        txtCopiarDetalhes.Text = CopiarParaAreaDeTransferencia(detalhesDoErro) ? "Copiado" : "Não deu para copiar";
        await Task.Delay(2000);
        txtCopiarDetalhes.Text = "Copiar detalhes";
    }

    // ───────────────────────── Configurações ─────────────────────────

    /// <summary>Nesta etapa, o .env (o mesmo do console), procurado da pasta do programa para cima.</summary>
    private static ConfiguracaoMinuta CarregarConfiguracao() => ConfiguracaoMinuta.Carregar(AppContext.BaseDirectory);

    private void Configuracoes_Click(object sender, RoutedEventArgs e) => AbrirConfiguracoes();

    /// <returns>Se as configurações foram salvas.</returns>
    private bool AbrirConfiguracoes(string? introducao = null)
    {
        if (estado == Estado.Processando)
            return false;
        var janela = new JanelaConfiguracoes(introducao) { Owner = this };
        janela.ShowDialog();
        if (!janela.Salvou)
            return false;

        // A configuração é relida a cada geração; aqui só se atualiza o que já está na tela.
        if (estado == Estado.Escolhido && video is not null)
        {
            try { baseTrabalhoConfig = CarregarConfiguracao().PastaTrabalho; }
            catch (MinutaException) { }
            MostrarVideoEscolhido();
        }
        return true;
    }

    /// <summary>Na primeira vez (sem chaves ou sem modelo), abre as configurações antes de tudo.</summary>
    private void ConferirPrimeiraVez()
    {
        ConfiguracaoMinuta config;
        try { config = CarregarConfiguracao(); }
        catch (MinutaException) { return; }
        if (config.Pendencias().Count == 0)
            return;
        AbrirConfiguracoes("Para começar, preencha as duas chaves e o modelo da análise. "
            + "Use \"Testar\" para conferir antes de salvar; nada é gasto no teste.");
    }

    // ───────────────────────── Teclado, arrastar e janela ─────────────────────────

    private void Janela_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var foco = Keyboard.FocusedElement;
        var digitando = foco is TextBox;
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;

        if (ctrl && e.Key == Key.O && estado != Estado.Processando)
        {
            EscolherArquivo();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.N && estado is Estado.Escolhido or Estado.Concluido or Estado.Erro)
        {
            NovoVideo();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.C && estado == Estado.Concluido && !digitando)
        {
            _ = CopiarTextoAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && estado == Estado.Processando)
        {
            Cancelar();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && !digitando && foco is not ButtonBase)
        {
            switch (estado)
            {
                case Estado.Escolhido: _ = GerarAsync(); e.Handled = true; break;
                case Estado.Concluido: AbrirDocumento_Click(this, e); e.Handled = true; break;
                case Estado.Erro: TentarDeNovo(); e.Handled = true; break;
            }
        }
        else if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.None && !digitando
                 && foco is not RadioButton && estado != Estado.Processando)
        {
            MudarFormato(e.Key == Key.Down ? 1 : -1);
            e.Handled = true;
        }
    }

    private void MudarFormato(int passo)
    {
        RadioButton[] botoes = [rbResumo, rbAnalise, rbAta];
        var atual = Array.FindIndex(botoes, b => b.IsChecked == true);
        var novo = Math.Clamp(atual + passo, 0, botoes.Length - 1);
        if (novo != atual)
            botoes[novo].IsChecked = true;
    }

    private static string? ArquivoArrastado(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } arquivos && File.Exists(arquivos[0]) ? arquivos[0] : null;

    private void Janela_DragOver(object sender, DragEventArgs e)
    {
        var aceita = estado != Estado.Processando && ArquivoArrastado(e) is not null;
        e.Effects = aceita ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        DestacarAreaSoltar(aceita);
    }

    private void Janela_DragLeave(object sender, DragEventArgs e) => DestacarAreaSoltar(false);

    private void Janela_Drop(object sender, DragEventArgs e)
    {
        DestacarAreaSoltar(false);
        if (estado != Estado.Processando && ArquivoArrastado(e) is { } caminho)
            _ = CarregarVideoAsync(caminho);
    }

    private void DestacarAreaSoltar(bool destacar)
    {
        retSoltar.Stroke = (Brush)FindResource(destacar ? "Destaque" : "BordaForte");
        retSoltar.Fill = destacar ? (Brush)FindResource("DestaqueSuave") : Brushes.Transparent;
    }

    private void Janela_Closing(object? sender, CancelEventArgs e)
    {
        if (estado == Estado.Processando)
        {
            var resposta = MessageBox.Show(this,
                "O documento ainda está sendo gerado. Fechar cancela o que está em andamento (as etapas concluídas ficam guardadas).\n\nFechar mesmo assim?",
                "Minuta", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (resposta != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            cancelamento?.Cancel();
        }

        preferencias.Formato = formatoId;
        preferencias.SemTelas = chkSemTelas.IsChecked == true;
        preferencias.GuardarJanela(this);
        preferencias.Salvar();
    }

    // ───────────────────────── Ajudantes ─────────────────────────

    private void LimparRefazer()
    {
        chkRetranscrever.IsChecked = false;
        chkRefazerFrames.IsChecked = false;
        chkRedescrever.IsChecked = false;
        chkReanalisar.IsChecked = false;
    }

    private static string Megabytes(long bytes) =>
        bytes >= 10_000_000 ? $"{bytes / 1_000_000.0:N0} MB" : $"{bytes / 1_000_000.0:N1} MB";

    /// <summary>Abre com o programa padrão do Windows; se não houver, tenta a alternativa (ex.: Bloco de Notas).</summary>
    private void AbrirComOWindows(string caminho, string? alternativa = null, string? argumentos = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(caminho) { UseShellExecute = true, Arguments = argumentos ?? "" });
        }
        catch (Win32Exception) when (alternativa is not null)
        {
            Process.Start(new ProcessStartInfo(alternativa) { UseShellExecute = true, Arguments = $"\"{caminho}\"" });
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(this, $"Não deu para abrir:\n{caminho}\n\n{ex.Message}", "Minuta", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>A área de transferência pode estar presa por outro programa por um instante: tenta algumas vezes.</summary>
    private static bool CopiarParaAreaDeTransferencia(string texto)
    {
        for (var tentativa = 0; tentativa < 3; tentativa++)
        {
            try
            {
                Clipboard.SetText(texto);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(80);
            }
        }
        return false;
    }

    private void PiscarSeEmSegundoPlano()
    {
        if (IsActive)
            return;
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = new WindowInteropHelper(this).Handle,
            dwFlags = 0x3 | 0xC, // FLASHW_ALL | FLASHW_TIMERNOFG: pisca até a janela voltar ao primeiro plano
            uCount = 0,
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
}
