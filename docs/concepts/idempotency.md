# Idempotency

::: tip In short
NCafe can deliver the same message more than once, and messages about one order can arrive in any order. Every
message handler is written so that a repeat or a late message changes nothing. This page explains why duplicates
happen in NCafe and how each handler makes them harmless.
:::

## Doing the same thing twice

A barista gets two tickets for Sam's latte, because the printer jammed and printed it again. A careful barista checks
the order number, sees that order 17 is already on the bar, and makes one latte, not two.

An operation is [idempotent](https://en.wikipedia.org/wiki/Idempotence) when doing it twice has the same effect as
doing it once. "Turn the light on" is idempotent. Press it twice and the light is on. "Toggle the light" is not. Press
it twice and the light is off again.

A message handler that is idempotent can receive the same message any number of times and leave the system as if it
had received it once.

## Why NCafe sees the same message twice

NCafe's messaging promises **at-least-once delivery**. Every message arrives, but some arrive more than once. The other
choice, at most once, could lose a message, and a lost `OrderPlacedMessage` is a drink nobody makes.

Here is where the second copy comes from:

1. **The relay publishes again.** The [outbox relay](/concepts/outbox), the part of each worker that turns stored
   events into messages, publishes a message. RabbitMQ, the message broker, confirms it. Then the worker stops before
   it acknowledges the event. KurrentDB, the database that stores the events, delivers the event again, and the relay
   publishes it again.
2. **A late publish lands.** A publish attempt that passed its 10-second deadline can still reach RabbitMQ later,
   after the relay has already retried it.
3. **The consumer never acknowledged.** The API's consumer, the code that takes messages off a queue, handles a
   message and stops before it acknowledges it. RabbitMQ delivers it again, to this copy or another one.
4. **A later step failed.** The handler stored its change, then something after it failed. Cashier's catalog write
   landed but Redis, the store for read models, did not confirm it was on disk in time. Or Barista stored a cancel but
   could not tell the open boards. The consumer runs the whole handler again.
5. **Someone replays.** A person moves [dead-lettered messages](/operations/dead-letters) back, replays
   [parked events](/operations/parked-events), or starts a new relay group, which publishes every stored event again.

Every copy of one message carries the same `MessageId`, the id of the event it came from.

## Out of order, too

Each message type has its own queue. See [Messaging with RabbitMQ](/concepts/messaging). So messages about the same
order travel on different queues and can overtake each other:

- `OrderPreparedMessage` can reach Cashier before `OrderPreparationStartedMessage`.
- `OrderCanceledMessage` can reach Barista before `OrderPlacedMessage`.
- `ProductChangedMessage` can reach Cashier before `ProductCreatedMessage`.

Retries make this more likely. A message that fails and waits for its next attempt lets later messages pass it.

## Why exactly-once delivery does not exist

It would be simpler if every message arrived exactly once. No broker can promise that, and an old puzzle called the
[two generals problem](https://en.wikipedia.org/wiki/Two_Generals%27_Problem) shows why.

Two generals on two hills must attack at the same time. Their only way to talk is a messenger who crosses a valley
where he can be caught. General A sends "attack at dawn". General B replies "agreed", but B cannot know whether the
reply arrived, so B is not sure A will attack. A could confirm the reply, but then A does not know whether that
confirmation arrived. Every message needs another one to confirm it, and no number of messages makes both sides sure.

The outbox relay is general A. It publishes a message and waits for RabbitMQ's confirm. If the confirm never comes, the
relay cannot tell whether RabbitMQ has the message. It can send it again, which risks a duplicate, or not, which risks a
loss. A consumer that crashes between its work and its acknowledgement is in the same spot. So every system picks
at-most-once, which can lose messages, or at-least-once, which can repeat them.

What you can get is an **exactly-once effect**. That is at-least-once delivery plus a receiver that treats a repeat
as a no-op. That is what NCafe does, and the rest of this page shows how.

Some brokers do advertise exactly-once. Kafka's version, described in its
[design documentation](https://kafka.apache.org/42/design/design/), combines a producer whose retries do not
duplicate messages with transactions that commit a consumer's position and the messages it produced together. That
holds while the work reads from Kafka and writes back to Kafka. A charge to a card, a row in another database or an
email sits outside that transaction, and Kafka's own documentation says such systems need to cooperate, for example by
storing the consumer's position next to their own data. NCafe's projections use the same trick. Each one writes its
checkpoint in the same Redis step as the item, as
[the commit script](/concepts/projections#the-checkpoint-and-the-commit-script) shows.

## The idempotent receiver

The [idempotent receiver](https://www.enterpriseintegrationpatterns.com/patterns/messaging/IdempotentReceiver.html)
pattern says the receiver, not the sender, makes duplicates safe. A common way is to store the id of every message
handled and drop any id seen before.

NCafe does not do that. No handler checks `MessageId`. The consumer puts it in each log line and on each trace span, so
you can see that two deliveries were the same message, but nothing keeps a list of handled ids.

Instead, each handler decides from the stored state. Before it writes, it asks "has this already happened?" If the
answer is yes, it writes nothing. That also makes late messages safe, which a list of ids would not.

| Handler | Message | Why a repeat or a late copy changes nothing |
|---|---|---|
| Barista `PlaceOrder` | `OrderPlacedMessage` | A new order can only start a stream that does not exist yet |
| Barista `CancelOrder` | `OrderCanceledMessage` | A canceled order stays canceled |
| Barista `RemakeOrder` | `OrderRemakeRequestedMessage` | Only a remake number above the current one counts |
| Cashier `RecordOrderPreparing`, `RecordOrderCompleted` | Barista's progress messages | Progress only moves forward, within the current remake |
| Cashier `RecordProductInCatalog`, `RemoveProductFromCatalog` | Admin's product messages | Only a higher product version is stored |

## How each handler does it

### Barista places an order once

Each order's events live in their own [stream](/concepts/event-sourcing) in KurrentDB. A new order appends its first
event with the expectation "this stream does not exist yet", called `NoStream`. KurrentDB checks that as it appends. A second copy of the same `OrderPlacedMessage` meets an existing stream, and the
append fails with `AggregateConflictException`:

```csharp
catch (AggregateConflictException)
{
    // A new order appends with NoStream. A conflict means placement or cancel already started the stream.
    logger.LogInformation("Order {OrderId} was already stored before this delivery; announcing it again if still open.", command.Id);
    var stored = await _repository.GetLatest<BaristaOrder>(command.Id) ?? throw new OrderNotFoundException(command.Id);
    return stored.IsOpen
        ? new PlaceOrderResult.Placed(stored.ToTicket(stored.Version))
        : new PlaceOrderResult.Ignored();
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Commands/PlaceOrder.cs)

Nothing new is stored. If the ticket is still open, Barista announces it to the boards again. That repairs a first
announcement that failed. The board keeps one copy per order id, so a second announcement replaces the first instead
of adding a ticket.

### Barista cancels and remakes

- **Cancel:** if the order is already canceled, `Cancel` raises no event. If Barista has never heard of the order,
  because the cancel overtook the placement, it starts the stream with `OrderCanceledBeforePlaced`. The late
  `OrderPlacedMessage` then meets an existing stream, finds the ticket closed, and is ignored.
- **Remake:** each remake request carries a number, 1 for the first remake and 2 for the second. Barista stores a
  remake only if the order is not canceled and the number is above the one it holds. A repeat carries the same
  number, so it changes nothing. A remake and a cancel, in either order and any number of times, end with the ticket
  canceled.

A repeated cancel of a placed ticket still tells the boards again, because the first copy may have stored the cancel
and then failed to send. A comment in the code says "A retry must broadcast again if the first send failed after
saving the cancel."
([source](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Messaging/CashierMessagesSubscriber.cs))

### Cashier records progress forward only

Barista reports two steps, preparation started and drink prepared. Cashier's `Order` only moves forward, from Placed
to Preparing, Completed and HandedOver. A message for a step the order has already reached or passed changes nothing:

```csharp
switch (Status)
{
    case OrderStatus.Placed:
        RaiseEvent(new OrderPreparationStarted(Id, startedAt));
        return;
    case OrderStatus.Preparing or OrderStatus.Completed or OrderStatus.HandedOver or OrderStatus.Canceled:
        return;
    default:
        // New and Abandoned: Barista never heard of a cart.
        throw new CannotPrepareOrderException(Id);
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Entities/Order.cs)

So "prepared" arriving before "started" completes the order, and the late "started" finds it Completed and does
nothing. Progress on a canceled order changes nothing either, because that drink is written off.

Each progress message also carries the remake number it belongs to:

- A lower number is from an earlier preparation, replaced by the remake. Cashier ignores it.
- A higher number than Cashier knows cannot happen, because Barista only learns remake numbers from Cashier. Cashier
  throws `ArgumentOutOfRangeException`, a permanent failure, and the message is dead-lettered.

When a message changes nothing, Cashier logs "Order {OrderId} is already {Status} at remake {Remake}; the message
changes nothing." and the consumer acknowledges it.

### Cashier keeps the newest product

Every product message carries Admin's `Version` of the product. Cashier's catalog stores an entry only if its version
is higher than the stored one, with `PutIfNewer`. A repeat has the same version, and a late message has a lower one, so
neither changes anything. A delete leaves a tombstone, an entry marked as deleted, at the delete's version. Admin
refuses any change after a delete, so nothing can beat the tombstone.
[Projections and read models](/concepts/projections#cashier-s-catalog-a-read-model-with-no-checkpoint) shows the details.

::: details Deeper: how a handler knows that nothing changed
An [aggregate](/concepts/event-sourcing) is the object that guards one stream's rules. An aggregate method that
decides "nothing to do" simply raises no event. The handlers compare the number of pending
events before and after the call. In outline:

```csharp
var pendingBefore = order.GetPendingEvents().Count;
progress(order);
if (order.GetPendingEvents().Count == pendingBefore)
{
    // log "the message changes nothing" and return without saving
}
```

They compare with the count before the call, not with zero. An aggregate built in memory, as in the tests, keeps
every event it raised pending, and only Infrastructure can clear them.

These handlers load with `GetLatest`, because a message carries no version a screen saw. If another write lands
between the load and the save, the save fails, and the handler loads again and decides again, up to three times. Most
often the other write is Barista's other progress message for the same order. See [Versions and conflicts](/concepts/concurrency).
:::

## Screens and the payment gateway

Screens protect their commands a different way. Each write to an existing order or product carries the version the
screen saw. If a screen sends the same write twice, the first one moves the version, and the second one gets a `409`
version conflict instead of a second effect. The web UI never sends a write again after a conflict. See
[Versions and conflicts](/concepts/concurrency).

The payment gateway is outside NCafe, so Cashier sends each charge and refund with an idempotency key, a label that
lets the gateway spot a repeat. Cashier builds the key from the order id and the attempt number. A gateway that
honours the key answers a repeated key with its first answer and takes no more money.
[Payment](/services/cashier/payment) explains it.

<div class="deeper">

**Go deeper:** [Two Barista instances](/services/barista/replicas) shows two consumers sharing one queue, and
[Dead-lettered messages](/operations/dead-letters) shows how to replay messages safely.

</div>

## Learn more

- Wikipedia, [Idempotence](https://en.wikipedia.org/wiki/Idempotence)
- Enterprise Integration Patterns, [Idempotent Receiver](https://www.enterpriseintegrationpatterns.com/patterns/messaging/IdempotentReceiver.html)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
