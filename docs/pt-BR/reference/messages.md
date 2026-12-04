# Mensagens entre serviços

::: tip Em resumo
Admin, Cashier e Barista nunca chamam um ao outro diretamente. Em vez disso, eles enviam mensagens pelo RabbitMQ. Esta
página lista todas as mensagens em um só lugar, com os campos, quem envia, quem recebe, o evento de origem e a
exchange, a routing key e as filas por onde cada uma passa. No final, ela traz as regras que transformam o nome de uma
mensagem em todos esses nomes.
:::

## Mensagens em palavras simples {#messages-in-plain-words}

Em um café, o caixa escreve a comanda do pedido e a coloca no balcão. O barista a pega quando estiver livre. Depois o
barista avisa "O latte do Sam está pronto", e o caixa ouve. Ninguém espera por ninguém. A comanda e o aviso são
**mensagens**.

Os serviços do NCafe funcionam do mesmo jeito. Uma **mensagem** é um pequeno documento JSON que diz que algo aconteceu,
como "este pedido foi feito". Os serviços passam mensagens pelo [RabbitMQ](https://www.rabbitmq.com/), um **message
broker** (broker de mensagens). Um broker é um programa que guarda as mensagens até o destinatário estar pronto para
recebê-las.

Quatro termos do RabbitMQ aparecem nesta página:

- Uma **exchange** é onde o remetente publica. Ela não guarda nada. Ela copia cada mensagem para as filas ligadas a
  ela.
- Uma **fila** (queue) guarda as mensagens em ordem até um destinatário pegá-las e confirmar que as tratou.
- Uma **routing key** é um rótulo em cada mensagem. Uma fila é ligada a uma exchange para uma routing key e só recebe
  as mensagens com esse rótulo.
- Uma **fila de dead letters** (dead-letter queue) é uma fila lateral. Uma mensagem que não pode ser tratada vai para
  lá e espera por uma pessoa.

<div class="deeper">

**Para ir mais fundo:** [Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica exchanges e filas passo a passo.

</div>

## Quem envia o quê {#who-sends-what}

Cada serviço publica a partir do seu worker. O **relay do outbox** do worker lê os eventos armazenados do serviço e
publica uma mensagem para cada evento de que outros serviços precisam. As APIs recebem as mensagens.

```mermaid
flowchart LR
  AW[admin-worker] -- produto criado, alterado, apagado --> AX{{exchange admin}}
  AX --> CA[cashier-api]
  CW[cashier-worker] -- pedido feito, cancelado, Remake solicitado --> CX{{exchange cashier}}
  CX --> BA[barista-api]
  BW[barista-worker] -- preparo iniciado, pronto --> BX{{exchange barista}}
  BX --> CA
```

| Mensagem | De | Para | Gerada a partir do evento |
|---|---|---|---|
| `ProductCreatedMessage` | Admin | Cashier | `ProductCreated` |
| `ProductChangedMessage` | Admin | Cashier | `ProductChanged` |
| `ProductDeletedMessage` | Admin | Cashier | `ProductDeleted` |
| `OrderPlacedMessage` | Cashier | Barista | `OrderPlaced` |
| `OrderCanceledMessage` | Cashier | Barista | `OrderCanceled` |
| `OrderRemakeRequestedMessage` | Cashier | Barista | `OrderRemakeRequested` |
| `OrderPreparationStartedMessage` | Barista | Cashier | `OrderPreparationStarted` |
| `OrderPreparedMessage` | Barista | Cashier | `OrderPrepared` |

O Admin não recebe mensagens. Todos os outros eventos ficam dentro do serviço que os armazenou. Por exemplo, o Cashier
nunca publica um pagamento, um reembolso, um carrinho abandonado ou uma entrega ao cliente, e o Barista nunca publica a
sua própria cópia de um pedido feito.

Código-fonte: [`AdminOutboxMapper.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Messages/AdminOutboxMapper.cs),
[`CashierOutboxMapper.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/CashierOutboxMapper.cs),
[`BaristaOutboxMapper.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Messages/BaristaOutboxMapper.cs).

## Campos {#fields}

`Id` é sempre o id do produto ou do pedido de que a mensagem trata. Os horários são escritos com o deslocamento em
relação ao UTC, como `2026-12-03T10:00:00+00:00`.

| Mensagem | Campos |
|---|---|
| `ProductCreatedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` |
| `ProductChangedMessage` | `Id`, `Name`, `Description`, `Price`, `Version`. O produto inteiro depois da edição. |
| `ProductDeletedMessage` | `Id`, `Version` |
| `OrderPlacedMessage` | `Id`, `OrderItems` (cada um com `ProductId`, `Name`, `Quantity`, `Price`), `CustomerName` |
| `OrderCanceledMessage` | `Id`, `CanceledAt` |
| `OrderRemakeRequestedMessage` | `Id`, `Remake`, `RequestedAt` |
| `OrderPreparationStartedMessage` | `Id`, `StartedAt`, `Remake` |
| `OrderPreparedMessage` | `Id`, `PreparedAt`, `Remake` |

`Version` é a revisão do evento do Admin no stream do produto. O Cashier a usa para manter só o estado mais novo de um
produto quando as mensagens chegam fora de ordem. `Remake` é o número do preparo. 0 é a primeira bebida, 1 a primeira
vez que o pedido é refeito, e assim por diante. O Barista copia esse número da `OrderRemakeRequestedMessage` para as
suas mensagens de progresso, para que o Cashier saiba de qual bebida uma mensagem trata.

O corpo é o record da mensagem escrito como JSON, com os nomes das propriedades exatamente como no C#. Um pedido feito
fica assim:

```json
{
  "Id": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "OrderItems": [
    { "ProductId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Name": "Latte", "Quantity": 1, "Price": 3.5 }
  ],
  "CustomerName": "Sam"
}
```

<div class="deeper">

**Para ir mais fundo:** [Catálogo de produtos](/pt-BR/services/cashier/catalog) mostra como o Cashier usa `Version`.
[Remake](/pt-BR/services/cashier/remake) mostra como ele usa `Remake`.

</div>

## Exchanges, routing keys e filas {#exchanges-routing-keys-and-queues}

Cada serviço publica em uma exchange com o nome dele. Cada API que recebe cria uma fila por tipo de mensagem, ligada a
essa exchange pela routing key daquela mensagem, e uma fila de dead letters ao lado dela.

Abaixo de cada tabela, a linha do publicador diz qual stream o relay dele lê e qual é o seu grupo de assinatura. O
stream é um **category stream** do KurrentDB, como `$ce-product`, que contém todos os eventos de todos os produtos. O
**grupo de assinatura** é o nome com que o KurrentDB lembra até onde o relay chegou.

### Na exchange `admin` {#on-the-admin-exchange}

| Routing key | Fila | Fila de dead letters |
|---|---|---|
| `product_created_message` | `cashier-service.admin.product_created_message` | `cashier-service.admin.product_created_message.dead-letter` |
| `product_changed_message` | `cashier-service.admin.product_changed_message` | `cashier-service.admin.product_changed_message.dead-letter` |
| `product_deleted_message` | `cashier-service.admin.product_deleted_message` | `cashier-service.admin.product_deleted_message.dead-letter` |

Publicador `admin-worker`, que lê `$ce-product` com o grupo `admin-outbox-relay`. Consumidor `cashier-api`.

### Na exchange `cashier` {#on-the-cashier-exchange}

| Routing key | Fila | Fila de dead letters |
|---|---|---|
| `order_placed_message` | `barista-service.cashier.order_placed_message` | `barista-service.cashier.order_placed_message.dead-letter` |
| `order_canceled_message` | `barista-service.cashier.order_canceled_message` | `barista-service.cashier.order_canceled_message.dead-letter` |
| `order_remake_requested_message` | `barista-service.cashier.order_remake_requested_message` | `barista-service.cashier.order_remake_requested_message.dead-letter` |

Publicador `cashier-worker`, que lê `$ce-order` com o grupo `cashier-outbox-relay`. Consumidor `barista-api`.
Sob o Aspire e o Docker Compose, duas instâncias de `barista-api` dividem essas filas, e o RabbitMQ entrega cada
mensagem a uma delas.

### Na exchange `barista` {#on-the-barista-exchange}

| Routing key | Fila | Fila de dead letters |
|---|---|---|
| `order_preparation_started_message` | `cashier-service.barista.order_preparation_started_message` | `cashier-service.barista.order_preparation_started_message.dead-letter` |
| `order_prepared_message` | `cashier-service.barista.order_prepared_message` | `cashier-service.barista.order_prepared_message.dead-letter` |

Publicador `barista-worker`, que lê `$ce-baristaOrder` com o grupo `barista-outbox-relay`. Consumidor
`cashier-api`.

<div class="deeper">

**Para ir mais fundo:** [O outbox](/pt-BR/concepts/outbox) explica como um evento armazenado vira uma mensagem.
[Duas instâncias do Barista](/pt-BR/services/barista/replicas) explica as filas compartilhadas.
[Mensagens em dead letter](/pt-BR/operations/dead-letters) mostra como olhar uma fila de dead letters.

</div>

## Regras de nomes {#naming-rules}

Todos os nomes acima vêm do nome do tipo C# da mensagem e de duas configurações. Ninguém escreve o nome de uma fila à
mão.

1. Uma mensagem é um record C# cujo nome termina em `Message` e que implementa `IBusMessage`.
2. A **routing key** é o nome do tipo em snake case minúsculo. `OrderPlacedMessage` vira `order_placed_message`.
3. O publicador envia para a exchange da sua configuração `RabbitMq:ExchangeName`, que é o nome do serviço, como
   `cashier`.
4. A cópia do record no destinatário leva `[Message("cashier")]`, o nome da exchange de onde ela vem.
5. A **fila** é `{QueuePrefix}.{exchange}.{routingKey}`. `RabbitMq:QueuePrefix` é o nome do destinatário seguido de
   `-service`, como `barista-service`.
6. A **fila de dead letters** é o nome da fila seguido de `.dead-letter`. Uma mensagem que o destinatário rejeita chega
   a ela pela exchange padrão do RabbitMQ.
7. As exchanges são exchanges do tipo topic duráveis, então sobrevivem a um reinício do broker. Tanto o publicador
   quanto o destinatário declaram a exchange, então qualquer um dos dois pode subir primeiro em um broker vazio. As
   filas são [quorum queues](https://www.rabbitmq.com/docs/quorum-queues) duráveis, um tipo de fila que o RabbitMQ
   guarda em disco e pode copiar para vários servidores.

Por isso, renomear um tipo de mensagem renomeia a routing key e as filas dela.
[Mude um contrato de mensagem](/pt-BR/contributing/contracts) explica como fazer isso com segurança.

Código-fonte: [`RabbitMqWireFormat.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqWireFormat.cs),
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).

## O que vai junto com o corpo {#what-travels-with-the-body}

O publicador define estas propriedades em toda mensagem:

| Propriedade | Valor |
|---|---|
| `MessageId` | O id do evento armazenado de onde a mensagem veio. Uma mensagem publicada duas vezes mantém o mesmo id. |
| `CorrelationId` | O id do produto ou do pedido, o mesmo `Id` do corpo. Um [correlation id](/pt-BR/reference/glossary#correlation-id) liga mensagens relacionadas. |
| `Timestamp` | Quando a mensagem foi publicada, em segundos inteiros |
| Persistent | Sim, então o RabbitMQ grava a mensagem em disco |

O publicador também publica com duas verificações de segurança. **Mandatory** significa que o RabbitMQ devolve uma
mensagem para a qual nenhuma fila está ligada, em vez de descartá-la. **Publisher confirms** significa que o publicador
espera até o RabbitMQ dizer que armazenou a mensagem. Se alguma das verificações falhar, ou se o RabbitMQ não confirmar
em 10 segundos, o relay do outbox tenta de novo mais tarde, para que nenhuma mensagem suma no caminho. Com as
configurações padrão, depois de 60 novas tentativas o relay **estaciona** (parks) o evento no KurrentDB. Ele separa o
evento para uma pessoa olhar. [Eventos estacionados](/pt-BR/operations/parked-events) cobre esse caso.

::: details Para ir mais fundo: por que os publicadores esperam pelo Cashier
Uma mensagem mandatory precisa de uma fila ligada, e a API que recebe cria as suas filas quando sobe. Por isso, sob o
Aspire, o `admin-worker` e o `barista-worker` só sobem depois que o `cashier-api` responde à verificação de saúde
`/alive`. O `cashier-worker` não espera pelo Barista, porque isso significaria esperar pelas duas instâncias dele. Em
vez disso, o relay dele tenta de novo até uma delas ter ligado as filas.
:::

## Como um destinatário trata uma mensagem {#how-a-receiver-handles-a-message}

Cada API que recebe pega uma mensagem por vez de cada fila. Então:

- Se o handler tem sucesso, a API confirma a mensagem (ack) e o RabbitMQ a apaga.
- Se o handler quebra uma regra de negócio, recebe um argumento inválido, ou se o corpo não é um JSON válido para o
  record, a API move a mensagem para a fila de dead letters na hora. Tentar de novo falharia do mesmo jeito.
- Se qualquer outra coisa falha, como um banco de dados fora do ar por um instante, a API tenta de novo. Ela faz até 4
  tentativas, esperando 200 ms, depois 400 ms, depois 800 ms. Se a última tentativa falhar, a mensagem vai para a fila
  de dead letters.

Alguns campos têm que estar presentes, senão o corpo conta como inválido e vai direto para a fila de dead letters:

| Destinatário | Mensagem | Campo obrigatório |
|---|---|---|
| Cashier | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` | `Version` |
| Cashier | `OrderPreparationStartedMessage`, `OrderPreparedMessage` | `Remake` |
| Barista | `OrderRemakeRequestedMessage` | `Remake` |
| Barista | `OrderPlacedMessage` | `OrderItems` |

Sem essa verificação, um número ausente seria lido como 0, o que parece uma primeira revisão real ou uma primeira
bebida real. Um `OrderItems` ausente chegaria ao handler sem lista nenhuma, então a verificação o recusa antes de o
handler rodar.

::: details Para ir mais fundo: duplicatas e a ordem das mensagens
O RabbitMQ entrega uma mensagem pelo menos uma vez (at-least-once), então um destinatário pode receber a mesma mensagem
duas vezes. Mensagens em filas diferentes também podem chegar em uma ordem diferente da que foram enviadas. Um
cancelamento pode chegar ao Barista antes do pedido que ele cancela. Todo handler é escrito para isso. O Cashier só
guarda um produto se a `Version` dele for maior do que a armazenada, e ignora o progresso de um Remake mais antigo. O
Barista registra um cancelamento que chega primeiro e ignora o pedido feito que vem depois.
:::

<div class="deeper">

**Para ir mais fundo:** [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que tratar uma mensagem
duas vezes tem que ser seguro. [O que acontece quando uma parte falha](/pt-BR/operations/failures) mostra as novas
tentativas e as dead letters em ação.

</div>

## Cada destinatário guarda a sua própria cópia {#each-receiver-keeps-its-own-copy}

O remetente e o destinatário não compartilham um projeto C#. Cada destinatário guarda a sua própria cópia dos records
que lê, no seu próprio projeto `Domain`, como
[`src/Cashier/NCafe.Cashier.Domain/Messages`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain/Messages).
Uma cópia tem que usar o mesmo nome de tipo e os mesmos nomes de propriedades, porque são eles que definem a routing
key e o JSON.

Testes de contrato conferem se as cópias batem. Um **teste de contrato** registra em um arquivo o que um destinatário
espera, e os testes do remetente provam que as mensagens dele se encaixam. O NCafe usa o [Pact](https://docs.pact.io/)
para isso, com um arquivo por par de destinatário e remetente em
[`contracts/pacts`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts):

| Arquivo | Destinatário | Remetente | Mensagens |
|---|---|---|---|
| `Cashier-Admin.json` | Cashier | Admin | As três mensagens de produto |
| `Barista-Cashier.json` | Barista | Cashier | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` |
| `Cashier-Barista.json` | Cashier | Barista | `OrderPreparationStartedMessage`, `OrderPreparedMessage` |

Cada mensagem esperada nesses arquivos também diz a sua exchange e a sua routing key.

<div class="deeper">

**Para ir mais fundo:** [Testes de contrato](/pt-BR/concepts/contract-testing) explica o Pact do zero.
[Mude um contrato de mensagem](/pt-BR/contributing/contracts) mostra uma mudança passo a passo.

</div>

## Saiba mais {#learn-more}

- RabbitMQ, [Topics tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- Pact, [How Pact works](https://docs.pact.io/getting_started/how_pact_works)
