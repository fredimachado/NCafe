# Projections and read models

::: tip In short
Commands store events in KurrentDB, but no screen reads events. Each service's worker turns the events into data shaped
for a screen and keeps it in Redis. This page explains how that projection runs, how it remembers where it stopped,
what happens when it fails, and why a screen can lag a moment behind a write.
:::

## The board and the bookmark

Picture the café's order book again, with one line for everything that happened. Nobody reads the whole book to find out
which drinks are ready. One person keeps the pickup board instead. Each time a new line goes into the book, they read
it and update the board. When they take a break, they leave a bookmark in the book, so they know where to start again.

NCafe has the same three parts:

- A **read model** is data kept in the shape one screen needs, like the board. Cashier's order view is one.
- A **projection** is the code that reads events in order and updates a read model, like the person at the board.
- A **checkpoint** is the bookmark, the position of the last event the projection applied.

Read models are the read side of [CQRS](/concepts/cqrs). They are worked out from the events, so you can throw one
away and rebuild it.

## The read models in NCafe

NCafe keeps every read model in [Redis](https://redis.io/docs/latest/), a database that holds its data in memory. Each
read model is one Redis [hash](https://redis.io/docs/latest/develop/data-types/hashes/), a key that holds a small table
of fields and values. Each field is one product's or order's id, and its value is that item as JSON.

| Redis key | What it holds | Built from | Kept by |
|---|---|---|---|
| `admin:product` | Admin's menu | `$ce-product` | Admin worker's projection |
| `cashier:order` | Cashier's placed orders | `$ce-order` | Cashier worker's projection |
| `barista:baristaOrder` | Barista's tickets | `$ce-baristaOrder` | Barista worker's projection |
| `cashier:product` | Cashier's copy of the menu | Admin's product messages | Cashier API's read-model writer |

The first three are projections of the service's own events. Each reads its service's
[category stream](/concepts/event-sourcing#category-streams-every-order-in-one-list), which links every event of one
kind into one list. The last one is different, and has [its own section](#cashier-s-catalog-a-read-model-with-no-checkpoint)
below.

A key has two parts. The first is the service's `ReadModels:KeyPrefix` setting, which is `admin`, `cashier` or `barista`. The
second is the read model's class name with a lowercase first letter. The same name picks the category stream, so
Cashier's `Order` class reads `$ce-order` and writes `cashier:order`
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/ReadModelKeys.cs)).

The prefix may hold only lowercase letters, digits and `-`, and the service refuses to start otherwise. With no `:` in
a prefix, one service's key can never equal another's.

## How a projection runs

Each worker runs one projection as a background service. Here is Cashier's, after a payment:

```mermaid
sequenceDiagram
  participant W as Cashier worker
  participant K as KurrentDB
  participant R as Redis
  W->>R: read the checkpoint of cashier:order
  R-->>W: 41
  W->>K: subscribe to $ce-order after 41
  K-->>W: OrderPaid, position 42
  W->>R: read the order and the checkpoint
  W->>W: apply OrderPaid to the order
  W->>R: commit the order and checkpoint 42
```

1. The worker reads its checkpoint from Redis and subscribes to the category stream just after it. With no checkpoint,
   it starts from the first event.
2. KurrentDB sends every stored event after that position, then every new one as it is appended.
3. For each event, the worker runs the matching handler, then commits the changed item and the new checkpoint together.

The handlers are short. Each one says which event creates an item and which events change it:

```csharp
projection.OnCreate<OrderPlaced>(Placed);
// ...
projection.OnUpdate<OrderPaid>(@event => @event.Id, (@event, order) =>
{
    order.Payment = PaymentStatus.Paid;
    order.PaidAt = @event.PaidAt;
    order.PaymentDeclineReason = null;
});
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Projections/OrderProjection.cs)

An event with no handler is skipped, with a log line such as "Skipping event 'OrderCreated' because it is not mapped."
Cashier's order view starts at `OrderPlaced`, so the cart events before it never reach the view.

### Every mapped event moves the version

Each item in a read model carries a `Version`. The projection sets it to the event's position in the item's own
stream, such as `order-<id>`, so it matches the aggregate's version. Screens send this version with their next command.
See [Versions and conflicts](/concepts/concurrency).

Only a mapped event moves the version. So Cashier maps `OrderChargeRequested` even though it changes no field. The code
says why:

```csharp
// Changes no field, but must be mapped: only a mapped event moves the view's version, and a view one revision
// behind the stream makes the screen's next write a version conflict.
projection.OnUpdate<OrderChargeRequested>(@event => @event.Id, (_, _) => { });
```

## The checkpoint and the commit script

The checkpoint lives in the same hash as the items, in a field named `$checkpoint`. An id never contains `$`, so no item
can clash with it. It holds a position in the category stream, such as `$ce-order`, not in one order's stream.

A commit must write the item and the checkpoint together. If the worker saved the item and crashed before saving the
checkpoint, it would apply the same event twice after a restart. So the commit is one
[Lua script](https://redis.io/docs/latest/develop/interact/programmability/eval-intro/) that Redis runs as a single step,
with nothing else running in between:

```lua
local current = redis.call('HGET', KEYS[1], ARGV[1])
if (ARGV[2] == '' and current) or (ARGV[2] ~= '' and current ~= ARGV[2]) then
  return {0, current}
end
redis.call('HSET', KEYS[1], ARGV[3], ARGV[4], ARGV[1], ARGV[5])
return {1}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisProjectionStore.cs)

The script first checks that the stored checkpoint is still the one the worker expects. Only then does it write, and its
only write is one `HSET` of the item and the checkpoint. Both change or neither does.

When the worker restarts, it reads `$checkpoint` and carries on from there. It logs "Subscribing to EventStore stream
'$ce-order' after checkpoint 41." and, once it has read every stored event, "Caught up with EventStore stream
'$ce-order'."

## When a projection fails

Many things can go wrong. KurrentDB or Redis can go away, or a handler can throw. The worker then logs an Error that starts with
"Projection of EventStore stream '$ce-order' failed; resubscribing from the last checkpoint", waits, and subscribes
again after the stored checkpoint. The wait starts at 1 second and doubles after each further failure, up to 30
seconds.

The checkpoint never moves past an event whose handler fails. So a handler that always fails on one event **stalls**
the projection. It retries that event forever, with an Error each time, and never reaches the events behind it. The
read model stops changing, although the API still accepts commands.

This is on purpose. A projection that skipped the event would leave a read model that is wrong, and nobody would know.
A stalled projection is loud. Someone fixes the handler or the data, restarts the worker, and it carries on from the
checkpoint. [When things go wrong](/operations/failures) lists the symptoms.

::: details Deeper: the retry settings and a typical permanent failure
The waits come from `EventStore:Resubscribe:InitialDelay`, default 1 second, and `EventStore:Resubscribe:MaxDelay`,
default 30 seconds. The worker checks them at start. The initial delay must be above zero, and the maximum must be at
least the initial delay and at most 5 minutes
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/ProjectionResubscribeSettings.cs)).

