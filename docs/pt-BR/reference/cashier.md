# API e eventos do Cashier

::: tip Em resumo
Esta página lista o que o Cashier expõe e armazena: os endpoints HTTP com exemplos de requisições e respostas, os textos
de erro, os eventos, as mensagens que o Cashier envia e recebe, as configurações, as chaves no Redis e as regras de
status. Use-a para consulta. As páginas do [Cashier](/pt-BR/services/cashier/) explicam por que cada regra existe.
:::

## Endereços {#addresses}

O Cashier tem dois programas. A **API do Cashier** responde a requisições HTTP com JSON e consome as mensagens do Admin
e do Barista. O **worker do Cashier** não tem endpoints próprios além dos health checks. Ele preenche a visão de
pedidos no [Redis](https://redis.io/), um banco de dados rápido em memória, e publica as mensagens do Cashier.

| Programa | Rodando sozinho | Docker Compose |
|---|---|---|
| API do Cashier | `http://localhost:5020` | `http://localhost:5020` |
| Worker do Cashier | `http://localhost:5025` | nenhuma porta publicada |

O web UI não chama a API diretamente. Ele passa pelo [gateway](/pt-BR/services/gateway), o ponto de entrada único
em `http://localhost:5050`, que encaminha todo caminho que começa com `/cashier` e remove esse prefixo. Assim, `GET /cashier/orders` no gateway chega a
`GET /orders` na API do Cashier. No [Aspire](/pt-BR/run/aspire), o painel mostra o endereço de cada programa.

No ambiente Development, a API também serve o Swagger, uma página que lista os endpoints e deixa você testá-los, em
`/swagger`.

## Endpoints {#endpoints}

Toda escrita que altera um pedido existente precisa da `version` que a tela viu por último. Os nomes das propriedades
JSON são camelCase, ou seja, começam com letra minúscula, como em `orderId`.

| Endpoint | Pelo gateway | Corpo | Sucesso |
|---|---|---|---|
| `GET /products` | `GET /cashier/products` | nenhum | 200, os produtos que não foram apagados |
| `GET /orders` | `GET /cashier/orders` | nenhum | 200, os 20 pedidos feitos mais recentemente mais todo pedido mais antigo que ainda deve um reembolso, do mais novo para o mais antigo |
| `GET /orders/ready` | `GET /cashier/orders/ready` | nenhum | 200, os pedidos Completed e Paid, do que ficou pronto primeiro para o último |
| `POST /orders` | `POST /cashier/orders` | `createdBy` | 201, `{ id, version }` |
| `POST /orders/add-item` | `POST /cashier/orders/add-item` | `orderId`, `productId`, `quantity`, `version` | 202, `{ version, name, unitPrice }` |
| `POST /orders/remove-item` | `POST /cashier/orders/remove-item` | `orderId`, `productId`, `quantity`, `version` | 202, `{ version }` |
| `POST /orders/place` | `POST /cashier/orders/place` | `orderId`, `customer.name`, `version` | 202, `{ version, total }` |
| `POST /orders/pay` | `POST /cashier/orders/pay` | `orderId`, `paymentToken`, `version` | 202, `{ version, payment, declineReason }` |
| `POST /orders/hand-over` | `POST /cashier/orders/hand-over` | `orderId`, `version` | 202, corpo vazio |
| `POST /orders/cancel` | `POST /cashier/orders/cancel` | `orderId`, `version` | 202, `{ version, payment, refundFailureReason }` |
| `POST /orders/refund` | `POST /cashier/orders/refund` | `orderId`, `version` | 202, `{ version, payment, refundFailureReason }` |
| `POST /orders/remake` | `POST /cashier/orders/remake` | `orderId`, `version` | 202, `{ version, remake }` |
| `GET /healthz` | `GET /cashier/healthz` | nenhum | 200, o texto `OK` |

Todo `POST` envia o corpo como JSON, com `Content-Type: application/json`. `GET /healthz` na raiz do gateway é a
verificação do próprio gateway, então use `/cashier/healthz` para verificar o Cashier pelo gateway.

`GET /health` e `GET /alive` são health checks, pequenos endpoints que dizem se o processo está funcionando. Eles só
existem no ambiente Development. O Aspire espera o `/alive` antes de iniciar os workers do Admin e do Barista, porque
esses workers publicam em filas que a API do Cashier cria quando inicia. O worker do Cashier responde a `GET /healthz`
com `OK` em qualquer ambiente, para as verificações de saúde dos contêineres.

Código-fonte: [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Program.cs).

## Erros {#errors}

Todo erro vem num corpo [problem details](https://www.rfc-editor.org/rfc/rfc9457), o formato JSON padrão para erros
HTTP, com o content type `application/problem+json`. Ele tem `type`, `title`, `status`, `detail` e um `traceId`.
O `traceId` identifica a requisição, para você encontrar os logs e o [trace](/pt-BR/concepts/observability) dela.

| Status | Quando |
|---|---|
| 400 | Um valor é inválido, falta um campo obrigatório como `version`, ou o JSON não pode ser lido |
| 404 | O pedido, o produto ou a linha do pedido não existe |
| 409 com `type: /problems/version-conflict` | O pedido já passou da `version` que você enviou. Recarregue e decida de novo. |
| 409 com o tipo padrão | Uma regra de negócio recusou a requisição. O `detail` diz qual. |
| 500 | Qualquer outra coisa, como o KurrentDB ou o Redis estarem inacessíveis. Nenhum detalhe é informado. |

Um conflito de versão tem esta cara:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Order '6f9619ff-8b86-d011-b42d-00c04fc964ff' was changed by someone else.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

Todos os outros erros usam o tipo padrão do seu status. Para um 409, é
`https://tools.ietf.org/html/rfc9110#section-15.5.10`. Quando as regras do próprio Cashier recusam uma requisição, o
`detail` é um destes textos:

| Status | `detail` | Gerado por |
|---|---|---|
| 400 | `The order creator must not be null or empty.` | criar |
| 400 | `The quantity '{quantity}' must be greater than zero.` | adicionar item, remover item |
| 400 | `The customer name must have at least 2 characters.` | fazer o pedido. Os espaços em volta do nome não contam, então um nome só com espaços também recebe este erro. |
| 400 | `A payment token of at most 100 characters is required.` | pagar |
| 404 | `Order '{id}' was not found.` | qualquer escrita |
| 404 | `Product '{id}' was not found.` | adicionar item, também para um produto apagado |
| 404 | `Order item {productId} was not found in order '{orderId}'.` | remover item |
| 409 | `Cannot add item '{productId}' to order '{orderId}' when status is not New.` | adicionar item |
| 409 | `Cannot remove item '{productId}' from order '{orderId}' when status is not New.` | remover item |
| 409 | `Cannot remove more items ({quantity}) than existing in the order '{orderId}'.` | remover item |
| 409 | `Cannot place order '{id}' when status is not New.` | fazer o pedido |
| 409 | `Cannot place order '{id}' when item list is empty.` | fazer o pedido |
| 409 | `Cannot take payment for order '{id}' when it is not placed.` | pagar |
| 409 | `Cannot hand over order '{id}' before it is ready.` | entregar |
| 409 | `Cannot hand over order '{id}' before it is paid.` | entregar |
| 409 | `Cannot cancel order '{id}' after it was handed over.` | cancelar |
| 409 | `Cannot refund order '{id}' unless it is canceled.` | reembolsar |
| 409 | `Cannot remake order '{id}' before it is prepared or after it is canceled.` | refazer |

Código-fonte: [`Exceptions`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain/Exceptions),
[`ProblemDetailsExceptionHandler.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs).

## Exemplos de requisição e resposta {#request-and-response-examples}

Estes exemplos acompanham um pedido do carrinho até o reembolso, então cada `version` é a que a resposta anterior
devolveu. O id do pedido é `6f9619ff-8b86-d011-b42d-00c04fc964ff` e o id do produto latte é
`3f2504e0-4f89-11d3-9a0c-0305e82c3301`.

### Criar um carrinho {#create-a-cart}

```http
POST /orders
Content-Type: application/json

{ "createdBy": "cashier-1" }
```

```http
HTTP/1.1 201 Created
Location: /orders

{ "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 0 }
```

### Adicionar um item {#add-an-item}

```http
POST /orders/add-item

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "productId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "quantity": 2,
  "version": 0
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 1, "name": "Latte", "unitPrice": 3.5 }
```

`name` e `unitPrice` são a linha como o pedido a armazena. Se o produto já está no pedido, eles são os valores de
quando ele foi adicionado pela primeira vez.

### Remover um item {#remove-an-item}

`quantity` é quantas unidades tirar: no mínimo 1 e no máximo a quantidade da linha. Tirar todas remove a linha.

```http
POST /orders/remove-item

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "productId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "quantity": 1,
  "version": 1
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 2 }
```

### Fazer o pedido {#place-the-order}

```http
POST /orders/place

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "customer": { "name": "Sam" },
  "version": 2
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 3, "total": 3.5 }
```

### Pagar {#pay}

```http
POST /orders/pay

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "paymentToken": "tok_approve",
  "version": 3
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 5, "payment": "Paid", "declineReason": null }
```

A versão pula dois porque o Cashier armazena `OrderChargeRequested` e depois `OrderPaid`. Com `tok_decline`, a
resposta é:

```json
{ "version": 5, "payment": "Declined", "declineReason": "Card declined (test card)." }
```

Pagar um pedido que já está Paid responde `Paid` na versão que você enviou e não cobra nada.

### Entregar {#hand-over}

O Barista inicia e conclui a bebida, o que adiciona dois eventos, então a lista de prontos mostra o pedido na versão 7.

```http
POST /orders/hand-over

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 7 }
```

```http
HTTP/1.1 202 Accepted
```

### Refazer {#remake}

```http
POST /orders/remake

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 8 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 9, "remake": 1 }
```

### Cancelar {#cancel}

```http
POST /orders/cancel

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 9 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 11, "payment": "Refunded", "refundFailureReason": null }
```

O Cashier armazenou `OrderCanceled` e `OrderRefunded`. Se o pedido tivesse sido pago com `tok_refund_fail`, o
primeiro reembolso falharia:

```json
{ "version": 11, "payment": "RefundFailed", "refundFailureReason": "Refund failed (test card)." }
```

Cancelar um carrinho na versão 0 responde `{ "version": 1, "payment": "Unpaid", "refundFailureReason": null }`,
porque o Cashier armazenou `OrderAbandoned`.

### Tentar o reembolso de novo {#retry-a-refund}

Este passo continua do reembolso que falhou acima, então o pedido está na versão 11 com `RefundFailed`.

```http
POST /orders/refund

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 11 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 12, "payment": "Refunded", "refundFailureReason": null }
```

Se não há nada a devolver, a resposta volta na versão que você enviou, com o status de pagamento atual, e o gateway
de pagamento não é chamado.

## O que as leituras devolvem {#what-the-reads-return}

`GET /orders` e `GET /orders/ready` devolvem pedidos da visão de pedidos. Essa é a cópia de cada pedido feito que o
`cashier-worker` mantém no Redis para as telas. Cada pedido tem esta forma:

```json
{
  "customerName": "Sam",
  "items": [
    { "productId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "name": "Latte", "quantity": 1, "unitPrice": 3.5 }
  ],
  "total": 3.5,
  "status": "Completed",
  "payment": "Paid",
  "paidAt": "2026-12-03T10:01:00+00:00",
  "paymentDeclineReason": null,
  "placedAt": "2026-12-03T10:00:00+00:00",
  "completedAt": "2026-12-03T10:04:00+00:00",
  "canceledAt": null,
  "refundFailureReason": null,
  "remake": 0,
  "version": 7,
  "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff"
}
```

`status` e `payment` vêm escritos como nomes, nunca como números. `version` é a versão do stream do pedido, pronta
para ser enviada de volta na próxima escrita.

`GET /products` devolve entradas com `id`, `version`, `name`, `description`, `price` e `isDeleted`. Aqui, `version` é
a revisão do produto no Admin. Nenhum comando do Cashier a envia de volta.

## Eventos {#events}

Um evento é o registro de algo que aconteceu com um pedido. O Cashier armazena seus eventos no
[KurrentDB](https://docs.kurrent.io/), um banco de dados que guarda cada evento em ordem e nunca os altera. O código
ainda o chama de EventStore, seu nome antigo.

Cada pedido tem seu próprio **stream**, uma lista ordenada de eventos, chamado `order-{id}`, em que o id é escrito
como 32 dígitos hexadecimais sem hífens. O worker lê todos eles pelo **stream de categoria** `$ce-order`, que o
KurrentDB monta a partir de todo stream cujo nome começa com `order-`. Todo evento também carrega o `Id` do pedido.

| Evento | Campos | Armazenado quando |
|---|---|---|
| `OrderCreated` | `CreatedBy`, `CreatedAt` | Um carrinho é criado |
| `OrderItemAdded` | `ProductId`, `Quantity`, `Name`, `Price` | Um produto é adicionado ao carrinho |
| `OrderItemRemoved` | `ProductId`, `Quantity` | Unidades são tiradas de uma linha do carrinho |
| `OrderPlaced` | `Customer`, `PlacedAt`, `Items` (cada um com `ProductId`, `Name`, `Quantity`, `Price`), `Total` | O pedido é feito a partir do carrinho |
| `OrderAbandoned` | `AbandonedAt` | Um carrinho é cancelado |
| `OrderCanceled` | `CanceledAt` | Um pedido feito é cancelado |
| `OrderChargeRequested` | `Attempt`, `Amount`, `PaymentToken`, `RequestedAt` | Antes de pedir a cobrança ao gateway de pagamento |
| `OrderPaid` | `Attempt`, `Amount`, `Reference`, `PaidAt` | O gateway aprovou a cobrança |
| `OrderPaymentDeclined` | `Attempt`, `Amount`, `Reason`, `DeclinedAt` | O gateway recusou a cobrança |
| `OrderRefunded` | `Attempt`, `Amount`, `Reference`, `RefundedAt` | O gateway reembolsou um pedido cancelado |
| `OrderRefundFailed` | `Attempt`, `Amount`, `Reason`, `FailedAt` | O gateway recusou o reembolso |
| `OrderPreparationStarted` | `StartedAt` | O Barista informou o início do preparo atual |
| `OrderCompleted` | `CompletedAt` | O Barista informou que o preparo atual terminou |
| `OrderHandedOver` | `HandedOverAt` | O pedido foi entregue |
| `OrderRemakeRequested` | `Remake`, `RequestedAt` | Alguém pediu para refazer o pedido |

Código-fonte: [`Events`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain/Events).

## Mensagens {#messages}

Os serviços trocam mensagens pelo [RabbitMQ](https://www.rabbitmq.com/), um message broker. Quem envia publica numa
**exchange**, e o RabbitMQ copia a mensagem para cada fila ligada a ela. O worker do Cashier publica na exchange
`cashier`. Cada mensagem carrega o id do evento armazenado como message id e o id do pedido como
[correlation id](/pt-BR/reference/glossary#correlation-id). A API do Cashier consome de filas nas exchanges `admin` e
`barista`, uma mensagem por vez em cada fila. [Mensagens entre serviços](/pt-BR/reference/messages) traz todos os
campos, filas e routing keys.

| Direção | Mensagem | Causa ou efeito no Cashier |
|---|---|---|
| Saída, para o Barista | `OrderPlacedMessage` | Vem de `OrderPlaced` |
| Saída, para o Barista | `OrderCanceledMessage` | Vem de `OrderCanceled` |
| Saída, para o Barista | `OrderRemakeRequestedMessage` | Vem de `OrderRemakeRequested` |
| Entrada, do Admin | `ProductCreatedMessage`, `ProductChangedMessage` | Armazena o produto em `cashier:product`, se a revisão dele for maior que a armazenada |
| Entrada, do Admin | `ProductDeletedMessage` | Armazena uma lápide (tombstone), uma entrada marcada como apagada, se a revisão for maior que a armazenada |
| Entrada, do Barista | `OrderPreparationStartedMessage` | Armazena `OrderPreparationStarted`, se o pedido está Placed naquele preparo |
| Entrada, do Barista | `OrderPreparedMessage` | Armazena `OrderCompleted`, se o pedido está Placed ou Preparing naquele preparo |

Uma mensagem de produto sem `Version`, ou com nome vazio, sem descrição ou com preço 0 ou menor, vai para a
**fila de dead letters** (dead-letter queue), uma fila à parte onde ela espera por uma pessoa. O mesmo acontece com uma
mensagem de progresso sem `Remake`, para um pedido que o Cashier não tem, para um carrinho, ou com um número de remake
maior que o do próprio pedido.

## Configurações {#settings}

Estes são os valores no `appsettings.json` de cada projeto, ou o padrão embutido quando o arquivo não define nenhum. No
Aspire, as connection strings vêm do AppHost. O **relay do outbox** é a parte do worker que transforma eventos
armazenados em mensagens. A **projeção** é a parte que mantém a visão de pedidos no Redis atualizada.

| Configuração | Projeto | Valor | O que faz |
|---|---|---|---|
| `ConnectionStrings:EventStore` | API, worker | `esdb://localhost:2113?tls=false` | Onde fica o KurrentDB. O nome diz EventStore porque o KurrentDB se chamava EventStoreDB. |
| `ConnectionStrings:RabbitMq` | API, worker | `amqp://myuser:mypassword@localhost:5672` | Onde fica o RabbitMQ |
| `ConnectionStrings:Redis` | API, worker | `localhost:6379` | Onde fica o Redis. O gravador do catálogo precisa de exatamente um servidor aqui. |
| `ReadModels:KeyPrefix` | API, worker | `cashier` | O início de toda chave no Redis. A API e o worker precisam usar o mesmo valor. |
| `RabbitMq:QueuePrefix` | API | `cashier-service` | O início de toda fila da qual o Cashier consome |
| `RabbitMq:Retry:MaxAttempts` | API | 4 | Tentativas por mensagem antes que uma falha passageira leve a mensagem para a fila de dead letters, entre 1 e 10 |
| `RabbitMq:Retry:InitialDelay` | API | 200 ms | Espera antes da primeira nova tentativa, dobrada a cada tentativa seguinte. Entre 0 e 1 segundo. |
| `RabbitMq:ExchangeName` | worker | `cashier` | A exchange em que o relay do outbox publica |
| `EventStore:OutboxRelay:Stream` | worker | `$ce-order` | O stream que o relay do outbox lê |
| `EventStore:OutboxRelay:GroupName` | worker | `cashier-outbox-relay` | O grupo de assinatura do relay, o nome com o qual o KurrentDB lembra até onde o relay chegou |
| `EventStore:OutboxRelay:InitialRetryDelay` | worker | 1 segundo | Espera depois de uma publicação que falhou, dobrada a cada vez |
| `EventStore:OutboxRelay:MaxRetryDelay` | worker | 30 segundos | A maior espera entre tentativas de publicação, no máximo 30 segundos |
| `EventStore:OutboxRelay:MaxRetryCount` | worker | 60 | Novas tentativas de um evento antes que o relay o estacione, entre 1 e 100. Com 60, um evento recebe 61 entregas. Só vale quando o relay cria o grupo. |
| `EventStore:Resubscribe:InitialDelay` | worker | 1 segundo | Espera antes de a projeção assinar de novo depois de uma falha, dobrada a cada vez |
| `EventStore:Resubscribe:MaxDelay` | worker | 30 segundos | A maior espera antes de assinar de novo. No mínimo `InitialDelay`, no máximo 5 minutos. |

Uma mensagem que o Cashier não consegue tratar vai para uma fila de dead letters.
[Mensagens em dead letter](/pt-BR/operations/dead-letters) mostra o que fazer com ela. Um evento que o relay não
consegue publicar é **estacionado** (parked), ou seja, posto de lado no KurrentDB, e
[Eventos estacionados](/pt-BR/operations/parked-events) cobre esse caso.

Os dois projetos param na inicialização se uma configuração que eles verificam estiver faltando ou fora do intervalo.
`ReadModels:KeyPrefix` só aceita letras minúsculas, dígitos e `-`. [Configuração](/pt-BR/reference/configuration)
cobre as configurações de todos os serviços.

## Chaves no Redis {#redis-keys}

O [Redis](https://redis.io/docs/latest/) é um armazenamento de dados em memória. O Cashier guarda ali os dados das
telas, em dois hashes. Um hash é uma única chave do Redis que guarda muitos campos com nome.

| Chave | Escrita por | Campos |
|---|---|---|
| `cashier:order` | `cashier-worker`, a projeção de pedidos | Um campo por id de pedido feito, com a visão do pedido em JSON, mais `$checkpoint`, a posição do último evento aplicado |
| `cashier:product` | API do Cashier, o consumidor de produtos | Um campo por id de produto, com o produto em JSON e a revisão do Admin. Produtos apagados ficam como lápides. Sem checkpoint. |

## Status do pedido {#order-status}

| De | Ação | Evento | Para |
|---|---|---|---|
| | Criar o carrinho | `OrderCreated` | New |
| New | Adicionar ou remover um item | `OrderItemAdded`, `OrderItemRemoved` | New |
| New | Fazer o pedido | `OrderPlaced` | Placed |
| New | Cancelar | `OrderAbandoned` | Abandoned, final |
| Placed | O Barista inicia | `OrderPreparationStarted` | Preparing |
| Placed ou Preparing | O Barista conclui | `OrderCompleted` | Completed |
| Completed, e Paid | Entregar | `OrderHandedOver` | HandedOver |
| Placed, Preparing ou Completed | Cancelar | `OrderCanceled` | Canceled, final |
| Completed ou HandedOver | Refazer | `OrderRemakeRequested` | Placed, com o próximo número de remake |

Requisições que não mudam nada:

- Cancelar um pedido que já está Abandoned ou Canceled. Um pedido Canceled que ainda deve um reembolso tenta o
  reembolso de novo.
- Pagar um pedido que já está Paid e não foi cancelado. A resposta é `Paid` na versão que você enviou.
- Reembolsar um pedido Canceled que não deve nada. A resposta traz a versão que você enviou.
- Entregar um pedido que já está HandedOver.
- Progresso do Barista para um passo que o pedido já alcançou ou passou, para um preparo anterior, ou para um pedido
  Canceled.

A visão de pedidos só conhece Placed, Preparing, Completed, HandedOver e Canceled, porque carrinhos nunca chegam a ela.

## Status do pagamento {#payment-status}

| De | Ação | Evento | Para |
|---|---|---|---|
| Unpaid ou Declined, pedido Placed, Preparing ou Completed | Pagar | `OrderChargeRequested` | Não muda, a cobrança fica pendente |
| Cobrança pendente | O gateway aprova | `OrderPaid` | Paid |
| Cobrança pendente | O gateway recusa | `OrderPaymentDeclined` | Declined |
| Paid ou RefundFailed, pedido Canceled | O gateway reembolsa | `OrderRefunded` | Refunded |
| Paid ou RefundFailed, pedido Canceled | O gateway recusa o reembolso | `OrderRefundFailed` | RefundFailed |

Um pedido deve um reembolso quando está Canceled e o pagamento está Paid ou RefundFailed.

## Chaves de idempotência {#idempotency-keys}

O Cashier envia uma chave de idempotência em toda chamada ao gateway de pagamento. Um gateway que recebe de novo a
mesma requisição com a mesma chave devolve a primeira resposta e não movimenta mais dinheiro.
[Pagamento](/pt-BR/services/cashier/payment) explica por quê.

| Chamada ao gateway | Chave |
|---|---|
| Cobrança | `{orderId}-{attempt}`, com o id do pedido como 32 dígitos hexadecimais sem hífens |
| Reembolso | `{orderId}-refund-{attempt}` |

## Saiba mais {#learn-more}

- IETF, [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- MDN, [HTTP response status codes](https://developer.mozilla.org/docs/Web/HTTP/Status)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
