# The outbox

::: tip In short
When Cashier places an order, two things must happen. Cashier stores the order, and Barista hears about it. Doing both
in one request can leave one done and the other not. NCafe avoids that with an outbox. A command only stores events, and a
relay in each worker publishes the messages later. This page shows the problem, the pattern, and how NCafe's relay
publishes, retries and gives up.
:::

## Two writes, one crash

Imagine Cashier's place-order handler did both jobs itself:

1. Append `OrderPlaced` to the order's [stream](/concepts/event-sourcing), its list of events, in KurrentDB, the
   database that stores every event.
2. Publish `OrderPlacedMessage` to [RabbitMQ](/concepts/messaging), the message broker that carries messages between
   services.

Now picture a busy morning. The cashier places Sam's latte order, and KurrentDB stores `OrderPlaced`. Right then the
Cashier API restarts, before step 2 runs. The cashier's screen shows the order as placed, Sam pays and waits at the
counter. Barista never got the message, so nobody makes the drink.

Swap the steps and it goes wrong the other way. Barista gets the message and starts the latte, then the append fails
because someone changed the order a moment earlier. Barista makes a drink for an order that was never placed.

This is the **dual-write problem**. One action writes to two systems, and nothing makes both writes succeed or fail
together. A crash, a timeout or a network blip between them leaves the two systems disagreeing.

## The transactional outbox

The [transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html) pattern removes the second
write from the request:

