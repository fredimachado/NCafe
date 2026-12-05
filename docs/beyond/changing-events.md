# Changing events and messages

::: tip In short
Code changes all the time, but a stored event stays as it was written, and a message can sit in a queue while the code
around it changes. This page explains the usual ways to change the shape of events and messages without breaking the
code that reads them: additive changes, tolerant readers, upcasting, new event types and, as a last resort, copying a
stream. It also shows why storing the .NET class name with each event ties the data to the code. NCafe uses almost none
of this. When the format changes, it wipes the data.
:::

## Old tickets in the drawer

Picture the café printing a new order ticket with a line for the type of milk. The baristas learn the new layout. Then
someone finds last month's tickets in a drawer and wants to check an old order. Those tickets have no milk line. A
barista who reads one has to know that "no milk line" means "regular milk", and must not refuse the ticket.

The café also has two kinds of paper. The order book is kept for years. The tickets that go from the counter to the bar
live for a few minutes. A new layout for the order book has to be readable next to every old page, forever. A new
ticket layout only has to work while some tickets of the old layout are still on the bar.

## Two promises

Software has the same two kinds of paper, and each makes a different promise.

| | Stored events | Messages |
|---|---|---|
| Who reads them | The aggregate on every load, projections, the outbox relay | The receiving service |
| When | At any time, years later, on every replay | While both versions of two services run, and while a message waits in a queue |
| Can you fix old ones? | No. An event is a fact about the past | They are gone once handled, so old ones disappear by themselves |

So an event is a promise forever. Every version of the code must read every event ever stored. A message is a promise
between the versions that run at the same moment, which matters most during a deploy. See
[Deploying without downtime](/beyond/deploying).

## Add, don't change

The safest change is an **additive change**: a new, optional field. Old readers ignore it, and new readers must cope
when it is missing. Removing a field, renaming it or changing its type or meaning is not additive, and needs one of the
techniques further down.

The other half is the **[tolerant reader](https://martinfowler.com/bliki/TolerantReader.html)**. A tolerant reader
takes only the fields it needs, ignores fields it does not know, and has a sensible meaning for a field that is
missing. With tolerant readers on both sides, a writer can add fields without asking anyone.

Greg Young calls this style a **weak schema**. The reader matches fields by name, fills a missing one with a default and
drops an unknown one. There is no schema file and no version check. It works well for additions. It cannot tell you
that a field was renamed, or that `Price` now means something else.

### What NCafe's serializer does

NCafe reads events and messages with [System.Text.Json](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/overview),
.NET's built-in JSON serializer, with its default options. That makes every reader a weak-schema reader:

- A field in the JSON that the class does not have is
  [ignored](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/missing-members).
- A field the class has but the JSON does not gets its default value: `null`, `0` or `false`.
- A field marked `[JsonRequired]` must be there, or reading fails with a `JsonException`.

NCafe uses both sides of that choice. Cashier's `OrderPlaced` event once had no `Items`. Older events read back with
`Items` set to `null`, and Cashier's outbox mapper skips them with the reason "OrderPlaced was stored before it carried
its items; skipped." That is a tolerant reader. On the message side, Cashier's copy of `OrderPreparationStartedMessage`
marks `Remake` as `[JsonRequired]`. A missing `Remake` would read as `0`, which means "the first preparation", and that
could be wrong. So Cashier refuses such a message and moves it to the [dead-letter queue](/operations/dead-letters).
Tolerate a missing field when its default is a true answer. Refuse the message when the default could be a wrong one.

::: details Deeper: the defaults in detail
NCafe's events are records with a constructor. System.Text.Json passes the default value for any constructor parameter
missing from the JSON, unless the option `RespectRequiredConstructorParameters` is on, and NCafe leaves it off. Events
and messages use the default options, so property names keep their C# spelling and must match exactly. The read models
in Redis use the web defaults instead, with camelCase names matched without regard to case
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/ReadModelJson.cs)).
:::

## When adding is not enough

### Upcasting

**Upcasting** turns an old event into the current shape while it is read, before any other code sees it. The stored
JSON stays as it is. The conversion happens in one place, between the event store and the event class:

```mermaid
flowchart LR
  K[("Stored event<br/>old shape")] --> U["Upcaster"]
  U --> C["Current class"]
  C --> A["Apply, projections, relay"]
```

Say a product's price had been stored as a number of cents, and the code now wants a decimal in euros. An upcaster
reads `"PriceInCents": 450` and hands on `"Price": 4.50`. The aggregate, the projection and the outbox mapper only ever
know the new shape. Upcasters can chain, version 1 to 2 and 2 to 3, so each one stays small.

In NCafe an upcaster would sit in two places. The repository and the relay read events through `AsAggregateEvent` in
[EventExtensions.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventExtensions.cs),
and each projection turns the JSON into an event by itself, in `EventStoreProjectionService`.

### A new event type, or a version in the name

When the meaning of a fact changes, give it a new event type with a new name. If Admin started tracking price changes
on their own, a new `ProductPriceChanged` would say so, while every old `ProductChanged` still means what it always
meant. The aggregate gets one more `Apply` method, and the projections one more handler.

Some teams put a version in the name instead, such as `OrderPlacedV2`. That works when the fact is the same and only the
shape changed in a way an upcaster cannot hide. The cost is that every reader handles both names forever. A common
middle way is to upcast `OrderPlacedV1` into `OrderPlacedV2` as it is read, so the rest of the code sees one type.

