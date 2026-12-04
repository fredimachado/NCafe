# Como o quadro do Barista se mantém certo

::: tip Em resumo
A página Barista fica sabendo das comandas por dois caminhos. Um é uma lista que ela lê com `GET /orders`. O outro são
mensagens ao vivo que o servidor envia para ela. Qualquer um dos dois pode chegar atrasado, e eles podem chegar em
qualquer ordem. Esta página explica as poucas regras que o quadro usa para juntar os dois, um passo pequeno de cada
vez.
:::

## O problema em palavras simples {#the-problem-in-plain-words}

Imagine a bancada do barista. Uma impressora no escritório imprime a lista de pedidos abertos a cada poucos segundos,
mas a impressora anda um pouco atrasada. Ao mesmo tempo, um ajudante grita cada pedido novo assim que ele chega. Às
vezes o grito vem antes da impressão, às vezes depois.

Um barista que confiasse só na impressão ignoraria um pedido gritado até a próxima impressão. Um barista que confiasse
só nos gritos nunca perceberia um que deixou passar. Então um bom barista mantém um caderninho. Ele anota o que ouviu e
o que fez, e confere cada nova impressão com ele.

A página Barista faz exatamente isso. O caderninho se chama **ledger** (livro de registros).

### Por que a lista e as mensagens discordam {#why-the-list-and-the-messages-disagree}

Três coisas no NCafe tornam isso necessário.

