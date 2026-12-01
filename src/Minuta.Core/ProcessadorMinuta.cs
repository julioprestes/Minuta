using Minuta.Core.Analises;
using System.Text;
using Minuta.Core.Configuracao;
using Minuta.Core.Documentos;
using Minuta.Core.Midia;
using Minuta.Core.Transcricoes;
using Minuta.Core.Visao;

namespace Minuta.Core;

/// <param name="Retranscrever">Ignora a transcrição salva (e, por consequência, a análise).</param>
/// <param name="Reanalisar">Ignora a análise salva e chama o modelo de novo.</param>
/// <param name="Perfil">Formato do documento. Padrão: <see cref="PerfisDocumento.Analise"/>.</param>
/// <param name="RefazerFrames">Ignora os frames já salvos e escolhe de novo.</param>
/// <param name="Redescrever">Ignora as descrições das telas salvas e chama o modelo de visão de novo.</param>
/// <param name="SemVisao">Pula a trilha visual (nenhuma imagem sai da máquina; não gasta cota com as telas).</param>
/// <param name="Contexto">Texto de quem enviou o vídeo (ex.: descrição do chamado). Orienta a análise, mas não é citado.</param>
/// <param name="BasePastaTrabalho">Onde criar a pasta de trabalho do vídeo. Null = ao lado do documento.</param>
public sealed record OpcoesProcessamento(
    bool Retranscrever = false, bool Reanalisar = false, PerfilDocumento? Perfil = null, bool RefazerFrames = false,
    bool Redescrever = false, bool SemVisao = false, string? Contexto = null, string? BasePastaTrabalho = null);

/// <param name="Frames">Frames escolhidos da tela; null se o arquivo não tem imagem (só áudio) ou com --sem-visao.</param>
/// <param name="Visao">Descrição das telas; null quando não há frames.</param>
/// <param name="CaminhoTelas">Lista das telas (<c>.telas.md</c>); null quando não há telas descritas.</param>
/// <param name="PastaTrabalho">Pasta com a transcrição, as telas, os frames e os caches deste vídeo.</param>
/// <param name="TranscricaoImportada">A entrada foi uma transcrição pronta (.vtt, .srt, .txt), não um vídeo.</param>
public sealed record ResultadoProcessamento(
    Transcricao Transcricao,
    string CaminhoTranscricaoTexto,
    bool TranscricaoReaproveitada,
    AnaliseVideo Analise,
    string CaminhoAnalise,
    bool AnaliseReaproveitada,
    string CaminhoDocumento,
    FramesExtraidos? Frames,
    DescricaoVisual? Visao,
    string? CaminhoVisao,
    string? CaminhoTelas,
    string PastaTrabalho,
    bool TranscricaoImportada = false);

