# Event sourcing

::: tip In short
NCafe does not keep a row with the latest state of each order. It keeps the list of everything that happened to it, as
events, and works out the current state by replaying that list. This is called event sourcing. This page explains
events, streams and aggregates, shows exactly how NCafe stores an event in KurrentDB, and explains why a stored event
is never changed.
:::

## The order book

Picture a café that writes every order in a notebook, one line per thing that happened:

1. Order 17 opened by the cashier.
2. One latte added.
3. One croissant added.
4. Order 17 placed for Sam.
5. Order 17 paid.

Nobody rubs a line out. If the cashier makes a mistake, they write a new line that corrects it. To know where order 17
stands, you read its lines from the top. A bank statement works the same way. Your balance is the sum of the lines.

[Event sourcing](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing) builds software this way. The
notebook lines are **events**, and the list of lines for one order is a **stream**. The stored events are the record of
truth. Everything else, such as a list of open orders for a screen, is worked out from them.

## Events

An event is a fact about something that already happened, named in the past tense: `OrderPlaced`, `OrderPaid`,
`ProductChanged`. In NCafe each event is a C# record that derives from `Event` in Core:

```csharp
public sealed record ProductChanged : Event
{
    public ProductChanged(Guid id, string name, string description, decimal price)
    {
        Id = id;
        Name = name;
        Description = description;
        Price = price;
    }

    public string Name { get; }
    public string Description { get; }
    public decimal Price { get; }
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Events/ProductChanged.cs)

`Id` is the id of the product or order the event belongs to. Every event also has a `Version`, its position in its
stream. The properties have no public setters, so other code cannot change an event once it exists.

## Streams

A stream is the ordered list of events for one thing. NCafe names each stream after the class that owns it and the
thing's id, written as 32 hex digits without dashes:

| Service | Stream name | Example events |
|---|---|---|
| Admin | `product-<id>` | `ProductCreated`, `ProductChanged`, `ProductDeleted` |
| Cashier | `order-<id>` | `OrderCreated`, `OrderItemAdded`, `OrderPlaced`, `OrderPaid`, `OrderHandedOver` |
| Barista | `baristaOrder-<id>` | `OrderPlaced`, `OrderPreparationStarted`, `OrderPrepared` |

Cashier and Barista both have an `OrderPlaced`, but they are different classes in different services, stored in
different streams. Each service owns its own streams and never reads another's. See
[Microservices](/concepts/microservices).

## Aggregates: the object that guards one stream

An **aggregate** is the object in the code that owns one stream and enforces its rules. The term comes from
[domain-driven design](https://martinfowler.com/bliki/DDD_Aggregate.html). Admin's aggregate is `Product`, Cashier's is
`Order` and Barista's is `BaristaOrder`. Each derives from `AggregateRoot` in Core.

You ask an aggregate to do something. It checks the rules, and if they allow it, it raises an event. Here is how a
product is changed:

```csharp
public void Change(string name, string description, decimal price)
{
    EnsureNotDeleted();
    RaiseEvent(new ProductChanged(Id, name, Validate(name, description, price), price));
}

private void Apply(ProductChanged @event)
{
    Name = @event.Name;
    Description = @event.Description;
    Price = @event.Price;
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Entities/Product.cs)

The work is split in two:

- `Change` decides. It refuses to change a deleted product and validates the values. If anything is wrong it throws, and
  no event exists.
- `Apply` only records. It copies the event's values onto the object, and it never refuses. An `Apply` method runs both
  when the event is first raised and every time the stream is replayed later, so it must never fail on an old event.

`RaiseEvent` calls `Apply` and keeps the event in a list of pending events. Nothing is stored yet. The command handler
then calls `IRepository.Save`, which appends the pending events to the stream.

```mermaid
flowchart LR
  C["Command handler"] -- "product.Change(...)" --> A["Product aggregate"]
  A -- "RaiseEvent" --> P["Pending events"]
  C -- "repository.Save" --> K[("KurrentDB<br/>product stream")]
  P --> K
```

## Rebuilding the current state

To load a product, the repository reads its stream from the first event and replays every event into a fresh object:

