# Messages between services

::: tip In short
Admin, Cashier and Barista never call each other directly. They send messages through RabbitMQ instead. This page lists
every message in one place, with its fields, who sends it, who receives it, the event it comes from, and the exchange,
routing key and queues it travels through. It ends with the rules that turn a message's name into all of those names.
:::

## Messages in plain words

At a café, the cashier writes an order slip and puts it on the bar. The barista picks it up when they are free. Later
the barista calls "Sam's latte is ready", and the cashier hears it. Nobody waits for anybody. The slip and the call are
**messages**.

NCafe's services work the same way. A **message** is a small JSON document that says something happened, such as "this
order was placed". The services pass messages through [RabbitMQ](https://www.rabbitmq.com/), a **message broker**. A
broker is a program that holds messages until the receiver is ready to take them.

Four RabbitMQ words appear on this page:

- An **exchange** is where a sender publishes. It holds nothing. It copies each message into the queues bound to it.
- A **queue** holds messages in order until a receiver takes them and confirms it handled them.
- A **routing key** is a label on each message. A queue is bound to an exchange for one routing key, and receives only
  messages with that label.
- A **dead-letter queue** is a side queue. A message that cannot be handled moves there and waits for a person.

<div class="deeper">

**Go deeper:** [Messaging with RabbitMQ](/concepts/messaging) explains exchanges and queues step by step.

</div>

## Who sends what

Each service publishes from its worker. The worker's **outbox relay** reads the service's stored events and publishes
one message for each event that other services need. The APIs receive the messages.

```mermaid
flowchart LR
  AW[admin-worker] -- product created, changed, deleted --> AX{{admin exchange}}
  AX --> CA[cashier-api]
  CW[cashier-worker] -- order placed, canceled, remake requested --> CX{{cashier exchange}}
  CX --> BA[barista-api]
  BW[barista-worker] -- preparation started, prepared --> BX{{barista exchange}}
  BX --> CA
```

| Message | From | To | Produced from the event |
|---|---|---|---|
| `ProductCreatedMessage` | Admin | Cashier | `ProductCreated` |
| `ProductChangedMessage` | Admin | Cashier | `ProductChanged` |
| `ProductDeletedMessage` | Admin | Cashier | `ProductDeleted` |
| `OrderPlacedMessage` | Cashier | Barista | `OrderPlaced` |
| `OrderCanceledMessage` | Cashier | Barista | `OrderCanceled` |
| `OrderRemakeRequestedMessage` | Cashier | Barista | `OrderRemakeRequested` |
| `OrderPreparationStartedMessage` | Barista | Cashier | `OrderPreparationStarted` |
| `OrderPreparedMessage` | Barista | Cashier | `OrderPrepared` |

Admin receives no messages. Every other event stays inside the service that stored it. For example, Cashier never
publishes a payment, a refund, an abandoned cart or a hand-over, and Barista never publishes its own copy of a placed
order.