/// <summary>
/// Pipeline do Minuta, usado pelo console e, depois, pela interface.
/// Vídeo → frames e descrição das telas → áudio e transcrição → linha do tempo → análise → documento .md.
/// Transcrição, telas e análise são salvas (na pasta de trabalho) e reaproveitadas para não gastar cota das APIs a
/// cada execução; o documento é sempre refeito (não chama API).
/// </summary>
public sealed class ProcessadorMinuta(ConfiguracaoMinuta config, HttpClient http)
{
    /// <param name="pastaSaida">Onde gravar o documento. O resto vai para a pasta de trabalho.</param>
    /// <param name="progresso">Frases de progresso (console).</param>
    /// <param name="etapas">Progresso por etapa (interface).</param>
    public async Task<ResultadoProcessamento> ProcessarAsync(
        FileInfo video,
        string pastaSaida,
        OpcoesProcessamento opcoes,
        IProgress<string>? progresso = null,
        CancellationToken cancelamento = default,
        IProgress<ProgressoEtapa>? etapas = null)
    {
        void Etapa(EtapaMinuta etapa, SituacaoEtapa situacao, string? detalhe = null) =>
            etapas?.Report(new ProgressoEtapa(etapa, situacao, detalhe));

        var nome = Path.GetFileNameWithoutExtension(video.Name);
        var perfil = opcoes.Perfil ?? PerfisDocumento.Analise;
        var caminhoDocumento = Path.Combine(pastaSaida, perfil.NomeArquivo(nome));

        var trabalho = Core.PastaTrabalho.Caminho(opcoes.BasePastaTrabalho ?? pastaSaida, nome);
        Directory.CreateDirectory(trabalho);
        var movidos = Core.PastaTrabalho.MoverArquivosAntigos(pastaSaida, trabalho, nome);
        if (movidos > 0)
            progresso?.Report($"{movidos} arquivo(s) de trabalho de uma versão anterior movido(s) para {trabalho}.");

        var caminhoJson = Path.Combine(trabalho, nome + ArquivoTranscricao.SufixoJson);
        var caminhoTexto = Path.Combine(trabalho, nome + ArquivoTranscricao.SufixoTexto);
        var caminhoAnalise = Path.Combine(trabalho, nome + ArquivoAnalise.Sufixo);

        // Falha cedo, antes de gastar tempo extraindo e transcrevendo.
        if (config.OpenRouterApiKey is null || config.ModeloAnalise is null)
            throw new MinutaException(
                $"{ConfiguracaoMinuta.VarOpenRouterApiKey} e {ConfiguracaoMinuta.VarModeloAnalise} são necessários para a análise.",
                "Preencha no .env e confira com \"minuta --checar\".");

        var caminhoVisao = Path.Combine(trabalho, nome + ArquivoVisao.Sufixo);
        FramesExtraidos? frames = null;
        DescricaoVisual? visao = null;
        Transcricao transcricao;
        var transcricaoReaproveitada = false;
        var importada = LeitorTranscricao.Aceita(video);

        if (importada)
        {
            // Transcrição pronta (reunião): sem áudio, sem telas e sem Whisper. Ler o arquivo é rápido e não chama API,
            // então é lido de novo a cada vez; a análise continua sendo reaproveitada pela assinatura das falas.
            Etapa(EtapaMinuta.LerTranscricao, SituacaoEtapa.Iniciada);
            var lida = LeitorTranscricao.Ler(video, config.Idioma);
            transcricao = lida.Transcricao;
            ArquivoTranscricao.Salvar(transcricao, caminhoJson, caminhoTexto);
            var detalhe = Contar(transcricao.Segmentos.Count, "fala", "falas")
                + (lida.Falantes.Count > 0 ? " · " + Contar(lida.Falantes.Count, "pessoa", "pessoas") : "");
            progresso?.Report($"Transcrição importada: {detalhe}, até {Transcricao.FormatarTempo(transcricao.Duracao!.Value)}.");
            if (lida.LinhasIgnoradas > 0)
                progresso?.Report($"Aviso: {Contar(lida.LinhasIgnoradas, "linha", "linhas")} antes da primeira fala com tempo "
                    + "ficaram de fora (título, data ou lista de participantes?).");
            Etapa(EtapaMinuta.LerTranscricao, SituacaoEtapa.Concluida, detalhe);
        }
        else
        {
            (frames, visao, transcricao, transcricaoReaproveitada) = await ProcessarMidiaAsync(
                video, trabalho, caminhoJson, caminhoTexto, caminhoVisao, opcoes, progresso, Etapa, cancelamento);
        }

        // A análise salva só vale para a mesma entrada (falas, telas e contexto).
        var assinatura = RedatorOpenRouter.AssinaturaDaEntrada(transcricao, visao, opcoes.Contexto);
        var analise = opcoes.Reanalisar
            ? null
            : ArquivoAnalise.Carregar(caminhoAnalise, video, config.ModeloAnalise, RedatorOpenRouter.VersaoPrompt, assinatura);
        var analiseReaproveitada = analise is not null;

        if (analiseReaproveitada)
        {
            progresso?.Report("Análise reaproveitada (use --reanalisar para refazer).");
            Etapa(EtapaMinuta.Analisar, SituacaoEtapa.Reaproveitada, DetalheCitacoes(analise!));
        }
        else
        {
            progresso?.Report($"Analisando com {config.ModeloAnalise} (OpenRouter)...");
            Etapa(EtapaMinuta.Analisar, SituacaoEtapa.Iniciada);
            analise = await new RedatorOpenRouter(http, config.OpenRouterApiKey, config.ModeloAnalise)
                .AnalisarAsync(transcricao with { Origem = OrigemTranscricao.De(video) }, visao, opcoes.Contexto, cancelamento);
            ArquivoAnalise.Salvar(analise, caminhoAnalise);
            Etapa(EtapaMinuta.Analisar, SituacaoEtapa.Concluida, DetalheCitacoes(analise));
        }

        progresso?.Report($"Montando o documento ({perfil.Titulo})...");
        Etapa(EtapaMinuta.MontarDocumento, SituacaoEtapa.Iniciada);
        var agora = DateTime.Now;

        // A lista das telas fica na pasta de trabalho, ao lado dos frames, para não poluir o documento.
        string? caminhoTelas = null;
        if (visao is not null)
        {
            caminhoTelas = Path.Combine(trabalho, nome + DocumentoTelas.Sufixo);
            var framesVistosDaLista = frames is null ? null : Core.PastaTrabalho.Relativo(trabalho, frames.Pasta);
            File.WriteAllText(caminhoTelas, DocumentoTelas.Gerar(visao, video.Name, framesVistosDaLista, agora), Utf8);
        }

        var resultado = new ResultadoProcessamento(
            transcricao, caminhoTexto, transcricaoReaproveitada, analise!, caminhoAnalise, analiseReaproveitada, caminhoDocumento,
            frames, visao, visao is null ? null : caminhoVisao, caminhoTelas, trabalho, importada);
        GravarDocumento(resultado, video.Name, perfil, opcoes.Contexto, agora);
        Etapa(EtapaMinuta.MontarDocumento, SituacaoEtapa.Concluida);
        return resultado;
    }