1. Read `product-<id>` from the start. If the stream does not exist, return nothing.
2. Create an empty `Product` with its private, parameterless constructor.
3. For each stored event, turn the JSON back into an event object and call the matching `Apply` method.

After the last event, the object holds the current state. No database row stores "the price is 4.50". The price is
whatever the last `ProductCreated` or `ProductChanged` said.

Each NCafe stream covers one product or one order, so it stays short. The repository replays the whole stream on every
load, and NCafe keeps no snapshots. [Long streams and snapshots](#long-streams-and-snapshots) explains when that would
change.

::: details Deeper: how `Apply` is found, and the version check
`AggregateRoot` calls `this.AsDynamic().Apply(@event)`, using the [ReflectionMagic](https://github.com/davidebbo/ReflectionMagic)
library. At run time, .NET picks the `Apply` overload whose parameter type matches the event, even though the methods
are private. So each aggregate needs one `Apply` method per event type it can raise.

Every event carries its position in the stream. `AggregateRoot.Version` starts at `-1` for an empty stream.
`RaiseEvent` stamps the new event with `Version + 1`. When an event is applied, the aggregate checks that its version is
exactly one more than its own, and throws `InvalidVersionException` otherwise. Then it adds one to its own version. So
the version of an aggregate is always the version of its last event, and the first event of a stream is version `0`.

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Core/Domain/AggregateRoot.cs) and
[repository](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreRepository.cs)
:::

## Long streams and snapshots

Replaying is cheap while a stream is short. A typical Cashier order has about ten events: `OrderCreated`, one
`OrderItemAdded` for each tap on a product, `OrderPlaced`, `OrderChargeRequested`, `OrderPaid`,
`OrderPreparationStarted`, `OrderCompleted` and `OrderHandedOver`. A remake or a cancel adds a few more. A product has
its create, its edits and perhaps a delete. Reading that many small events is quick.

Now picture a stream that never ends, such as a bank account open for twenty years, or a café till that records every
sale. Each load would replay tens of thousands of events, and loading would get slower every day.

The usual fix is a [snapshot](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). Every so often,
say every 500 events, the code saves the aggregate's state as it stands after a known version. A load then reads the
newest snapshot and replays only the events after it. The events stay the record of truth, and the snapshot is only a
shortcut.

The shortcut has costs:

- **Snapshots have a shape.** A snapshot stores the aggregate's fields. When the class gains, loses or renames a field,
  old snapshots no longer fit. Each snapshot needs a version of its own, and the code must ignore or rebuild the old
  ones.
- **It is a second thing to keep right.** A bug in the snapshot code, or a change to an `Apply` method, can make the
  snapshot disagree with what replaying the events would give. Loads still work, so nobody notices.

So NCafe has none. Its streams are short because of how it draws them, one per order and one per product, not one per
customer or per till.

That is also the usual alternative: keep streams short by design. Accountants **close the books** at the end of each
period. They carry the closing balance into the new period and stop writing in the old one. A till would get one
stream per shift, ending with an event such as "shift closed" that carries the cash total the next shift starts from.
NCafe has no till, so this is only an example. Kurrent's
[Keep your streams short!](https://kurrentdb.kurrent.io/blog/keep-your-streams-short-temporal-modelling-for-fast-reads-and-optimal-data-retention)
describes the pattern, and its article on [snapshots](https://kurrentdb.kurrent.io/blog/snapshots-in-event-sourcing)
calls them a last resort.

## KurrentDB, the event store

An **event store** is a database built for streams of events. You can append events to the end of a stream, read a
stream, and subscribe to be told about new events. You cannot update or delete a single event in the middle.

NCafe uses [KurrentDB](https://www.kurrent.io/). It used to be called EventStoreDB, and the code still says
`EventStore` in class names such as `EventStoreRepository`, in settings such as `EventStore:OutboxRelay:Stream`, and in
the Aspire resource name `eventstore`.

![The KurrentDB stream browser listing streams such as baristaOrder-361c78268fc94427b99f0b9d62ce18cf and order-361c78268fc94427b99f0b9d62ce18cf](/images/eventstore.png)

This screenshot is from an older version, when the product was still called Event Store. It shows the same order in
two streams, Cashier's `order-…` and Barista's `baristaOrder-…`, with the same id. [Look inside](/run/look-inside)
shows how to open the current UI.

## How NCafe stores one event

When `Save` appends an event, KurrentDB stores four things with it:

| Part | What NCafe puts there | Example |
|---|---|---|
| Event id | A new random UUID | `b1c3…` |
| Event type | The event class's short name | `ProductChanged` |
| Data | The event as JSON, with property names as written in C# | `Name`, `Description`, `Price`, `Id` and the event's version |
| Metadata | A small JSON object naming the .NET class | `{"EventClrTypeName":"NCafe.Admin.Domain.Events.ProductChanged, NCafe.Admin.Domain, …"}` |

The metadata is how NCafe reads the event back. `EventClrTypeName` holds the full .NET type name, and the repository
uses it to turn the JSON into the right class. KurrentDB's .NET client can also add `$traceId` and `$spanId` to the
metadata when tracing is on, so later work on this event joins the same trace. See [The outbox](/concepts/outbox) and
[Observability](/concepts/observability).

The event id matters later. When the [outbox relay](/concepts/outbox) publishes this event as a message, it uses this
id as the message's id, so every copy of that message has the same id.

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventExtensions.cs)

## Category streams: every order in one list

The workers need every event of one kind, not one order at a time. KurrentDB builds that for them with a
**category stream**. Its built-in `$by_category` projection takes the part of a stream name before the first `-`, and
links every event of every matching stream into one stream named `$ce-<category>`:

- `$ce-product` links every event of every `product-…` stream.
- `$ce-order` links every event of every `order-…` stream.
- `$ce-baristaOrder` links every event of every `baristaOrder-…` stream.

The category stream holds links, not copies, so each event is still stored once. These system projections must be
running. Docker Compose turns them on with `KURRENTDB_RUN_PROJECTIONS=All` and
`KURRENTDB_START_STANDARD_PROJECTIONS=true`
([source](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml)). Under Aspire, the KurrentDB
hosting integration sets the same two settings.

Each worker reads its service's category stream twice: once to build read models, which is a
[projection](/concepts/projections), and once to publish messages, which is the [outbox relay](/concepts/outbox).

## Why events are never changed

A stored event is a fact about the past, and other parts of the system have already acted on it:

- Every later load of the aggregate replays it. Changing it would change the past state of every order that has it.
- A projection has already applied it to a read model, and its position is saved in a checkpoint.
- The outbox relay may already have published it as a message, and another service has stored what that message said.

So NCafe never edits a stored event. When an event needs more information, new events get a new property and old
events simply lack it. The code that reads them has to cope with both.

NCafe has a real case. Cashier's `OrderPlaced` did not always carry the order's items. Events stored before that change
have no `Items`, and deserialising them gives `null`. Cashier's outbox mapper checks for this and skips them with the
reason "OrderPlaced was stored before it carried its items; skipped."
([source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/CashierOutboxMapper.cs)).

::: warning Renaming an event class
The stored metadata names the event's class, and the projections match events by their type name. If you rename or
move an event class, events stored under the old name no longer load. Keep event class names stable, or reset the demo
data. [Reset and rebuild data](/operations/reset) shows how.
:::

<div class="deeper">

**Go deeper:** [CQRS](/concepts/cqrs) shows how a command loads an aggregate, decides and appends, and
[Versions and conflicts](/concepts/concurrency) explains how the stream version stops two screens from overwriting each
other.

</div>

[Changing events and messages](/beyond/changing-events) shows how a real system changes an event's shape without
wiping its data, and [Personal data in an event log](/beyond/personal-data) covers what to do when the law says
something must be erased.

## Learn more

- Microsoft, [Event Sourcing pattern](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing)
- Martin Fowler, [Event Sourcing](https://martinfowler.com/eaaDev/EventSourcing.html)
- Martin Fowler, [DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html)
- [KurrentDB documentation](https://docs.kurrent.io/)
