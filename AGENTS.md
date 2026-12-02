# Minuta — instruções para agentes

## Objetivo
Transformar gravações de reuniões e de tela em um documento `.md` curto, pesquisável e fiel ao que foi dito e mostrado: resumo, decisões, regras de negócio, dúvidas em aberto, passos para reproduzir um erro, próximos passos e cards de tarefa.

Caso de uso principal: vídeos em que alguém **mostra um fluxo de sistema e fala sobre ele** (análise de requisitos, relato de erro). O documento é **para desenvolvimento**.

**Reuniões ao vivo não são o foco:** ferramentas como o Claude Meetings já fazem notas e ações. O Minuta complementa: para reuniões, a prioridade é **importar a transcrição pronta** e gerar o documento de desenvolvimento a partir dela. O perfil *Ata* fica simples e secundário (sem investir em ênfase de prompt nem em campos de responsável e prazo).

## Arquitetura
```
vídeo ─▶ trilha de áudio (FFmpeg ─▶ Transcritor) ─┐
      └▶ trilha visual (FFmpeg ─▶ Visão)  [Fase 2] ┴▶ linha do tempo [mm:ss] ─▶ Redator (JSON) ─▶ perfil ─▶ .md
```
- **Transcritor:** Whisper via Groq. **Redator:** modelo via OpenRouter, com saída JSON validada. **Visão:** modelo multimodal (Fase 2). Cada papel tem modelo configurável no `.env`.
- **Núcleo geral, perfil específico.** A extração é uma só (um JSON geral com citações). O **perfil** escolhe as seções, a ênfase do prompt e o modelo do Markdown.
  - Perfis do repositório (genéricos): *Análise para desenvolvimento* (principal) e *Ata de reunião* (secundário); depois *Relato de erro*.
  - Perfis personalizados ficam em pasta local ignorada pelo git.
- Lógica em `Minuta.Core`; `Minuta.Cli` (console) e `Minuta.Desktop` (WPF) só a usam.

## Fases
Não comece uma fase antes de a anterior funcionar. Exceção: a Fase 3 só entra quando houver necessidade, e a Fase 4 pode vir antes dela.
1. **MVP (console):** vídeo COM áudio → áudio → transcrição → análise → `.md`, com os perfis *Análise para desenvolvimento* e *Ata de reunião*.
2. **Trilha visual:** frames escolhidos por mudança de tela, por menção na fala ("aqui", "clico em") e por intervalo, analisados por modelo multimodal e somados à linha do tempo. Também cobre vídeos sem áudio.
3. **Áudio longo:** dividir o áudio acima do limite de upload (~1h40) e juntar as transcrições. Só quando houver necessidade: os vídeos de análise têm no máximo uns 15 min, e as reuniões longas tendem a vir por transcrição pronta.
4. **Interface desktop** simples (WPF).
5. Depois:
   - **importar transcrição pronta** como entrada, no lugar do Whisper: Claude Meetings (reuniões ao vivo) e arquivos de legenda/transcrição. O Whisper continua para os vídeos. Substitui a ideia de capturar reuniões ao vivo pelo app;
   - provedores configuráveis (ex.: API da Anthropic direto);
   - **modo local** (Whisper local + modelo local, nada sai da máquina);
   - gravação de tela pelo app, com registro real dos cliques (vídeos de análise, não reuniões).

## Estado atual
Atualize esta seção ao fim de cada etapa. O porquê das escolhas está em [docs/DECISOES.md](docs/DECISOES.md).

