# Decisões do projeto

Registro do porquê das escolhas, para retomar o trabalho em qualquer máquina. Datas no formato AAAA-MM-DD.

## 2026-11-12 — Arquitetura

- **Biblioteca + clientes.** Toda a lógica fica em `Minuta.Core`. O console (`Minuta.Cli`) e a interface WPF (`Minuta.Desktop`) só chamam a biblioteca. O pipeline fica em `ProcessadorMinuta`, não no console.
- **WPF movido para `src/Minuta.Desktop`.** Com o `.csproj` na raiz, ele compilaria os `.cs` dos outros projetos (o SDK inclui todas as subpastas).
- **Sem pacotes externos no Core.** `HttpClient`, `System.Text.Json` e um leitor próprio de `.env`. Só o projeto de testes usa xUnit.
- **Duas trilhas, três papéis.** Trilha de áudio e trilha visual (Fase 3) viram uma linha do tempo `[mm:ss]`. Papéis:
  - Transcritor: Whisper no Groq.
  - Redator: LLM no OpenRouter.
  - Visão: modelo multimodal.
  Cada papel tem modelo configurável.
- **O modelo devolve JSON, o código escreve o Markdown.** O formato fica estável e as citações podem ser conferidas contra a transcrição.

## 2026-11-12 — Transcrição: Whisper (Groq), não um LLM multimodal

- Avaliado: `nvidia/nemotron-3-nano-omni-30b-a3b-reasoning:free` (aceita áudio no OpenRouter). Descartado para a transcrição porque:
  - não devolve tempos reais, só estimados;
  - pode resumir ou reescrever a fala;
  - não aceita saída estruturada;
  - é um modelo de raciocínio (mais lento);
  - divide a cota de 50 requisições por dia.
- A regra "cada card cita o trecho que o justifica" depende de uma transcrição **independente e fiel**. Se o mesmo modelo ouve e resume, ele confere a si mesmo.
- O Whisper no Groq tem plano gratuito. Os US$ 0,111/h são do plano pago; um vídeo de 10 min seria cerca de US$ 0,02.
- O Omni continua candidato para a **trilha visual** (aceita vídeo direto), assim como o `thinkingmachines/inkling-2-small:free` (aceita imagem, mas não JSON Schema).

## 2026-11-12 — Áudio

- Extração em **Opus, mono, 16 kHz, 32 kbps** (`.audio.ogg`). O Whisper reduz tudo a 16 kHz mono de qualquer forma. Fica em cerca de 2 MB a cada 10 min (medido: 10 min = 2,1 MB).
- Limite de upload do Groq gratuito: **25 MB**, cerca de 1h40 de áudio. Acima disso, erro claro; a divisão do áudio é a Fase 2.
- **Silêncio descartado** com o critério do Whisper original (`no_speech_prob > 0,6` e `avg_logprob < -1`). Isso evita frases inventadas em trechos mudos.
- **Baixa confiança** marcada com `(?)` quando `avg_logprob < -1` ou `compression_ratio > 2,4`.
- A transcrição é salva (`.transcricao.json` e `.txt`) e **reaproveitada** se o vídeo não mudou (nome, tamanho e data), para não gastar cota a cada ajuste de prompt. `--retranscrever` força uma nova.

## 2026-11-12 — Produto: núcleo geral, perfis de documento

- O Minuta é **projeto pessoal e genérico** (portfólio). Nada de empresa ou cliente real no repositório; testes só com vídeos simulados.
- Uma extração geral; o **perfil** escolhe as seções, a ênfase do prompt e o modelo do Markdown.
  - No repositório: *Análise para desenvolvimento* e *Ata de reunião*; depois *Relato de erro*.
  - Perfis personalizados (ex.: o formato de uma empresa) ficam em **pasta local fora do git**.
- Não separamos quem fala: o foco é o resumo geral, e nos vídeos de análise normalmente só uma pessoa fala. Citações no formato `[mm:ss]`, o mesmo da transcrição em `.txt`.
- Nova ordem das fases: reuniões comuns só precisam de áudio longo + perfil *Ata*, o que é mais barato que a trilha visual.

## 2026-11-12 — Privacidade

- **Groq:** não guarda dados por padrão; pode registrar entradas por até 30 dias (diagnóstico e abuso). Retenção Zero (ZDR) disponível em Data Controls, em qualquer plano. Dados nos EUA.
- **OpenRouter:** não guarda prompts por padrão, mas vale a política do provedor de cada modelo. Modelos gratuitos podem registrar ou treinar com os dados.
- Para uso com dados reais: plano com retenção zero, provedor aprovado pela organização ou o **modo local** (Whisper local + modelo local), planejado para depois.

## 2026-11-13 — Análise (Fase 1, etapa 4)

- **Saída estruturada estrita.** `response_format: json_schema` com `strict: true` e `provider.require_parameters: true`, para o OpenRouter só usar provedores que respeitam o schema. O schema é escrito sem `$ref`, porque nem todo provedor aceita.
- **Um JSON geral** (resumo, decisões, regras, dúvidas, passos, próximos passos, cards), igual para todos os perfis. Cada item traz citações `{tempo, trecho literal}`.
- **Conferência no código, não confiança no modelo.**
  - O trecho é procurado na transcrição, ignorando acentos, maiúsculas e pontuação, e pode atravessar segmentos.
  - Achou: o tempo passa a ser o do segmento real.
  - Não achou: a citação fica marcada como não conferida (⚠).
  - Trechos com menos de 8 caracteres não contam.
- **Dúvidas podem não ter citação:** muitas vezes são justamente o que não foi dito. Os outros itens exigem citação.
- **JSON fora do formato** é pedido de novo uma vez antes de dar erro. A resposta cortada por tamanho (`finish_reason: length`) é tratada.
- **Cache da análise** (`.analise.json`) por vídeo, modelo e `VersaoPrompt`, para ajustar o documento (etapa 5) sem gastar a cota de 50 requisições por dia.
- **Teste real** (vídeo fictício de 1 min, `nemotron-3.5-super-vl:free`): 13 s; 12 de 12 citações conferidas. O modelo levantou como dúvidas o que não foi dito (reservas, quantidades) em vez de inventar.

