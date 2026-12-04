# Versions and conflicts

::: tip In short
Two people can change the same order or product at the same moment, from two screens. Without care, one of them
silently undoes the other. NCafe stops that with a version number. Every write says which version it was based on,
and a write based on an old version is refused. This page shows the problem, the two checks, and what each screen does
when it is refused.
:::

## Two screens, one latte

Alex and Jo both run the café's Admin page. Both open the latte, which is at version 3 and costs 4.00.

1. Alex changes the price to 4.50 and saves. The latte is now at version 4.
2. Jo, still looking at version 3, fixes a typo in the description and saves.

Jo's edit sends the whole product as Jo saw it, with the name, the description and the old price, 4.00. If NCafe simply stored it,
the latte would cost 4.00 again. Alex's change would be gone, and neither of them would know. This is called a
**lost update**.

## Optimistic concurrency

One fix is to lock the latte while Alex edits it, so Jo has to wait. That is called pessimistic locking, and it makes
everyone wait for the slowest person.

NCafe uses [optimistic concurrency](https://en.wikipedia.org/wiki/Optimistic_concurrency_control) instead. Nobody
locks anything. Each write carries the version the person saw, and NCafe checks it when the write arrives. If the
thing has moved on since, NCafe refuses the write, and the person looks again.

```mermaid
sequenceDiagram
  participant A as Alex's screen
  participant J as Jo's screen
  participant API as Admin API
  A->>API: PUT latte, price 4.50, version 3
  API-->>A: 200, version 4
  J->>API: PUT latte, new description, version 3
  API-->>J: 409 version conflict
  J->>API: GET /products
  API-->>J: latte at version 4, price 4.50
```

Jo sees the new price, and edits the description again on top of it.

## Where versions come from

Every product and order is an [event stream](/concepts/event-sourcing). Its **version** is the position of its last
event. It is `0` after the first event, and one more for each event after that.

- **Read models carry it.** Each item a `GET` returns has a `version`. The [projection](/concepts/projections) sets
  it to the position of the last event it applied.
- **Most writes return it.** A successful command usually answers with the new version, such as `{ "version": 4 }`.
  The screen uses that for its next write without waiting for a reload. A few writes answer without a body. These
  are Admin's create and delete, Barista's Complete and Cashier's hand-over.
- **Every write sends it.** Commands that change an existing order or product carry `Version`. The records mark it
  required, for example `[property: JsonRequired] long Version` on `PlaceOrder`, so a body without it is a `400`.
  Admin's delete takes it as `?version=` in the query string.

The cart shows the chain well. Creating the order returns version 0. Adding a latte returns version 1, and the cart
sends 1 with its next item. Each answer feeds the next request.

## Two checks

`EventStoreRepository` is the class that loads and saves aggregates. An [aggregate](/concepts/event-sourcing) is the
object that guards one stream, such as one order. The repository checks the version twice:

| Check | When | What it catches |
|---|---|---|
| Load time | `GetById` loads the aggregate and compares its version with the one the screen sent | A screen that is out of date. It is refused before any business rule runs |
| Append time | `Save` tells KurrentDB "append only if the stream is still at revision N" | Another write that landed between this load and this save |

```csharp
public async Task<TAggregate> GetById<TAggregate>(Guid id, long expectedVersion) where TAggregate : AggregateRoot
{
    var aggregate = await Load<TAggregate>(id);
    if (aggregate is not null && aggregate.Version != expectedVersion)
    {
        // ...
        throw new AggregateConflictException(typeof(TAggregate), id);
    }

    return aggregate;
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreRepository.cs)

The append-time check belongs to KurrentDB, the database that stores the events. `Save` works out the revision the stream had before the new events, or "no
stream yet" for a brand new aggregate, and passes it with the append. If the stream has moved, KurrentDB throws
`WrongExpectedVersionException`, and `Save` turns it into the same `AggregateConflictException`.

The load-time check alone would leave a gap. Two requests could both load version 3, both pass, and both append. The
append-time check closes that gap. Only the first append succeeds.

## Two kinds of 409

NCafe's APIs answer every error as [problem details](https://www.rfc-editor.org/rfc/rfc9457), a standard JSON shape
for HTTP errors. Its `type` field names the kind of problem. An `AggregateConflictException` becomes `409 Conflict`
with a special problem type:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Product '0f8fad5b-d9cb-469f-a165-70867728950e' was changed by someone else."
}
```

A business rule can also answer `409`, for example "Cannot place order '...' when item list is empty." That one has the
default problem type. The two mean different things, and the web UI tells them apart by the `type`:

| | Version conflict | Rule conflict |
|---|---|---|
| `type` | `/problems/version-conflict` | The default for `409` |
| Means | What the screen showed is out of date | The current state does not allow this |
| The screen | Reloads or starts over, and never sends the write again | Shows the `detail` in an error message |

The web UI's check is one function:

```ts
/** What the screen shows is out of date. Screens reload or abandon; they never re-send the write. */
export function isVersionConflict(error: unknown): error is ApiError {
  return error instanceof ApiError && error.status === 409 && error.problemType === versionConflictType
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/api.ts)

The screen never retries by itself, because the person decided based on old data. After a reload they may decide
differently. [HTTP APIs](/concepts/http-apis) lists every status code.

## What each screen does after a version conflict

| Screen | Write | Message shown | Then |
|---|---|---|---|
| Admin | Edit or delete a product | "Latte was changed elsewhere", "Reloading the menu." | Reloads the menu. The edit dialog closes |
| Cashier, new order | Add or remove an item, place, cancel the cart | "This order was changed elsewhere", "Start the order again." | The cart empties, and the next item starts a new order |
| Cashier, orders list | Pay, cancel, remake, refund | "Sam's order was changed elsewhere", "Reloading the orders." | Reloads the list. An open dialog closes |
| Pickup | Hand over | "Sam's order was changed elsewhere", "Reloading the board." | Reloads the board |
| Barista | Start or complete a drink | "Sam's order was changed elsewhere", "Reloading the orders." | Reloads the board |

"Latte" and "Sam" stand for the product's name and the customer's name.

## Conflicts inside message handlers

A message from another service carries no screen version. When Barista reports that a drink is ready, Cashier must
record it on the order as it is now. So message handlers load with `GetLatest`, which skips the load-time check. See
[CQRS](/concepts/cqrs#getbyid-or-getlatest).

The append-time check still applies. Barista's two progress messages for one order can arrive at Cashier together, on
two queues. Both load version 5, both decide, and only the first save succeeds. The second handler then loads the
order again and decides again on version 6:

```csharp
catch (AggregateConflictException) when (attempt < MaxAttempts)
{
    logger.LogInformation(
        "Order {OrderId} changed while recording Barista's progress; reloading (attempt {Attempt} of {MaxAttempts}).",
        orderId, attempt, MaxAttempts);
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RecordOrderProgress.cs)

Cashier's progress handlers and Barista's cancel and remake handlers each try up to three times this way. After the
third conflict, the exception reaches the RabbitMQ consumer, the code in the API that takes messages off a queue. A
conflict is not a business rule failure, so the consumer treats it as transient and retries the delivery. See
[Messaging with RabbitMQ](/concepts/messaging#when-a-handler-fails).

::: details Deeper: payment mixes both kinds of load
`PayForOrder` loads with `GetById` and the screen's version, so a stale screen cannot charge anyone. A conflict while
storing the charge request means nothing was charged, and the screen gets its `409`.

Once the payment gateway has answered, money may have moved, so the answer must be stored. If that save meets a conflict,
usually because Barista's progress landed meanwhile, the handler reloads with `GetLatest` and records the answer on
the newest version. It tries up to three saves. It rethrows after the third conflict, or sooner if the order no longer
waits for this charge, because another request or a cancel already recorded it.
([source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PayForOrder.cs))
:::

::: details Deeper: why every event must reach the read model
A screen takes its version from the read model. If the projection skipped an event, the read model's version would
stay one behind the stream, and the screen's next write would always fail with a version conflict.

So projections map every event that follows the item's creation, even events that change no field. The comment on
Barista's projection of `OrderPreparationStarted` says so. "Required for the version too: an event without a handler
does not advance the read model's version, so every reload after a start would carry a stale version and Complete
would answer 409." Cashier maps `OrderChargeRequested` with an empty update for the same reason.
:::

<div class="deeper">

**Go deeper:** [Duplicates and idempotency](/concepts/idempotency) shows how message handlers cope with repeats, and
[Two Barista instances](/services/barista/replicas) shows the version check across two copies of one API.

</div>

## Learn more

- Wikipedia, [Optimistic concurrency control](https://en.wikipedia.org/wiki/Optimistic_concurrency_control)
- Martin Fowler, [Optimistic Offline Lock](https://martinfowler.com/eaaCatalog/optimisticOfflineLock.html)
- KurrentDB, [documentation](https://docs.kurrent.io/), the section on appending events and expected revisions
- RFC 9457, [Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