Source: [`AdminOutboxMapper.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Messages/AdminOutboxMapper.cs),
[`CashierOutboxMapper.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/CashierOutboxMapper.cs),
[`BaristaOutboxMapper.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Messages/BaristaOutboxMapper.cs).

## Fields

`Id` is always the id of the product or the order the message is about. Times are written with their offset from UTC,
such as `2026-12-03T10:00:00+00:00`.

| Message | Fields |
|---|---|
| `ProductCreatedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` |
| `ProductChangedMessage` | `Id`, `Name`, `Description`, `Price`, `Version`. The whole product after the edit. |
| `ProductDeletedMessage` | `Id`, `Version` |
| `OrderPlacedMessage` | `Id`, `OrderItems` (each `ProductId`, `Name`, `Quantity`, `Price`), `CustomerName` |
| `OrderCanceledMessage` | `Id`, `CanceledAt` |
| `OrderRemakeRequestedMessage` | `Id`, `Remake`, `RequestedAt` |
| `OrderPreparationStartedMessage` | `Id`, `StartedAt`, `Remake` |
| `OrderPreparedMessage` | `Id`, `PreparedAt`, `Remake` |

`Version` is the revision of Admin's event in the product's stream. Cashier uses it to keep only the newest state of a
product when messages arrive out of order. `Remake` is the preparation number. 0 is the first drink, 1 the first
remake, and so on. Barista copies it from `OrderRemakeRequestedMessage` onto its progress messages, so Cashier can tell
which drink a message is about.

The body is the message record written as JSON, with property names exactly as in C#. A placed order looks like this:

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

**Go deeper:** [Product catalog](/services/cashier/catalog) shows how Cashier uses `Version`.
[Remake](/services/cashier/remake) shows how it uses `Remake`.

</div>

## Exchanges, routing keys and queues

Each service publishes to one exchange named after itself. Each receiving API creates one queue per message type,
bound to that exchange for that message's routing key, and one dead-letter queue next to it.

Below each table, the publisher's line names the stream its relay reads and its subscription group. The stream is a
KurrentDB **category stream**, such as `$ce-product`, which holds every event of every product. The **subscription
group** is the name under which KurrentDB remembers how far the relay got.

### On the `admin` exchange

| Routing key | Queue | Dead-letter queue |
|---|---|---|
| `product_created_message` | `cashier-service.admin.product_created_message` | `cashier-service.admin.product_created_message.dead-letter` |
| `product_changed_message` | `cashier-service.admin.product_changed_message` | `cashier-service.admin.product_changed_message.dead-letter` |
| `product_deleted_message` | `cashier-service.admin.product_deleted_message` | `cashier-service.admin.product_deleted_message.dead-letter` |

Publisher `admin-worker`, which reads `$ce-product` with the group `admin-outbox-relay`. Consumer `cashier-api`.

### On the `cashier` exchange

| Routing key | Queue | Dead-letter queue |
|---|---|---|
| `order_placed_message` | `barista-service.cashier.order_placed_message` | `barista-service.cashier.order_placed_message.dead-letter` |
| `order_canceled_message` | `barista-service.cashier.order_canceled_message` | `barista-service.cashier.order_canceled_message.dead-letter` |
| `order_remake_requested_message` | `barista-service.cashier.order_remake_requested_message` | `barista-service.cashier.order_remake_requested_message.dead-letter` |

Publisher `cashier-worker`, which reads `$ce-order` with the group `cashier-outbox-relay`. Consumer `barista-api`.
Under Aspire and Docker Compose, two `barista-api` instances share these queues, and RabbitMQ gives each message to one
of them.

### On the `barista` exchange

| Routing key | Queue | Dead-letter queue |
|---|---|---|
| `order_preparation_started_message` | `cashier-service.barista.order_preparation_started_message` | `cashier-service.barista.order_preparation_started_message.dead-letter` |
| `order_prepared_message` | `cashier-service.barista.order_prepared_message` | `cashier-service.barista.order_prepared_message.dead-letter` |

Publisher `barista-worker`, which reads `$ce-baristaOrder` with the group `barista-outbox-relay`. Consumer
`cashier-api`.

<div class="deeper">

**Go deeper:** [The outbox](/concepts/outbox) explains how a stored event becomes a message.
[Two Barista instances](/services/barista/replicas) explains the shared queues.
[Dead-lettered messages](/operations/dead-letters) shows how to look at a dead-letter queue.

</div>

## Naming rules

Every name above comes from the message's C# type name and two settings. Nobody writes a queue name by hand.

1. A message is a C# record whose name ends in `Message` and that implements `IBusMessage`.
2. The **routing key** is the type name in lowercase snake case. `OrderPlacedMessage` becomes `order_placed_message`.
3. The publisher sends to the exchange in its `RabbitMq:ExchangeName` setting, which is the service's name, such as
   `cashier`.
4. The receiver's copy of the record carries `[Message("cashier")]`, the name of the exchange it comes from.
5. The **queue** is `{QueuePrefix}.{exchange}.{routingKey}`. `RabbitMq:QueuePrefix` is the receiver's name followed by
   `-service`, such as `barista-service`.
6. The **dead-letter queue** is the queue's name followed by `.dead-letter`. A message the receiver rejects reaches it
   through RabbitMQ's default exchange.
7. Exchanges are durable topic exchanges, so they survive a broker restart. Both the publisher and the receiver declare
   the exchange, so either one can start first on an empty broker. Queues are durable
   [quorum queues](https://www.rabbitmq.com/docs/quorum-queues), a queue type that RabbitMQ stores on disk and can copy
   to several servers.

Renaming a message type therefore renames its routing key and its queues. [Change a message contract](/contributing/contracts)
explains how to do that safely.

Source: [`RabbitMqWireFormat.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqWireFormat.cs),
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).

## What travels with the body

The publisher sets these properties on every message:

