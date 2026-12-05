# Messaging with RabbitMQ

::: tip In short
NCafe's services never call each other. When something happens that another service cares about, the service sends a
message through RabbitMQ, and the other service picks it up when it can. This page explains exchanges, queues and
acknowledgements, how NCafe names them, and what happens when a message cannot be handled.
:::

## Tickets on the rail

In a busy café, the cashier does not walk to the barista and wait for the drink. They clip a ticket to the rail and
serve the next customer. The barista takes tickets off the rail as they free up. If the barista steps out, the tickets
wait on the rail.

A **message** is that ticket, a small piece of data that says what happened, such as "order 17 was placed". A
[message broker](https://en.wikipedia.org/wiki/Message_broker) is the rail. It is a program that holds messages until
the receiver takes them. NCafe uses [RabbitMQ](https://www.rabbitmq.com/). The [Docker Compose](/run/docker) setup
runs RabbitMQ 4.4.

Because messages wait in the broker, a service can be slow, restarting or down for a while, and nothing is lost. The
sender never waits for the receiver. See [Microservices](/concepts/microservices) for why the services stay apart.

## The parts of RabbitMQ

A message passes through four parts on its way from one service to another:

- An **exchange** is where a sender publishes. It does not store messages. It only decides which queues get a copy.
- A **routing key** is a label on each message. The exchange uses it to choose queues.
- A **queue** stores messages, in order, until a receiver takes them.
- A **binding** is a rule that connects a queue to an exchange. It says "send me the messages with this routing key".

The receiver is a **consumer**. It reads from one queue.

```mermaid
flowchart LR
  P["Cashier worker"] -- "routing key<br/>order_placed_message" --> X{{"exchange<br/>cashier"}}
  X -- "binding" --> Q[("queue<br/>barista-service.cashier.<br/>order_placed_message")]
  Q --> C1["Barista API 1"]
  Q --> C2["Barista API 2"]
```

NCafe's exchanges are [topic exchanges](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet), which match routing
keys against each binding. Each binding in NCafe names one exact routing key.

## What NCafe sends

Each service publishes to its own exchange, and only its [worker](/services/workers), the background program next to
its API, publishes. Cashier's and Barista's APIs consume.

| Exchange | Message | Consumed by |
|---|---|---|
| `admin` | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` | Cashier API, to keep its [catalog](/services/cashier/catalog) |
| `cashier` | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` | Barista API |
| `barista` | `OrderPreparationStartedMessage`, `OrderPreparedMessage` | Cashier API |

Every message is a C# record that implements `IBusMessage`. The sender and the receiver each have their own copy of the
record, in their own Domain project. The two copies must agree on names and fields, and
[Contract testing](/concepts/contract-testing) checks that they do. [Messages between services](/reference/messages) lists every field.

## What a message carries

A message can say very little or a lot. Martin Fowler
[describes two styles](https://martinfowler.com/articles/201701-event-driven.html), among others:

- An **event notification** is thin. It says "product 42 changed", and a receiver that wants the details asks the
  sender. The message stays small and the receiver always reads the latest data. But the receiver depends on the sender
  being up, and every change costs a call back.
- **Event-carried state transfer** is fat. The message carries the data the receiver needs, so the receiver keeps its
  own copy and never calls back. It keeps working while the sender is down. In exchange, the copy is only
  [eventually consistent](/concepts/consistency), the same data lives in two places, and every field in the message is
  something the sender must keep sending.

NCafe's [integration rule](/concepts/microservices) forbids calling back, so its messages carry what the receiver
needs. A `ProductChangedMessage` carries the whole product, name, description, price and `Version`, even when the edit
changed only the price. Cashier's [catalog](/services/cashier/catalog) is built from those messages alone, which is
event-carried state transfer. `OrderPlacedMessage` carries every line, with its product id, name, quantity and price,
and the customer's name, so Barista never needs the menu. `OrderCanceledMessage` carries only the order id and the time,
because the fact itself is all Barista needs.

A message is also not the event behind it. Each service's [outbox mapper](/concepts/outbox#which-events-become-messages)
turns a few private events into message records. Cashier's `OrderPlaced` holds a `Customer`, and the mapper sends only
`CustomerName`. Domain-driven design calls such a shared, documented format between services a
[published language](https://www.domainlanguage.com/ddd/reference/). A service can change its own events freely, as
long as the mapper still produces the same messages. Changing the messages themselves needs more care, because another
team's code reads them. [Changing events and messages](/beyond/changing-events) covers that.

## How NCafe names things

NCafe builds every name from the message class, so nothing has to be configured per message:

| Name | Rule | Example |
|---|---|---|
| Exchange | The publishing service's `RabbitMq:ExchangeName` setting | `cashier` |
| Routing key | The message class name in snake case | `order_placed_message` |
| Queue | `<RabbitMq:QueuePrefix>.<exchange>.<routing key>` | `barista-service.cashier.order_placed_message` |
| Dead-letter queue | The queue name plus `.dead-letter` | `barista-service.cashier.order_placed_message.dead-letter` |

The queue prefix is `barista-service` for Barista and `cashier-service` for Cashier. A consumer's copy of a message
names the exchange it comes from with a C# [attribute](https://learn.microsoft.com/dotnet/csharp/advanced-topics/reflection-and-attributes/),
a label in square brackets on the class:

```csharp
[Message("cashier")]
public sealed record OrderPlacedMessage(Guid Id, [property: JsonRequired] OrderItem[] OrderItems, string CustomerName) : IBusMessage;
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Messages/OrderPlacedMessage.cs)
and [naming code](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqWireFormat.cs)

## Receiving messages

An API subscribes to each message type in its `Program.cs`. Here is Barista:

```csharp
app.UseMessageSubscriber()
   .Subscribe<OrderPlacedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message))
   .Subscribe<OrderCanceledMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message))
   .Subscribe<OrderRemakeRequestedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message));
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Program.cs)

