# Cashier

::: tip In short
Cashier runs the counter. It owns each order from the first tap on the menu until the customer walks away with the cup:
the cart, the payment, a cancel with its refund, a free remake and the hand-over. This page shows Cashier's parts, the
life of an order, and how the pieces fit, with links to a page for each topic.
:::

## What Cashier does

Think of the person at the till in a café. They take the order, take the money, call the order through to the
baristas and hand over the cup when it is ready. They never make the drink themselves.

NCafe's Cashier service does the same jobs. It owns:

- **Orders.** Each order is a list of events in [KurrentDB](https://www.kurrent.io/), the event store, in a stream
  named `order-{id}`. A stream is the ordered list of events that belongs to one thing.
- **The order view.** A ready-to-read copy of every placed order in [Redis](https://redis.io/), under the key
  `cashier:order`. The Orders list and the Pickup board read it.
- **Its own copy of the menu.** Products copied from Admin's messages, under `cashier:product`.
- **Payment.** Charges and refunds, through a payment gateway.

Barista makes the drinks. Cashier and Barista never call each other. They only exchange messages through
[RabbitMQ](/concepts/messaging).

## Three projects

Cashier's code lives in [`src/Cashier`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier). Like every NCafe
service, it is split into three projects, following [Clean Architecture](/concepts/clean-architecture).

| Project | What it holds | Runs as |
|---|---|---|
| [`NCafe.Cashier.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain) | The business rules. The `Order` aggregate, its events, the commands and queries, the order view, the payment gateway interface and the outbox mapper. No database or network code. | A library |
| [`NCafe.Cashier.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api) | The HTTP endpoints, the consumers for Admin's and Barista's messages, and the fake payment gateway. | `cashier-api`, port 5020 when run on its own |
| [`NCafe.Cashier.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker) | The order projection and the outbox relay. | `cashier-worker`, port 5025 when run on its own |

An **aggregate** is one business object that guards its own rules, here a single order. Every change to it goes
through one of its methods, and each method either refuses or records an event.

<div class="deeper">

**Go deeper:** [Workers](/services/workers) explains why the projection and the relay run apart from the API.
[Cashier API and events](/reference/cashier) lists every endpoint, event and setting.

</div>

## The life of an order

An order has two separate statuses. The **order status** says where the drink is. The **payment status** says where
the money is. An order is ready for pickup when it is Completed and Paid, whichever happened first.

```mermaid
stateDiagram-v2
  [*] --> New: create cart
  New --> Placed: place
  New --> Abandoned: cancel
  Placed --> Preparing: Barista starts
  Placed --> Completed: Barista completes
  Preparing --> Completed: Barista completes
  Completed --> HandedOver: hand over, if Paid
  Placed --> Canceled: cancel
  Preparing --> Canceled: cancel
  Completed --> Canceled: cancel
  Completed --> Placed: remake
  HandedOver --> Placed: remake
  Abandoned --> [*]
  Canceled --> [*]
```

New is the cart. Abandoned and Canceled are final. A remake sends a finished order back to Placed so Barista makes it
again.

```mermaid
stateDiagram-v2
  [*] --> Unpaid
  Unpaid --> Paid: charge approved
  Unpaid --> Declined: charge declined
  Declined --> Paid: next charge approved
  Paid --> Refunded: order canceled, refund works
  Paid --> RefundFailed: order canceled, refund fails
  RefundFailed --> Refunded: retry works
```

A declined order can be charged again, and a failed refund can be retried. Refunds only happen on a canceled order.

<div class="deeper">

**Go deeper:** [Payment](/services/cashier/payment), [Cancel and refund](/services/cashier/cancel-and-refund),
[Remake](/services/cashier/remake) and [Pickup](/services/cashier/pickup) each follow one path through these diagrams.

</div>

## The cart

The cart is an order in status New. The Cashier page builds it with four requests:

1. `POST /orders` creates the cart. Cashier stores `OrderCreated` and answers with the new order's `id` and `version`.
   The request needs a `createdBy` value. The web UI sends `cashier-1`.
2. `POST /orders/add-item` adds a product. Cashier looks the product up in its own copy of the menu, so the product
   must exist there and must not be deleted. The quantity must be at least 1. Cashier stores `OrderItemAdded` with the
   product's name and price, and answers with the new version and the line's name and unit price.
3. `POST /orders/remove-item` takes units off a line. The quantity must be at least 1, the product must be on the
   order, and you cannot remove more units than the line holds. Cashier stores `OrderItemRemoved`.
4. `POST /orders/place` places the order for a customer. Cashier trims spaces from both ends of the name, which then
   needs at least 2 characters. The order needs at least one item. Cashier stores `OrderPlaced` with a copy of every
   line and the total.

Items can be added or removed only while the order is New. Once it is placed, the lines are fixed.

If a product is already on the order, adding more of it keeps the name and price the line was first added with. A
price change in Admin affects new lines only. [Product catalog](/services/cashier/catalog) explains why.

The cart never appears in Redis. The order view starts at placement, so the Cashier page keeps the cart from the
answers to these requests.

## How every screen write works

Two cashiers could look at the same order on two screens. If both click at once, one of them acted on old data.
NCafe stops that with a **version**, the number of the last event in the order's stream. The first event is number 0.

Every request that changes an existing order sends the version the screen last saw. The Cashier API then does four
things:

1. **Load at that version.** It reads the order's events and rebuilds the order. If the stream has moved past the
   version the screen sent, it answers with the [HTTP status code](/concepts/http-apis) `409 Conflict` and the
   problem type `/problems/version-conflict`, a short label in the error body that names the kind of error.
2. **Decide.** It calls one method on the `Order` aggregate, such as `PlaceOrder`. The method checks the rules and
   either refuses, or records a new event.
3. **Append.** It adds the new event to the stream, telling KurrentDB which revision it expects the stream to be at. If
   another write slipped in between, KurrentDB refuses, and the API answers 409 the same way.
4. **Return the new version.** The screen sends that version with its next write.

```mermaid
sequenceDiagram
  actor Screen as Cashier page
  participant API as Cashier API
  participant K as KurrentDB
  Screen->>API: POST /orders/place with version 1
  API->>K: read the events of this order
  API->>API: rebuild the order, check it is at version 1
  API->>API: PlaceOrder checks the rules, records OrderPlaced
  API->>K: append OrderPlaced, expecting revision 1
  K-->>API: the stream is now at revision 2
  API-->>Screen: 202 with version 2 and the total
```

A request that leaves out `version` is refused with 400. A request for an order that does not exist gets 404.

::: details Deeper: where this lives in the code
The handlers call `IRepository.GetById<Order>(id, version)`, which throws `AggregateConflictException` when the stream
is at another revision. `IRepository.Save` appends at the revision the aggregate was loaded at, and turns KurrentDB's
wrong-expected-version error into the same exception. The HTTP layer maps it to 409 with
`type: /problems/version-conflict`. Domain refusals, such as placing an empty order, are also 409, with the default
problem type and their own reason. The command records mark `Version` with `[JsonRequired]`, so a missing version is a
400 instead of a write at revision 0.

The code still says `EventStore` in type and setting names, because KurrentDB used to be called EventStoreDB.
:::

<div class="deeper">

**Go deeper:** [Versions and conflicts](/concepts/concurrency) explains this check from scratch.
[Event sourcing](/concepts/event-sourcing) explains rebuilding an order from its events.

</div>

## Progress from Barista

When a barista clicks **Start**, Barista sends `OrderPreparationStartedMessage` to Cashier. When the barista clicks
**Complete**, it sends `OrderPreparedMessage`. Cashier records each step as an event on its own order stream,
`OrderPreparationStarted` or `OrderCompleted`, with Barista's time.

Three rules make this safe when messages arrive late, twice or out of order:

- **Forward only.** Within one preparation, an order moves forward from Placed to Preparing, Completed and HandedOver.
  A message for a step the order has already reached or passed changes nothing. The two messages travel on two
  queues, so the completion can arrive before the start. The order then goes straight from Placed to Completed.
- **Remake numbers.** Each message carries `Remake`, the number of the preparation it reports. A message about an
  earlier preparation changes nothing. A number higher than any Cashier asked for means the message is broken, so the
  consumer sets it aside in a [dead-letter queue](/operations/dead-letters), a side queue for messages that could not
  be handled.
- **No screen version.** A message was not decided on a screen, so there is no version to check. Cashier loads the
  order at its latest revision instead. If another write lands first, it reloads and tries again, up to 3 times. After
  that, the consumer's own retries take over.

Progress on a canceled order changes nothing. The drink is written off.

::: details Deeper: the exact rules
`BaristaMessagesSubscriber` turns the messages into `RecordOrderPreparing` and `RecordOrderCompleted`. Both run
`OrderProgress.Record`, which calls `IRepository.GetLatest<Order>` and then `Order.StartPreparation` or
`Order.Complete`.

| Order status | `StartPreparation` | `Complete` |
|---|---|---|
| Placed | records `OrderPreparationStarted` | records `OrderCompleted` |
| Preparing | no change | records `OrderCompleted` |
| Completed, HandedOver, Canceled | no change | no change |
| New or Abandoned | refused, dead-lettered | refused, dead-lettered |

A message for an unknown order is dead-lettered too. When nothing changes, Cashier logs
`Order {OrderId} is already {Status} at remake {Remake}; the message changes nothing.` and the consumer acknowledges
the message.
:::

<div class="deeper">

**Go deeper:** [Remake](/services/cashier/remake) explains remake numbers.
[Duplicates and idempotency](/concepts/idempotency) explains why a handler must cope with the same message twice.

</div>

## The order view and the two queries

`cashier-worker` reads every event from Cashier's order streams and keeps the order view in Redis up to date. This is
a [projection](/concepts/projections), a separate copy of the data shaped for the screens.

- The view starts at `OrderPlaced`. Carts, including abandoned ones, never appear in it.
- Every event after placement updates the view, even `OrderChargeRequested`, which changes no field. The view's
  `version` must equal the stream's version, or the screen's next write would be a conflict.
- Each order in the view holds its customer name, lines, total, order status, payment status, the times it was
  placed, paid, completed and canceled, any decline or refund failure reason, and its remake number.

Two queries read the view:

| Query | Endpoint | Returns |
|---|---|---|
| `GetOrders` | `GET /orders` | The 20 most recently placed orders, newest first, plus every older order that still owes a refund. |
| `GetReadyOrders` | `GET /orders/ready` | Every order that is Completed and Paid, oldest ready first. |

A third query, `GetProducts` on `GET /products`, reads the menu copy.

<div class="deeper">

**Go deeper:** [CQRS](/concepts/cqrs) explains why reads and writes use different data.
[Pickup](/services/cashier/pickup) explains the ready list.
Source: [`OrderProjection.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Projections/OrderProjection.cs).

</div>

## What Cashier tells Barista

The Cashier API never sends messages itself. It only stores events. The outbox relay in `cashier-worker` reads the
stored events and asks `CashierOutboxMapper` which ones Barista should hear about:

| Stored event | Message to Barista |
|---|---|
| `OrderPlaced` | `OrderPlacedMessage` with the order id, the lines and the customer name |
| `OrderCanceled` | `OrderCanceledMessage` with the order id and the cancel time |
| `OrderRemakeRequested` | `OrderRemakeRequestedMessage` with the order id, the remake number and the request time |
| Any other event | Nothing. Carts, payments and refunds stay inside Cashier. |

The relay publishes to the `cashier` **exchange**, the named entry point in RabbitMQ that publishers send to. It marks
the event as sent only after RabbitMQ confirms it.
Because the API never talks to RabbitMQ to publish, you can place and pay for an order while RabbitMQ is down.

::: details Deeper: an old `OrderPlaced` without items
Early versions of NCafe stored `OrderPlaced` without its lines. The mapper skips such an event with a log line instead
of publishing an empty order. `Order.PlaceOrder` refuses an empty order, so only an old event can lack items.
:::

<div class="deeper">

**Go deeper:** [The outbox](/concepts/outbox) explains how a stored event becomes a message.
[Messages between services](/reference/messages) lists every message.

</div>

## Tests

Cashier has three test projects. None of them needs Docker. They replace KurrentDB, Redis and RabbitMQ with fakes made
with [FakeItEasy](https://fakeiteasy.github.io/).

| Project | What it checks |
|---|---|
| [`NCafe.Cashier.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain.Tests) | Unit tests of every rule. `OrderTests` drives progress in any order and repetition, checks that a cancel and a hand-over never both happen, that a remake never charges again and that a refund is paid at most once. Other tests cover each handler, the outbox mapper, the projection and the queries. |
| [`NCafe.Cashier.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api.Tests) | Runs the real API in memory with [`WebApplicationFactory`](https://learn.microsoft.com/aspnet/core/test/integration-tests). Checks status codes, problem types and JSON shapes, and that the API never calls RabbitMQ during a request. The `Contracts` folder holds the [contract tests](/concepts/contract-testing) with Admin and Barista. |
| [`NCafe.Cashier.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker.Tests) | Checks that the worker runs the order projection and the outbox relay, reads `$ce-order` and publishes to `cashier`. |

<div class="deeper">

**Go deeper:** [Run the checks](/contributing/checks) shows how to run them.
[Message contracts](/contributing/contracts) explains how to change a contract.

</div>

## Pages in this section

- [Product catalog](/services/cashier/catalog) covers Cashier's copy of the menu, kept from Admin's messages.
- [Payment](/services/cashier/payment) covers charging a card without ever charging twice.
- [Cancel and refund](/services/cashier/cancel-and-refund) covers abandoning a cart, canceling an order and refunding
  it.
- [Remake](/services/cashier/remake) covers making a drink again at no charge.
- [Pickup](/services/cashier/pickup) covers the ready list and the hand-over.

## Learn more

- Martin Fowler, [DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html)
- Microsoft, [Event sourcing pattern](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing)
- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