**Fase 1, concluída:**
- ✅ Etapa 1, estrutura: solução com Core, Cli, Desktop e testes; configuração por `.env`; `minuta --checar`.
- ✅ Etapa 2, áudio: `ExtratorAudio` (ffprobe confere o arquivo; ffmpeg gera Opus mono 16 kHz em `<video>.audio.ogg`).
- ✅ Etapa 3, transcrição: `TranscritorGroq` (Whisper, `verbose_json`, descarte de silêncio, novas tentativas). Salva `<video>.transcricao.json` e `.txt` e reaproveita se o vídeo não mudou (`--retranscrever` refaz). Testada com chave real em vídeo fictício.
- ✅ Etapa 4, análise: `RedatorOpenRouter` (JSON Schema estrito, `require_parameters`, novas tentativas via `ChamadorComTentativas`, compartilhado com o Groq).
  - `ConferenciaCitacoes` acha cada trecho na transcrição (sem acentos nem pontuação) e corrige o tempo.
  - Salva `<video>.analise.json` e reaproveita (`--reanalisar` refaz; mudar `VersaoPrompt` invalida).
  - Testada com `nvidia/nemotron-3.5-super-vl:free`: 12 de 12 citações conferidas.
- ✅ Glossário do Whisper: `glossario.txt` local (ou `MINUTA_GLOSSARIO`), enviado no `prompt`; até 500 caracteres; mudar o glossário refaz a transcrição.
- ✅ Filtro de repetição: trecho que é quase só uma frase curta repetida (≥ 4 vezes, ≥ 80% das palavras) é descartado como ruído; repetição menor marca `(?)`.
- ✅ Resposta bruta do Groq gravada em `<video>.groq.json` (diagnóstico). Em investigação: um trecho de vídeo real vem com letras cortadas a partir do acento (ver DECISOES).
- ✅ Etapa 5, documento: `GeradorDocumento` monta `<video>.minuta.md` a partir da análise, com os perfis `analise` (padrão) e `ata` (`--perfil`). Seções vazias não aparecem; tempos `[mm:ss]` e ⚠ para citação não conferida. O console mostra só a contagem e o caminho.

**Fase 2, concluída (trilha visual):**
- ✅ Etapa 1, frames: `DetectorMudancas` compara quadros pequenos em cinza lidos crus da saída do ffmpeg (sem biblioteca de imagem). Escolhe a tela quando ela muda e assenta, ignora o cursor, pega um frame por intervalo longo se algo mudou e o último quadro.
  - `ExtratorFrames` salva os JPEG (até 1280 px) em `<video>.frames/`, com `indice.json`, e reaproveita (`--refazer-frames` refaz; mudar `VersaoSelecao` invalida).
  - Testada em vídeo real de 3,5 min: 35 frames em ~15 s, incluindo menus e submenus abertos.
- ✅ Etapa 2, descrição: `DescritorFramesOpenRouter` manda os frames em lotes de 10 (base64, cada um com rótulo e tempo) e recebe, por JSON Schema estrito, o título da janela, o caminho do menu, os campos e valores, as mensagens, os botões, uma descrição e a ação provável.
  - Casa cada item com o frame pelo número; um lote incompleto é pedido de novo uma vez e depois aceito, com o frame faltante vazio.
  - Cada lote recebe o resumo da última tela do lote anterior.
  - Modelo em `OPENROUTER_MODELO_VISAO` (vazio = o da análise). Cache `<video>.visao.json` (`--redescrever` refaz). `--sem-visao` pula a trilha visual.
  - A parte comum do OpenRouter (requisição, erros, leitura da resposta, ajudantes do schema) foi para `Http/OpenRouterChat`.
  - Testada com vídeo sintético (telas fictícias + narração TTS): 4 telas, menu destacado e mensagem de erro lidos certo.
