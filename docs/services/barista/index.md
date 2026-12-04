# Barista

::: tip In short
Barista is the kitchen side of the café. It turns each order from Cashier into a ticket, lets the barista start and
complete it, and pushes every change to all open Barista screens at once. It also reports progress back to Cashier.
This page follows a ticket from the moment it arrives to the moment it leaves the board.
:::

## The ticket idea

In a real café, the cashier writes the order on a ticket and puts it on the rail. The barista does not care about the
price or the payment. A ticket only needs a name to call out and the drinks to make. When the drink is done, the ticket
comes off the rail.

Barista works the same way. Its record of an order is a `BaristaOrder`, an **aggregate**, which is a small cluster of data
that changes as one unit ([Martin Fowler](https://martinfowler.com/bliki/DDD_Aggregate.html)). It holds the customer's name,
the items, and whether the ticket is started, completed or canceled. It knows nothing about money.

Barista stores every change as an **event** in [KurrentDB](https://www.kurrent.io/), the event store, in a list of
events per ticket called a **stream**. A ticket's stream is `baristaOrder-{id}`, with the order id written as 32 hex
digits. This is [event sourcing](/concepts/event-sourcing).

Two things change a ticket:

- **Messages from Cashier.** A placed order, a cancel and a remake arrive through [RabbitMQ](/concepts/messaging), the
  message broker. No screen can create or cancel a ticket.
- **The barista's clicks.** **Start** and **Complete** on the Barista page call the Barista API over HTTP.

| Project | What it does |
|---|---|
| [`NCafe.Barista.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain) | The rules. `BaristaOrder`, its six events, the five commands, the board query, the read model and the outbox mapper. |
| [`NCafe.Barista.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Api) | The HTTP API, the consumer of Cashier's messages, and the SignalR hub, the live connection that pushes changes to the screens. Runs as two copies. |
| [`NCafe.Barista.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Worker) | `barista-worker`. Builds the board's list in Redis and publishes progress messages to Cashier. |
| [`NCafe.Shared`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared) | The records the hub sends to the screens. |

## The life of a ticket

```mermaid
stateDiagram-v2
  state "Canceled before placed" as Early
  [*] --> Waiting: order placed
  [*] --> Early: cancel arrives first
  Waiting --> Started: Start
  Waiting --> Completed: Complete
  Started --> Completed: Complete
  Waiting --> Canceled: cancel
  Started --> Canceled: cancel
  Completed --> Canceled: cancel
  Completed --> Waiting: remake
  Canceled --> [*]
  Early --> [*]
```

| State | What it means | On the board? |
|---|---|---|
| Waiting | Barista has the order. Nobody has started it. | Yes, with a **Start** and a **Complete** button |
| Started | A barista clicked **Start**. | Yes, with a **Preparing** badge and only **Complete** |
| Completed | A barista clicked **Complete**. | No |
| Canceled | The cashier canceled the order. A completed drink that gets canceled is a **write-off**. It was made, and it is thrown away. | No |
| Canceled before placed | The cancel reached Barista before the order did. | No, there was never a ticket to show |

A remake reopens a completed ticket. It goes back to Waiting with a **remake number**, 1 for the first remake, 2 for
the second, and the board shows a **Remake** badge (**Remake 2** for the second). In the code, a ticket is **open**
while it is placed and neither completed nor canceled (`IsOpen` in
[`BaristaOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Entities/BaristaOrder.cs)).

Completing does not need a start. A barista can click **Complete** on a waiting ticket.

## Receiving orders from Cashier

Cashier's worker publishes three messages to the RabbitMQ **exchange** `cashier`, the named entry point that publishers
send to. Each goes to its own **queue**, a waiting line of messages that RabbitMQ keeps until a consumer takes them.
Barista's queues are named after the message:

| Message | Queue |
|---|---|
| `OrderPlacedMessage` | `barista-service.cashier.order_placed_message` |
| `OrderCanceledMessage` | `barista-service.cashier.order_canceled_message` |
| `OrderRemakeRequestedMessage` | `barista-service.cashier.order_remake_requested_message` |

A background service in the Barista API takes one message at a time from each queue and calls
[`CashierMessagesSubscriber`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Messaging/CashierMessagesSubscriber.cs).
The subscriber runs a command, then tells the screens what changed. Only when the handler finishes does the consumer
tell RabbitMQ it is done with the message.

RabbitMQ can deliver the same message twice, for example after a crash. The three messages also travel on three
separate queues, so a cancel can overtake the order it cancels. Every handler is therefore **idempotent**, which means
handling a message twice has the same effect as handling it once.

<div class="deeper">

**Go deeper:** [Duplicates and idempotency](/concepts/idempotency) explains why messages repeat and how handlers cope.

</div>

### An order is placed

1. `PlaceOrderHandler` builds a new `BaristaOrder` from the message, which raises `OrderPlaced`. The placement time is
   Barista's own clock, the moment Barista recorded the ticket. The board sorts by this time.
2. It saves the ticket as a brand-new stream. KurrentDB refuses the save if the stream already exists.
3. The subscriber sends `ReceiveOrder` to every Barista screen, with the ticket at version 0.

::: details Deeper: the same order arrives twice
The second delivery tries to create the stream again, and KurrentDB refuses because it exists. The handler then loads
the ticket as it is stored now.

- If the ticket is still open, the handler stores nothing and returns it. The subscriber sends `ReceiveOrder` again,
  with the current version, remake number and start time. A screen that missed the first announcement gets it now.
- If the ticket is completed or canceled, or the stream was started by an early cancel, the handler returns
  `Ignored`, and no screen hears anything.

The stored customer name, items and placement time always win over the repeated message. The code is in
[`PlaceOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Commands/PlaceOrder.cs).
:::

### An order is canceled

`CancelOrderHandler` loads the ticket and records the cancel with the time Cashier sent. Four situations are possible:

| Situation | What Barista stores | What the screens hear |
|---|---|---|
| The ticket is open or completed | `OrderCanceled` | `OrderCanceled` |
| The ticket was placed and is already canceled | Nothing | `OrderCanceled` again |
| Barista has never seen the order | `OrderCanceledBeforePlaced`, which starts the stream | Nothing, because no screen knows the order |
| Barista has seen only an earlier cancel | Nothing | Nothing |

The second row looks odd but is on purpose. The comment in the subscriber says "A retry must broadcast again if the
first send failed after saving the cancel."

The Barista page shows "Sam's order was canceled" with "Stop preparing it." and drops the ticket.

::: details Deeper: a cancel that overtakes its order
If the cancel arrives first, Barista starts the stream with `OrderCanceledBeforePlaced`. When the placement arrives
later, it tries to create a stream that already exists, finds a ticket that was never placed, and is ignored. The end
state is the same whichever message comes first, and however often each is delivered. The tests in
[`CancelOrderTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain.Tests/Commands/CancelOrderTests.cs)
try orders such as "PX", "XP" and "XPXP", where P is a placement and X a cancel.
:::

::: details Deeper: two writes at the same moment
A cancel carries no version from a screen, so the handler loads the ticket at whatever version it has now. A barista
could complete the ticket between that load and the save. KurrentDB then refuses the save because the stream moved on.
The handler reloads and tries again, up to three times in total. If the third save also fails, the error goes to the
consumer, which retries the whole message.
:::

### A remake is requested

The cashier can ask for a completed drink to be made again. Cashier sends `OrderRemakeRequestedMessage` with the next
remake number.

1. `RemakeOrderHandler` loads the ticket.
2. `RequestRemake` raises `OrderRemakeRequested`. The ticket is open again, not started and not completed, at the new
   remake number. The placement time stays the same.
3. The subscriber sends `ReceiveOrder` with the reopened ticket. The board shows it with the **Remake** badge and the
   toast "Remake · Sam". A toast is a small notice that pops up in a corner of the page and fades.

::: details Deeper: repeated, old and canceled remakes
`RequestRemake` stores nothing when:

- the ticket is canceled. A cancel is final, and the drink stays written off.
- the remake number is equal to or lower than the one the ticket already has. That is a repeated delivery, or an older
  remake that a newer one replaced.

If the ticket is still open after that, the handler returns it as it is, and the subscriber announces it again. If it
is closed, nothing is announced. Like a cancel, a remake loads the latest version and retries a refused save up to
three times.

A remake for an order Barista has never seen is an error that cannot fix itself, so the message goes straight to the
dead-letter queue. So does a remake message without `Remake`, because the field is required when the message is read.

The rule only compares numbers. It does not check that the ticket is completed. Cashier only requests a remake for a
completed order, so in practice the ticket is completed.
:::

::: details Deeper: when a handler fails
The consumer gives each message up to four attempts, waiting 200, 400 and 800 ms between them. A message it cannot
read, or a handler error that a retry cannot fix, goes to the queue's dead-letter queue at once. A broken placement is
one example, such as an empty item list or a quantity of zero. Each queue's dead-letter queue has the same name with
`.dead-letter` on the end. The code is
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
:::

<div class="deeper">

**Go deeper:** [Dead-lettered messages](/operations/dead-letters) explains how to inspect and replay them.
[Cancel and refund](/services/cashier/cancel-and-refund) and [Remake](/services/cashier/remake) show the Cashier side.

</div>

## Start and Complete

The barista clicks **Start** or **Complete** on a ticket. The page sends the order id and the ticket's **version**, the
number of the last event in the ticket's stream:

```json
{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 0 }
```

**Start** goes to `POST /barista/orders/started`, and **Complete** to `POST /barista/orders/prepared`. The handler
loads the ticket at exactly that version. If the stream has moved on, another screen changed the ticket first, and
Barista answers with the [HTTP status code](/concepts/http-apis) `409 Conflict` and the problem type
`/problems/version-conflict`, a short label in the error body that names the kind of error. The page shows "Sam's order
was changed elsewhere" with "Reloading the orders." This check is
[optimistic concurrency](/concepts/concurrency).

| Click | Ticket state | Barista stores | HTTP answer | Screens hear |
|---|---|---|---|---|
| Start | Waiting | `OrderPreparationStarted` | `202 Accepted` with the new version, such as `{"version":1}` | `OrderStarted` |
| Start | Started | Nothing | `202`, the version you sent | Nothing |
| Start | Completed | Nothing | `409`, "Cannot start preparing order '...' when it is completed." | Nothing |
| Complete | Waiting or Started | `OrderPrepared` | `201 Created`, empty body | `OrderCompleted` |
| Complete | Completed | Nothing | `201` | Nothing |
| Start or Complete | Canceled | Nothing | `409`, "Order '...' was canceled." | Nothing |

The version from Start's answer is the one the page sends with Complete. Both `OrderPreparationStarted` and
`OrderPrepared` carry the ticket's remake number.

After a successful write, `BoardAnnouncer` tells the screens. It sends only when an event was stored, so a repeated
click is silent. If the send fails, it logs a Warning and still answers with success, because the write is stored.
Its comment says "Screens that miss its broadcast catch up on their next GET."

## What every screen hears

The Barista API sends four messages to every connected screen through [SignalR](/concepts/real-time), a library that
keeps a connection open so the server can push:

| Hub method | Payload | When |
|---|---|---|
| `ReceiveOrder` | The ticket: `id`, `orderItems`, `customer`, `orderPlacedAt`, `version`, `remake`, `preparationStartedAt` | Placed, reopened by a remake, or delivered again while open |
| `OrderStarted` | The same ticket shape | A Start stored an event |
| `OrderCompleted` | `id`, `version` | A Complete stored an event |
| `OrderCanceled` | `id` | A placed ticket was canceled, now or before |

The screens may be connected to either Barista copy. A Redis **backplane** passes each message to both, so every tab
hears it.

<div class="deeper">

**Go deeper:** [Live updates](/concepts/real-time) explains hubs, WebSockets and the backplane.
[How the Barista board stays right](/services/web-ui/barista-board) shows how the page combines pushed messages with
its own reloads.

</div>

## The board's list: `barista:baristaOrder`

When a page opens or reloads, it asks `GET /barista/orders`. That answer comes from a prepared copy of the tickets in
[Redis](https://redis.io/), a fast in-memory database. The copy is a **read model**, and `barista-worker` keeps it up
to date with a **projection**, the code that reads every stored event and updates the copy.

The worker follows `$ce-baristaOrder`, a stream that KurrentDB fills with the events of every ticket.
`BaristaOrderProjectionService` maps each event:

| Event | Change to the read model |
|---|---|
| `OrderPlaced` | Adds the ticket: customer name, placement time, and items with name and quantity |
| `OrderPreparationStarted` | Sets `preparationStartedAt` |
| `OrderPrepared` | Sets `isCompleted` and `orderPreparedAt` |
| `OrderCanceled` | Sets `isCanceled` and `canceledAt` |
| `OrderRemakeRequested` | Sets `remake`, clears `isCompleted`, `preparationStartedAt` and `orderPreparedAt` |
| `OrderCanceledBeforePlaced` | Nothing. The worker skips it, so no row is created. |

The projection also stores each ticket's `version`, the number of the last event it applied. Its comment explains why
`OrderPreparationStarted` needs a handler. Without one, the read model's version would stay behind after a Start, so
every reload would carry an old version and Complete would answer 409.

All tickets live in one Redis hash, `barista:baristaOrder`, with one field per order id and a `$checkpoint` field that
records how far the worker has read. `GET /orders` returns the tickets that are neither completed nor canceled, oldest
placement first.

<div class="deeper">

**Go deeper:** [Projections and read models](/concepts/projections) explains checkpoints. The source is
[`BaristaOrderProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Worker/Projections/BaristaOrderProjectionService.cs).

</div>

## Telling Cashier: the outbox mapper

Cashier shows each order as Preparing and then Completed, so it needs to hear about Start and Complete. The Barista
API never publishes. `barista-worker` runs an **outbox relay** that reads the stored events and publishes a message for
each one that matters to Cashier. If RabbitMQ is down, the events wait in KurrentDB. This is the
[outbox pattern](/concepts/outbox).

`BaristaOutboxMapper` decides which events become messages:

| Event | Message to Cashier | Fields |
|---|---|---|
| `OrderPreparationStarted` | `OrderPreparationStartedMessage` | `Id`, `StartedAt`, `Remake` |
| `OrderPrepared` | `OrderPreparedMessage` | `Id`, `PreparedAt`, `Remake` |
| Any other event | None | |

Both go to the exchange `barista`. The remake number lets Cashier ignore late progress from an earlier preparation.
`OrderPlaced`, `OrderCanceled` and `OrderRemakeRequested` are not sent back. They record facts that came from Cashier
in the first place.

## Two copies of the API

The Barista API runs as two copies that share one queue per message, one read model and one backplane. Either copy can
take any message and any click.

<div class="deeper">

**Go deeper:** [Two Barista instances](/services/barista/replicas) explains how the two copies share the work safely.

</div>

## Tests

| Project | What it checks |
|---|---|
| [`NCafe.Barista.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain.Tests) | Every rule of `BaristaOrder`. Each handler, including repeated deliveries and refused saves. Placements, cancels and remakes delivered in every order and repeated, using an in-memory repository. The outbox mapper and the board query. |
| [`NCafe.Barista.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Api.Tests) | Start, Complete and the board list over HTTP, with their status codes and error bodies. `OrderHubWireTests` connects a real SignalR client and pins the JSON names of every hub message, and checks that a failed send still answers with success. When the subscriber announces and when it stays silent. `Contracts/CashierContractTests.cs` checks both directions of the conversation with Cashier against `contracts/pacts/Barista-Cashier.json` and `contracts/pacts/Cashier-Barista.json`. |
| [`NCafe.Barista.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Worker.Tests) | The worker runs the projection and the relay on `$ce-baristaOrder` and the `barista` exchange. The projection handlers for a start, a cancel and a remake, and that `OrderCanceledBeforePlaced` has none. |

The API tests replace the Redis backplane with an in-memory one, so no test needs a running KurrentDB, RabbitMQ or
Redis.

<div class="deeper">

**Go deeper:** [Contract testing](/concepts/contract-testing) explains the pact files.
[Barista API and events](/reference/barista) lists every endpoint, event, message and setting.

</div>

## Learn more

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- Microsoft, [Overview of ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction)
- Wikipedia, [Idempotence](https://en.wikipedia.org/wiki/Idempotence)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