## 2026-11-13 — Claude Meetings: complemento, não concorrente

- A Anthropic lançou o **Claude Meetings** (beta, 2026-11-10/12).
  - **O que faz:** entra ao vivo em chamadas do Google Meet, toma notas e gera ações; guarda transcrição, resumo e descrições de tela, sem o áudio.
  - **Disponibilidade:** só nos planos Team e Enterprise e fora de organizações com retenção zero.
  - **Convidados externos:** por padrão, não fica em chamadas com eles.
- **Não cobre o caso central do Minuta:**
  - vídeos **já gravados**, de qualquer ferramenta;
  - o analista gravando sozinho o fluxo na tela;
  - documentos para desenvolvimento com citações conferidas.
- **Decisão:** em vez de capturar reuniões ao vivo pelo app (ideia antiga), o Minuta vai **importar uma transcrição pronta** como entrada alternativa ao Whisper: a do Claude Meetings e, de forma geral, arquivos de transcrição ou legenda. O Whisper continua para os vídeos. A análise, os perfis e a conferência de citações são os mesmos para as duas entradas.
- **A investigar quando chegar a hora:**
  - como obter a transcrição do Claude Meetings fora do claude.ai (exportação manual ou API);
  - se ela traz tempos por trecho (necessários para as citações `[mm:ss]`).
- A gravação de tela pelo app com registro dos cliques continua nos planos: ela é para vídeos de análise, não para reuniões.

## 2026-11-13 — Glossário do Whisper

- **Problema:** num vídeo real, o Whisper ouviu um termo do domínio errado (trocou por palavras parecidas). Siglas e nomes de telas sofrem mais.
- **Solução:** campo `prompt` da transcrição. A documentação do Groq diz que ele serve para "guiar o estilo ou indicar a grafia de palavras incomuns", aceita até **224 tokens** e deve estar no idioma do áudio.
- **Arquivo local:** `glossario.txt` ao lado do `.env` ou o caminho em `MINUTA_GLOSSARIO`. Fica fora do git porque os termos costumam ser da empresa ou do cliente. O repositório só tem `glossario.exemplo.txt`, com termos genéricos.
- **Formato:** um termo por linha, `#` para comentário. O prompt enviado é `Glossário: termo1, termo2.`
- **Limite:** 500 caracteres, abaixo dos 224 tokens por segurança, já que o tokenizador não está disponível aqui. O que passa disso fica de fora, com aviso.
- **Cache:** o prompt usado fica salvo na transcrição. Se o glossário mudar, o vídeo é transcrito de novo (e, por consequência, analisado de novo).
- **Teste** (vídeo fictício, glossário com 3 termos, nenhum deles falado): o texto saiu idêntico, sem termos inventados. Os trechos ficaram menores (7 → 10), o que deixa os tempos das citações mais precisos.

## 2026-11-13 — Filtro de repetição (alucinação com ruído)

- **Problema:** num vídeo real, o barulho do teclado virou "E aí E aí E aí…" (18 vezes) num trecho de 20 s. O Groq não marcou esse trecho como silêncio nem como baixa confiança, então os critérios do Whisper não pegaram.
- **Solução no código:** procurar a maior sequência de uma frase de 1 a 4 palavras repetida **4 ou mais vezes seguidas**, ignorando acentos, maiúsculas e pontuação.
  - Se a repetição cobre **80% ou mais** das palavras do trecho, ele é descartado e contado como ruído, junto com o silêncio.
  - Se cobre menos (fala real com repetição no meio), o trecho fica, marcado com `(?)`.
- "Não, não, não" (3 vezes) não conta como repetição.
- O filtro roda ao interpretar a resposta do Groq: transcrições já salvas só mudam com `--retranscrever`.

## 2026-11-13 — Letras cortadas num trecho (hipótese, a confirmar)

- No mesmo vídeo, um trecho longo, de fala rápida, perdeu as letras a partir do acento ("até" → "at", "não" → "n").
- **Hipótese:** o erro vem do Whisper, não do Minuta. O resto da mesma resposta tem acentos normais, e um erro de leitura do texto trocaria caracteres ("Ã©") em todos os trechos, em vez de sumir com letras num só.
- **Turbo testado (2026-11-13):** o `whisper-large-v3-turbo` cortou o mesmo trecho, do mesmo jeito. Também errou mais nomes e perdeu 30 s de fala importante. Continuamos com o `whisper-large-v3`.
  - A transcrição salva é ASCII puro nesse trecho: não há caractere escondido, as letras já não vieram.
- **Resposta bruta (2026-11-16):** a cada transcrição, o Minuta grava `<video>.groq.json` exatamente como chegou, antes de interpretar e mesmo que seja inválida. O arquivo fica fora do git e o programa não o lê.
  - Se o campo `text` (a transcrição inteira) vier certo e só o trecho vier cortado, é falha do Groq ao montar os trechos, e dá para corrigir o trecho a partir do `text`.
  - Se o `text` também vier cortado, é o modelo: no máximo, marcar o trecho com `(?)`.
- **Resultado do diagnóstico (2026-11-16):**
  - O `text` da resposta bruta também vem cortado: o erro acontece dentro do Groq, não na montagem dos trechos nem no Minuta.
  - **O mesmo pedaço de áudio (24 s), enviado sozinho, volta perfeito**, com e sem glossário ("até então a estrutura está ok… histórico… lá… não").
  - **Conclusão:** o erro depende do contexto do áudio longo. O Whisper transcreve em janelas de 30 s condicionadas ao texto anterior, e uma janela "sem acentos" contamina o resto dela. Não é um problema da gravação.
  - Os campos `seek` e `tokens` da resposta não batem com o texto do trecho; não servem para o diagnóstico.
- **Decisão: não corrigir por enquanto.** Re-transcrever sozinhos os trechos suspeitos resolveria, mas a análise já entende o contexto mesmo com essas falhas, e o resumo sai correto. Fica como ideia caso o problema passe a prejudicar o documento.

