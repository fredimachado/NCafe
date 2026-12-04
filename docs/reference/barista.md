# Barista API and events

::: tip In short
This page lists everything Barista exposes and stores: its HTTP endpoints with example requests and answers, its error
texts, its live messages to the board, its events, the messages it receives and sends, its settings, its Redis key and
its ticket states. Use it to look things up. The [Barista](/services/barista/) pages explain why each rule exists.
:::

## Addresses

Barista has two programs. The **Barista API** answers HTTP requests, consumes Cashier's messages and pushes live
updates to the board. It runs as two copies, as [Two Barista instances](/services/barista/replicas) explains. The
**Barista worker** has no endpoints of its own beyond health checks. It fills the ticket list in [Redis](https://redis.io/), a fast in-memory
database, and publishes Barista's messages.

| Program | Run on its own | Docker Compose |
|---|---|---|
| Barista API | `http://localhost:5030`, one copy | `http://localhost:5030` and `http://localhost:5031`, one per copy |
| Barista worker | `http://localhost:5035` | no port published |

The web UI does not call the API directly. It goes through the [gateway](/services/gateway), the single entry point at
`http://localhost:5050`, which forwards every path that starts with `/barista` and removes that prefix. So
`GET /barista/orders` on the gateway reaches `GET /orders` on a Barista copy. Under [Aspire](/run/aspire), the
dashboard shows each program's address.

In the Development environment, the API also serves Swagger, a page that lists the endpoints and lets you try them, at
`/swagger`.

## Endpoints

Start and Complete need the `version` the screen last saw. JSON property names are camelCase, which means they start
with a small letter, as in `orderId`.

| Endpoint | Through the gateway | Body | Success |
|---|---|---|---|
| `GET /orders` | `GET /barista/orders` | none | 200, the open tickets, oldest placed first |
| `POST /orders/started` | `POST /barista/orders/started` | `orderId`, `version` | 202, `{ version }` |
| `POST /orders/prepared` | `POST /barista/orders/prepared` | `orderId`, `version` | 201, `Location: /orders`, empty body |
| `/orderHub` | `/barista/orderHub` | SignalR connection | see [Hub messages](#hub-messages) |
| `GET /healthz` | `GET /barista/healthz` | none | 200, the text `OK` |

`GET /health` and `GET /alive` are health checks, small endpoints that say whether the process works. They exist only
in the Development environment. The worker has them too, and Aspire uses the worker's `/alive` to know when it is up.
The worker also answers `GET /healthz` with `OK` in every environment, for container health checks.

Source: [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Program.cs).

## Errors

Every error is a [problem details](https://www.rfc-editor.org/rfc/rfc9457) body, the standard JSON shape for HTTP
errors, with the content type `application/problem+json`. It has `type`, `title`, `status`, `detail` and a `traceId`.
The `traceId` identifies the request, so you can find its logs and its [trace](/concepts/observability).

| Status | When |
|---|---|
| 400 | `version` is missing, a value has the wrong type, or the JSON cannot be read |
| 404 | Barista has no ticket with that id |
| 409 with `type: /problems/version-conflict` | The ticket has moved past the `version` you sent. Reload and decide again. |
| 409 with the default type | A ticket rule refused the request. `detail` says which. |
| 500 | Anything else, such as the event store being unreachable. No detail is given. |

A version conflict looks like this:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "BaristaOrder '6f9619ff-8b86-d011-b42d-00c04fc964ff' was changed by someone else.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

Every other error uses the standard type for its status. For a 409 that is
`https://tools.ietf.org/html/rfc9110#section-15.5.10`. When a ticket rule refuses a request, the `detail` is one of
these texts:

| Status | `detail` | Raised by |
|---|---|---|
| 404 | `Order '{id}' was not found.` | Start, Complete |
| 409 | `Cannot start preparing order '{id}' when it is completed.` | Start |
| 409 | `Order '{id}' was canceled.` | Start, Complete |

The API checks the version before any ticket rule. So a Start with an old version answers the version conflict, even
if the ticket was canceled meanwhile.

Source: [`Exceptions`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain/Exceptions),
[`BaristaOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Entities/BaristaOrder.cs),
[`ProblemDetailsExceptionHandler.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs).

## Request and response examples

These examples follow Sam's order, id `6f9619ff-8b86-d011-b42d-00c04fc964ff`, two lattes. Barista stored `OrderPlaced`
when the order arrived from Cashier, so the ticket starts at version 0.

### List the open tickets

```http
GET /orders
```

```http
HTTP/1.1 200 OK

[
  {
    "customerName": "Sam",
    "items": [ { "name": "Latte", "quantity": 2 } ],
    "orderPlacedAt": "2026-12-03T10:00:00+00:00",
    "preparationStartedAt": null,
    "orderPreparedAt": null,
    "isCompleted": false,
    "isCanceled": false,
    "canceledAt": null,
    "remake": 0,
    "version": 0,
    "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff"
  }
]
```

The list holds only tickets that are neither completed nor canceled. Items carry only the name and the quantity.
`orderPlacedAt` is the time Barista received the order, by Barista's clock. `version` is the ticket stream's version,
ready to send back with the next write. `remake` is 0 for the first preparation and goes up by one with each remake.

### Start

```http
POST /orders/started
Content-Type: application/json

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 0 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 1 }
```

Starting a ticket that is already started stores nothing and answers the version you sent:

```http
POST /orders/started

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 1 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 1 }
```

### Complete

```http
POST /orders/prepared
Content-Type: application/json

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 1 }
```

```http
HTTP/1.1 201 Created
Location: /orders
```

Barista stored `OrderPrepared`, so the ticket is now at version 2. The answer has no body. A ticket can be completed
without a start. Completing a ticket that is already completed stores nothing and answers 201 again.

## Hub messages

[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) is the ASP.NET Core library that pushes
updates to browsers. Its **hub** is the endpoint browsers connect to, at `/orderHub` on the API and
`/barista/orderHub` through the gateway. The web UI connects only over a
[WebSocket](https://developer.mozilla.org/docs/Web/API/WebSockets_API), a connection that stays open, and skips
SignalR's negotiate request, as [Live updates](/concepts/real-time) explains. Browsers only listen. The hub has no
methods they can call.

Each message goes to every connected browser on both copies. The **Redis backplane**, a shared Redis channel that both
copies listen to, passes it from one copy to the other.

| Client method | Payload | Sent by | Sent when |
|---|---|---|---|
| `ReceiveOrder` | The ticket | The message subscriber | Barista stored a new order, stored a remake, or got a repeat of either while the ticket is open |
| `OrderStarted` | The ticket, after the start | `BoardAnnouncer` | A Start stored `OrderPreparationStarted` |
| `OrderCompleted` | `id`, `version` | `BoardAnnouncer` | A Complete stored `OrderPrepared` |
| `OrderCanceled` | `id` | The message subscriber | Barista stored a cancel for a placed order, or got a repeat of it |

A repeated Start or Complete that stores nothing sends nothing. If a send from `BoardAnnouncer` fails, it logs a
Warning and the HTTP request still succeeds. If a send from the message subscriber fails, that attempt fails and the
consumer tries the message again.

The ticket payload, as `ReceiveOrder` sends it when Sam's order arrives:

```json
{
  "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "orderItems": [ { "name": "Latte", "quantity": 2 } ],
  "customer": "Sam",
  "orderPlacedAt": "2026-12-03T10:00:00+00:00",
  "version": 0,
  "remake": 0,
  "preparationStartedAt": null
}
```

`OrderStarted` sends the same shape with `version` 1 and `preparationStartedAt` set. The other two payloads:

```json
{ "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 2 }
```

```json
{ "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff" }
```

The first is `OrderCompleted`. A screen hides any copy of the ticket at or below that version. The second is
`OrderCanceled`.

Source: [`IOrderHubClient.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Hubs/IOrderHubClient.cs),
[`NCafe.Shared/Hubs`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared/Hubs),
[`OrderHubWireTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api.Tests/OrderHubWireTests.cs).

## Events

An event is a record of something that happened to a ticket. Barista stores these events in
[KurrentDB](https://www.kurrent.io/), the event store that used to be called EventStoreDB. Each ticket has its own
**stream**, an ordered list of events, named `baristaOrder-{id}`, where the id is Cashier's order id written as 32 hex
digits without dashes. The worker reads all tickets at once through the **category stream** `$ce-baristaOrder`, which
KurrentDB builds from every stream whose name starts with `baristaOrder-`. Every event also carries the order `Id`.

| Event | Fields | Stored when |
|---|---|---|
| `OrderPlaced` | `OrderPlacedAt`, `OrderItems` (each `ProductId`, `Name`, `Quantity`, `Price`), `Customer` | An order arrives for a ticket that does not exist yet |
| `OrderCanceledBeforePlaced` | `CanceledAt` | A cancel arrives before its order. The late order is then ignored. |
| `OrderCanceled` | `CanceledAt`, Cashier's time | A cancel arrives for a placed ticket that is not canceled yet. A completed ticket keeps its completion. |
| `OrderRemakeRequested` | `Remake`, `RequestedAt` | A remake arrives with a number above the ticket's current one, for a ticket that is not canceled |
| `OrderPreparationStarted` | `Remake`, `PreparationStartedAt` | A Start on a Waiting ticket |
| `OrderPrepared` | `Remake`, `OrderPreparedAt` | A Complete on a ticket that is not completed |

`OrderPlacedAt`, `PreparationStartedAt` and `OrderPreparedAt` come from Barista's clock. `CanceledAt` and `RequestedAt`
come from Cashier's message.

Source: [`Events`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain/Events).

## Messages

[RabbitMQ](https://www.rabbitmq.com/) carries messages between NCafe's services. A publisher sends each message to an
**exchange**, a named entry point, with a **routing key**, a label that decides which queues get a copy. The routing
key is the message name in snake_case, lowercase words joined by underscores. Message bodies use PascalCase property
names, which start with a capital letter, as in the C# record.
[Messages between services](/reference/messages) has every message in NCafe.

### In, from Cashier

The Barista API consumes these from the `cashier` exchange. Both copies read the same queues, and RabbitMQ gives each
message to one of them.

| Message | Fields | Queue | What Barista does |
|---|---|---|---|
| `OrderPlacedMessage` | `Id`, `OrderItems` (each `ProductId`, `Name`, `Quantity`, `Price`), `CustomerName` | `barista-service.cashier.order_placed_message` | Stores `OrderPlaced`, or keeps the stored ticket if one exists. Sends `ReceiveOrder` while the ticket is open. |
| `OrderCanceledMessage` | `Id`, `CanceledAt` | `barista-service.cashier.order_canceled_message` | Stores `OrderCanceled`, or `OrderCanceledBeforePlaced` for an unknown id. Sends `OrderCanceled` for a placed ticket. |
| `OrderRemakeRequestedMessage` | `Id`, `Remake` (required), `RequestedAt` | `barista-service.cashier.order_remake_requested_message` | Stores `OrderRemakeRequested` if the number is higher. Sends `ReceiveOrder` while the ticket is open. |

```json
{
  "CustomerName": "Sam",
  "Id": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "OrderItems": [
    { "Name": "Latte", "Price": 3.5, "ProductId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Quantity": 2 }
  ]
}
```

Each queue has a matching **dead-letter queue**, a side queue for messages that could not be handled, such as
`barista-service.cashier.order_placed_message.dead-letter`. The queues are quorum queues, a durable RabbitMQ queue type
that stores messages on disk and can keep copies on several servers.

::: details Deeper: how the consumer retries
Each copy takes one message at a time from each queue. It acknowledges the message, which tells RabbitMQ it may
delete it, only after the handler succeeds.

- A passing failure, such as a version conflict or Redis being down, is tried again. With the defaults, the consumer
  makes up to 4 attempts, waiting 200, 400 and 800 ms between them, and then dead-letters the message.
- A permanent failure goes to the dead-letter queue at once. That covers a body that cannot be read, an order without
  `OrderItems`, a remake without `Remake` or with a number of 0 or less, a remake for an unknown order, and an order
  with an empty item list, no customer, an item without a name, or a quantity or price of 0 or less.

[Dead-lettered messages](/operations/dead-letters) explains how to look at them and send them again.
:::

### Out, to Cashier

The worker's [outbox relay](/concepts/outbox), the part that turns stored events into messages, reads each stored event
and publishes these to the `barista` exchange. Other events publish
nothing. `OrderPlaced` and `OrderRemakeRequested` came from Cashier, so Barista never sends them back.

| Message | Fields | From event | Routing key | Cashier's queue |
|---|---|---|---|---|
| `OrderPreparationStartedMessage` | `Id`, `StartedAt`, `Remake` | `OrderPreparationStarted` | `order_preparation_started_message` | `cashier-service.barista.order_preparation_started_message` |
| `OrderPreparedMessage` | `Id`, `PreparedAt`, `Remake` | `OrderPrepared` | `order_prepared_message` | `cashier-service.barista.order_prepared_message` |

```json
{ "Id": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "PreparedAt": "2026-12-03T10:04:00+00:00", "Remake": 0 }
```

Each message also carries the stored event's id as its message id and the order id as its
[correlation id](/reference/glossary#correlation-id), a label that ties related messages together. The relay publishes
with mandatory routing, so a message that no queue is bound to counts as a failed publish and is tried again.

Source: [`Messages`](https://github.com/fredimachado/NCafe/tree/main/src/Barista/NCafe.Barista.Domain/Messages),
[`Barista-Cashier.json`](https://github.com/fredimachado/NCafe/blob/main/contracts/pacts/Barista-Cashier.json),
[`Cashier-Barista.json`](https://github.com/fredimachado/NCafe/blob/main/contracts/pacts/Cashier-Barista.json).

## Settings

These are the values in each project's `appsettings.json`, or the built-in default where the file sets none. Under
Aspire, the connection strings come from the AppHost instead.

| Setting | Project | Value | What it does |
|---|---|---|---|
| `ConnectionStrings:EventStore` | API, worker | `esdb://localhost:2113?tls=false` | Where KurrentDB is. The name says EventStore because KurrentDB used to be called EventStoreDB. |
| `ConnectionStrings:RabbitMq` | API, worker | `amqp://myuser:mypassword@localhost:5672` | Where RabbitMQ is |
| `ConnectionStrings:Redis` | API, worker | `localhost:6379` | Where Redis is. The API also uses it for the SignalR backplane. |
| `ReadModels:KeyPrefix` | API, worker | `barista` | The start of every Redis key. Lowercase letters, digits and `-` only. The API and the worker must use the same value. |
| `RabbitMq:QueuePrefix` | API | `barista-service` | The start of every queue Barista consumes from. The file writes it as `queuePrefix`, which reads the same. |
| `RabbitMq:Retry:MaxAttempts` | API | 4 | Attempts per message before a passing failure is dead-lettered, between 1 and 10 |
| `RabbitMq:Retry:InitialDelay` | API | 200 ms | Wait before the first retry, doubled for each further one. Between 0 and 1 second. |
| `RabbitMq:ExchangeName` | worker | `barista` | The exchange the outbox relay publishes to |
| `EventStore:OutboxRelay:Stream` | worker | `$ce-baristaOrder` | The stream the outbox relay reads |
| `EventStore:OutboxRelay:GroupName` | worker | `barista-outbox-relay` | The relay's subscription group, the name under which KurrentDB remembers how far the relay got |
| `EventStore:OutboxRelay:InitialRetryDelay` | worker | 1 second | Wait after a failed publish, doubled each time |
| `EventStore:OutboxRelay:MaxRetryDelay` | worker | 30 seconds | The longest wait between publish attempts, at most 30 seconds |
| `EventStore:OutboxRelay:MaxRetryCount` | worker | 60 | Retries of one event before the relay parks it, between 1 and 100. With 60, an event gets 61 deliveries. Applied only when the relay creates its group. |
| `EventStore:Resubscribe:InitialDelay` | worker | 1 second | Wait before the projection subscribes again after a failure, doubled each time |
| `EventStore:Resubscribe:MaxDelay` | worker | 30 seconds | The longest wait before resubscribing. At least `InitialDelay`, at most 5 minutes. |

The backplane's channel prefix, `barista`, is not a setting. It is written in the API's `Program.cs`. A program stops
at startup if a setting it validates is missing or out of range. A parked event waits in KurrentDB until someone replays
it, as [Parked events](/operations/parked-events) explains. [Configuration](/reference/configuration) covers the
settings of every service.

## Redis

| Key | Written by | Fields |
|---|---|---|
| `barista:baristaOrder` | `barista-worker`, the ticket [projection](/concepts/projections) | One field per order id, holding the ticket as JSON, plus `$checkpoint`, the position of the last event applied |

Completed and canceled tickets stay in the hash. `GET /orders` leaves them out. A cancel that arrived before its order
creates no field, because the projection has no handler for `OrderCanceledBeforePlaced`. Only the worker writes this
key. Both API copies only read it.

The SignalR backplane uses Redis channels, not keys. Their names start with `barista`.

Source: [`BaristaOrderProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Worker/Projections/BaristaOrderProjectionService.cs).

## Ticket states

| State | What is set | Open | In `GET /orders` |
|---|---|---|---|
| Waiting | Placed, not started | yes | yes |
| Started | `preparationStartedAt` | yes | yes |
| Completed | `isCompleted` | no | no |
| Canceled | `isCanceled`. A canceled ticket can also be completed, which means the drink was written off. | no | no |
| Canceled before placed | Canceled, never placed | no | no, there is no row |

A remake reopens a ticket. It sets the new `remake` number and clears the start and the completion, so the ticket is
Waiting again.

| From | Action | Event | To | Hub message |
|---|---|---|---|---|
| no ticket | Order arrives | `OrderPlaced` | Waiting | `ReceiveOrder` |
| no ticket | Cancel arrives | `OrderCanceledBeforePlaced` | Canceled before placed | none |
| Waiting | Start | `OrderPreparationStarted` | Started | `OrderStarted` |
| Started | Start | none, 202 at the same version | Started | none |
| Waiting or Started | Complete | `OrderPrepared` | Completed | `OrderCompleted` |
| Completed | Complete | none, 201 | Completed | none |
| Completed | Start | none, 409 | Completed | none |
| Waiting, Started or Completed | Cancel arrives | `OrderCanceled` | Canceled | `OrderCanceled` |
| Canceled | Cancel arrives again | none | Canceled | `OrderCanceled` again |
| Canceled | Start or Complete | none, 409 | Canceled | none |
| Canceled | Remake arrives | none | Canceled | none |
| Not canceled | Remake with a higher number | `OrderRemakeRequested` | Waiting | `ReceiveOrder` |
| Not canceled | Remake with the same or a lower number | none | unchanged | `ReceiveOrder` if open |
| Waiting or Started | Order arrives again | none | unchanged | `ReceiveOrder` |
| Completed or Canceled | Order arrives again | none | unchanged | none |
| Canceled before placed | Order, cancel or remake arrives | none | unchanged | none |

## Learn more

- IETF, [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- Microsoft, [Overview of ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
