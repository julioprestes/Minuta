namespace Minuta.Core;

/// <summary>Etapas do pipeline, na ordem em que o <see cref="ProcessadorMinuta"/> as executa.</summary>
public enum EtapaMinuta
{
    EscolherTelas,
    LerTelas,
    ExtrairAudio,
    Transcrever,

    /// <summary>Só quando a entrada é uma transcrição pronta (.vtt, .srt, .txt): no lugar das quatro anteriores.</summary>
    LerTranscricao,
    Analisar,
    MontarDocumento,
}

public enum SituacaoEtapa
{
    /// <summary>Começou (ou avançou: pode vir de novo com outro detalhe, ex.: "lote 2 de 4").</summary>
    Iniciada,
    Concluida,

    /// <summary>Resultado salvo usado de novo: não chamou API.</summary>
    Reaproveitada,

    /// <summary>Não se aplica a este vídeo (sem áudio, sem imagem, "sem visão").</summary>
    Pulada,
}

/// <summary>
/// Progresso estruturado, para a interface mostrar a lista de etapas. O console continua com as frases
/// (<c>IProgress&lt;string&gt;</c>).
/// </summary>
public sealed record ProgressoEtapa(EtapaMinuta Etapa, SituacaoEtapa Situacao, string? Detalhe = null)
{
    /// <summary>Etapas que mandam dados para um serviço de IA (e podem gastar crédito) quando executadas.</summary>
    public static bool ChamaApi(EtapaMinuta etapa) =>
        etapa is EtapaMinuta.LerTelas or EtapaMinuta.Transcrever or EtapaMinuta.Analisar;
}