## 2026-11-13 — Documento (Fase 1, etapa 5)

- **O código escreve o Markdown** a partir de `.analise.json`. Trocar de perfil ou ajustar o formato não chama API; o documento é sempre refeito.
- **Perfil = dados:** id, título e lista de seções (tipo, título, estilo: marcadores, numerada ou tarefas). Isso prepara a leitura de perfis personalizados de uma pasta local.
  - `analise`: resumo, passos para reproduzir, regras, decisões, dúvidas, cards e próximos passos.
  - `ata`: resumo, decisões, próximos passos e pendências.
- **Seções vazias não aparecem**, para o documento ficar curto.
- **Itens:** texto em uma linha com os tempos `[mm:ss]` no fim. ⚠ marca citação não conferida ou citação obrigatória ausente. Dúvida sem citação aparece como *(não dito no vídeo)*.
- **Cards:** descrição, critérios de aceite como checklist e o trecho literal que os originou.
- **Cabeçalho:** vídeo, duração, data, modelos e quantas citações foram conferidas. **Rodapé:** legenda das marcas e o nome do `.txt` da transcrição.
- **Saída:** `<video>.minuta.md`, sobrescrito a cada execução (já está no `.gitignore`).

## 2026-11-16 — Reposicionamento: foco em vídeos de análise

- **Situação:** se a empresa usar o Claude Meetings, ele cobre a ata de reuniões ao vivo no Meet (notas, resumo e ações) melhor que o Minuta, sem precisar gravar e baixar arquivo. Não vale competir nisso.
- **Onde o Minuta continua útil:**
  - vídeos gravados, sobretudo de análise e relato de erro (tela + fala), de qualquer origem;
  - Teams e Zoom (o Claude Meetings só atende o Meet);
  - reuniões com convidados externos (por padrão, o Claude Meetings não entra nelas) e organizações sem plano Team/Enterprise;
  - documento **para desenvolvimento**, com citações conferidas no código e formato fixo (perfil);
  - no futuro, a trilha visual e o modo local.
- **Decisões:**
  - O perfil *Ata* fica simples e secundário, sem ênfase de prompt nem campos de responsável e prazo.
  - Para reuniões, a prioridade passa a ser **importar a transcrição pronta** (Claude Meetings, `.vtt`/`.srt`).
  - Nova ordem de prioridade: ajustes do prompt → perfis personalizados → Fase 3 (trilha visual) → importar transcrição → Fase 2 (áudio longo), esta só se houver necessidade.
  - Isso substitui a ordem anterior (áudio longo antes da trilha visual), que fazia sentido quando reuniões comuns eram um caso central.

## 2026-11-16 — Fases trocadas: trilha visual vira a Fase 2

- **Motivo:** o foco são vídeos de análise, que têm no máximo uns 15 minutos (bem abaixo do limite de cerca de 1h40 de áudio). E apareceu um caso real que só a parte visual resolve: um vídeo sem fala, só com o analista clicando.
- **Nova numeração:** Fase 2 = trilha visual; Fase 3 = áudio longo, só se houver necessidade.
- As entradas anteriores deste arquivo usam a numeração antiga (trilha visual = Fase 3, áudio longo = Fase 2).
- **Objetivo da Fase 2 para vídeos sem fala:** o modelo de visão não conhece o sistema. O documento deve ser **literal e descritivo** (caminho de menus, título das telas, campos, valores, botões e mensagens exatamente como aparecem), para que outra pessoa ou outro chat com o contexto do sistema consiga localizar o problema. Interpretações ficam marcadas como prováveis, e o que o vídeo não mostra vira dúvida.

## 2026-11-16 — Escolha dos frames (Fase 2, etapa 1)

- **Sem biblioteca de imagem:** o ffmpeg entrega quadros de 320×180 em tons de cinza, crus, pela saída padrão, a 2 por segundo. O código compara os bytes. Nenhuma dependência nova e cerca de 15 s para 3,5 min de vídeo.
- **Métrica:** fração de pixels cuja diferença de brilho passa de 24. Na escala reduzida, o cursor andando muda menos de 0,1% dos pixels; uma janela, um menu ou uma tela nova mudam muito mais.
- **Regra:** a tela é escolhida quando muda e **assenta** (dois quadros seguidos parados, cerca de 0,5 s), e só se ficou diferente do último frame escolhido (0,2% ou mais). Animações e carregamentos não geram vários frames.
  - Tela parada por 15 s com alguma mudança pequena (ex.: digitação) gera um frame de intervalo.
  - O último quadro entra se for diferente, porque costuma mostrar o resultado.
  - Teto de 60 frames, mantendo o primeiro, o último e as maiores mudanças.
- **A imagem sai do meio do trecho parado** (+0,25 s), não da borda. No primeiro teste real, o detector achou o menu aberto, mas o JPEG tirado na borda pegava o quadro de antes de o menu abrir.
- **Teste real** (3,5 min, 1152×720): 35 frames. Os menus e submenus abertos foram capturados, inclusive o caminho completo de um relatório que a transcrição tinha cortado ("relat gerenciais posi posi de t").
- Os frames ficam ao lado do vídeo, em `<video>.frames/`, fora do git: mostram a tela inteira e podem ter dados reais.

## 2026-11-16 — Descrição das telas (Fase 2, etapa 2)

- **Modelos gratuitos do OpenRouter que aceitam imagem** (lista da API consultada em 2026-11-16):

  | Modelo | JSON Schema estrito | Resultado |
  |---|---|---|
  | `thinkingmachines/inkling-2-small:free` | não | **403**: "only available on agentic harnesses". A versão gratuita só funciona em ferramentas de agente listadas pelo OpenRouter, não num app próprio. |
  | `inclusionai/ling-3.2-flash:free` | sim | **429**: sobrecarregado no provedor ("rate-limited upstream"); lançado em 2026-11-13. Candidato para testar de novo depois. |
  | `nvidia/nemotron-3.5-super-vl:free` | sim | **Escolhido.** A descrição oficial cita "GUI screenshots". É o mesmo modelo da análise. |
  | `particle-ai/particle-1:free`, `dots-studio/dots-3-note-preview:free` | sim | não testados (o primeiro é focado em código) |
  | `google/gemma-4-*:free` | não (só `response_format` simples) | não testados |