| Property | Value |
|---|---|
| `MessageId` | The id of the stored event the message came from. A message published twice keeps the same id. |
| `CorrelationId` | The id of the product or the order, the same as the body's `Id`. A [correlation id](/reference/glossary#correlation-id) ties related messages together. |
| `Timestamp` | When the message was published, in whole seconds |
| Persistent | Yes, so RabbitMQ writes the message to disk |

The publisher also publishes with two safety checks. **Mandatory** means RabbitMQ returns a message that no queue is
bound for, instead of dropping it. **Publisher confirms** means the publisher waits until RabbitMQ says it stored the
message. If either check fails, or RabbitMQ does not confirm within 10 seconds, the outbox relay tries again later, so
a message does not vanish on the way. With the default settings, after 60 retries the relay **parks** the event in
KurrentDB. It sets the event aside for a person to look at.
[Parked events](/operations/parked-events) covers that case.

::: details Deeper: why the publishers wait for Cashier
A mandatory message needs a bound queue, and the receiving API creates its queues when it starts. So under Aspire,
`admin-worker` and `barista-worker` start only after `cashier-api` answers its `/alive` health check. `cashier-worker`
does not wait for Barista, because that would mean waiting for both of its instances. Instead, its relay retries until
one of them has bound the queues.
:::

## How a receiver handles a message

Each receiving API takes one message at a time from each queue. Then:

- If the handler succeeds, the API confirms the message and RabbitMQ deletes it.
- If the handler breaks a business rule, gets a bad argument, or the body is not valid JSON for the record, the API
  moves the message to the dead-letter queue at once. Trying again would fail the same way.
- If anything else fails, such as a database that is briefly down, the API tries again. It makes up to 4 attempts,
  waiting 200 ms, then 400 ms, then 800 ms. If the last attempt fails, the message goes to the dead-letter queue.

Some fields must be present, or the body counts as invalid and goes straight to the dead-letter queue:

| Receiver | Message | Required field |
|---|---|---|
| Cashier | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` | `Version` |
| Cashier | `OrderPreparationStartedMessage`, `OrderPreparedMessage` | `Remake` |
| Barista | `OrderRemakeRequestedMessage` | `Remake` |
| Barista | `OrderPlacedMessage` | `OrderItems` |

Without the check, a missing number would be read as 0, which looks like a real first revision or a real first drink.
A missing `OrderItems` would reach the handler as no list at all, so the check turns it away before the handler runs.

::: details Deeper: duplicates and the order of messages
RabbitMQ delivers a message at least once, so a receiver can get the same message twice. Messages on different queues
can also arrive in a different order than they were sent. A cancel can reach Barista before the order it cancels.
Every handler is written for this. Cashier keeps a product only if its `Version` is higher than the stored one, and
ignores progress for an older remake. Barista records a cancel that arrives first and ignores the placement that
follows.
:::

<div class="deeper">

**Go deeper:** [Duplicates and idempotency](/concepts/idempotency) explains why handling a message twice must be safe.
[What happens when a part fails](/operations/failures) shows retries and dead letters in action.

</div>

## Each receiver keeps its own copy

The sender and the receiver do not share a C# project. Each receiver keeps its own copy of the records it reads, in its
own `Domain` project, such as
[`src/Cashier/NCafe.Cashier.Domain/Messages`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain/Messages).
A copy must use the same type name and the same property names, because those decide the routing key and the JSON.

Contract tests check that the copies match. A **contract test** records what a receiver expects in a file, and the
sender's tests prove its messages fit. NCafe uses [Pact](https://docs.pact.io/) for this, with one file per receiver
and sender in [`contracts/pacts`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts):

| File | Receiver | Sender | Messages |
|---|---|---|---|
| `Cashier-Admin.json` | Cashier | Admin | The three product messages |
| `Barista-Cashier.json` | Barista | Cashier | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` |
| `Cashier-Barista.json` | Cashier | Barista | `OrderPreparationStartedMessage`, `OrderPreparedMessage` |

Each expected message in these files also names its exchange and routing key.

<div class="deeper">

**Go deeper:** [Contract testing](/concepts/contract-testing) explains Pact from scratch.
[Change a message contract](/contributing/contracts) walks through a change.

</div>

## Learn more

- RabbitMQ, [Topics tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- Pact, [How Pact works](https://docs.pact.io/getting_started/how_pact_works)