    /// <summary>Vídeo ou áudio: trilha visual (frames e descrição das telas) e trilha de áudio (extração e Whisper).</summary>
    private async Task<(FramesExtraidos?, DescricaoVisual?, Transcricao, bool TranscricaoReaproveitada)> ProcessarMidiaAsync(
        FileInfo video, string trabalho, string caminhoJson, string caminhoTexto, string caminhoVisao, OpcoesProcessamento opcoes,
        IProgress<string>? progresso, Action<EtapaMinuta, SituacaoEtapa, string?> etapa, CancellationToken cancelamento)
    {
        void Etapa(EtapaMinuta e, SituacaoEtapa situacao, string? detalhe = null) => etapa(e, situacao, detalhe);

        var ffmpeg = LocalizadorFfmpeg.Localizar(config.FfmpegPath);
        var info = await new ExtratorAudio(ffmpeg).InspecionarAsync(video.FullName, cancelamento);
        if (!info.TemAudio && (!info.TemVideo || opcoes.SemVisao))
            throw new MinutaException(
                $"O arquivo não tem áudio{(info.TemVideo ? "" : " nem imagem")}: {video.Name}",
                info.TemVideo ? "Sem áudio, o Minuta depende das telas: rode sem --sem-visao." : null);

        // Trilha visual: frames da tela (local) e a descrição de cada um (modelo de visão).
        FramesExtraidos? frames = null;
        if (opcoes.SemVisao || !info.TemVideo)
        {
            var motivo = opcoes.SemVisao ? "telas não enviadas" : "o arquivo não tem imagem";
            Etapa(EtapaMinuta.EscolherTelas, SituacaoEtapa.Pulada, motivo);
            Etapa(EtapaMinuta.LerTelas, SituacaoEtapa.Pulada, motivo);
        }
        else
        {
            Etapa(EtapaMinuta.EscolherTelas, SituacaoEtapa.Iniciada);
            frames = await ObterFramesAsync(video, ffmpeg, trabalho, opcoes, progresso, cancelamento);
            Etapa(EtapaMinuta.EscolherTelas, frames.Reaproveitados ? SituacaoEtapa.Reaproveitada : SituacaoEtapa.Concluida,
                Contar(frames.Frames.Count, "quadro", "quadros"));
        }

        DescricaoVisual? visao = null;
        if (frames is { Frames.Count: > 0 })
            visao = await ObterVisaoAsync(video, frames, caminhoVisao, opcoes, progresso, Etapa, cancelamento);
        else if (frames is not null)
            Etapa(EtapaMinuta.LerTelas, SituacaoEtapa.Pulada, "nenhuma tela escolhida");

        // Trilha de áudio.
        var (transcricao, transcricaoReaproveitada) = await ObterTranscricaoAsync(
            video, ffmpeg, info, trabalho, caminhoJson, caminhoTexto, opcoes, progresso, Etapa, cancelamento);
        if (transcricao.Vazia)
        {
            if (visao is null || visao.Telas.All(t => t.Vazia))
                throw new MinutaException(
                    "Nenhuma fala foi reconhecida e não há telas descritas para analisar.",
                    info.TemAudio ? "Ouça o .audio.ogg para conferir se a narração está audível." : null);
            if (info.TemAudio)
                progresso?.Report("Nenhuma fala reconhecida: a análise usa só as telas.");
        }

        return (frames, visao, transcricao, transcricaoReaproveitada);
    }

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Grava o documento de um perfil a partir de um resultado já processado, na pasta de <see cref="ResultadoProcessamento.CaminhoDocumento"/>.
    /// Não chama API: é o que a interface usa ao trocar o formato depois de gerar.
    /// </summary>
    /// <returns>Caminho do documento gravado (<c>&lt;video&gt;.&lt;perfil&gt;.md</c>).</returns>
    public static string GravarDocumento(
        ResultadoProcessamento resultado, string nomeArquivoVideo, PerfilDocumento perfil, string? contexto, DateTime? geradoEm = null)
    {
        var pastaSaida = Path.GetDirectoryName(resultado.CaminhoDocumento)!;
        var caminho = Path.Combine(pastaSaida, perfil.NomeArquivo(Path.GetFileNameWithoutExtension(nomeArquivoVideo)));

        // Os caminhos no documento são relativos a ele, para os links funcionarem e a pasta poder ser movida junto.
        Directory.CreateDirectory(pastaSaida);
        string Rel(string c) => Core.PastaTrabalho.Relativo(pastaSaida, c);
        var documento = GeradorDocumento.Gerar(
            resultado.Analise, resultado.Transcricao, perfil, nomeArquivoVideo, geradoEm ?? DateTime.Now, new ExtrasDocumento
            {
                ArquivoTranscricao = resultado.Transcricao.Vazia ? null : Rel(resultado.CaminhoTranscricaoTexto),
                Visao = resultado.Visao,
                PastaFrames = resultado.Frames is null ? null : Rel(resultado.Frames.Pasta),
                ArquivoTelas = resultado.CaminhoTelas is null ? null : Rel(resultado.CaminhoTelas),
                Contexto = contexto,
                DaTranscricao = resultado.TranscricaoImportada,
            });
        File.WriteAllText(caminho, documento, Utf8);
        return caminho;
    }