- **Teste comparativo** com duas telas sintéticas (menu com submenu e janela de erro): o Nemotron leu o caminho do menu até o item destacado, a mensagem exata e os campos com valores.
  - **Limitação:** ele às vezes "corrige" o texto da tela (acrescentou o acento em "Modulo"), mesmo com a regra de copiar literalmente. Como não há transcrição da tela para conferir, as descrições não passam por conferência, como as citações da fala.
- **Envio:** formato de chat completions, com `image_url` em data URL base64 (JPEG). A documentação recomenda texto antes das imagens; cada imagem vai precedida de um rótulo "Frame N [mm:ss]".
- **Lotes de 10 frames:** ~900 tokens de entrada por imagem de 1152×720. Um vídeo de 35 frames gasta 4 requisições da cota de 50 por dia, mais 1 da análise.
- **Continuidade:** cada lote leva o resumo da última tela do lote anterior, para a descrição dizer o que mudou.
- **`--sem-visao`:** pula a trilha visual inteira, para vídeos cuja tela tenha dados sensíveis ou quando a cota estiver curta. A tela costuma mostrar mais dados reais que a fala.

## 2026-11-16 — Linha do tempo e prompt v2 (Fase 2, etapa 3)

- **Uma entrada só para o redator:** falas e telas intercaladas por tempo (`[mm:ss] fala: …` / `[mm:ss] tela: …`). Na mesma marca de tempo, a tela vem antes, porque a fala costuma comentar o que já está na tela.
- **Citações das telas também são conferidas:** o trecho tem de existir na linha da tela, como já acontece com a fala. Se o trecho está na fala e na tela, conta como fala. Se aparece em várias telas, vale a mais próxima do tempo informado pelo modelo.
- **Prompt v2:**
  - nomes exatos da tela nos passos e nos cards (são a chave de busca no sistema);
  - fala e tela divergentes viram dúvida;
  - sugestão ("poderia ter", "o cliente gostaria") não é decisão;
  - comentário não é passo;
  - aspas simples nos textos.
- **"A tela mostra o que o sistema fez, não o que deveria fazer."** No primeiro teste com o vídeo mudo, o modelo transformou a mensagem de erro em regra ("o sistema deve exibir 'Estoque insuficiente'"). Agora, sem fala nem contexto, ele descreve os passos e pergunta qual é o problema e o esperado.
- **Aspas duplas quebravam itens:** o modelo citava nomes da tela entre aspas duplas dentro do texto, e a saída virava fragmentos ("Abrir a janela", "com botões OK e Salvar"). Resolvido pedindo aspas simples.
- **`--contexto`:** texto de quem enviou o vídeo (ex.: o chamado). Orienta a análise, mas não é citável, e o que o vídeo não confirmar vira dúvida. Aparece no cabeçalho do documento, separado do que veio do vídeo.
- **Cache por assinatura:** a análise salva só vale se a entrada for a mesma (hash da mensagem: falas, telas e contexto). Substitui a regra "transcrição nova invalida a análise", que não cobria telas nem contexto.
- **Vídeo sem fala:** a transcrição fica vazia e a análise usa só as telas. Só dá erro se também não houver telas.
- **Testes reais** (vídeo fictício de 20 s com telas sintéticas e narração TTS):
  - com fala e contexto: 14 de 14 citações, 10 da tela. A divergência entre a fala ("abro um novo pedido") e a tela (menu destacando "Consulta de pedidos") virou dúvida.
  - mudo: 7 de 7, todas da tela, sem regra nem card inventados.

## 2026-11-16 — A fala manda; as telas num arquivo à parte (ajuste da Fase 2)

O primeiro teste num vídeo real de análise (3,5 min, 35 frames) mostrou dois problemas:
- **Um requisito dito sumiu.** A fala citava um menu e a tela mostrava uma janela com outro nome. Em vez de registrar a divergência como dúvida, o modelo descartou o pedido. Hipóteses: a regra "divergência vira dúvida" foi lida como "na dúvida, tire", e as 35 linhas de tela diluíram a fala.
- **O documento ficou poluído:** a seção "Telas do vídeo" listava as 35 telas, várias repetidas, e o modelo de visão punha a barra de menus inteira no "caminho do menu".

Mudanças:
- **Prompt da análise v3:** a fala é a fonte principal. Todo pedido dito vira regra, card ou passo, e a divergência com a tela nunca elimina o item: ele fica como foi dito, e a divergência vira dúvida. O modelo confere, antes de responder, se cada pedido dito está em alguma regra ou card.
- **Telas repetidas juntadas** (`DescricaoVisual.TelasDistintas`):
  - Iguais são as que têm os mesmos textos copiados da tela (janela, menu, campos, mensagens e botões). A descrição, escrita com palavras do modelo, não conta. Sem nenhum texto copiado, só junta se a descrição for igual.
  - A linha do tempo manda `[mm:ss] tela (até mm:ss): …` uma vez só. A conferência das citações usa a mesma lista.