- ✅ Etapa 3, linha do tempo: `LinhaDoTempo` junta falas (`fala:`) e telas (`tela:`) por `[mm:ss]`; é o que o redator recebe e o que a conferência usa.
  - `ConferenciaCitacoes` confere nas falas (podem atravessar trechos) e nas telas (a mais próxima do tempo informado). A fala tem prioridade. `Citacao` ganhou `DaTela` e `Frame`.
  - Prompt `VersaoPrompt` 2: nomes exatos da tela nos passos e cards; fala × tela divergentes viram dúvida; sugestão não é decisão; comentário não é passo; a tela mostra o que o sistema fez, não o que deveria (sem fala nem contexto, nada de regra ou card só pela tela); aspas simples nos textos.
  - `--contexto "..."`: orienta a análise, não é citável, aparece no cabeçalho do `.md`.
  - Cache da análise por **assinatura** da entrada (falas + telas + contexto), no lugar de "a transcrição foi reaproveitada".
  - Vídeo sem áudio ou sem fala usa só as telas; só dá erro se também não houver telas (ou com `--sem-visao`).
  - Documento: citações de tela marcadas *(tela)*, link para a imagem nos cards, seção "Telas do vídeo" (perfil `analise`), modelos e contexto no cabeçalho.
  - Testada com vídeo fictício com fala + `--contexto` (14 de 14 citações, 10 da tela) e com a versão muda dele (7 de 7, todas da tela; sem regra inventada).
- ✅ Ajuste depois do primeiro vídeo real (um requisito dito tinha sumido; documento poluído pelas telas):
  - Prompt da análise `VersaoPrompt` 3: a fala é a fonte principal, e a divergência com a tela nunca elimina o item (ele fica como foi dito, e a divergência vira dúvida).
  - `DescricaoVisual.TelasDistintas()` junta telas iguais em sequência (mesmos textos copiados da tela). A linha do tempo manda `tela (até mm:ss)` uma vez só.
  - A lista das telas saiu do `.md` principal e foi para `<video>.telas.md` (`DocumentoTelas`), feito para anexar a um chat que conheça o sistema. O principal mantém *(tela)* e "ver tela" nos cards e cita o arquivo no rodapé. O perfil `analise` não tem mais a seção de telas.
  - Prompt da visão `VersaoPrompt` 2: `caminho_menu` só com menu suspenso aberto (a barra de menus não conta) e título completo da janela.
  - Testado no vídeo fictício (9 de 9; divergência virou dúvida e o passo ficou) e no mudo (6 de 6).
  - No vídeo real o resultado foi parcial: o menu e as citações melhoraram, mas o requisito voltou só como dúvida, e as telas ainda pesam demais (ver DECISOES).
- ✅ Segundo ajuste:
  - Com fala, a tela entra na linha do tempo enxuta: janela, menu e mensagens (`LinhaDoTempo.TextoEnxutoDaTela`). Sem fala, vai completa.
  - Prompt da análise `VersaoPrompt` 4: pedido × frase de contexto; passos só com erro ou sem fala; confirmação com o cliente é dúvida; frases continuam na fala seguinte.
  - Prompt da visão `VersaoPrompt` 3 (sai "título completo").
  - `DadosPessoais.Mascarar` troca CPF, CNPJ, telefone e e-mail das telas por `[oculto]` antes do cache.
  - Fictícios ok (com variação do modelo gratuito). No vídeo real, o pedido voltou como card e os dados pessoais saíram ocultos.
- ✅ Perfil Resumo e pasta de trabalho:
  - Perfil `resumo`: o que o vídeo mostra, o que se pede (`TipoSecao.Pedidos`: títulos dos cards, ou regras), passos (se for erro) e dúvidas.
  - Cada perfil grava `<video>.<perfil>.md` (`PerfilDocumento.NomeArquivo`); trocar de perfil não chama API.
  - Prompt da análise `VersaoPrompt` 5: resumo explicativo de 3 a 6 frases; dúvidas só com o que muda o que deve ser feito.
  - `PastaTrabalho`: transcrição, telas, frames, áudio e caches vão para `<video>.minuta/`, ao lado do documento, ou dentro de `--trabalho` / `MINUTA_PASTA_TRABALHO`.
    - Os links do documento são relativos.
    - Os arquivos antigos que estavam ao lado do vídeo são movidos na primeira execução.
  - Testado nos vídeos fictícios (resumo, analise sem API, mudo e migração) e no vídeo real, aprovado pelo desenvolvedor.
  - "O que se pede" saía só dos cards: quando o modelo juntou três pedidos num card, a lista ficou com um só.