1. **A lista fica atrasada.** `GET /orders` lê o [modelo de leitura](/pt-BR/concepts/projections) do Barista, uma
   cópia das comandas abertas no [Redis](https://redis.io/), um banco de dados rápido em memória, na chave
   `barista:baristaOrder`. Um programa em segundo plano, o `barista-worker`, a atualiza depois que cada evento é
   gravado. Por um instante depois de qualquer mudança, a lista fica para trás.
2. **Mensagens e GETs disputam corrida.** O servidor envia uma mensagem no instante em que grava uma mudança. Um GET
   pode estar a caminho ao mesmo tempo. Qualquer um dos dois pode chegar primeiro à página.
3. **Duas cópias, muitas abas.** A API do Barista roda como [duas cópias](/pt-BR/services/barista/replicas). Cada GET
   pode chegar a qualquer uma delas. As duas leem o mesmo Redis, mas dois GETs com um instante de diferença podem ler
   antes e depois da mesma atualização. Várias abas do Barista também podem clicar em Start e Complete na mesma
   comanda.

Se a página mostrasse só a lista mais nova, uma comanda que acabou de chegar sumiria por alguns segundos, e uma comanda
que você acabou de concluir voltaria a aparecer. Se mostrasse só as mensagens, uma única mensagem perdida deixaria o
quadro errado para sempre.

## Uma lista mais um caderninho {#a-list-plus-a-notepad}

```mermaid
flowchart LR
  G["GET /orders"] --> L["Lista buscada"]
  H["Mensagens ao vivo"] --> N["Ledger"]
  W["Seus Start e Complete"] --> N
  L --> O["openOrders"]
  N --> O
  O --> T["Comandas na tela"]
```

A página guarda tudo em uma entrada do cache do
[TanStack Query](https://tanstack.com/query/latest/docs/framework/react/overview), o armazenamento de dados do servidor
no lado do navegador. A entrada tem quatro partes:

| Parte | O que guarda |
|---|---|
| `fetched` | A lista do GET enviado por último que voltou |
| `listed` | A cópia mais nova de cada comanda que algum GET mostrou |
| `ledger` | O que esta página aprendeu sozinha, pelas mensagens e pelos próprios cliques |
| `gets` | O log de GETs: quais GETs a página enviou e o mais novo que falhou |

Uma função chamada `openOrders` junta tudo nas comandas que você vê. Tudo isso fica em
[`orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/orders.ts).

## Versões, em poucas palavras {#versions-briefly}

O Barista guarda cada comanda como um **stream**, uma lista de eventos no KurrentDB, o event store. Cada comanda tem uma
`version`, a posição do último evento no seu stream. Uma versão maior quer dizer uma cópia mais nova da mesma comanda.

- **Start** grava um evento e responde com a nova versão.
- **Complete** grava um evento, `OrderPrepared`, então a conclusão fica na versão enviada mais um.
- Um **remake** reabre a comanda em uma versão maior e aumenta o número `remake` dela.

A página compara versões o tempo todo. [Versões e conflitos](/pt-BR/concepts/concurrency) explica as versões em geral.

## O ledger {#the-ledger}

O ledger tem um contador chamado `clock`. Cada mudança no ledger soma um a ele. Ele não é uma hora do dia. Ele só diz
qual mudança veio primeiro.

| Parte do ledger | O que lembra | Quem preenche |
|---|---|---|
| `announced` | A cópia mais nova de cada comanda que o servidor enviou, e o clock de quando ela chegou | As mensagens `ReceiveOrder` e `OrderStarted` |
| `started` | Os inícios que esta página viu confirmados | O seu **Start** |
| `completed` | Para cada comanda, a maior versão que uma conclusão gravou | O seu **Complete** e as mensagens `OrderCompleted` |
| `canceled` | As comandas que o servidor disse que foram canceladas. Isso é definitivo | As mensagens `OrderCanceled` |
| `conflicted` | As comandas cuja gravação teve um conflito de versão, com o clock e a versão enviada | O seu **Start** ou **Complete** |

Uma mensagem que a página já conhece não muda nada. Ela não mexe no cache e não mostra um toast, o pequeno aviso que
aparece em um canto da página. Por isso uma mensagem entregue duas vezes não faz mal.

## O log de GETs {#the-get-log}

Cada GET recebe um número de envio, `sent`, e lembra o clock do ledger no momento em que foi enviado, `since`. O log
guarda o maior de cada um, e o GET mais novo que falhou.

O número de envio resolve um problema. O TanStack Query pode guardar a resposta de um GET mais antigo depois da de um
mais novo. A página sempre fica com a lista que foi **enviada** por último, não com a que **chegou** por último.

O número `since` resolve outro. Ele diz à página quais mudanças do ledger a lista já poderia conhecer. Uma mensagem que
chegou depois que um GET foi enviado é mais nova que a lista desse GET.

::: details Para ir mais fundo: o número do primeiro GET
O primeiro de todos os GETs, enviado enquanto o cache está vazio, recebe o número 1 e não é escrito no log. Escrevê-lo
terminaria o estado de carregamento da consulta cedo demais. Todo GET depois dele é escrito no log antes de ser enviado
e recebe o número 2 ou mais. Um segundo "primeiro" GET só pode ser enviado depois que o primeiro foi cancelado, então
dois GETs com o número 1 nunca podem ser guardados juntos. O log fica com a entrada do cache, então uma página reaberta
ou um hot reload vê todos os GETs enviados antes. Um hot reload é o servidor de desenvolvimento trocando o código
alterado sem recarregar a página inteira.
:::

## Como o quadro é desenhado {#how-the-board-is-drawn}

`openOrders` monta o quadro em passos pequenos.

1. Começa com a lista enviada por último. Para cada comanda nela, usa a cópia mais nova que algum GET mostrou.
2. Adiciona uma comanda que o servidor enviou e que falta nessa lista, mas só se o envio veio depois de a lista ser
   enviada e nenhum GET mostrou essa versão ou uma mais nova.
3. Se uma cópia enviada pelo servidor ou um início confirmado é mais novo que uma comanda no quadro, mostra a cópia mais
   nova. Um início nunca adiciona uma comanda sozinho.
4. Remove toda comanda cuja versão é igual ou menor que a da sua conclusão.
5. Remove toda comanda cancelada.
6. Remove uma comanda escondida por um conflito de versão, até chegar uma lista enviada depois do conflito.
7. Ordena o resto pelo momento em que o pedido foi feito, do mais antigo para o mais novo.

O quadro também esconde uma comanda enquanto o seu próprio **Complete** para ela está em andamento.

## Corrida 1: um pedido novo chega durante um GET lento {#race-1-a-new-order-arrives-during-a-slow-get}

O pedido do Ben chega por mensagem enquanto um GET está a caminho. O GET leu o modelo de leitura antes de ele ter o Ben.

```mermaid
sequenceDiagram
  participant P as Página Barista
  participant A as API do Barista
  participant H as Hub
  P->>A: GET /orders, enviado no clock 0
  H-->>P: ReceiveOrder Ben, clock do ledger 1
  A-->>P: lista sem o Ben
  Note over P: o Ben veio depois que este GET foi enviado, então o Ben fica
  P->>A: próximo GET, enviado no clock 1
  A-->>P: lista com o Ben
  Note over P: agora a própria lista mostra o Ben
```

A regra do passo 2 mantém o Ben no quadro. O envio do Ben tem clock 1, que é depois do `since` 0 da lista, então a
lista não tinha como saber dele.

::: details Para ir mais fundo: quando um GET mais novo ainda não tem a comanda
Suponha que o próximo GET seja enviado depois do envio do servidor, e o modelo de leitura ainda esteja atrasado, então
ele também não tem o Ben. Agora o envio não é mais novo que a lista, e o passo 2 deixa o Ben de fora. A página acredita
na lista mais nova. O Ben volta com o primeiro GET enviado depois que o modelo de leitura se atualizou. Esse GET sai
dentro de um intervalo de 10 segundos, mais o tempo de qualquer GET que já estava em andamento naquele tick.
:::

## Corrida 2: você conclui uma comanda e depois chega uma lista mais antiga {#race-2-you-complete-a-ticket-then-an-older-list-arrives}

A comanda da Ana está na versão 4. Você clica em **Complete** enquanto a conexão está voltando, e o recarregamento
depois da reconexão lê o modelo de leitura antes de ele ver a sua conclusão.

```mermaid
sequenceDiagram
  participant P as Página Barista
  participant A as API do Barista
  P->>A: POST /orders/prepared, Ana na versão 4
  Note over P: Ana escondida enquanto o Complete está em andamento
  P->>A: GET /orders depois da reconexão
  A-->>P: 201 Created
  Note over P: o ledger marcou Ana concluída até a 5
  A-->>P: a lista ainda tem a Ana na versão 4
  Note over P: 4 é menor ou igual a 5, a Ana continua escondida
```

O toast diz "Ana's order is ready". A lista antiga não consegue trazer a Ana de volta, porque o passo 4 remove toda
cópia igual ou menor que a da conclusão. Se a Ana for refeita depois, o remake tem uma versão maior e aparece de novo.

## Corrida 3: duas abas e um clique desatualizado {#race-3-two-tabs-and-one-stale-click}

Duas abas do Barista mostram a Ana na versão 4. A aba B inicia a comanda dela, o que a leva para a versão 5. A aba A
deveria saber disso por uma mensagem `OrderStarted`, mas essa mensagem nunca chegou. Isso pode acontecer. Se o servidor
não consegue enviá-la, ele registra a falha no log e mesmo assim responde à aba B.

```mermaid
sequenceDiagram
  participant TA as Aba A
  participant TB as Aba B
  participant A as API do Barista
  TB->>A: POST /orders/started, Ana na versão 4
  A-->>TB: 202, versão 5
  TA->>A: POST /orders/prepared, Ana na versão 4
  A-->>TA: 409 conflito de versão
  Note over TA: esconde a Ana na versão 4 ou menor
  TA->>A: um recarregamento, GET /orders
  A-->>TA: Ana na versão 5, iniciada
  Note over TA: a Ana volta, marcada como Preparing
```

A aba A nunca envia o Complete de novo sozinha. O barista vê a Ana como **Preparing** e pode clicar em **Complete** de
novo, agora com a versão 5.

## Quando uma gravação é recusada {#when-a-write-is-refused}

Os passos por trás da Corrida 3, um de cada vez:

1. Um **Start** ou **Complete** recebe HTTP 409 com o tipo de problema `/problems/version-conflict`.
2. O ledger registra o conflito, com o clock atual e a versão que a página enviou.
3. A página esconde as cópias daquela comanda iguais ou menores que essa versão. Uma cópia mais nova que ela já tem
   continua, por exemplo um remake, ou um início que outra aba anunciou.
4. Um toast diz "Ana's order was changed elsewhere" com "Reloading the orders.".
5. Assim que nenhum GET está rodando, a página envia um recarregamento. Um GET que já está em andamento não é
   cancelado. Ele termina, e o recarregamento vem depois.
6. Quando chega uma lista enviada depois do conflito, a comanda deixa de ser escondida e essa lista decide.

A página envia um recarregamento automático por conflito. Se ele falhar, o próximo tick de 10 segundos ou o botão
**Retry** assume. Enquanto o recarregamento não pode rodar, por exemplo enquanto a rede está fora, um alerta diz
**Orders may be out of date** com "An order was changed elsewhere.".

::: details Para ir mais fundo: por que o recarregamento é ligado a um clock
O efeito que envia o recarregamento observa o clock do conflito mais novo que ainda está esperando, e não uma flag de
sim ou não. A resposta de um recarregamento e um conflito novo podem cair na mesma atualização da tela. Uma flag
continuaria "sim" durante os dois e perderia o segundo recarregamento. O clock muda, então o segundo conflito ganha o
seu próprio recarregamento.

O log de GETs também registra o clock que cada GET cobre. Um recarregamento que foi enviado, mesmo um que falhou, conta
como o recarregamento daquele conflito. Por isso reabrir a página não envia um segundo.
:::

## Quando o seu próprio Complete falha por outro motivo {#when-your-own-complete-fails-for-another-reason}

Se o **Complete** falha sem um conflito, a comanda volta e um toast diz "Could not complete Ana's order" com o motivo
dado pelo servidor. Se a página tem uma cópia enviada pelo servidor dessa comanda, ela também dá um clock novo a essa
cópia. Assim, uma lista enviada antes da falha não consegue esconder a comanda. Isso só vale para uma cópia enviada do
mesmo preparo. Uma cópia enviada mais nova, como um remake, mantém o clock com que chegou.

## Mensagens ao vivo {#live-messages}

O servidor envia quatro tipos de mensagem para todas as abas do Barista abertas. Elas passam pelo Redis entre as duas
cópias do Barista, então uma aba conectada a qualquer uma das cópias recebe todas.

| Mensagem | Traz | O que a página faz | Toast |
|---|---|---|---|
| `ReceiveOrder` | A comanda inteira | Registra em `announced`, a não ser que a comanda esteja cancelada, já concluída naquela versão, ou que a página tenha essa versão ou uma mais nova | "New order · Ana" ou "Remake · Ana", só se a página não tinha nenhuma cópia naquele remake ou em um posterior |
| `OrderStarted` | A comanda inteira, na versão do início | Registra em `announced` | Nenhum. O selo **Preparing** é a novidade |
| `OrderCompleted` | `{id, version}` | Registra a conclusão | Nenhum. A comanda saindo é a novidade |
| `OrderCanceled` | `{id}` | Registra o cancelamento | "Ana's order was canceled" com "Stop preparing it.", se a comanda estava na tela |

`ReceiveOrder` cobre um pedido novo, uma comanda reaberta depois de um remake e a repetição de qualquer um dos dois. A
mensagem chama o cliente de `customer` e os itens de `orderItems`. A página renomeia os campos para bater com a lista.

A página confere cada mensagem com o [Zod](https://zod.dev/) e ignora uma com o formato errado.

## Ticks de reconciliação {#reconcile-ticks}

Mensagens podem se perder, por exemplo enquanto a conexão está fora. Por isso a página também recarrega a lista em um
temporizador. Isso se chama **reconcile** (reconciliação).

- A cada 10 segundos, enquanto a aba está visível, a página pede a lista de novo.
- Se um GET já está rodando em um tick, o tick se junta a ele. Ele não o cancela nem envia um segundo.
- Uma aba escondida pula ticks. Quando você a mostra de novo, ela envia um GET.
- Depois de uma reconexão, ou de um restart depois que a conexão fechou, a página envia um GET novo, mesmo em uma aba
  escondida.
- Um GET que falhou não é tentado de novo na hora. O próximo tick é a nova tentativa.

Enquanto os GETs falham, um alerta diz **Could not load orders** com o erro e um botão **Retry**. As comandas que já
estão na tela continuam. As mensagens ao vivo não apagam o alerta. O próximo GET bem-sucedido apaga.

::: details Para ir mais fundo: por que a página roda o seu próprio temporizador
O TanStack Query tem um `refetchInterval` embutido, mas ele reinicia o temporizador toda vez que o cache muda. Nesta
página, cada mensagem ao vivo e cada clique escrevem no cache. Um quadro movimentado ficaria empurrando o
recarregamento para depois e talvez nunca recarregasse. Por isso a página roda um `setInterval` simples de 10 segundos
e chama `refetch` com `cancelRefetch: false`, que se junta a um GET em andamento. Ela consulta o `focusManager` do
TanStack para pular ticks enquanto a aba está escondida.

Em uma reconexão, a página primeiro cancela qualquer GET em andamento, porque esse GET foi enviado antes de a conexão
voltar e pode não ter o que aconteceu nesse meio-tempo. Depois ela marca a lista como desatualizada, o que envia um GET
novo.
:::

## A conexão ao vivo {#the-live-connection}

A página se conecta com o cliente JavaScript do
[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction), a biblioteca da Microsoft para mensagens do
servidor para o navegador. A conexão usa um
[WebSocket](https://developer.mozilla.org/en-US/docs/Web/API/WebSockets_API), uma conexão que fica aberta para que o
servidor possa enviar a qualquer momento. O código está em
[`use-order-hub.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/use-order-hub.ts).

| Configuração | Valor | Por quê |
|---|---|---|
| Endereço | `{baristaBaseAddress}/orderHub`, ou seja, `/barista/orderHub` no gateway | O gateway o repassa para uma cópia do Barista |
| `skipNegotiation` | `true` | Normalmente o SignalR primeiro envia uma requisição "negotiate" e depois abre a conexão. Com duas cópias, essas duas requisições poderiam chegar a cópias diferentes. Pular essa etapa deixa tudo em uma requisição só |
| `transport` | Só WebSockets | Pular o negotiate exige isso |
| `withCredentials` | `false` | O NCafe não tem login, então a conexão não precisa de cookies |
| Reconexão automática | O padrão do SignalR | Tenta de novo depois de 0, 2, 10 e 30 segundos e depois desiste |
| Restart depois de fechar | A cada 5 segundos | Continua tentando depois que a reconexão automática desiste, até você sair da página |

A pílula no cabeçalho da página acompanha a conexão:

```mermaid
stateDiagram-v2
  [*] --> Connecting
  Connecting --> Live: o start dá certo
  Connecting --> Offline: o start falha
  Live --> Reconnecting: a conexão cai
  Reconnecting --> Live: reconectou, recarrega
  Reconnecting --> Offline: 4 tentativas falharam
  Offline --> Live: o start dá certo após 5 s
  Offline --> Offline: o start falha, espera 5 s
```

A primeira conexão bem-sucedida não recarrega a lista, porque o primeiro GET da página já cobre isso. Toda reconexão ou
restart depois disso recarrega, porque mensagens podem ter se perdido enquanto a conexão estava fora.

::: details Para ir mais fundo: pequenos detalhes no código da conexão
- O [StrictMode](https://react.dev/reference/react/StrictMode) do React roda os efeitos duas vezes em desenvolvimento. A
  página adia o primeiro start por um instante, então a primeira execução é desfeita antes de conectar.
- Um start que falhou e um fechamento podem pedir um restart ao mesmo tempo. A página mantém só um restart esperando.
- Sair da página para a conexão e cancela qualquer restart que esteja esperando.
:::

## Por quanto tempo a página lembra {#how-long-the-page-remembers}

O ledger, o log de GETs e as listas ficam em uma única entrada do cache. O TanStack Query descarta uma entrada 5 minutos
depois que nenhuma página a usa, e recarregar o navegador apaga tudo. Então, se você sair do Barista e voltar dentro de
5 minutos, a página ainda sabe o que você concluiu, ainda mostra um alerta de carregamento que estava na tela e não
reenvia o recarregamento de um conflito.

## Testes {#tests}

O quadro é a parte da Web UI com mais testes.
[`barista-page.test.tsx`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/barista-page.test.tsx)
controla a página de verdade com um servidor falso e um hub falso, incluindo cada corrida desta página.
[`orders.test.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/orders.test.ts)
testa as funções do ledger diretamente. Vários desses testes repetem um conjunto de eventos, como um envio do servidor,
um início, uma conclusão e dois GETs, em todas as ordens possíveis e conferem o quadro a cada vez.

<div class="deeper">

**Para ir mais fundo:** [A Web UI](/pt-BR/services/web-ui/) trata das outras páginas. [Barista](/pt-BR/services/barista/)
e [Duas instâncias do Barista](/pt-BR/services/barista/replicas) explicam o lado do servidor dessas mensagens.
[Atualizações ao vivo](/pt-BR/concepts/real-time) explica o SignalR desde o começo.

</div>

## Saiba mais {#learn-more}

- Microsoft, [ASP.NET Core SignalR JavaScript client](https://learn.microsoft.com/aspnet/core/signalr/javascript-client)
- TanStack Query, [Important defaults](https://tanstack.com/query/latest/docs/framework/react/guides/important-defaults)
- Wikipedia, [Eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency)
- MDN, [The WebSocket API](https://developer.mozilla.org/en-US/docs/Web/API/WebSockets_API)