- **Lista das telas em `<video>.telas.md`:** saiu do documento principal, que volta ao formato da primeira versão. O principal só conta as telas no cabeçalho, mantém o *(tela)* e o link "ver tela" nos cards e aponta o arquivo no rodapé. O `.telas.md` traz as telas distintas, com o intervalo, os campos, a descrição e o link da imagem, para anexar a um chat que conheça o sistema.
- **Prompt da visão v2:** `caminho_menu` só quando um menu suspenso estiver aberto, do menu principal até o item destacado. A barra de menus, as abas e as listas apenas visíveis não contam. Pede também o título completo da janela.
- **Console:** mostra só a contagem das telas e o caminho do `.telas.md` (antes listava todas).
- **Papel do Minuta, discutido com o desenvolvedor:** ele registra fielmente o que foi dito e mostrado, para quem não viu o vídeo e para quem gravou não ter de transcrever. A análise final, com o contexto do sistema, pode ser feita depois, por uma pessoa ou por um chat que conheça o sistema. Até onde a documentação oficial mostra (consultada em 2026-11-16), o chat do Claude aceita documentos e imagens, mas não vídeo.
- **Testes reais (vídeo fictício):**
  - com fala e contexto: 9 de 9 citações. O passo ficou como foi dito ("abrir 'Novo pedido'"), e a divergência com o menu destacado ("Consulta de pedidos") virou dúvida.
  - mudo: 6 de 6, todas da tela, só passos e dúvidas, sem regra nem card.
  - **Vídeo real, resultado parcial:**
    - Melhorou: o caminho do menu veio certo, as telas caíram de 35 para 27, as citações bateram (35 de 35) e o requisito que tinha sumido reapareceu, mas só como dúvida.
    - Piorou: um card nasceu de uma frase de contexto, como se fosse pedido ("quando o cliente for cadastrar…" virou "implementar o cadastro", que já existe); vieram 16 passos para reproduzir num vídeo de requisito; e alguns títulos de janela pioraram, trocados por rótulos de campo.
    - Os campos das telas trazem dados pessoais (nome, CPF, endereço) para o `.telas.md`.
    - Hipótese: a tela ainda pesa demais na entrada do redator, sobretudo a lista de campos. Fica para o próximo ajuste.

## 2026-11-16 — Tela enxuta, pedido × contexto e dados pessoais (segundo ajuste da Fase 2)

- **Tela enxuta quando há fala:**
  - Na linha do tempo do redator, a tela entra só com janela, menu aberto e mensagens: os nomes que servem para localizar no sistema. Campos, descrição e ação provável ficam de fora.
  - Telas que ficam iguais depois de enxugadas (só os campos mudavam) viram uma, e tela sem nenhum desses nomes não entra.
  - Sem fala, a tela vai completa, porque é a única fonte.
  - O `.telas.md` continua com os campos e a descrição.
- **Prompt da análise v4:**
  - "Pedido" é o que se quer mudar ou acrescentar ("o cliente deseja", "que conste"). Frase que só situa o fluxo ("quando o cliente for cadastrar…") é contexto, e o que a tela já mostra funcionando não vira regra nem card.
  - Passos para reproduzir só quando há erro ou o vídeo não tem fala. Em vídeo de requisito, o caminho até a tela entra no card.
  - Algo a confirmar com o cliente é dúvida, não card.
  - A transcrição quebra as frases em linhas: o modelo deve ler as falas seguidas antes de dizer que algo ficou cortado.
- **Prompt da visão v3:** saiu a frase "título completo da janela", que fez o modelo trocar o título da janela por rótulos de campo. Ficou a regra do menu aberto.
- **Dados pessoais (`DadosPessoais.Mascarar`):** CPF, CNPJ, telefone e e-mail copiados da tela viram `[oculto]` logo na leitura da resposta do modelo de visão, antes do cache. Assim, não chegam à análise, ao `.visao.json` nem ao `.telas.md`.
  - Ficam números que não são documento: safra "2025-2026", CEP, valores, datas e chaves de 44 dígitos.
  - Nomes e endereços não têm formato fixo e continuam. As imagens dos frames também guardam tudo, e o modelo de visão já viu a tela inteira.
- **Testes reais (vídeo fictício):**
  - Com fala: 9 de 9 e depois 17 de 17. Numa rodada, a divergência entre fala e menu virou dúvida; na outra, não. É variação do modelo gratuito com o mesmo prompt.
  - Mudo: 5 de 6, com 1 citação não conferida marcada com ⚠; só passos e dúvidas.
  - O vídeo real fica para o desenvolvedor rodar.
- **Vídeo real, depois do segundo ajuste:**
  - O pedido que tinha sumido voltou como card, e sumiram os passos de um vídeo sem erro e os cards errados.
  - O CPF e o telefone saíram ocultos.
  - Ficou um card para três pedidos; os outros dois ficaram como regra.

## 2026-11-16 — Perfil Resumo e pasta de trabalho

- **O problema:** o documento de análise virou uma lista de regras e cards que repete a fala. Para entender o caso sem ver o vídeo, funcionava melhor o formato da primeira versão: um resumo que explica, as dúvidas e os passos.
- **Perfil, não segundo arquivo:**
  - Primeiro pensamos em gerar dois documentos por vídeo. Ficou um perfil novo, `resumo`, ao lado de `analise` e `ata`.
  - A extração continua sendo uma só; cada perfil é só uma forma de montar o documento, e trocar não chama API.
  - Cada perfil grava o próprio arquivo (`video.<perfil>.md`), então gerar dois não sobrescreve nada.
- **O perfil Resumo traz:**
  - "O que o vídeo mostra" (o resumo da análise);
  - "O que se pede": os títulos dos cards, que já são o pedido em uma frase, ou as regras quando não há card;
  - passos para reproduzir (só se for erro);
  - dúvidas.
  - Não traz critérios de aceite nem regras.
- **Prompt da análise v5:**
  - O resumo vira uma explicação de 3 a 6 frases para quem não viu o vídeo: o que foi mostrado e em que tela, o problema ou o pedido, e o que ficou em aberto. Antes eram 2 a 5 frases sobre "do que o vídeo trata".
  - As dúvidas ficam só com o que muda o que deve ser feito. Nada de perguntas sobre pessoas, nomes, saudações ou frases soltas: num vídeo curto, o modelo tinha perguntado quem era uma pessoa citada de passagem.