- ✅ Correção dos pedidos:
  - Prompt da análise `VersaoPrompt` 6: um card por pedido, com o título sendo o pedido em uma frase, com a tela.
  - `GeradorDocumento.Pedidos`: os títulos dos cards mais as regras que nenhum card cobre (as que não citam o mesmo momento do vídeo que algum card).
  - Testado nos fictícios (com fala: 1 pedido, sem repetir a regra; mudo: nenhum pedido) e no vídeo real, aprovado pelo desenvolvedor.
- Limitação conhecida do modelo gratuito: um pedido dito em várias falas seguidas pode virar card na tela errada, com a citação conferida (ver DECISOES). A conferência garante que o trecho existe, não que foi entendido.

**Fase 4, concluída (interface WPF, layout baseado no modelo "F" do Claude Design):**
- ✅ Etapa 1, janela principal (`Minuta.Desktop`):
  - Opções à esquerda (formato em "pílulas", contexto, "Não enviar as telas", opções avançadas) e, à direita, um painel por estado: vazio (arrastar ou escolher), vídeo escolhido (`ffprobe`: duração, tem áudio), processando (lista de etapas, cancelar), concluído (citações conferidas, abrir, copiar, abrir pasta, salvar cópia) e erro (mensagem, o que fazer, onde parou, se gastou API).
  - Core: `ProgressoEtapa` (etapa e situação, parâmetro opcional do `ProcessarAsync`; o console não muda), `ProcessadorMinuta.GravarDocumento` (trocar o formato depois de gerar não chama API) e `NumerosDocumento` (palavras, itens por seção e citações).
  - Cores e estilos em `App.xaml` (um dicionário só, para tema escuro ou cor da empresa depois); ícones da fonte do Windows; sem pacotes e sem MVVM.
  - Configuração: o `.env` procurado da pasta do programa para cima. O ⚙ abre o `.env` no Bloco de Notas.
  - Aceita o vídeo como argumento (arrastar sobre o `.exe`).
  - "Salvar em" no cartão do vídeo: escolhe a pasta do documento e da pasta de trabalho antes de gerar (padrão: a do vídeo) e avisa quando a escolha faz refazer o que já estava guardado.
  - Testado com os vídeos fictícios: gerar, cancelar no meio, trocar o formato sem API, erro de arquivo inválido.