### Copy and transform, the last resort

Sometimes the old events are simply wrong for the new model. Then a team copies each affected stream into a new one,
converting the events on the way, points the code at the new streams and archives the old ones. This is a
**copy-and-transform** migration. It is the only way to "change" stored events, and it is expensive. The copied events
get new ids and new positions. Every projection and every outbox relay sees them as new events, so read models must be
rebuilt and the relay must not publish them a second time. Teams keep it for rare cases, such as a split of one
aggregate into two.

## The class name in the metadata

When NCafe stores an event, it writes two names with it
([how NCafe stores one event](/concepts/event-sourcing#how-ncafe-stores-one-event)):

- The **event type**, which is the class's short name, such as `OrderPlaced`.
- The metadata field `EventClrTypeName`, which is the class's
  [assembly-qualified name](https://learn.microsoft.com/dotnet/api/system.type.assemblyqualifiedname): its namespace,
  its class name and the name of the .NET assembly it lives in, such as
  `NCafe.Cashier.Domain.Events.OrderPlaced, NCafe.Cashier.Domain, …`.

Different readers use different names. The repository, which loads aggregates, and the outbox relay call
`Type.GetType` on `EventClrTypeName`. The projections ignore the metadata and look up a handler by the event type. So a
change to the class does different things in each place. Each reader meets old events at its own time: the repository
on every load, the relay when it sends an event for the first time or again, and a projection when it rebuilds.

| You change the class | Loading an aggregate | Outbox relay | Projection |
|---|---|---|---|
| Move it to another namespace or project | Fails. `Type.GetType` finds nothing, so reading the event throws | Parks the event: "Parking OrderPlaced … it cannot be mapped to an integration message." | Still works, because the short name is the same |
| Rename it | Fails the same way | Parks the event | Logs "Skipping event 'OrderPlaced' because it is not mapped." and moves on, so the read model quietly lacks it |

This is a **coupling**: the stored data depends on how the code is laid out. Moving a folder is an ordinary refactor,
yet here it makes the history unreadable. The name is also .NET's, so a service in another language could not use it.

The usual fix is a **stable event type name**. Each event gets a name chosen once and never changed, such as
`OrderPlaced` or `cashier.order-placed`. The code keeps a map from that name to the class that reads it today, built
when the service starts. A test checks that no two classes claim the same name. A class can then move or be renamed,
and only the map changes. NCafe already writes a stable-looking name, the event type. A real system would read events
by that name through such a map, and stop writing `EventClrTypeName`.

## Messages: the same rules, both versions in flight

Messages follow the same rules, with one more problem: during a deploy, both versions are live at once. An old Cashier
can send to a new Barista, a new Cashier to an old Barista, and a queue can still hold messages that an old Cashier sent
before it stopped. A change to a message must work in all three cases.

NCafe reads messages with the same System.Text.Json defaults, so an added field is safe, as long as the receiver does
not mark it `[JsonRequired]` before every sender fills it.
[Change a message contract](/contributing/contracts#who-changes-first) gives the order: the provider first when the
consumer starts reading a new field, the consumer first when a field goes away, and both names side by side for a
rename. The [pacts](/concepts/contract-testing) check each step.

The class name matters for messages too. NCafe makes a message's routing key from its class name, so
`OrderPlacedMessage` travels as `order_placed_message`, and the receiving queue's name ends with it. Renaming a message
class therefore makes a new message type with a new queue. Treat it like any new message: the consumer subscribes
first, so the queue exists before anything is sent. Otherwise the outbox relay finds no queue, retries, and finally
parks the events, as [What happens when a part fails](/operations/failures) describes for a Barista that has never
started.

## What NCafe does today

NCafe wipes the data. [Reset and rebuild data](/operations/reset) says it plainly: NCafe never converts old data to a
new format, and when the shape of an event, a message or a read model changes, you reset KurrentDB, RabbitMQ and Redis
together. The warning in [Event sourcing](/concepts/event-sourcing#why-events-are-never-changed) says the same for a
renamed event class.

That is a fair choice for a demo. Its data is test orders that nobody needs, and no customer loses anything. Without
upcasters and type maps, the code stays shorter and easier to follow. NCafe still shows the first steps: the
tolerant read of `OrderPlaced` without items, `[JsonRequired]` where a default would lie, and pacts that check every
message.

If NCafe kept real data, it would add these first:

1. A stable event type name with a map to classes, in place of `EventClrTypeName`, so a refactor cannot break history.
2. One upcasting step on the read path, shared by the repository, the relay and the projections.
3. Tests that read a stored JSON sample of every old event version, so an incompatible change fails in CI and not in
   production.

<div class="deeper">

**Go deeper:** [Deploying without downtime](/beyond/deploying) covers running two versions side by side, and
[Contract testing](/concepts/contract-testing) shows how NCafe checks the messages.

</div>

## Learn more

- Greg Young, [Versioning in an Event Sourced System](https://leanpub.com/esversioning)
- Martin Fowler, [Tolerant Reader](https://martinfowler.com/bliki/TolerantReader.html)
- Microsoft, [Handle unmapped members during deserialization](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/missing-members)
- Microsoft, [Require properties for deserialization](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/required-properties)