- **Pasta de trabalho `<video>.minuta/`:**
  - Ao lado do vídeo ficam só os documentos; transcrição, telas, frames, áudio e caches vão para a pasta de trabalho.
  - O padrão é uma pasta ao lado, não o temp, porque o temp pode ser limpo (aí a transcrição e as telas seriam refeitas) e porque assim os links do documento continuam valendo se a pasta for movida junto. `--trabalho` ou `MINUTA_PASTA_TRABALHO` mudam o lugar.
  - Os links do documento são relativos a ele.
  - Na primeira execução, os arquivos de trabalho deixados ao lado do vídeo por versões anteriores são movidos para a pasta nova, sem sobrescrever nada. O antigo `video.minuta.md` fica onde está, porque é documento do usuário.
- **Testes reais (vídeos fictícios):**
  - Com fala, no perfil `resumo`: o resumo explica o fluxo, o problema e o que ficou em aberto, com 12 de 12 citações. O perfil `analise` saiu do cache, sem chamar API.
  - Mudo: o resumo descreve as telas e diz que, sem fala, o problema não foi informado.
  - A migração moveu os arquivos antigos dos dois vídeos.
- **Vídeo real:** aprovado pelo desenvolvedor. O resumo explicou os três pedidos, mas "O que se pede" trouxe só um, porque o modelo juntou tudo num card.

## 2026-11-16 — "O que se pede" com um card por pedido e regras sem card

- **Prompt da análise v6:** um card por pedido. Pedidos em telas diferentes ou sobre comportamentos diferentes viram cards separados, e o título é o pedido em uma frase, com a tela onde vale.
- **Rede de segurança no código:**
  - A lista "O que se pede" junta os títulos dos cards e as regras que nenhum card cobre.
  - Uma regra está coberta quando cita o mesmo momento do vídeo (tempo e origem, fala ou tela) que algum card.
  - Assim, se o modelo voltar a juntar pedidos, o que ficou só como regra aparece mesmo assim. Não é preciso comparar textos, que o modelo escreve de jeitos diferentes.

## 2026-11-24 — Limitação conhecida: citação conferida não é interpretação certa

- **O que aconteceu (vídeo real, descrito de forma genérica):** um pedido foi dito em várias falas seguidas: a condição ("quando houver um cadastro X"), o caminho até a tela, onde fica o campo e o que ele deve mostrar. O card saiu na tela da condição, e não na tela do campo. Ele citou só a última fala, e a citação estava conferida.
- **Por quê:** a informação estava inteira na transcrição; o modelo gratuito não juntou as falas (o prompt v4 já avisa que a frase continua na fala seguinte). Entre uma execução e outra o resultado varia.
- **Decisão:** seguir com o modelo gratuito nos testes. Hipótese (não testada): um modelo maior junta as falas. Ideia para depois: pedir que cada card cite também a fala que diz onde fica.
- **Lição:** a conferência garante que o trecho existe no vídeo, não que foi entendido. Por isso o documento traz os tempos, e a interface diz isso ao lado do número de citações conferidas.

## 2026-11-26 — Interface (Fase 4, etapa 1)

- **Ordem:** a interface veio antes dos perfis personalizados, que só entram se fizerem falta. Ela é o que tira o Minuta do terminal para quem não é técnico.
- **Layout:** baseado no modelo "F" feito no Claude Design. Opções à esquerda e, à direita, um painel por estado (vazio, vídeo escolhido, processando, concluído, erro), com uma barra de atalhos no rodapé. O documento **não** aparece no app: ele é aberto, copiado ou salvo.
- **Sem MVVM e sem pacotes.** É uma janela só; o code-behind basta. O que dá para testar sem WPF ficou no Core (`NumerosDocumento`, `GravarDocumento`).
- **Progresso por etapa:** `ProcessarAsync` ganhou um `IProgress<ProgressoEtapa>` opcional (etapa, situação, detalhe). O console continua com as frases. A barra mostra etapas concluídas, não porcentagem nem "faltam X s": não há estimativa confiável de tempo, e número inventado contradiz o Minuta.
- **Trocar o formato depois de gerar** usa `ProcessadorMinuta.GravarDocumento` com o resultado em memória, em vez de rodar o pipeline de novo. Assim é garantido que não chama API, mesmo que o contexto tenha sido editado depois.
- **"Nada foi enviado · nenhum crédito gasto"** só aparece no erro quando nenhuma etapa que chama API (ler telas, transcrever, analisar) chegou a começar.
- **Opções de refazer** desmarcam sozinhas depois de gerar, porque gastam API. "Analisar de novo" (no concluído) existe porque o modelo gratuito varia.
- **Fora desta etapa:** barra de título personalizada (fica a do Windows, mais estável), miniatura do vídeo, resolução, estimativa de tempo, notificação do Windows (precisaria de pacote; no lugar, progresso e piscar no ícone da barra de tarefas) e ajuda (F1). A tela de configurações é a etapa 2; por enquanto o ⚙ abre o `.env`.
- **Tema:** cores, fontes e estilos em `App.xaml`, num dicionário só. O tema Fluent embutido no WPF foi descartado porque o layout usa estilos próprios.
- **Onde salvar** (pedido depois do primeiro teste: o app gravava ao lado do vídeo sem perguntar):
  - Uma linha "Salvar em" no cartão do vídeo, antes de gerar, em vez de um diálogo a cada vez. A sugestão é a pasta do vídeo; "Alterar…" usa o `OpenFolderDialog` do próprio WPF.
  - O documento e a pasta `<video>.minuta/` vão juntos para a pasta escolhida, para os links relativos do `.md` continuarem valendo. Com `MINUTA_PASTA_TRABALHO` no `.env`, a pasta de trabalho continua lá, e a linha mostra isso.
  - O que já foi feito fica na pasta de trabalho. Se ela existe na pasta do vídeo e não na escolhida, a linha avisa que tudo será refeito e gasta API. Não copia nada sozinho: a escolha fica com quem usa.
  - Lembrar a última pasta entre execuções fica para a etapa 3, junto com as outras escolhas.

## 2026-11-26 — Ícone, escolhas lembradas, FFmpeg e `.exe` (Fase 4, etapa 3)