    private static string DetalheCitacoes(AnaliseVideo analise)
    {
        var citacoes = analise.TodasAsCitacoes.ToList();
        return $"{citacoes.Count(c => c.Conferida)} de {citacoes.Count} citações conferidas";
    }

    private static string Contar(int n, string singular, string plural) => $"{n} {(n == 1 ? singular : plural)}";

    private static int ContarPalavras(Transcricao t) =>
        t.Segmentos.Sum(s => s.Texto.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);

    /// <summary>Transcrição vazia para vídeos sem trilha de áudio (só a tela).</summary>
    private Transcricao SemAudio(FileInfo video, InfoMidia info) =>
        new("(sem áudio)", config.Idioma, info.Duracao, []) { Origem = OrigemTranscricao.De(video) };

    private async Task<DescricaoVisual> ObterVisaoAsync(
        FileInfo video, FramesExtraidos frames, string caminho, OpcoesProcessamento opcoes,
        IProgress<string>? progresso, Action<EtapaMinuta, SituacaoEtapa, string?> etapa, CancellationToken cancelamento)
    {
        var modelo = config.ModeloVisaoEfetivo!; // a análise já exige o modelo, então aqui ele existe
        if (!opcoes.Redescrever
            && ArquivoVisao.Carregar(caminho, video, modelo, DescritorFramesOpenRouter.VersaoPrompt, frames.Frames) is { } salva)
        {
            progresso?.Report("Descrição das telas reaproveitada (use --redescrever para refazer).");
            etapa(EtapaMinuta.LerTelas, SituacaoEtapa.Reaproveitada, DetalheTelas(salva));
            return salva;
        }

        etapa(EtapaMinuta.LerTelas, SituacaoEtapa.Iniciada, null);
        var visao = await new DescritorFramesOpenRouter(http, config.OpenRouterApiKey!, modelo)
            .DescreverAsync(frames, progresso, cancelamento,
                aoIniciarLote: (lote, total) => etapa(EtapaMinuta.LerTelas, SituacaoEtapa.Iniciada, $"lote {lote} de {total}"))
            with { Origem = OrigemTranscricao.De(video) };
        ArquivoVisao.Salvar(visao, caminho);
        etapa(EtapaMinuta.LerTelas, SituacaoEtapa.Concluida, DetalheTelas(visao));
        return visao;
    }

    private static string DetalheTelas(DescricaoVisual visao) =>
        Contar(visao.TelasDistintas().Count, "tela distinta", "telas distintas");

    private static async Task<FramesExtraidos> ObterFramesAsync(
        FileInfo video, FerramentasFfmpeg ffmpeg, string pastaSaida, OpcoesProcessamento opcoes,
        IProgress<string>? progresso, CancellationToken cancelamento)
    {
        progresso?.Report("Escolhendo os frames da tela...");
        var frames = await new ExtratorFrames(ffmpeg).ExtrairAsync(
            video, pastaSaida, refazer: opcoes.RefazerFrames, cancelamento: cancelamento);
        progresso?.Report(frames.Reaproveitados
            ? $"Frames reaproveitados: {frames.Frames.Count} (use --refazer-frames para escolher de novo)."
            : $"Frames: {frames.Frames.Count} salvos.");
        return frames;
    }

