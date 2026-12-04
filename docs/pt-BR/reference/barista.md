# API e eventos do Barista

::: tip Em resumo
Esta página lista tudo o que o Barista expõe e armazena: os endpoints HTTP com exemplos de requisições e respostas, os
textos de erro, as mensagens ao vivo para o quadro, os eventos, as mensagens que ele recebe e envia, as configurações,
a chave no Redis e os estados da comanda. Use-a para consulta. As páginas do [Barista](/pt-BR/services/barista/)
explicam por que cada regra existe.
:::

## Endereços {#addresses}

O Barista tem dois programas. A **API do Barista** responde a requisições HTTP, consome as mensagens do Cashier e envia
atualizações ao vivo para o quadro. Ela roda em duas cópias, como explica
[Duas instâncias do Barista](/pt-BR/services/barista/replicas). O **worker do Barista** não tem endpoints próprios além
dos health checks. Ele preenche a lista de comandas no [Redis](https://redis.io/), um banco de dados rápido em memória,
e publica as mensagens do Barista.

| Programa | Rodando sozinho | Docker Compose |
|---|---|---|
| API do Barista | `http://localhost:5030`, uma cópia | `http://localhost:5030` e `http://localhost:5031`, uma por cópia |
| Worker do Barista | `http://localhost:5035` | nenhuma porta publicada |

O web UI não chama a API diretamente. Ele passa pelo [gateway](/pt-BR/services/gateway), o ponto de entrada único em
`http://localhost:5050`, que encaminha todo caminho que começa com `/barista` e remove esse prefixo. Assim,
`GET /barista/orders` no gateway chega a `GET /orders` numa cópia do Barista. No [Aspire](/pt-BR/run/aspire), o
painel mostra o endereço de cada programa.

No ambiente Development, a API também serve o Swagger, uma página que lista os endpoints e deixa você testá-los, em
`/swagger`.

## Endpoints {#endpoints}

Start e Complete precisam da `version` que a tela viu por último. Os nomes das propriedades JSON são camelCase, ou
seja, começam com letra minúscula, como em `orderId`.

| Endpoint | Pelo gateway | Corpo | Sucesso |
|---|---|---|---|
| `GET /orders` | `GET /barista/orders` | nenhum | 200, as comandas abertas, da feita há mais tempo para a mais recente |
| `POST /orders/started` | `POST /barista/orders/started` | `orderId`, `version` | 202, `{ version }` |
| `POST /orders/prepared` | `POST /barista/orders/prepared` | `orderId`, `version` | 201, `Location: /orders`, corpo vazio |
| `/orderHub` | `/barista/orderHub` | conexão SignalR | veja [Mensagens do hub](#hub-messages) |
| `GET /healthz` | `GET /barista/healthz` | nenhum | 200, o texto `OK` |

`GET /health` e `GET /alive` são health checks, pequenos endpoints que dizem se o processo está funcionando. Eles só
existem no ambiente Development. O worker também os tem, e o Aspire usa o `/alive` do worker para saber quando ele
está de pé.
O worker também responde a `GET /healthz` com `OK` em qualquer ambiente, para as verificações de saúde dos contêineres.

Código-fonte: [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Program.cs).

## Erros {#errors}

Todo erro vem num corpo [problem details](https://www.rfc-editor.org/rfc/rfc9457), o formato JSON padrão para erros
HTTP, com o content type `application/problem+json`. Ele tem `type`, `title`, `status`, `detail` e um `traceId`.
O `traceId` identifica a requisição, para você encontrar os logs e o [trace](/pt-BR/concepts/observability) dela.

| Status | Quando |
|---|---|
| 400 | Falta a `version`, um valor tem o tipo errado, ou o JSON não pode ser lido |
| 404 | O Barista não tem comanda com esse id |
| 409 com `type: /problems/version-conflict` | A comanda já passou da `version` que você enviou. Recarregue e decida de novo. |
| 409 com o tipo padrão | Uma regra da comanda recusou a requisição. O `detail` diz qual. |
| 500 | Qualquer outra coisa, como o event store estar inacessível. Nenhum detalhe é informado. |

Um conflito de versão tem esta cara:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "BaristaOrder '6f9619ff-8b86-d011-b42d-00c04fc964ff' was changed by someone else.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

Todos os outros erros usam o tipo padrão do seu status. Para um 409, é
`https://tools.ietf.org/html/rfc9110#section-15.5.10`. Quando uma regra da comanda recusa uma requisição, o `detail` é
um destes textos:

| Status | `detail` | Gerado por |
|---|---|---|
| 404 | `Order '{id}' was not found.` | Start, Complete |
| 409 | `Cannot start preparing order '{id}' when it is completed.` | Start |
| 409 | `Order '{id}' was canceled.` | Start, Complete |

A API verifica a versão antes de qualquer regra da comanda. Então um Start com uma versão antiga responde com o
conflito de versão, mesmo que a comanda tenha sido cancelada nesse meio-tempo.

Código-fonte: [`Exceptions`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain/Exceptions),
[`BaristaOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Entities/BaristaOrder.cs),
[`ProblemDetailsExceptionHandler.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs).

## Exemplos de requisição e resposta {#request-and-response-examples}

Estes exemplos acompanham o pedido de Sam, id `6f9619ff-8b86-d011-b42d-00c04fc964ff`, dois lattes. O Barista armazenou
`OrderPlaced` quando o pedido chegou do Cashier, então a comanda começa na versão 0.

### Listar as comandas abertas {#list-the-open-tickets}

```http
GET /orders
```

```http
HTTP/1.1 200 OK

[
  {
    "customerName": "Sam",
    "items": [ { "name": "Latte", "quantity": 2 } ],
    "orderPlacedAt": "2026-12-03T10:00:00+00:00",
    "preparationStartedAt": null,
    "orderPreparedAt": null,
    "isCompleted": false,
    "isCanceled": false,
    "canceledAt": null,
    "remake": 0,
    "version": 0,
    "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff"
  }
]
```

A lista só traz comandas que não foram concluídas nem canceladas. Os itens trazem só o nome e a quantidade.
`orderPlacedAt` é a hora em que o Barista recebeu o pedido, pelo relógio do Barista. `version` é a versão do stream da
comanda, pronta para ser enviada de volta na próxima escrita. `remake` é 0 no primeiro preparo e sobe um a cada vez
que o pedido é refeito.

### Start {#start}

```http
POST /orders/started
Content-Type: application/json

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 0 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 1 }
```

Iniciar uma comanda que já foi iniciada não armazena nada e responde com a versão que você enviou:

```http
POST /orders/started

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 1 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 1 }
```

### Complete {#complete}

```http
POST /orders/prepared
Content-Type: application/json

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 1 }
```

```http
HTTP/1.1 201 Created
Location: /orders
```

O Barista armazenou `OrderPrepared`, então a comanda agora está na versão 2. A resposta não tem corpo. Uma comanda pode
ser concluída sem ter sido iniciada. Concluir uma comanda que já foi concluída não armazena nada e responde 201 de novo.

## Mensagens do hub {#hub-messages}

O [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) é a biblioteca do ASP.NET Core que envia
atualizações para os navegadores. O **hub** dele é o endpoint ao qual os navegadores se conectam, em `/orderHub` na
API e `/barista/orderHub` pelo gateway. O web UI se conecta só por
[WebSocket](https://developer.mozilla.org/docs/Web/API/WebSockets_API), uma conexão que fica aberta, e pula a
requisição de negociação (negotiate) do SignalR, como explica [Atualizações ao vivo](/pt-BR/concepts/real-time). Os
navegadores só escutam. O hub não tem métodos que eles possam chamar.

Cada mensagem vai para todo navegador conectado nas duas cópias. O **backplane do Redis**, um canal compartilhado do
Redis que as duas cópias escutam, passa a mensagem de uma cópia para a outra.

| Método do cliente | Payload | Enviado por | Enviado quando |
|---|---|---|---|
| `ReceiveOrder` | A comanda | O assinante de mensagens | O Barista armazenou um pedido novo, armazenou um remake, ou recebeu uma repetição de qualquer um dos dois enquanto a comanda está aberta |
| `OrderStarted` | A comanda, depois do início | `BoardAnnouncer` | Um Start armazenou `OrderPreparationStarted` |
| `OrderCompleted` | `id`, `version` | `BoardAnnouncer` | Um Complete armazenou `OrderPrepared` |
| `OrderCanceled` | `id` | O assinante de mensagens | O Barista armazenou um cancelamento para um pedido feito, ou recebeu uma repetição dele |

Um Start ou Complete repetido que não armazena nada não envia nada. Se um envio do `BoardAnnouncer` falha, ele registra
um Warning no log e a requisição HTTP ainda dá certo. Se um envio do assinante de mensagens falha, aquela tentativa
falha e o consumidor tenta a mensagem de novo.

O payload da comanda, como o `ReceiveOrder` o envia quando o pedido de Sam chega:

```json
{
  "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "orderItems": [ { "name": "Latte", "quantity": 2 } ],
  "customer": "Sam",
  "orderPlacedAt": "2026-12-03T10:00:00+00:00",
  "version": 0,
  "remake": 0,
  "preparationStartedAt": null
}
```

O `OrderStarted` envia a mesma forma com `version` 1 e `preparationStartedAt` preenchido. Os outros dois payloads:

```json
{ "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 2 }
```

```json
{ "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff" }
```

O primeiro é o `OrderCompleted`. Uma tela esconde qualquer cópia da comanda nessa versão ou abaixo dela. O segundo é o
`OrderCanceled`.

Código-fonte: [`IOrderHubClient.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Hubs/IOrderHubClient.cs),
[`NCafe.Shared/Hubs`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared/Hubs),
[`OrderHubWireTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api.Tests/OrderHubWireTests.cs).

## Eventos {#events}

Um evento é o registro de algo que aconteceu com uma comanda. O Barista armazena esses eventos no
[KurrentDB](https://www.kurrent.io/), o event store que se chamava EventStoreDB. Cada comanda tem seu próprio
**stream**, uma lista ordenada de eventos, chamado `baristaOrder-{id}`, em que o id é o id do pedido no Cashier escrito
como 32 dígitos hexadecimais sem hífens. O worker lê todas as comandas de uma vez pelo **stream de categoria**
`$ce-baristaOrder`, que o KurrentDB monta a partir de todo stream cujo nome começa com `baristaOrder-`. Todo evento
também carrega o `Id` do pedido.

| Evento | Campos | Armazenado quando |
|---|---|---|
| `OrderPlaced` | `OrderPlacedAt`, `OrderItems` (cada um com `ProductId`, `Name`, `Quantity`, `Price`), `Customer` | Chega um pedido para uma comanda que ainda não existe |
| `OrderCanceledBeforePlaced` | `CanceledAt` | Um cancelamento chega antes do seu pedido. O pedido atrasado é então ignorado. |
| `OrderCanceled` | `CanceledAt`, hora do Cashier | Chega um cancelamento para uma comanda feita que ainda não foi cancelada. Uma comanda concluída mantém a conclusão. |
| `OrderRemakeRequested` | `Remake`, `RequestedAt` | Chega um remake com número acima do atual da comanda, para uma comanda que não foi cancelada |
| `OrderPreparationStarted` | `Remake`, `PreparationStartedAt` | Um Start numa comanda Waiting |
| `OrderPrepared` | `Remake`, `OrderPreparedAt` | Um Complete numa comanda que não está concluída |

`OrderPlacedAt`, `PreparationStartedAt` e `OrderPreparedAt` vêm do relógio do Barista. `CanceledAt` e `RequestedAt`
vêm da mensagem do Cashier.

Código-fonte: [`Events`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain/Events).

## Mensagens {#messages}

O [RabbitMQ](https://www.rabbitmq.com/) leva as mensagens entre os serviços do NCafe. Quem publica envia cada mensagem
para uma **exchange**, um ponto de entrada com nome, com uma **routing key**, um rótulo que decide quais filas recebem
uma cópia. A routing key é o nome da mensagem em snake_case, palavras minúsculas unidas por sublinhados. Os corpos das
mensagens usam nomes de propriedade em PascalCase, que começam com letra maiúscula, como no record C#.
[Mensagens entre serviços](/pt-BR/reference/messages) traz todas as mensagens do NCafe.

### Entrada, do Cashier {#in-from-cashier}

A API do Barista consome estas mensagens da exchange `cashier`. As duas cópias leem as mesmas filas, e o RabbitMQ
entrega cada mensagem a uma delas.

| Mensagem | Campos | Fila | O que o Barista faz |
|---|---|---|---|
| `OrderPlacedMessage` | `Id`, `OrderItems` (cada um com `ProductId`, `Name`, `Quantity`, `Price`), `CustomerName` | `barista-service.cashier.order_placed_message` | Armazena `OrderPlaced`, ou mantém a comanda armazenada se ela já existir. Envia `ReceiveOrder` enquanto a comanda está aberta. |
| `OrderCanceledMessage` | `Id`, `CanceledAt` | `barista-service.cashier.order_canceled_message` | Armazena `OrderCanceled`, ou `OrderCanceledBeforePlaced` para um id desconhecido. Envia `OrderCanceled` para uma comanda feita. |
| `OrderRemakeRequestedMessage` | `Id`, `Remake` (obrigatório), `RequestedAt` | `barista-service.cashier.order_remake_requested_message` | Armazena `OrderRemakeRequested` se o número for maior. Envia `ReceiveOrder` enquanto a comanda está aberta. |

```json
{
  "CustomerName": "Sam",
  "Id": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "OrderItems": [
    { "Name": "Latte", "Price": 3.5, "ProductId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Quantity": 2 }
  ]
}
```

Cada fila tem uma **fila de dead letters** (dead-letter queue) correspondente, uma fila à parte para mensagens que não
puderam ser tratadas, como `barista-service.cashier.order_placed_message.dead-letter`. As filas são quorum queues, um
tipo durável de fila do RabbitMQ que grava as mensagens em disco e pode manter cópias em vários servidores.

::: details Para ir mais fundo: como o consumidor tenta de novo
Cada cópia pega uma mensagem por vez de cada fila. Ela confirma a mensagem (ack), o que diz ao RabbitMQ que ele pode
apagá-la, só depois que o handler dá certo.

- Uma falha passageira, como um conflito de versão ou o Redis fora do ar, é tentada de novo. Com os padrões, o
  consumidor faz até 4 tentativas, esperando 200, 400 e 800 ms entre elas, e depois manda a mensagem para a fila de
  dead letters.
- Uma falha permanente vai direto para a fila de dead letters. Isso cobre um corpo que não pode ser lido, um pedido sem
  `OrderItems`, um remake sem `Remake` ou com número 0 ou menor, um remake para um pedido desconhecido, e um pedido com
  lista de itens vazia, sem cliente, com um item sem nome, ou com quantidade ou preço 0 ou menor.

[Mensagens em dead letter](/pt-BR/operations/dead-letters) explica como olhar essas mensagens e enviá-las de novo.
:::

### Saída, para o Cashier {#out-to-cashier}

O [relay do outbox](/pt-BR/concepts/outbox) do worker, a parte que transforma eventos armazenados em mensagens, lê cada
evento armazenado e publica estas mensagens na exchange `barista`. Os outros eventos não publicam nada. `OrderPlaced` e
`OrderRemakeRequested` vieram do Cashier, então o Barista nunca os envia de volta.

| Mensagem | Campos | Do evento | Routing key | Fila do Cashier |
|---|---|---|---|---|
| `OrderPreparationStartedMessage` | `Id`, `StartedAt`, `Remake` | `OrderPreparationStarted` | `order_preparation_started_message` | `cashier-service.barista.order_preparation_started_message` |
| `OrderPreparedMessage` | `Id`, `PreparedAt`, `Remake` | `OrderPrepared` | `order_prepared_message` | `cashier-service.barista.order_prepared_message` |

```json
{ "Id": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "PreparedAt": "2026-12-03T10:04:00+00:00", "Remake": 0 }
```

Cada mensagem também carrega o id do evento armazenado como message id e o id do pedido como
[correlation id](/pt-BR/reference/glossary#correlation-id), um rótulo que liga mensagens relacionadas. O relay publica
com roteamento obrigatório (mandatory), então uma mensagem sem nenhuma fila ligada conta como publicação que falhou e é
tentada de novo.

Código-fonte: [`Messages`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain/Messages),
[`Barista-Cashier.json`](https://github.com/fredimachado/NCafe/blob/main/contracts/pacts/Barista-Cashier.json),
[`Cashier-Barista.json`](https://github.com/fredimachado/NCafe/blob/main/contracts/pacts/Cashier-Barista.json).

## Configurações {#settings}

Estes são os valores no `appsettings.json` de cada projeto, ou o padrão embutido quando o arquivo não define nenhum. No
Aspire, as connection strings vêm do AppHost.

| Configuração | Projeto | Valor | O que faz |
|---|---|---|---|
| `ConnectionStrings:EventStore` | API, worker | `esdb://localhost:2113?tls=false` | Onde fica o KurrentDB. O nome diz EventStore porque o KurrentDB se chamava EventStoreDB. |
| `ConnectionStrings:RabbitMq` | API, worker | `amqp://myuser:mypassword@localhost:5672` | Onde fica o RabbitMQ |
| `ConnectionStrings:Redis` | API, worker | `localhost:6379` | Onde fica o Redis. A API também o usa para o backplane do SignalR. |
| `ReadModels:KeyPrefix` | API, worker | `barista` | O início de toda chave no Redis. Só letras minúsculas, dígitos e `-`. A API e o worker precisam usar o mesmo valor. |
| `RabbitMq:QueuePrefix` | API | `barista-service` | O início de toda fila da qual o Barista consome. O arquivo escreve `queuePrefix`, que é lido do mesmo jeito. |
| `RabbitMq:Retry:MaxAttempts` | API | 4 | Tentativas por mensagem antes que uma falha passageira leve a mensagem para a fila de dead letters, entre 1 e 10 |
| `RabbitMq:Retry:InitialDelay` | API | 200 ms | Espera antes da primeira nova tentativa, dobrada a cada tentativa seguinte. Entre 0 e 1 segundo. |
| `RabbitMq:ExchangeName` | worker | `barista` | A exchange em que o relay do outbox publica |
| `EventStore:OutboxRelay:Stream` | worker | `$ce-baristaOrder` | O stream que o relay do outbox lê |
| `EventStore:OutboxRelay:GroupName` | worker | `barista-outbox-relay` | O grupo de assinatura do relay, o nome com o qual o KurrentDB lembra até onde o relay chegou |
| `EventStore:OutboxRelay:InitialRetryDelay` | worker | 1 segundo | Espera depois de uma publicação que falhou, dobrada a cada vez |
| `EventStore:OutboxRelay:MaxRetryDelay` | worker | 30 segundos | A maior espera entre tentativas de publicação, no máximo 30 segundos |
| `EventStore:OutboxRelay:MaxRetryCount` | worker | 60 | Novas tentativas de um evento antes que o relay o estacione, entre 1 e 100. Com 60, um evento recebe 61 entregas. Só vale quando o relay cria o grupo. |
| `EventStore:Resubscribe:InitialDelay` | worker | 1 segundo | Espera antes de a projeção assinar de novo depois de uma falha, dobrada a cada vez |
| `EventStore:Resubscribe:MaxDelay` | worker | 30 segundos | A maior espera antes de assinar de novo. No mínimo `InitialDelay`, no máximo 5 minutos. |

O prefixo de canal do backplane, `barista`, não é uma configuração. Ele está escrito no `Program.cs` da API. Um
programa para na inicialização se uma configuração que ele valida estiver faltando ou fora do intervalo. Um evento
estacionado (parked) espera no KurrentDB até alguém reprocessá-lo, como explica
[Eventos estacionados](/pt-BR/operations/parked-events). [Configuração](/pt-BR/reference/configuration) cobre as
configurações de todos os serviços.

## Redis {#redis}

| Chave | Escrita por | Campos |
|---|---|---|
| `barista:baristaOrder` | `barista-worker`, a [projeção](/pt-BR/concepts/projections) de comandas | Um campo por id de pedido, com a comanda em JSON, mais `$checkpoint`, a posição do último evento aplicado |

Comandas concluídas e canceladas continuam no hash. O `GET /orders` as deixa de fora. Um cancelamento que chegou antes
do seu pedido não cria campo, porque a projeção não tem handler para `OrderCanceledBeforePlaced`. Só o worker escreve
nessa chave. As duas cópias da API só a leem.

O backplane do SignalR usa canais do Redis, não chaves. Os nomes deles começam com `barista`.

Código-fonte: [`BaristaOrderProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Worker/Projections/BaristaOrderProjectionService.cs).

## Estados da comanda {#ticket-states}

| Estado | O que está preenchido | Aberta | Em `GET /orders` |
|---|---|---|---|
| Waiting | Feita, não iniciada | sim | sim |
| Started | `preparationStartedAt` | sim | sim |
| Completed | `isCompleted` | não | não |
| Canceled | `isCanceled`. Uma comanda cancelada também pode estar concluída, o que quer dizer que a bebida foi descartada. | não | não |
| Canceled before placed | Cancelada, nunca feita | não | não, não existe linha |

Um remake reabre uma comanda. Ele define o novo número de `remake` e limpa o início e a conclusão, então a comanda
volta a ser Waiting.

| De | Ação | Evento | Para | Mensagem do hub |
|---|---|---|---|---|
| sem comanda | Chega o pedido | `OrderPlaced` | Waiting | `ReceiveOrder` |
| sem comanda | Chega o cancelamento | `OrderCanceledBeforePlaced` | Canceled before placed | nenhuma |
| Waiting | Start | `OrderPreparationStarted` | Started | `OrderStarted` |
| Started | Start | nenhum, 202 na mesma versão | Started | nenhuma |
| Waiting ou Started | Complete | `OrderPrepared` | Completed | `OrderCompleted` |
| Completed | Complete | nenhum, 201 | Completed | nenhuma |
| Completed | Start | nenhum, 409 | Completed | nenhuma |
| Waiting, Started ou Completed | Chega o cancelamento | `OrderCanceled` | Canceled | `OrderCanceled` |
| Canceled | Chega o cancelamento de novo | nenhum | Canceled | `OrderCanceled` de novo |
| Canceled | Start ou Complete | nenhum, 409 | Canceled | nenhuma |
| Canceled | Chega um remake | nenhum | Canceled | nenhuma |
| Não cancelada | Remake com número maior | `OrderRemakeRequested` | Waiting | `ReceiveOrder` |
| Não cancelada | Remake com número igual ou menor | nenhum | sem mudança | `ReceiveOrder` se aberta |
| Waiting ou Started | Chega o pedido de novo | nenhum | sem mudança | `ReceiveOrder` |
| Completed ou Canceled | Chega o pedido de novo | nenhum | sem mudança | nenhuma |
| Canceled before placed | Chega pedido, cancelamento ou remake | nenhum | sem mudança | nenhuma |

## Saiba mais {#learn-more}

- IETF, [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- Microsoft, [Overview of ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