- **Ordem:** o desenvolvedor liberou a etapa 3 antes da 2 (configurações). Enquanto a 2 não vem, o `.exe` publicado lê o `.env` da pasta dele.
- **Logos** (trocadas em 2026-11-30, ver "Logo nova em vetor")**:** desenhadas pelo desenvolvedor, em três versões: aspas com ✓ (principal), com ✕ (erro) e com três pontos (carregando). No app, as do ✓ e do ✕ entram recortadas (`CroppedBitmap`); a de carregando entra sem os pontos, que são desenhados no XAML para acender em sequência.
- **Ícone:** a logo com ✓ sobre um quadrado branco arredondado com borda cinza clara, para aparecer em barra de tarefas clara ou escura. Gerado uma vez (System.Drawing) com entradas PNG de 16 a 256 px; nos tamanhos pequenos a logo ocupa mais do quadrado para o ✓ continuar visível.
- **Nome do executável:** continua `Minuta.Desktop.exe`, porque o console já se chama `minuta` e dois assemblies com o mesmo nome confundem.
- **Escolhas lembradas** em `%APPDATA%\Minuta\preferencias.json`, gravado ao fechar. Ficam formato, "Não enviar as telas", pasta de "Salvar em" e posição da janela (reposta só se a barra de título couber na tela). Contexto e opções de refazer não: são de um vídeo só, e refazer gasta API. Arquivo ausente ou corrompido vale como padrão, sem erro.
- **FFmpeg:** o PATH do programa é o de quando ele abriu, então instalar o FFmpeg com o Minuta aberto não adiantava. Agora o `LocalizadorFfmpeg` também olha o PATH do usuário e do sistema lidos na hora, as pastas do winget e a pasta do programa (para levar `ffmpeg.exe` junto). O PATH do processo continua tendo prioridade. Não baixamos nem instalamos nada pelo app: ele só mostra e copia o comando.
- **`.exe`:** autocontido e em arquivo único, com compressão (~62 MB), para rodar sem o .NET instalado. Sem trimming (o WPF não suporta). As opções ficam no comando do README, não no `.csproj`, para não mudar o `dotnet build` normal; os perfis `.pubxml` são ignorados pelo `.gitignore`.

## 2026-11-26 — Configurações e ajustes de uso (Fase 4, etapa 2)

- **Onde gravar:** no mesmo `.env` do console, em vez de `%APPDATA%\Minuta` como estava planejado. Assim console e interface usam a mesma configuração, e quem preferir editar à mão continua podendo ("Abrir o .env no Bloco de Notas"). Sem `.env`, ele é criado na pasta do programa.
- **Segurança:** a tela não muda o risco: as chaves já ficavam em texto puro no `.env`, na conta do usuário. Ela só evita expô-las na tela (campo de senha; o olho mostra quando o usuário pede). Criptografar o `.env` (DPAPI) foi descartado por ora: o console também precisaria ler, e o ganho é pequeno numa máquina pessoal.
- **Gravar sem estragar o arquivo:** `ArquivoEnv.Atualizar` troca só o valor das chaves conhecidas; comentários, linhas em branco, ordem e chaves desconhecidas ficam. Grava num `.tmp` e troca, para não deixar um `.env` pela metade.
- **"Testar" sem gastar crédito:** Groq `GET /openai/v1/models` (confere a chave e se o Whisper escolhido existe); OpenRouter `GET /api/v1/key` (confere a chave) e `GET /api/v1/models` (lista pública: o modelo existe, aceita `response_format`/`structured_outputs` e, o da visão, `image` em `input_modalities`). Usa o que está nos campos, antes de salvar.
- **Primeira vez:** se faltam chaves ou o modelo da análise (`Pendencias()`), as configurações abrem antes de tudo.
- **Variável do Windows vale mais que o `.env`** (regra antiga). A tela avisa quando alguma está definida, senão mudar o campo parece não funcionar.
- **Ajustes de uso:**
  - Formatos viraram cartões com nome e uma linha do que trazem, com borda: sem fundo, as opções não pareciam clicáveis. Análise é o padrão (é o perfil principal).
  - "Ata" virou "Ata de reunião".
  - O placeholder do contexto ficou curto ("Ex.: texto do chamado") e some ao clicar; a explicação foi para uma linha embaixo da caixa.
  - As caixas de texto aplicavam o `Padding` duas vezes (no estilo e no próprio controle): o texto ficava mais para dentro que o placeholder.

## 2026-11-30 — Logo nova em vetor

- **Desenho:** balão com aspas e um selo no canto, feito com IA a partir do conceito anterior (aspas com ✓, ✕ e "…"). O selo diz o estado: M (marca, no cabeçalho e no ícone), "…" (processando), ✓ verde (concluído), ✕ vermelho (erro). Ficou a versão cheia, que continua legível em tamanho pequeno; a de contorno vira traço fino.
- **Vetor no app, não imagem:** os SVGs têm um traçado só cada um, então as formas foram copiadas para `Geometry` no `App.xaml` (com furos por EvenOdd) e desenhadas com `Path`. Fica nítido em qualquer tamanho e as cores ficam junto das outras do tema. Os PNGs recortados (`CroppedBitmap`) saíram.
- **Processando:** os pontos são furos no selo; um círculo da cor do selo cobre cada furo e some por um instante, um depois do outro, como no `selo-processando.svg`.
- **Ícone:** `Recursos/gerar-icone.ps1` lê os SVGs de `Recursos/svg/` e gera `minuta.ico` (16 a 256 px) e `icone-256.png` com o WPF, sem pacote. De 16 a 24 px vai só o balão: o selo M viraria um borrão. Os SVGs foram guardados sem o bloco de metadados que veio embutido.

## 2026-12-01 — Tema escuro (Fase 4, etapa 4)