A typical permanent failure is an update for an item the read model does not have. The handler for `OrderPaid` needs
the order view that `OrderPlaced` created. If it is missing, the worker throws "Order {id} does not exist, so OrderPaid
cannot update it." and stalls there.

If KurrentDB ends the subscription without an error, the worker waits the initial delay and subscribes again, the same
way.
:::

## Two copies of one worker

NCafe runs one worker per service. While a worker restarts or is redeployed, the old and the new copy can run for a
moment side by side, both reading the same events and writing the same hash.

The commit script makes that safe, because each copy commits only on top of the checkpoint it expects. Suppose copy A
commits event 42. Copy B then tries to commit event 42 on top of checkpoint 41, and the script refuses, because the
stored checkpoint is now 42.

Copy B sees that 42 already includes its event, takes 42 as its own checkpoint and skips the event. Each event changes
the read model once, and the checkpoint never moves backwards.

A test, `TwoInstances_ApplyEachEventOnce`, runs two projections against one store to check this
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure.Tests/EventStore/EventStoreProjectionServiceTests.cs)).

## When Redis goes back in time

Redis keeps its data in memory. With `appendonly yes`, it also writes every change to an
[append-only file](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) on disk and replays it
when it starts. NCafe runs Redis with `appendfsync everysec`, which flushes that file to disk about once a second. A
crash can lose the last second of writes.

So Redis can come back older than the worker last saw it. The same happens if someone deletes a key, or restores an
old backup. The items and the checkpoint sit in one hash and were committed together, so they go back together. The
read model is still consistent, only older.

The worker notices at its next mapped event. The checkpoint it finds is not the one it expects, so it throws an exception whose message ends
"The read side changed under it; resubscribing from the stored checkpoint." The worker logs it with the same
"Projection of EventStore stream … failed" Error as any other failure. It then subscribes again from the stored
checkpoint and applies the lost events again. If the whole key is gone, it starts from the first event and
rebuilds the read model.