The handler turns the message into a [command](/concepts/cqrs), a request to change something, and sends it through [MediatR](https://github.com/jbogard/MediatR), a
library that passes a request to the class that handles it, like an HTTP endpoint does. When the API starts,
`RabbitMqConsumerService` sets up each subscription:

1. It opens a channel, a light session inside the one RabbitMQ connection, for this message type.
2. It declares the dead-letter queue and the queue. Declaring creates them if they do not exist yet.
3. It declares the exchange and binds the queue to it with the routing key.
4. It sets the prefetch to 1 and starts consuming, with manual acknowledgements.

Cashier's API answers its `/alive` health check, the address a tool calls to ask "are you running?", only after it has
bound its queues. The [Aspire](/run/aspire) setup, which starts every part of NCafe on your machine, relies on this. It
starts the Admin and Barista workers only after Cashier's API is alive, because Cashier binds the queues they publish
to.

### Acknowledgements

A consumer **acknowledges** a message to tell the broker "done, you can delete it". NCafe acknowledges only after the
handler has finished. If the API crashes halfway, the broker never got the acknowledgement, so it delivers the message
again, to this API or another copy.

So a message can arrive more than once, but it is never lost. This is called **at-least-once delivery**, and every
handler must cope with it. [Duplicates and idempotency](/concepts/idempotency) shows how.

### Prefetch

The **prefetch** is how many unacknowledged messages the broker may hand one consumer at a time. NCafe sets it to 1.
Each consumer works on one message per queue, and the next one waits in the queue, where another consumer can take it.
See the [RabbitMQ docs on prefetch](https://www.rabbitmq.com/docs/consumer-prefetch).

### Competing consumers

Barista's API runs as two copies. Both consume from the same queues. RabbitMQ gives each message to one of them, never
both. This pattern is called [competing consumers](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CompetingConsumers.html),
and it spreads the work. [Two Barista instances](/services/barista/replicas) covers the rest of that setup.

### Quorum queues

Every NCafe queue is a [quorum queue](https://www.rabbitmq.com/docs/quorum-queues). This is RabbitMQ's durable queue
type. It writes messages to disk and can keep copies on several RabbitMQ servers. NCafe declares every queue as
durable, so queues survive a broker restart.

## When a handler fails

A handler can fail for two kinds of reason, and NCafe treats them differently:

- A **transient** failure may pass by itself. Redis, the store for the lists that screens read, is restarting. Or
  KurrentDB, the database that stores every event, is briefly unreachable. Trying again a moment later often works.
- A **permanent** failure will fail the same way every time. The message breaks a domain rule, or its body is not
  valid JSON. Trying again is pointless.

| Exception | Kind | What the consumer does |
|---|---|---|
| A `DomainException`, such as `OrderNotFoundException` | Permanent | Dead-letters the message at once |
| `ArgumentException` and the exceptions derived from it | Permanent | Dead-letters the message at once |
| `JsonException`, or a body that does not deserialise | Permanent | Dead-letters the message at once |
| Anything else | Transient | Tries again, up to 4 attempts in all |

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/MessageFailure.cs)

```mermaid
flowchart LR
  D["Delivery"] --> H["Run handler"]
  H -- "success" --> A["Acknowledge"]
  H -- "transient,<br/>attempts left" --> W["Wait 200, 400,<br/>then 800 ms"]
  W --> H
  H -- "permanent, or<br/>last attempt" --> N["Dead-letter"]
```

Between attempts the consumer waits 200 ms, then 400 ms, then 800 ms. Each attempt runs in a fresh
[dependency injection](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection) scope. The consumer
logs "Attempt 1 of 4 failed for message ..." at Warning for each retry, and "Dead-lettering message ... after 4
attempt(s)." at Error when it gives up.

### Dead-letter queues

A **dead-letter queue** holds messages that could not be handled, so a person can look at them. NCafe gives every queue
its own.

To dead-letter a message, the consumer rejects it without asking for it back. RabbitMQ then moves it to the dead-letter
queue, where it stays until someone moves it back or deletes it. [Dead-lettered messages](/operations/dead-letters) shows how to
inspect and replay them.

::: details Deeper: retry settings and queue arguments
The retries come from two settings:

- `RabbitMq:Retry:MaxAttempts`, default 4, allowed 1 to 10.
- `RabbitMq:Retry:InitialDelay`, default 200 ms, allowed 0 to 1 second. The wait before attempt `n` is
  `InitialDelay * 2^(n-2)`.

The API checks both at start. At the maximum settings, the nine waits add up to 511 seconds. The code keeps that below
RabbitMQ's default acknowledgement timeout, after which the broker would close the channel of a consumer that holds a
message too long. `RabbitMq:QueuePrefix` is also required for any service that consumes.

Each main queue is declared with these arguments:

| Argument | Value | Effect |
|---|---|---|
| `x-queue-type` | `quorum` | A quorum queue |
| `x-dead-letter-exchange` | `""` | Rejected messages go through the default exchange, which routes by queue name |
| `x-dead-letter-routing-key` | the dead-letter queue's name | So they land in this queue's dead-letter twin |
| `x-dead-letter-strategy` | `at-least-once` | RabbitMQ keeps a message until the dead-letter queue has confirmed it |
| `x-overflow` | `reject-publish` | RabbitMQ applies `at-least-once` only with this setting; with the default `drop-head` it falls back to at-most-once. The queues set no length limit, so no publish is refused |

The dead-letter queue is a plain quorum queue with no other arguments.
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs))
:::