    /// <summary>Transcrição salva ou nova. Pode voltar vazia (sem fala); quem chama decide se isso é erro.</summary>
    private async Task<(Transcricao, bool Reaproveitada)> ObterTranscricaoAsync(
        FileInfo video, FerramentasFfmpeg ffmpeg, InfoMidia info, string pastaSaida, string caminhoJson, string caminhoTexto,
        OpcoesProcessamento opcoes, IProgress<string>? progresso, Action<EtapaMinuta, SituacaoEtapa, string?> etapa,
        CancellationToken cancelamento)
    {
        if (!info.TemAudio)
        {
            progresso?.Report("O vídeo não tem áudio: a análise usa só as telas.");
            etapa(EtapaMinuta.ExtrairAudio, SituacaoEtapa.Pulada, "o vídeo não tem áudio");
            etapa(EtapaMinuta.Transcrever, SituacaoEtapa.Pulada, "o vídeo não tem áudio");
            return (SemAudio(video, info), false);
        }

        var glossario = config.CaminhoGlossario is null ? null : Glossario.Carregar(config.CaminhoGlossario);
        if (glossario is not null)
        {
            progresso?.Report($"Glossário: {glossario.Termos.Count} termo(s) de {config.CaminhoGlossario}.");
            if (glossario.TermosIgnorados.Count > 0)
                progresso?.Report($"Aviso: {glossario.TermosIgnorados.Count} termo(s) não couberam no limite do Whisper "
                    + $"e ficaram de fora: {string.Join(", ", glossario.TermosIgnorados)}.");
        }

        if (!opcoes.Retranscrever && ArquivoTranscricao.Carregar(caminhoJson, video, glossario?.Prompt) is { } salva)
        {
            progresso?.Report("Transcrição reaproveitada (use --retranscrever para refazer).");
            etapa(EtapaMinuta.ExtrairAudio, SituacaoEtapa.Reaproveitada, null);
            etapa(EtapaMinuta.Transcrever, SituacaoEtapa.Reaproveitada, Contar(ContarPalavras(salva), "palavra", "palavras"));
            return (salva, true);
        }

        if (config.GroqApiKey is null)
            throw new MinutaException(
                $"{ConfiguracaoMinuta.VarGroqApiKey} não definida; ela é necessária para a transcrição.",
                "Crie uma chave em https://console.groq.com/keys e coloque no .env.");

        progresso?.Report("Extraindo o áudio...");
        etapa(EtapaMinuta.ExtrairAudio, SituacaoEtapa.Iniciada, null);
        var audio = await new ExtratorAudio(ffmpeg).ExtrairAsync(video, pastaSaida, cancelamento);
        progresso?.Report($"Áudio: {audio.Bytes / 1_000_000.0:N1} MB, duração {(audio.Duracao is { } d ? Transcricao.FormatarTempo(d) : "desconhecida")}.");
        etapa(EtapaMinuta.ExtrairAudio, SituacaoEtapa.Concluida, $"{audio.Bytes / 1_000_000.0:N1} MB");

        // Resposta do Groq como chegou, para diagnosticar erros de transcrição (ex.: texto cortado).
        var caminhoRespostaBruta = Path.Combine(pastaSaida,
            Path.GetFileNameWithoutExtension(video.Name) + ArquivoTranscricao.SufixoRespostaBruta);

        progresso?.Report($"Transcrevendo com {config.ModeloTranscricao} (Groq)...");
        etapa(EtapaMinuta.Transcrever, SituacaoEtapa.Iniciada, null);
        var transcricao = await new TranscritorGroq(
                http, config.GroqApiKey, config.ModeloTranscricao, config.Idioma, glossario?.Prompt)
            .TranscreverAsync(audio.Caminho, caminhoRespostaBruta, cancelamento);
        transcricao = transcricao with
        {
            Duracao = transcricao.Duracao ?? audio.Duracao,
            Origem = OrigemTranscricao.De(video),
        };

        ArquivoTranscricao.Salvar(transcricao, caminhoJson, caminhoTexto);
        etapa(EtapaMinuta.Transcrever, SituacaoEtapa.Concluida, Contar(ContarPalavras(transcricao), "palavra", "palavras"));
        return (transcricao, false);
    }
}