1. The request writes only to its own database. It stores the outgoing message there too, in an "outbox", in the same
   [transaction](https://en.wikipedia.org/wiki/Database_transaction) as the change. A transaction is a group of
   writes that the database keeps all together or not at all.
2. A separate process, the **relay**, reads the outbox and publishes each message. It marks a message as sent only after
   the broker confirms it.

Now there is one write per request, so it either happens or it does not. If the relay crashes, it starts again from the
first message it has not marked, so every stored change gets published.

## The event store is the outbox

NCafe needs no outbox table. The stored events already are the list of everything that happened, in order. So the relay
reads the events themselves, and each service decides which of them other services should hear about.

```mermaid
flowchart LR
  H["Command handler"] -- "append OrderPlaced" --> K[("KurrentDB<br/>$ce-order")]
  K -- "persistent subscription" --> R["Outbox relay<br/>in Cashier worker"]
  R -- "OrderPlacedMessage" --> MQ{{"RabbitMQ<br/>exchange cashier"}}
```

A command handler never touches RabbitMQ. It appends events and returns. The relay runs in each service's
[worker](/services/workers), the background program next to its API. It sits next to the
[projection](/concepts/projections) and reads the same **category stream**. KurrentDB builds a category stream by
itself. For example, `$ce-order` links every event from every `order-...` stream, so one reader sees all of Cashier's
orders in the order they were stored.

### Which events become messages

Most events are private to their service. The few that other services need are called **integration events**. Each
Domain project has an **outbox mapper** that looks at one event and answers with one of three results:

| Result | Meaning | The relay then |
|---|---|---|
| `Publish(message)` | Other services need this | Publishes the message, then acknowledges the event |
| `Skip(reason)` | An integration event that must not be published | Logs the reason and acknowledges the event |
| `Ignore` | Not an integration event | Acknowledges the event |

Here is Cashier's mapper:

```csharp
public OutboxMapping Map(Event @event) => @event switch
{
    // Order.PlaceOrder rejects an empty order, so null Items can only mean a legacy event.
    OrderPlaced { Items: null } => new OutboxMapping.Skip(
        "OrderPlaced was stored before it carried its items; skipped."),
    OrderPlaced placed => new OutboxMapping.Publish(new OrderPlacedMessage(
        placed.Id,
        placed.Items.Select(i => new OrderItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray(),
        placed.Customer.Name)),
    OrderCanceled canceled => new OutboxMapping.Publish(new OrderCanceledMessage(canceled.Id, canceled.CanceledAt)),
    OrderRemakeRequested remake => new OutboxMapping.Publish(
        new OrderRemakeRequestedMessage(remake.Id, remake.Remake, remake.RequestedAt)),
    _ => new OutboxMapping.Ignore(),
};
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/CashierOutboxMapper.cs)

The mapper does no input or output. If it throws, the event can never be mapped, and the relay parks it. Admin's mapper
publishes all three product events. Barista's publishes `OrderPreparationStarted` and `OrderPrepared`.

Another way to build a relay is change data capture, which reads a database's own change log.
[Queues and logs](/beyond/log-brokers) explains it, and why NCafe does not need it.

## How the relay reads events

The relay reads through a KurrentDB **persistent subscription**. The server keeps the subscription's position, in a
named **group**, and waits for the relay to answer each event:

- **Ack** means done. The server moves on.
- **Nack with retry** means try again. The server delivers the event again and counts the delivery.
- **Nack with park** means give up for now. The server moves the event to the group's list of parked events and
  carries on with the next one.

This differs from the projection, which keeps its own position in Redis, the store that holds the read models. Each
worker's group reads its service's category stream:

| Worker | Stream | Group |
|---|---|---|
| Admin | `$ce-product` | `admin-outbox-relay` |
| Cashier | `$ce-order` | `cashier-outbox-relay` |
| Barista | `$ce-baristaOrder` | `barista-outbox-relay` |

The settings are `EventStore:OutboxRelay:Stream` and `EventStore:OutboxRelay:GroupName`. A new group starts at the
first event of the stream, so a fresh group publishes every stored event once more.

## Publish, then acknowledge

For each event, the relay publishes first and acknowledges the event only after RabbitMQ confirms the message:

```mermaid
sequenceDiagram
  participant K as KurrentDB
  participant R as Outbox relay
  participant MQ as RabbitMQ
  K->>R: OrderPlaced, delivery 0
  R->>R: mapper says Publish
  R->>MQ: OrderPlacedMessage
  MQ-->>R: confirmed
  R->>K: ack
```

If the relay crashes after the confirm and before the ack, KurrentDB delivers the event again and the relay publishes
the message a second time. So a message can be published twice, but a stored event is never left unpublished. This is
at-least-once delivery. Every copy carries the event's id as its `MessageId`, and every consumer is built to handle the
same message twice. See [Duplicates and idempotency](/concepts/idempotency).

### When publishing fails

If RabbitMQ is down, has no queue for the message, refuses it or does not confirm within 10 seconds, the relay waits,
then nacks the event with retry. The wait starts at 1 second and doubles with each delivery of the same event, up to 30 seconds.

Once an event has been retried as often as the group allows, 60 times by default, the next failure parks it. The relay
logs an Error such as "Parking OrderPlaced ... after 61 failed publish attempts." and the next events flow again. A
parked event stays parked until someone replays it. [Parked events](/operations/parked-events) shows how.

The relay also parks events it can never publish. These are an event it cannot read back, an event the mapper throws
on, and a link whose target stream was deleted. It acknowledges KurrentDB's own system events, whose type starts with
`$`, without publishing.

::: details Deeper: the timing budget and the one-at-a-time buffer
KurrentDB gives the relay a fixed time to answer each event, the group's message timeout. If the relay takes longer,
KurrentDB assumes it died and delivers the event again, maybe to another relay, while the first one still holds it. So
the relay's worst case must fit inside that timeout:

| Part | Time |
|---|---|
| One publish attempt, channel cleanup included | 10 s |
| The longest wait before the nack, `MaxRetryDelay` | at most 30 s |
| A margin for the nack and acks | 20 s |
| Message timeout set on the group | 60 s |

The relay subscribes with a buffer size of 1, so it holds one event at a time. A slow event can never make other
events wait in the buffer until they time out.

The wait comes before the nack on purpose. KurrentDB redelivers a retried event within milliseconds, so a wait after
the nack would come too late. If the worker stops during the wait, the relay leaves the event unanswered,
and the next subscriber gets it.

The settings and their limits, all checked at start:

- `EventStore:OutboxRelay:InitialRetryDelay`, default 1 second, above zero and at most `MaxRetryDelay`.
- `EventStore:OutboxRelay:MaxRetryDelay`, default 30 seconds, at most 30 seconds.
- `EventStore:OutboxRelay:MaxRetryCount`, default 60, from 1 to 100.

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/OutboxRelaySettings.cs)
:::

::: details Deeper: the group's settings are checked at every subscribe
KurrentDB stores a group's settings when the group is created, and the relay never changes an existing group. Before
each subscribe, the relay creates the group if it is missing, with these settings: resolve links, start from the first
event, a 60-second message timeout, the configured `MaxRetryCount`, and the `DispatchToSingle` strategy. If the group
already exists, the relay leaves it as it is.

Then it reads the stored settings back and checks them:

- If KurrentDB returns no settings, the relay logs an Error and does not consume.
- If resolve links is turned off, it logs an Error and does not consume. Without it, the relay would get raw link
  events instead of the events they point to.
- If the message timeout is shorter than 10 s plus `MaxRetryDelay` plus 20 s, it logs an Error and does not consume.
- If the stored `MaxRetryCount` differs from the setting, it logs a Warning and uses the stored value, because that is
  the one KurrentDB enforces.

After an Error, the relay asks again after its usual backoff, so it starts consuming once someone fixes the group. The
log asks you to update the existing group in place rather than delete it.
[Parked events](/operations/parked-events#update-the-group-in-place) shows how.
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs))
:::

## One trace from request to Barista

[Distributed tracing](https://opentelemetry.io/docs/concepts/signals/traces/) follows one piece of work across
services, as a tree of timed steps called spans. The outbox could break that tree, because the publish happens later,
in another process.

NCafe keeps the tree whole. When the API appends an event, KurrentDB's .NET client writes the current trace's
`$traceId` and `$spanId` into the event's metadata. The relay reads them back and starts its "OrderPlaced relay" span
as a child of that trace. So the trace runs from the HTTP request that placed the order, through the relay, on to
Barista. [Observability](/concepts/observability) shows what that looks like.

::: details Deeper: what the relay adds to each message
The relay builds two ids for each message:

- `MessageId` is the id of the resolved event, not of the link in the category stream. It stays the same whichever
  stream links to the event.
- `CorrelationId` is the event's `Id`, the id of the order or product. Every NCafe event carries it.

The relay's span carries both, as `messaging.message.id` and `messaging.message.conversation_id`. If the metadata holds
no valid trace, the relay starts a new trace, and the message is still published.
:::

<div class="deeper">

**Go deeper:** [Messaging with RabbitMQ](/concepts/messaging) explains what happens after the publish, and
[Parked events](/operations/parked-events) shows how to replay an event the relay gave up on.

</div>

## Learn more

- microservices.io, [Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html)
- Microsoft, [Transactional Outbox pattern with Azure Cosmos DB](https://learn.microsoft.com/azure/architecture/databases/guide/transactional-outbox-cosmos)
- [KurrentDB documentation](https://docs.kurrent.io/), the persistent subscriptions section
- OpenTelemetry, [Traces](https://opentelemetry.io/docs/concepts/signals/traces/)