## Messages can arrive out of order

A queue keeps its messages in the order they were published. That does not mean they are handled in that order.
RabbitMQ's page on [broker semantics](https://www.rabbitmq.com/docs/semantics) says so. With more than one consumer
on a queue, each consumer can see messages out of order. In NCafe, three things change the order:

- **Competing consumers.** The two Barista copies take turns. Copy A takes message 1 and copy B takes message 2. With a
  prefetch of 1, each works on one message at a time, and B can finish first.
- **Retries.** A message that fails waits in its consumer for its next attempt. Meanwhile the other copy takes the
  messages behind it.
- **Redelivery.** A message whose consumer crashed comes back after later ones were handled. A dead-lettered message
  may be replayed hours later.

On top of that, each message type has its own queue, so two messages about one order travel separately. NCafe does not
try to restore the order. Every handler gives the right result whatever order messages arrive in, as
[Duplicates and idempotency](/concepts/idempotency#out-of-order-too) shows.

Systems that need the order keep it per key, such as per order id, with one of these:

- **Partition by key.** Send every message for one key to the same queue, and give each queue a single consumer.
  RabbitMQ's [consistent hash exchange](https://github.com/rabbitmq/rabbitmq-server/tree/main/deps/rabbitmq_consistent_hash_exchange),
  a plugin that ships with RabbitMQ but must be enabled, picks a queue from a hash of the routing key or a header. In
  [Kafka](https://kafka.apache.org/documentation/), messages with the same key go to the same partition, and each
  partition is read in order by one consumer of a group.
- **Single active consumer.** A queue declared with `x-single-active-consumer` set to `true` delivers to one consumer
  at a time, and another takes over if it goes away. Order holds, but that queue loses its parallel work. See
  [Consumers](https://www.rabbitmq.com/docs/consumers#single-active-consumer).
- **Streams.** A [RabbitMQ stream](https://www.rabbitmq.com/docs/streams) is a log that consumers read by position
  without removing messages. Super streams split it into partitions, each read in order by one active consumer.
  [Queues and logs](/beyond/log-brokers) compares the two models.

Each choice has a cost. A message that keeps failing blocks every message behind it with the same key, just as a
failing event stalls a [projection](/concepts/projections#when-a-projection-fails). And the order only holds within one
key, never across keys.

## Publishing messages

Only the [outbox relay](/concepts/outbox) in each worker publishes, through `RabbitMqPublisher`. Each publish follows
the same steps:

1. Open a new channel with **publisher confirms** turned on. A confirm is the broker saying "I have this message".
2. Declare the exchange, so it exists even if no consumer has started yet.
3. Publish with `mandatory` set, so the broker hands back a message that no queue is bound to receive.
4. Wait for the confirm. The whole publish, from opening the channel to the confirm, must finish within 10 seconds.

Each message is marked **persistent**, so RabbitMQ writes it to disk. It also carries two ids:

- `MessageId` is the id of the stored event the message came from. Every copy of one message has the same id.
- `CorrelationId` is the id of the order or product, so you can find every message about one order.

If the broker hands the message back, refuses it or does not confirm in time, the publish throws. The relay then keeps
the event and tries again later. A message is never quietly dropped.

The channel is closed after each publish, so a channel that failed is never used again.
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqPublisher.cs))

## Stopping cleanly

When an API shuts down, the consumer stops in three steps:

1. It cancels each consumer at the broker, so no new message arrives.
2. It waits for the messages already in a handler to finish and be acknowledged.
3. It closes the channels.

A message waiting between two attempts does not get its next attempt. The consumer leaves it unacknowledged, and the
broker delivers it again to another copy or after the restart. If shutdown takes longer than the host allows, the
consumer aborts its channels, and the broker delivers every unacknowledged message again.

<div class="deeper">

**Go deeper:** [The outbox](/concepts/outbox) explains how a stored event becomes a message, and
[Duplicates and idempotency](/concepts/idempotency) shows why a message that arrives twice does no harm.

</div>

## Learn more

- RabbitMQ, [tutorials](https://www.rabbitmq.com/tutorials)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
- Enterprise Integration Patterns, [Competing Consumers](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CompetingConsumers.html)