An idle worker notices nothing until the next event arrives, so until then the API serves the older data. To rebuild a
read model on purpose, delete its key and restart the worker. [Reset and rebuild data](/operations/reset) shows how.

[Backups and high availability](/beyond/backup) explains which stores a real system backs up, and what a restore to
an older point breaks.

## Cashier's catalog: a read model with no checkpoint

Cashier needs product names and prices to fill a cart. Products belong to Admin, and a service never reads another
service's streams. See [Microservices](/concepts/microservices).

So Admin publishes a message for each change: `ProductCreatedMessage`, `ProductChangedMessage` or
`ProductDeletedMessage`. Each carries Admin's `Version` of the product. Cashier's API receives them and keeps its own
copy in `cashier:product`.

This read model has no checkpoint. Cashier has no stream it could read again, and a [message](/concepts/messaging) is
gone from its queue once Cashier acknowledges it. So the catalog follows two other rules, through
`IReadModelWriter<Product>`:

1. **Keep the newest.** `PutIfNewer` stores an entry only if its `Version` is higher than the stored one. The three
   messages arrive on three queues, so they can come in any order and more than once. Any order ends with the same
   catalog. A delete leaves a **tombstone**, an entry marked `IsDeleted` at the delete's version. Admin refuses any
   change after a delete, so no later message can bring the product back.
2. **Make it durable before saying yes.** A lost write could never be rebuilt. So after each write, the writer asks
   Redis to confirm that the write is on disk before Cashier acknowledges the message.

```csharp
public Task PutIfNewer(T model) =>
    WriteDurably(database => database.ScriptEvaluateAsync(
        PutIfNewerScript, [_key], [model.Id.ToString(), ReadModelJson.Serialize(model), model.Version],
        CommandFlags.DemandMaster));
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisReadModelWriter.cs)

::: details Deeper: how the writer proves a write is on disk
After the write, the writer sends [`WAITAOF`](https://redis.io/docs/latest/commands/waitaof/) `1 0 2000`. Redis answers
once the append-only file holding this connection's writes is flushed to disk, or after 2 seconds. With
`appendfsync everysec` that takes up to about a second, so each product message waits about that long.

- If the flush is not confirmed in time, the writer throws `TimeoutException`. The consumer treats it as a transient
  failure, one that may go away by itself, and tries the message again.
- `WAITAOF` only covers writes sent on the same connection. The writer notes the connection's id and socket count
  before the write and after `WAITAOF`. If either changed, it throws and the message is tried again.
- A message older than the stored entry still writes the stored entry back unchanged. That way the flush covers the
  entry that wins, even if another copy of Cashier wrote it.
- `WAITAOF` blocks the connection that sends it. So the writer has its own Redis connection, named
  `ncafe-read-model-writer`, and reads never queue behind it.
- The proof only holds for one standalone Redis server. A connection string with more than one endpoint stops the
  service at start.
- A read model type has one writer, either a projection or `IReadModelWriter`, never both. Registering both stops the service at
  start.
:::

Because the catalog cannot rebuild itself, losing `cashier:product` needs a manual replay of Admin's events.
[Product catalog](/services/cashier/catalog) covers it.

## What lag means for screens

When a command succeeds, the API answers at once with the new version. The read model catches up a moment later, once
the worker has read the event and committed it. A `GET` sent in between still returns the old data. This is
[eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency). Every read model reaches the latest state,
just not at the same instant as the write.

Each screen copes in its own way:

- **Admin:** after you create or edit a product, the page asks for the menu again, up to 5 times, 600 ms apart, until
  the list shows the new product or the saved version.
- **Cashier orders:** the list reloads every 3 seconds. Until a row reaches the version a write returned, the screen
  shows the fields that write changed, such as the new payment status, over the older row.
- **Pickup:** the board reloads every 3 seconds.
- **Barista board:** the API pushes each change to every open board right after the write, and the page reloads the
  full list every 10 seconds. See [Live updates](/concepts/real-time).

<div class="deeper">

**Go deeper:** [The web UI](/services/web-ui/) shows how each screen fetches and holds data, and
[Workers](/services/workers) shows what else runs next to each projection.

</div>

[Eventual consistency](/concepts/consistency) explains which data is always current, and how each screen shows you
your own changes.

## Learn more

- Microsoft, [Materialized View pattern](https://learn.microsoft.com/azure/architecture/patterns/materialized-view)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
- Redis, [Hashes](https://redis.io/docs/latest/develop/data-types/hashes/)
- Martin Fowler, [CQRS](https://martinfowler.com/bliki/CQRS.html)