- **Troca na hora, sem reabrir:** as cores passaram de `StaticResource` para `DynamicResource` (e `SetResourceReference` no código). Trocar o valor de uma chave em `Application.Resources` atualiza todas as telas abertas. Com `StaticResource`, seria preciso reabrir o programa.
- **Duas paletas, mesmas chaves:** o `App.xaml` continua sendo o tema claro (e a referência de quais cores existem); `TemaEscuro.xaml` só redefine os valores. Na primeira troca, as cores claras são guardadas para poder voltar.
- **Igual ao Windows como padrão:** quem usa o Windows escuro já recebe o Minuta escuro. O valor vem de `HKCU\...\Themes\Personalize\AppsUseLightTheme`, e o `SystemEvents.UserPreferenceChanged` reaplica quando o modo do Windows muda com o Minuta aberto.
- **Na preferência, não no `.env`:** é escolha visual de quem usa este computador, como a posição da janela; o `.env` fica para chaves, modelos e pastas, que o console também lê.
- **Prévia nas configurações:** clicar num tema já muda a tela; Salvar guarda, Cancelar (ou fechar) volta ao de antes.
- **Botão de tema no topo, no lugar do ⚙:** havia dois botões de configurações na mesma tela (o do topo e o de baixo, ao lado de gerar). O do topo virou lua/sol, que alterna entre Claro e Escuro e guarda na hora; o ícone mostra o tema para onde vai. Ele sempre grava uma escolha fixa, mesmo vindo de "Igual ao Windows": voltar a acompanhar o Windows é coisa rara, que fica nas configurações. `Tema.Mudou` mantém o ícone certo quando a troca vem das configurações ou do Windows.
- **Barra de título:** `DwmSetWindowAttribute` com o atributo 20 (modo escuro imersivo), em cada janela e a cada troca. Em Windows antigo a chamada falha sem efeito.
- **Controles do Windows:** a caixa de marcar e a barra de rolagem padrão desenham em claro mesmo no escuro; ganharam estilo próprio, fino, nas cores do tema. O texto sobre o azul continua branco nos dois temas.
- **Azul da logo:** no fundo escuro o `#1F4E9C` quase some; o escuro usa `#5A86D8`. Os furos da logo mostram o fundo, então funcionam nos dois.

## 2026-12-01 — Importar transcrição pronta (Fase 5)

- **Para que serve:** reuniões gravadas por outras ferramentas (Teams, Zoom, Meet, Claude Meetings) chegam como texto. O Minuta gera o mesmo documento de desenvolvimento a partir delas, com as citações conferidas, sem Whisper e sem telas.
- **Mesma `Transcricao` do Whisper:** o leitor converte o arquivo nela, e linha do tempo, análise, conferência, perfis e cache não mudam. `Modelo` vira "importada (.vtt)" e é o que marca a origem (`Transcricao.Importada`).
- **Formatos:** `.vtt` e `.srt` por serem padrão (Teams e Zoom exportam `.vtt`); `.txt` com o tempo de cada fala, nos jeitos mais comuns de copiar uma transcrição. Hora no meio da frase não vira fala nova: só conta tempo no começo da linha, entre colchetes ou parênteses depois de um nome curto, ou depois do nome sozinho na linha.
- **Sem tempo, erro:** os tempos são a base da conferência e dos `[mm:ss]` do documento. Um `.txt` sem nenhum tempo é recusado com a dica do formato, em vez de virar um documento sem como conferir.
- **Os tempos são os do arquivo:** não são recalculados (nem quando parecem hora do relógio), para quem for conferir achar o trecho no próprio arquivo.
- **Falas não são juntadas:** juntar falas seguidas da mesma pessoa (o `.vtt` do Teams quebra frases) deixava a citação com o tempo da primeira; no teste, um trecho dito em 00:23 saiu como 00:16. A conferência já acha trechos que atravessam falas, então cada uma fica com o próprio tempo.
- **Quem falou** entra na frente da fala ("Ana: …"): em reunião, quem disse importa para decisões e próximos passos. Vem de `<v Nome>` no `.vtt` ou de "Nome:" no texto.
- **O modelo é avisado:** o prompt fala em vídeo e telas, e no primeiro teste o resumo dizia "o vídeo não mostra telas" e havia dúvidas de "em qual tela". A mensagem das transcrições diz que é uma conversa sem vídeo nem telas. Só ela muda: a dos vídeos continua igual, então a assinatura deles e as análises guardadas valem (sem subir `VersaoPrompt`).
- **Claude Meetings:** a página oficial (support.claude.com, artigo "Use Claude Meetings", consultada em 2026-12-01) fala de notas com resumo e ações, transcrição e descrições de tela na página da reunião, e de perguntar ao Claude sobre reuniões passadas num chat. Não fala de exportar nem de modelo próprio de anotações. Fica pendente ver como a transcrição sai copiada da página.

## 2026-12-01 — Console no Linux

- **Só o console:** o `Minuta.Core` e o `Minuta.Cli` já eram `net10.0`, sem API do Windows (o localizador do FFmpeg já pulava registro e winget fora do Windows). A interface é WPF, que só existe no Windows. Levá-la ao Linux seria refazer as janelas em Avalonia, com pacote externo: fica para quando alguém precisar.
- **Comando de instalação por sistema:** `winget` no Windows, `brew` no macOS, `apt` no Linux (o mais comum), com `dnf` e `pacman` na dica, já que o gerenciador muda com a distribuição.
- **Executável único `linux-x64`**, gerado do Windows mesmo. Não usa `InvariantGlobalization`: a conferência das citações tira acentos com normalização Unicode, e sem poder testar preferi não arriscar o modo invariante. Assim, o .NET usa a ICU (`libicu`), que a maioria das distribuições já traz; se faltar, o programa avisa ao abrir.
- **Não testado num Linux:** nesta máquina não há WSL nem Docker. Compila, os testes passam no Windows e o arquivo gerado é um ELF x86-64; falta rodar de verdade.

## Limites dos planos gratuitos (consultados em 2026-11-12)

| Provedor | Limite |
|---|---|
| Groq Whisper | 20 req/min, 2.000 req/dia, 2 h de áudio por hora, 8 h por dia (fontes secundárias; conferir em console.groq.com/settings/limits) |
| OpenRouter `:free` | 20 req/min; 50 req/dia com menos de US$ 10 em créditos já comprados, 1.000/dia com pelo menos US$ 10 |
