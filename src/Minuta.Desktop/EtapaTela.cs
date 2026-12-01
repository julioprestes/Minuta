using System.ComponentModel;
using System.Diagnostics;
using Minuta.Core;
using Minuta.Core.Documentos;

namespace Minuta.Desktop;

public enum EstadoEtapa
{
    Pendente,
    Atual,
    Concluida,
    Reaproveitada,
    Pulada,
    Falhou,
}

/// <summary>Uma linha da lista de etapas do painel "processando".</summary>
public sealed class EtapaTela(EtapaMinuta etapa, string nome, string icone) : INotifyPropertyChanged
{
    private readonly Stopwatch relogio = new();
    private EstadoEtapa estado;
    private string? detalhe;

    public event PropertyChangedEventHandler? PropertyChanged;

    public EtapaMinuta Etapa { get; } = etapa;
    public string Nome { get; } = nome;

    /// <summary>Glifo da fonte de ícones do Windows, para o cabeçalho.</summary>
    public string Icone { get; } = icone;

    public EstadoEtapa Estado => estado;

    /// <summary>À direita da linha: o resultado da etapa e quanto tempo levou.</summary>
    public string TextoDireita => estado switch
    {
        EstadoEtapa.Concluida => Juntar(detalhe, NumerosDocumento.DuracaoCurta(relogio.Elapsed)),
        EstadoEtapa.Reaproveitada => Juntar(detalhe, "reaproveitada"),
        EstadoEtapa.Pulada => detalhe ?? "não se aplica",
        _ => "",
    };

    /// <summary>Embaixo do nome, só na etapa em andamento (ex.: "lote 2 de 4").</summary>
    public string? TextoAbaixo => estado == EstadoEtapa.Atual ? detalhe : null;

    public bool Terminada => estado is EstadoEtapa.Concluida or EstadoEtapa.Reaproveitada or EstadoEtapa.Pulada;

    /// <param name="transcricao">A entrada é uma transcrição pronta: sem telas, áudio nem Whisper.</param>
    public static IEnumerable<EtapaTela> Todas(bool transcricao = false) => transcricao
        ? DoVideo().Where(e => e.Etapa is EtapaMinuta.Analisar or EtapaMinuta.MontarDocumento)
            .Prepend(new EtapaTela(EtapaMinuta.LerTranscricao, "Lendo a transcrição", ""))
        : DoVideo();

    private static IEnumerable<EtapaTela> DoVideo() =>
    [
        new(EtapaMinuta.EscolherTelas, "Escolhendo as telas", ""),
        new(EtapaMinuta.LerTelas, "Lendo as telas", ""),
        new(EtapaMinuta.ExtrairAudio, "Extraindo o áudio", ""),
        new(EtapaMinuta.Transcrever, "Transcrevendo a fala", ""),
        new(EtapaMinuta.Analisar, "Analisando", ""),
        new(EtapaMinuta.MontarDocumento, "Montando o documento", ""),
    ];

    public void Aplicar(ProgressoEtapa p)
    {
        switch (p.Situacao)
        {
            case SituacaoEtapa.Iniciada:
                if (estado != EstadoEtapa.Atual)
                    relogio.Restart();
                Mudar(EstadoEtapa.Atual, p.Detalhe);
                break;
            case SituacaoEtapa.Concluida:
                relogio.Stop();
                Mudar(EstadoEtapa.Concluida, p.Detalhe);
                break;
            case SituacaoEtapa.Reaproveitada:
                Mudar(EstadoEtapa.Reaproveitada, p.Detalhe);
                break;
            case SituacaoEtapa.Pulada:
                Mudar(EstadoEtapa.Pulada, p.Detalhe);
                break;
        }
    }

    public void MarcarFalha()
    {
        relogio.Stop();
        Mudar(EstadoEtapa.Falhou, null);
    }

    private void Mudar(EstadoEtapa novo, string? novoDetalhe)
    {
        estado = novo;
        detalhe = novoDetalhe;
        foreach (var nomePropriedade in new[] { nameof(Estado), nameof(TextoDireita), nameof(TextoAbaixo) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nomePropriedade));
    }

    private static string Juntar(string? a, string b) => string.IsNullOrEmpty(a) ? b : $"{a} · {b}";
}
