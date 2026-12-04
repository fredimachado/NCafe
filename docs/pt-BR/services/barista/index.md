# Barista

::: tip Em resumo
O Barista é a cozinha do café. Ele transforma cada pedido que vem do Cashier em uma comanda, deixa o barista iniciar e
concluir essa comanda e envia cada mudança para todas as telas do Barista abertas ao mesmo tempo. Ele também informa o
andamento ao Cashier. Esta página acompanha uma comanda desde o momento em que ela chega até o momento em que sai do
quadro.
:::

## A ideia da comanda {#the-ticket-idea}

Em um café de verdade, o caixa anota o pedido em uma comanda e pendura no trilho. O barista não se importa com o preço
nem com o pagamento. Uma comanda só precisa de um nome para chamar e das bebidas a preparar. Quando a bebida fica
pronta, a comanda sai do trilho.

O Barista funciona do mesmo jeito. O registro que ele guarda de um pedido é um `BaristaOrder`, um **agregado**, ou seja,
um pequeno conjunto de dados que muda como uma unidade ([Martin Fowler](https://martinfowler.com/bliki/DDD_Aggregate.html)).
Ele guarda o nome do cliente, os itens e se a comanda foi iniciada, concluída ou cancelada. Ele não sabe nada de
dinheiro.

O Barista grava cada mudança como um **evento** no [KurrentDB](https://www.kurrent.io/), o event store, em uma lista de
eventos por comanda chamada **stream**. O stream de uma comanda é `baristaOrder-{id}`, com o id do pedido escrito em 32
dígitos hexadecimais. Isso é [event sourcing](/pt-BR/concepts/event-sourcing).

Duas coisas mudam uma comanda:

- **Mensagens do Cashier.** Um pedido feito, um cancelamento e um pedido para refazer chegam pelo
  [RabbitMQ](/pt-BR/concepts/messaging), o message broker. Nenhuma tela consegue criar ou cancelar uma comanda.
- **Os cliques do barista.** **Start** e **Complete** na página Barista chamam a API do Barista por HTTP.

| Projeto | O que faz |
|---|---|
| [`NCafe.Barista.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain) | As regras. O `BaristaOrder`, seus seis eventos, os cinco comandos, a consulta do quadro, o modelo de leitura e o mapeador do outbox. |
| [`NCafe.Barista.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Api) | A API HTTP, o consumidor das mensagens do Cashier e o hub do SignalR, a conexão ao vivo que envia as mudanças para as telas. Roda como duas cópias. |
| [`NCafe.Barista.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Worker) | `barista-worker`. Monta a lista do quadro no Redis e publica mensagens de andamento para o Cashier. |
| [`NCafe.Shared`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared) | Os registros que o hub envia para as telas. |

## A vida de uma comanda {#the-life-of-a-ticket}

```mermaid
stateDiagram-v2
  state "Aguardando" as Waiting
  state "Iniciada" as Started
  state "Concluída" as Completed
  state "Cancelada" as Canceled
  state "Cancelada antes de ser feita" as Early
  [*] --> Waiting: pedido feito
  [*] --> Early: o cancelamento chega antes
  Waiting --> Started: Start
  Waiting --> Completed: Complete
  Started --> Completed: Complete
  Waiting --> Canceled: cancelamento
  Started --> Canceled: cancelamento
  Completed --> Canceled: cancelamento
  Completed --> Waiting: refazer
  Canceled --> [*]
  Early --> [*]
```

| Estado | O que significa | Aparece no quadro? |
|---|---|---|
| Aguardando | O Barista tem o pedido. Ninguém começou a prepará-lo. | Sim, com um botão **Start** e um **Complete** |
| Iniciada | Um barista clicou em **Start**. | Sim, com um selo **Preparing** e só o **Complete** |
| Concluída | Um barista clicou em **Complete**. | Não |
| Cancelada | O caixa cancelou o pedido. Uma bebida concluída que é cancelada vira uma **perda** (write-off): foi feita e vai para o lixo. | Não |
| Cancelada antes de ser feita | O cancelamento chegou ao Barista antes do pedido. | Não, nunca houve uma comanda para mostrar |

Refazer reabre uma comanda concluída. Ela volta para Aguardando com um **número de remake**, 1 no primeiro remake, 2 no
segundo, e o quadro mostra um selo **Remake** (**Remake 2** no segundo). No código, uma comanda está **aberta**
enquanto foi feita e não está nem concluída nem cancelada (`IsOpen` em
[`BaristaOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Entities/BaristaOrder.cs)).

Concluir não exige iniciar antes. Um barista pode clicar em **Complete** em uma comanda que está aguardando.

## Recebendo pedidos do Cashier {#receiving-orders-from-cashier}

O worker do Cashier publica três mensagens na **exchange** `cashier` do RabbitMQ, o ponto de entrada com nome para o
qual os publicadores enviam. Cada uma vai para a sua própria **fila**, uma fila de espera de mensagens que o RabbitMQ
guarda até um consumidor pegá-las. As filas do Barista têm o nome da mensagem:

| Mensagem | Fila |
|---|---|
| `OrderPlacedMessage` | `barista-service.cashier.order_placed_message` |
| `OrderCanceledMessage` | `barista-service.cashier.order_canceled_message` |
| `OrderRemakeRequestedMessage` | `barista-service.cashier.order_remake_requested_message` |

Um serviço em segundo plano na API do Barista pega uma mensagem de cada vez de cada fila e chama o
[`CashierMessagesSubscriber`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Messaging/CashierMessagesSubscriber.cs).
O subscriber executa um comando e depois avisa as telas sobre o que mudou. Só quando o handler termina o consumidor
diz ao RabbitMQ que terminou com a mensagem.

O RabbitMQ pode entregar a mesma mensagem duas vezes, por exemplo depois de uma queda. As três mensagens também
viajam em três filas separadas, então um cancelamento pode passar na frente do pedido que ele cancela. Por isso todo
handler é **idempotente**: tratar uma mensagem duas vezes tem o mesmo efeito que tratá-la uma vez.

<div class="deeper">

**Para ir mais fundo:** [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que as mensagens se
repetem e como os handlers lidam com isso.

</div>

### Um pedido é feito {#an-order-is-placed}

1. O `PlaceOrderHandler` cria um novo `BaristaOrder` a partir da mensagem, o que gera `OrderPlaced`. O horário do
   pedido vem do relógio do próprio Barista, o momento em que o Barista registrou a comanda. O quadro ordena por esse
   horário.
2. Ele salva a comanda como um stream novo. O KurrentDB recusa o salvamento se o stream já existe.
3. O subscriber envia `ReceiveOrder` para todas as telas do Barista, com a comanda na versão 0.

::: details Para ir mais fundo: o mesmo pedido chega duas vezes
A segunda entrega tenta criar o stream de novo, e o KurrentDB recusa porque ele já existe. O handler então carrega a
comanda como ela está gravada agora.

- Se a comanda ainda está aberta, o handler não grava nada e a devolve. O subscriber envia `ReceiveOrder` de novo, com
  a versão, o número de remake e o horário de início atuais. Uma tela que perdeu o primeiro aviso recebe agora.
- Se a comanda está concluída ou cancelada, ou se o stream foi iniciado por um cancelamento antecipado, o handler
  devolve `Ignored` e nenhuma tela fica sabendo de nada.

O nome do cliente, os itens e o horário do pedido gravados sempre valem mais que a mensagem repetida. O código está em
[`PlaceOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Commands/PlaceOrder.cs).
:::

### Um pedido é cancelado {#an-order-is-canceled}

O `CancelOrderHandler` carrega a comanda e registra o cancelamento com o horário que o Cashier enviou. Há quatro
situações possíveis:

| Situação | O que o Barista grava | O que as telas recebem |
|---|---|---|
| A comanda está aberta ou concluída | `OrderCanceled` | `OrderCanceled` |
| A comanda foi feita e já está cancelada | Nada | `OrderCanceled` de novo |
| O Barista nunca viu o pedido | `OrderCanceledBeforePlaced`, que inicia o stream | Nada, porque nenhuma tela conhece o pedido |
| O Barista só viu um cancelamento anterior | Nada | Nada |

A segunda linha parece estranha, mas é de propósito. O comentário no subscriber diz "A retry must broadcast again if
the first send failed after saving the cancel." (uma nova tentativa precisa avisar de novo se o primeiro envio falhou
depois de o cancelamento ser salvo).

A página Barista mostra "Sam's order was canceled" com "Stop preparing it." e tira a comanda.

::: details Para ir mais fundo: um cancelamento que passa na frente do pedido
Se o cancelamento chega primeiro, o Barista inicia o stream com `OrderCanceledBeforePlaced`. Quando o pedido chega
depois, ele tenta criar um stream que já existe, encontra uma comanda que nunca foi feita e é ignorado. O estado final
é o mesmo, qualquer que seja a mensagem que chega primeiro e quantas vezes cada uma é entregue. Os testes em
[`CancelOrderTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain.Tests/Commands/CancelOrderTests.cs)
testam ordens como "PX", "XP" e "XPXP", em que P é um pedido e X um cancelamento.
:::

::: details Para ir mais fundo: duas gravações no mesmo instante
Um cancelamento não traz versão de nenhuma tela, então o handler carrega a comanda na versão que ela tiver agora. Um
barista pode concluir a comanda entre esse carregamento e o salvamento. O KurrentDB então recusa o salvamento, porque
o stream avançou. O handler recarrega e tenta de novo, até três vezes no total. Se o terceiro salvamento também falhar,
o erro vai para o consumidor, que tenta a mensagem inteira de novo.
:::

### Um pedido para refazer {#a-remake-is-requested}

O caixa pode pedir que uma bebida concluída seja feita de novo. O Cashier envia `OrderRemakeRequestedMessage` com o
próximo número de remake.

1. O `RemakeOrderHandler` carrega a comanda.
2. `RequestRemake` gera `OrderRemakeRequested`. A comanda fica aberta de novo, nem iniciada nem concluída, com o novo
   número de remake. O horário do pedido continua o mesmo.
3. O subscriber envia `ReceiveOrder` com a comanda reaberta. O quadro a mostra com o selo **Remake** e o toast
   "Remake · Sam". Um toast é um pequeno aviso que aparece em um canto da página e some.

::: details Para ir mais fundo: remakes repetidos, antigos e cancelados
`RequestRemake` não grava nada quando:

- a comanda está cancelada. Um cancelamento é definitivo, e a bebida continua contada como perda.
- o número de remake é igual ou menor que o que a comanda já tem. Isso é uma entrega repetida, ou um remake mais
  antigo que um mais novo substituiu.

Se depois disso a comanda ainda está aberta, o handler a devolve como está, e o subscriber avisa sobre ela de novo. Se
está fechada, nada é avisado. Como no cancelamento, o remake carrega a versão mais recente e tenta de novo um
salvamento recusado até três vezes.

Um remake de um pedido que o Barista nunca viu é um erro que não se resolve sozinho, então a mensagem vai direto para a
fila de dead letters. O mesmo acontece com uma mensagem de remake sem `Remake`, porque o campo é obrigatório quando a
mensagem é lida.

A regra só compara números. Ela não verifica se a comanda está concluída. O Cashier só pede para refazer um pedido
concluído, então na prática a comanda está concluída.
:::

::: details Para ir mais fundo: quando um handler falha
O consumidor dá a cada mensagem até quatro tentativas, esperando 200, 400 e 800 ms entre elas. Uma mensagem que ele não
consegue ler, ou um erro do handler que uma nova tentativa não resolve, vai na hora para a fila de dead letters da
fila. Um pedido com defeito é um exemplo, como uma lista de itens vazia ou uma quantidade zero. A fila de dead letters
de cada fila tem o mesmo nome com `.dead-letter` no final. O código está em
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
:::

<div class="deeper">

**Para ir mais fundo:** [Mensagens em dead letter](/pt-BR/operations/dead-letters) explica como inspecioná-las e
reenviá-las. [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) e
[Remake](/pt-BR/services/cashier/remake) mostram o lado do Cashier.

</div>

## Start e Complete {#start-and-complete}

O barista clica em **Start** ou **Complete** em uma comanda. A página envia o id do pedido e a **versão** da comanda, o
número do último evento no stream da comanda:

```json
{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 0 }
```

**Start** vai para `POST /barista/orders/started`, e **Complete** para `POST /barista/orders/prepared`. O handler
carrega a comanda exatamente nessa versão. Se o stream avançou, outra tela mudou a comanda antes, e o Barista responde
com o [código de status HTTP](/pt-BR/concepts/http-apis) `409 Conflict` e o tipo de problema
`/problems/version-conflict`, um rótulo curto no corpo do erro que diz qual é o tipo de erro. A página mostra "Sam's
order was changed elsewhere" com "Reloading the orders." Essa verificação é a
[concorrência otimista](/pt-BR/concepts/concurrency).

| Clique | Estado da comanda | O Barista grava | Resposta HTTP | As telas recebem |
|---|---|---|---|---|
| Start | Aguardando | `OrderPreparationStarted` | `202 Accepted` com a nova versão, como `{"version":1}` | `OrderStarted` |
| Start | Iniciada | Nada | `202`, a versão que você enviou | Nada |
| Start | Concluída | Nada | `409`, "Cannot start preparing order '...' when it is completed." | Nada |
| Complete | Aguardando ou Iniciada | `OrderPrepared` | `201 Created`, corpo vazio | `OrderCompleted` |
| Complete | Concluída | Nada | `201` | Nada |
| Start ou Complete | Cancelada | Nada | `409`, "Order '...' was canceled." | Nada |

A versão da resposta do Start é a que a página envia com o Complete. Tanto `OrderPreparationStarted` quanto
`OrderPrepared` levam o número de remake da comanda.

Depois de uma gravação bem-sucedida, o `BoardAnnouncer` avisa as telas. Ele só envia quando um evento foi gravado,
então um clique repetido não gera aviso. Se o envio falha, ele registra um Warning no log e mesmo assim responde com
sucesso, porque a gravação está feita. O comentário dele diz "Screens that miss its broadcast catch up on their next
GET." (as telas que perdem o aviso se atualizam no próximo GET).

## O que todas as telas recebem {#what-every-screen-hears}

A API do Barista envia quatro mensagens para todas as telas conectadas pelo [SignalR](/pt-BR/concepts/real-time), uma
biblioteca que mantém uma conexão aberta para que o servidor possa enviar dados:

| Método do hub | Conteúdo | Quando |
|---|---|---|
| `ReceiveOrder` | A comanda: `id`, `orderItems`, `customer`, `orderPlacedAt`, `version`, `remake`, `preparationStartedAt` | Feita, reaberta por um remake, ou entregue de novo enquanto aberta |
| `OrderStarted` | O mesmo formato de comanda | Um Start gravou um evento |
| `OrderCompleted` | `id`, `version` | Um Complete gravou um evento |
| `OrderCanceled` | `id` | Uma comanda feita foi cancelada, agora ou antes |

As telas podem estar conectadas a qualquer uma das cópias do Barista. Um **backplane** no Redis passa cada mensagem
para as duas, então todas as abas recebem.

<div class="deeper">

**Para ir mais fundo:** [Atualizações ao vivo](/pt-BR/concepts/real-time) explica hubs, WebSockets e o backplane.
[Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board) mostra como a página junta as
mensagens recebidas com os seus próprios recarregamentos.

</div>

## A lista do quadro: `barista:baristaOrder` {#the-board-s-list-barista-baristaorder}

Quando uma página abre ou recarrega, ela pede `GET /barista/orders`. Essa resposta vem de uma cópia preparada das
comandas no [Redis](https://redis.io/), um banco de dados rápido em memória. A cópia é um **modelo de leitura**, e o
`barista-worker` a mantém atualizada com uma **projeção**, o código que lê cada evento gravado e atualiza a cópia.

O worker acompanha `$ce-baristaOrder`, um stream que o KurrentDB preenche com os eventos de todas as comandas. O
`BaristaOrderProjectionService` mapeia cada evento:

| Evento | Mudança no modelo de leitura |
|---|---|
| `OrderPlaced` | Adiciona a comanda: nome do cliente, horário do pedido e itens com nome e quantidade |
| `OrderPreparationStarted` | Preenche `preparationStartedAt` |
| `OrderPrepared` | Preenche `isCompleted` e `orderPreparedAt` |
| `OrderCanceled` | Preenche `isCanceled` e `canceledAt` |
| `OrderRemakeRequested` | Preenche `remake` e limpa `isCompleted`, `preparationStartedAt` e `orderPreparedAt` |
| `OrderCanceledBeforePlaced` | Nada. O worker o ignora, então nenhuma linha é criada. |

A projeção também guarda a `version` de cada comanda, o número do último evento que ela aplicou. O comentário dela
explica por que `OrderPreparationStarted` precisa de um handler. Sem ele, a versão no modelo de leitura ficaria para
trás depois de um Start, então todo recarregamento traria uma versão antiga e o Complete responderia 409.

Todas as comandas ficam em um único hash do Redis, `barista:baristaOrder`, com um campo por id de pedido e um campo
`$checkpoint` que registra até onde o worker já leu. `GET /orders` devolve as comandas que não estão nem concluídas nem
canceladas, do pedido mais antigo para o mais novo.

<div class="deeper">

**Para ir mais fundo:** [Projeções e modelos de leitura](/pt-BR/concepts/projections) explica os checkpoints. O código
está em
[`BaristaOrderProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Worker/Projections/BaristaOrderProjectionService.cs).

</div>

## Avisando o Cashier: o mapeador do outbox {#telling-cashier-the-outbox-mapper}

O Cashier mostra cada pedido como Preparing e depois como Completed, então ele precisa saber dos Starts e Completes. A
API do Barista nunca publica. O `barista-worker` roda um **relay do outbox** que lê os eventos gravados e publica uma
mensagem para cada um que importa para o Cashier. Se o RabbitMQ está fora do ar, os eventos esperam no KurrentDB. Esse
é o [padrão outbox](/pt-BR/concepts/outbox).

O `BaristaOutboxMapper` decide quais eventos viram mensagens:

| Evento | Mensagem para o Cashier | Campos |
|---|---|---|
| `OrderPreparationStarted` | `OrderPreparationStartedMessage` | `Id`, `StartedAt`, `Remake` |
| `OrderPrepared` | `OrderPreparedMessage` | `Id`, `PreparedAt`, `Remake` |
| Qualquer outro evento | Nenhuma | |

As duas vão para a exchange `barista`. O número de remake permite que o Cashier ignore um andamento atrasado de um
preparo anterior. `OrderPlaced`, `OrderCanceled` e `OrderRemakeRequested` não são enviados de volta. Eles registram
fatos que vieram do Cashier em primeiro lugar.

## Duas cópias da API {#two-copies-of-the-api}

A API do Barista roda como duas cópias que compartilham uma fila por mensagem, um modelo de leitura e um backplane.
Qualquer cópia pode pegar qualquer mensagem e qualquer clique.

<div class="deeper">

**Para ir mais fundo:** [Duas instâncias do Barista](/pt-BR/services/barista/replicas) explica como as duas cópias
dividem o trabalho com segurança.

</div>

## Testes {#tests}

| Projeto | O que verifica |
|---|---|
| [`NCafe.Barista.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain.Tests) | Todas as regras do `BaristaOrder`. Cada handler, incluindo entregas repetidas e salvamentos recusados. Pedidos, cancelamentos e remakes entregues em todas as ordens e repetidos, usando um repositório em memória. O mapeador do outbox e a consulta do quadro. |
| [`NCafe.Barista.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Api.Tests) | Start, Complete e a lista do quadro por HTTP, com seus códigos de status e corpos de erro. O `OrderHubWireTests` conecta um cliente SignalR de verdade, fixa os nomes JSON de cada mensagem do hub e verifica que um envio que falhou ainda responde com sucesso. Quando o subscriber avisa e quando fica em silêncio. `Contracts/CashierContractTests.cs` verifica as duas direções da conversa com o Cashier contra `contracts/pacts/Barista-Cashier.json` e `contracts/pacts/Cashier-Barista.json`. |
| [`NCafe.Barista.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Worker.Tests) | O worker roda a projeção e o relay em `$ce-baristaOrder` e na exchange `barista`. Os handlers da projeção para um início, um cancelamento e um remake, e que `OrderCanceledBeforePlaced` não tem nenhum. |

Os testes da API trocam o backplane do Redis por um em memória, então nenhum teste precisa de um KurrentDB, RabbitMQ
ou Redis rodando.

<div class="deeper">

**Para ir mais fundo:** [Testes de contrato](/pt-BR/concepts/contract-testing) explica os arquivos de pact.
[API e eventos do Barista](/pt-BR/reference/barista) lista cada endpoint, evento, mensagem e configuração.

</div>

## Saiba mais {#learn-more}

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- Microsoft, [Overview of ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction)
- Wikipedia, [Idempotence](https://en.wikipedia.org/wiki/Idempotence)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
