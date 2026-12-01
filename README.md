<img src="src/Minuta.Desktop/Recursos/icone-256.png" width="96" alt="Logo do Minuta">

# Minuta

O Minuta transforma vídeos em que alguém mostra um sistema na tela e explica um pedido ou um erro em um documento Markdown curto para desenvolvimento. O documento traz resumo, regras de negócio, dúvidas em aberto, passos para reproduzir e cards de tarefa. Cada item cita o momento do vídeo (`[mm:ss]`) que o justifica, e o próprio programa confere se o trecho citado existe na fala ou na tela.

Também aceita a transcrição pronta de uma reunião (`.vtt`, `.srt` ou `.txt` com o tempo de cada fala) e gera o mesmo documento, sem áudio nem telas.

![Janela do Minuta com um documento pronto e 11 de 11 citações conferidas](docs/janela.png)

## Arquitetura

```
vídeo ─▶ FFmpeg ─▶ áudio ─▶ Whisper (Groq) ────────────▶ falas [mm:ss] ─┐
      └▶ FFmpeg ─▶ telas que mudam ─▶ modelo de visão ─▶ telas [mm:ss] ─┴▶ linha do tempo
transcrição pronta (.vtt, .srt, .txt) ─────────────────▶ falas [mm:ss] ──▶ linha do tempo

linha do tempo ─▶ modelo de linguagem (OpenRouter) ─▶ JSON validado ─▶ conferência das citações ─▶ .md
```

- **Nada é inventado:** o que não está no vídeo vira dúvida em aberto. A citação que não for achada na transcrição ou nas telas é sinalizada.
- O Markdown é montado pelo código, em três formatos: *Análise* (padrão), *Resumo* e *Ata de reunião*.
- Transcrição, telas e análise ficam guardadas numa pasta de trabalho, então trocar de formato não chama nenhuma API.

## Tecnologias

- **Linguagem:** C# / .NET 10
- **Interface:** WPF, com tema claro e escuro
- **Mídia:** FFmpeg (áudio e quadros do vídeo)
- **IA:** Whisper via Groq (transcrição) e modelos via OpenRouter (análise e visão), com saída em JSON Schema
- **Testes:** xUnit

| Projeto | Papel |
|---|---|
| `src/Minuta.Core` | Toda a lógica: mídia, transcrição, análise e documento |
| `src/Minuta.Desktop` | Interface WPF |
| `src/Minuta.Cli` | Programa de console `minuta` |
| `tests/Minuta.Core.Tests` | Testes, com vídeos sintéticos gerados pelo FFmpeg |

## Pré-requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- FFmpeg: `winget install Gyan.FFmpeg`
- Chaves do [Groq](https://console.groq.com/keys) e do [OpenRouter](https://openrouter.ai/settings/keys), os dois com plano gratuito

## Como rodar

1. Clone o repositório.
2. Abra a interface:
   ```bash
   dotnet run --project src/Minuta.Desktop
   ```
   Na primeira vez abre a tela de configurações, que grava as chaves no `.env`. Quem preferir pode copiar o `.env.example` para `.env` e preencher à mão.
3. Arraste um vídeo para a janela e clique em **Gerar documento**.

Pelo console:

```bash
dotnet run --project src/Minuta.Cli -- caminho/do/video.mp4 --perfil resumo
dotnet run --project src/Minuta.Cli -- caminho/da/reuniao.vtt --perfil ata
```

Para gerar um `.exe` único, que roda sem o .NET instalado:

```bash
dotnet publish src/Minuta.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publicar
```

Testes: `dotnet test`.

## Privacidade

O áudio vai para o Groq; o texto e as imagens das telas, para o OpenRouter. Modelos gratuitos podem usar os dados para treino. O Minuta oculta CPF, CNPJ, telefone e e-mail lidos da tela, mas o modelo de visão vê a imagem inteira. Quando a tela tiver dados sensíveis, marque "Não enviar as telas" (ou use `--sem-visao` no console).
