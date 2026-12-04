# CQRS

::: tip In short
NCafe splits every service into two halves. The write side takes commands, checks the rules and stores events in
KurrentDB. The read side answers queries from data prepared in Redis, a fast in-memory database. This split is called CQRS. This page shows how a
command and a query each travel through the code, and when a command loads an order with `GetById` or `GetLatest`.
:::

## Two kinds of request

A café gets two kinds of request. "One latte for Sam, please" changes something, because a drink has to be made and paid
for. "Is my latte ready?" changes nothing. Someone just looks at the pickup board.

Software has the same split. A **command** asks the system to change something, such as "place this order". A
**query** asks a question and changes nothing, such as "which orders are open?".

[CQRS](https://learn.microsoft.com/azure/architecture/patterns/cqrs), Command Query Responsibility Segregation, says
the two should use different models. The code that decides whether Sam's order can be placed needs the order's rules
and its full history. The pickup board only needs a short list of names. Forcing both through one model makes both
worse, so CQRS gives each its own.

## The two sides in NCafe

![NCafe's CQRS and event sourcing: commands load an aggregate from KurrentDB and append events, a projection in the worker fills Redis, and queries read Redis only](/images/ncafe-cqrs-event-sourcing.svg)

| | Write side | Read side |
|---|---|---|
| Takes | Commands, such as `PlaceOrder` | Queries, such as `GetOrders` |
| Works with | An [aggregate](/concepts/event-sourcing#aggregates-the-object-that-guards-one-stream), the object that holds one order's rules, such as Cashier's `Order`, rebuilt from its events | A read model, such as Cashier's order view, stored as JSON |
| Stores in | [KurrentDB](/concepts/event-sourcing), as events | Redis, in one hash per read model |
| Code | A command handler in the service's Domain project | A query handler in the same project |
| Answers | The new `version`, or an error | The data, each item with its `version` |

Between the two sides runs a [projection](/concepts/projections) in the service's worker. It reads every new event and
updates the read model in Redis.

## How a command travels

Every command follows the same three steps: load, decide, append.

```mermaid
sequenceDiagram
  participant API as Cashier API
  participant H as PlaceOrderHandler
  participant R as IRepository
  participant O as Order aggregate
  participant K as KurrentDB
  API->>H: PlaceOrder(orderId, customer, version)
  H->>R: GetById(orderId, version)
  R->>K: read order-id stream
  R-->>H: Order, rebuilt from its events
  H->>O: PlaceOrder(customer, now)
  O-->>O: check the rules, raise OrderPlaced
  H->>R: Save(order)
  R->>K: append OrderPlaced at the expected revision
  R-->>H: new version
```

Here is the handler itself:

```csharp
public async Task<PlacedOrder> Handle(PlaceOrder command, CancellationToken cancellationToken)
{
    var order = await _repository.GetById<Order>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

    order.PlaceOrder(command.Customer, _timeProvider.GetUtcNow());

    return new PlacedOrder(await _repository.Save(order), order.Total);
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PlaceOrder.cs)

1. **Load.** `GetById` reads the `order-<id>` stream and replays it into an `Order`. If the order has moved past the
   version the screen sent, it throws, and the API answers `409`.
2. **Decide.** `order.PlaceOrder` checks the rules. An empty cart throws `CannotPlaceEmptyOrderException`. If the rules
   pass, it raises `OrderPlaced`.
3. **Append.** `Save` appends the new events to the stream and returns the stream's new version. The API sends that
   version back to the screen, which uses it for the next command.

The handler does not touch Redis's order view and does not send any message. Another order screen learns about the
change when the projection updates the view. Barista learns about it when the [outbox relay](/concepts/outbox)
publishes `OrderPlacedMessage`.

One command also reads the read side, but only for reference data. Adding an item to a cart looks up the product's
name and price in Cashier's catalog in Redis, then stores them in the `OrderItemAdded` event
([source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/AddItemToOrder.cs)).
From then on the order keeps that name and price, whatever happens to the catalog.

## How a query travels

A query is much simpler. It never touches KurrentDB and never loads an aggregate.

```mermaid
sequenceDiagram
  participant API as Cashier API
  participant H as GetOrdersHandler
  participant R as IReadModelRepository
  participant D as Redis
  API->>H: GetOrders
  H->>R: GetAll()
  R->>D: HGETALL cashier:order
  R-->>H: every order view
  H-->>API: newest 20, plus orders owing a refund
```

```csharp
public async Task<Order[]> Handle(GetOrders query, CancellationToken cancellationToken)
{
    var newestFirst = (await orders.GetAll()).OrderByDescending(order => order.PlacedAt).ToArray();
    return [.. newestFirst.Where((order, index) => index < GetOrders.Limit || order.OwesRefund())];
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Queries/GetOrders.cs)

`IReadModelRepository<T>` has two methods, `GetById` and `GetAll`, and no way to write. The read model is already in
the shape the screen needs, so the handler only filters and sorts. Admin's `GetProducts` drops deleted products, and
Cashier's `GetReadyOrders` keeps orders that are both Completed and Paid.

## `GetById` or `GetLatest`

`IRepository` has two ways to load an aggregate. The difference is whether a person's screen made the decision.

| | `GetById(id, expectedVersion)` | `GetLatest(id)` |
|---|---|---|
| Loads | The aggregate, if it is still at the version the caller saw | The aggregate at whatever version it has now |
| On a newer version | Throws `AggregateConflictException`, so the API answers `409` | Loads it anyway |
| Used for | Commands from a screen, such as add an item, place, pay, cancel, hand over, start, complete, edit or delete a product | Integration messages, and recording a payment gateway's answer |
| Append-time check | Yes | Yes |

A screen's command carries the version the person saw, because they decided based on what was on screen. If the
order changed since, their decision may no longer make sense, so NCafe refuses it.

A message from another service has no screen version. When Barista reports that a drink is ready, Cashier must record
it on the order as it is now, so `RecordOrderCompletedHandler` uses `GetLatest`. The append is still checked. If another
write landed between the load and the save, the save fails and the handler loads again.
[Versions and conflicts](/concepts/concurrency) walks through both cases.

::: details Deeper: the payment case
`PayForOrder` starts with `GetById` at the screen's version, so a stale screen cannot charge. It stores the charge
request, then asks the payment gateway. If saving the gateway's answer meets a conflict, because Barista's progress
landed on the order in the meantime, the handler reloads with `GetLatest` and records the answer on the newest
version, up to three saves. The screen's version decided the charge, and the money has moved, so the answer must not
be lost to an unrelated change.
([source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PayForOrder.cs))
:::

## What the split buys, and what it costs

- **Each side has the right shape.** The `Order` aggregate holds counts of payment and refund attempts, the gateway's
  payment reference and any charge still waiting for an answer. No screen shows those. The order view holds a customer
  name, lines, a total, a status, a payment status and a few timestamps, ready to display.
- **Reads never wait for writes.** A busy board reading Redis does not slow down a command appending to KurrentDB.
- **The read side can be thrown away and rebuilt.** It is worked out from the events, so a projection can rebuild it
  from the start. Cashier's copy of the menu is the one exception. It comes from Admin's messages, not from events, so
  nothing rebuilds it by itself. See [Projections and read models](/concepts/projections).
- **The cost is lag.** After a command succeeds, the read model catches up a moment later. A `GET` sent right after a
  write can still show the old data. This is called
  [eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency), and the screens are written to cope with
  it.

<div class="deeper">

**Go deeper:** [Projections and read models](/concepts/projections) explains how the read side is kept up to date, and
[Cashier](/services/cashier/) shows every command and query of one service.

</div>

## Learn more

- Microsoft, [CQRS pattern](https://learn.microsoft.com/azure/architecture/patterns/cqrs)
- Martin Fowler, [CQRS](https://martinfowler.com/bliki/CQRS.html)
- Greg Young, [CQRS Documents](https://cqrs.files.wordpress.com/2010/11/cqrs_documents.pdf)