- ✅ Etapa 3, pronta para usar fora do SDK (liberada antes da Etapa 2):
  - Logo em vetor (trocada depois): balão com aspas e um selo no canto, desenhado no `App.xaml` a partir de `Recursos/svg/`. Selo M no cabeçalho, "…" animado no processamento, ✓ verde no concluído, ✕ vermelho no erro. `minuta.ico` (logo sobre quadrado branco arredondado; só o balão até 24 px) é o ícone do `.exe` e da janela, gerado por `Recursos/gerar-icone.ps1`.
  - `Preferencias`: formato, "Não enviar as telas", pasta de "Salvar em" e posição da janela em `%APPDATA%\Minuta\preferencias.json`, salvos ao fechar. A pasta escolhida vale para os próximos vídeos; o botão "Pasta do vídeo" volta ao padrão.
  - FFmpeg: `LocalizadorFfmpeg` procura também na pasta do programa (e em `ffmpeg\`, `ffmpeg\bin\`), no PATH do usuário e do sistema lidos na hora e nas pastas do winget. Instalar com o app aberto e "Tentar de novo" funciona. Sem FFmpeg, o erro (`FfmpegNaoEncontradoException`) traz o botão "Copiar comando de instalação".
  - `.exe` único e autocontido (~62 MB) com `dotnet publish` (comando no README), em `publicar/` (ignorada pelo git).
  - Testado com o publicado: gerar, erro com `.mp4` falso, escolhas lembradas ao reabrir.
- ✅ Etapa 2, configurações (`JanelaConfiguracoes`), depois da 3:
  - Edita o mesmo `.env` do console (`ArquivoEnv.Atualizar`/`Gravar`: troca só os valores, mantém comentários, ordem e outras chaves; cria na pasta do programa se não houver) e o `glossario.txt`.
  - Chaves mascaradas, com olho para mostrar; links para criar as chaves e ver os modelos; aviso quando uma variável do Windows vale mais que o `.env`.
  - "Testar" (`VerificadorConfiguracao`) sem gastar crédito: Groq lista os modelos (chave e Whisper), OpenRouter consulta a chave (`/api/v1/key`) e a lista pública de modelos (existe, aceita JSON Schema, a visão aceita imagem); FFmpeg local.
  - Abre sozinha na primeira vez, quando falta chave ou modelo.
- ✅ Ajustes pedidos depois do uso: formatos em cartões com uma linha de descrição dentro (a borda mostra que são clicáveis), Análise como padrão, "Ata de reunião", placeholder do contexto que some ao clicar. As caixas de texto aplicavam o espaçamento interno duas vezes (texto e placeholder desalinhados); corrigido no estilo.
- ✅ ⓘ em cada cartão de formato: balão com o que o formato traz e para quem é (o texto fica no `AutomationProperties.HelpText` do cartão, lido também por leitor de tela), ao passar o mouse ou clicar. O clique no ⓘ não escolhe o formato. Os balões de ajuda ganharam estilo nas cores do tema.
- ✅ Etapa 4, tema escuro:
  - As cores do `App.xaml` são o tema claro; `TemaEscuro.xaml` tem as mesmas chaves com os valores do escuro (a logo fica num azul mais claro). `Tema.Aplicar` copia um conjunto por cima do outro.
  - Todas as cores são usadas com `DynamicResource` no XAML e `SetResourceReference` no código (`MainWindow.ComCor`), então a troca vale na hora, sem reabrir. Cor nova tem que seguir essa regra.
  - "Aparência" nas configurações: Igual ao Windows (padrão; lê `AppsUseLightTheme` e acompanha quando o Windows muda), Claro ou Escuro. Prévia na hora; guardado em `preferencias.json` ao salvar; Cancelar desfaz.
  - O ⚙ do topo virou o botão de tema (lua no claro, sol no escuro): alterna entre Claro e Escuro e guarda na hora. "Igual ao Windows" só pelas configurações; o ⚙ de "Configurações" continua embaixo, ao lado do botão de gerar.
  - Barra de título escura (`DwmSetWindowAttribute`, atributo 20). Caixa de marcar e barra de rolagem ganharam estilo próprio (as do Windows ficavam claras no escuro).
  - Testado: telas de vídeo escolhido, processando, concluído, erro e configurações no escuro; troca para claro com as configurações abertas e volta ao cancelar.
  - O "tema local" (nome, logo e cor de uma empresa, fora do git) fica para quando fizer falta.

**Fase 5, em andamento:**
- ✅ Importar transcrição pronta (reuniões):
  - `LeitorTranscricao` lê `.vtt` (falante de `<v Nome>`), `.srt` e `.txt` com o tempo de cada fala (`[00:01:23] Nome: texto`, `01:23 - texto`, `Nome (00:01:23): texto`, `Nome 01:23` com o texto nas linhas seguintes, tempo sozinho na linha). Gera a mesma `Transcricao` do Whisper (`Modelo` "importada (.vtt)"), com o nome de quem falou na frente da fala.
  - Cada fala fica com o tempo do arquivo (sem juntar falas seguidas, para a citação apontar o trecho certo); tempos fora de ordem são ordenados; linhas antes da primeira fala com tempo ficam de fora, com aviso; arquivo sem nenhuma fala com tempo dá erro com dica. UTF-8, UTF-16 com BOM ou Latin-1.
  - `ProcessadorMinuta`: transcrição não usa FFmpeg, telas nem Groq; nova etapa `LerTranscricao`; a análise é reaproveitada pela assinatura, como nos vídeos. `ResultadoProcessamento.TranscricaoImportada`.
  - A mensagem ao modelo avisa que é uma conversa sem vídeo nem telas (só para transcrições: a assinatura dos vídeos não mudou e as análises guardadas continuam valendo).
  - Documento: "Transcrição:", "conferidas na transcrição", "Origem na transcrição"; no Resumo, "Do que se trata".
  - Console: `minuta reuniao.vtt`. Interface: aceita `.vtt`/`.srt`/`.txt`, cartão de transcrição (falas, pessoas), três etapas, opções de telas e transcrição desligadas.
  - Testado com reuniões fictícias (`.vtt` com 3 pessoas: 13 de 13 citações; `.txt`: 7 de 7) e na interface.
  - Claude Meetings: a documentação oficial não traz exportação nem modelo próprio de anotações. Falta ver como a transcrição sai copiada da página da reunião (exemplo fictício) para conferir se o `.txt` cobre.
- ✅ Console no Linux: `Minuta.Core` e `Minuta.Cli` já eram `net10.0`; o comando de instalação do FFmpeg passou a ser o do sistema (`winget`, `brew` ou `apt`, com dnf e pacman na dica). Executável `linux-x64` único gerado com `dotnet publish` (comando no README). Compila e os testes passam, mas **não foi rodado num Linux** (sem WSL nem máquina Linux no momento). A interface continua só Windows (WPF); no Linux seria Avalonia, só se fizer falta.

**Próximos passos, em ordem de prioridade** (cada um precisa de liberação):
1. Claude Meetings: conferir o formato da transcrição copiada quando houver um exemplo.
2. Rodar o console num Linux de verdade (WSL ou máquina): `--checar`, um vídeo fictício e uma transcrição.
3. Fase 3 (áudio longo), se aparecer necessidade.
- Tema local (nome, logo, cor de uma empresa, fora do git): só se fizer falta.
- Perfis personalizados lidos de pasta local: só se fizer falta.
- Ideias anotadas: filtro de frases alucinadas do Whisper ("acompanhe o vídeo…"); re-transcrever sozinhos os trechos com letras cortadas; pedir que cada card cite também a fala que diz onde fica (tela/menu).
- Chaves protegidas com DPAPI no lugar do texto puro do `.env`: quando outras pessoas forem usar o `.exe`. O console lê o mesmo `.env`, então os dois precisam mudar juntos.

**Para rodar numa máquina nova:**
1. Instalar o .NET 10 SDK e o FFmpeg (`winget install Gyan.FFmpeg`; para o console, abrir um terminal novo).
2. Copiar `.env.example` para `.env` e preencher as chaves.
3. Rodar `dotnet test` e `dotnet run --project src/Minuta.Cli -- --checar`.
4. Interface: `dotnet run --project src/Minuta.Desktop`.

## Regras de trabalho
- Plano curto primeiro; código só depois da aprovação do desenvolvedor.
- Uma etapa por vez. Ao terminar: parar, dizer como testar e sugerir a mensagem de commit.
- **Só comece a próxima etapa com liberação explícita** ("pode fazer"). Mostrar uma chave configurada ou um teste rodando não é liberação.
- Antes de decidir sobre um provedor de IA, consultar a documentação oficial atual (custos, limites, tamanho máximo de arquivo, tratamento dos dados).
- Chaves só em variáveis de ambiente ou `.env`. `.env` no `.gitignore`; manter `.env.example` atualizado.
- **Não inventar.** O que não estiver no vídeo vira dúvida em aberto. Cada card cita o trecho (com tempo) que o justifica, e o código confere a citação contra a transcrição.
- Tratar: arquivo inválido, FFmpeg ausente, falha de rede, resposta inválida da API.
- Evitar dependências e abstrações desnecessárias.
- **Repositório pessoal e genérico:** nenhum nome, dado ou formato de empresa ou cliente real. Testes só com vídeos simulados e dados fictícios.
- Responder em português.
