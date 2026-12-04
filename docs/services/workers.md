# Workers

::: tip In short
Each NCafe service has a second program next to its API, called a worker. The worker keeps the service's lists in
Redis up to date and sends the service's messages to RabbitMQ. This page says what each worker does, why that work
lives outside the API, and how to check that a worker is healthy.
:::

## What a worker is

Picture the café's back room. The cashier serves customers at the counter. Someone in the back copies each new order
onto the board and carries the tickets to the barista. Nobody at the counter waits for that person, and the back room
can pause for a minute without closing the counter.

In NCafe that back room is a **worker**. It is a small .NET program that users never call. It runs two
[hosted services](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services). A hosted service is a
background task that .NET starts with the program and stops when the program shuts down. A worker's two tasks are:

- **The projection.** It reads the service's events from KurrentDB, the database that stores every event, and writes
  a ready-to-read copy of the data into [Redis](https://redis.io/docs/latest/), a fast in-memory store. That copy is
  called a **read model**. The API answers list requests from it.
  [Projections and read models](/concepts/projections) explains the idea.
- **The outbox relay.** It reads the same events and turns the ones other services need into messages on
  [RabbitMQ](/concepts/messaging), the message broker. [The outbox](/concepts/outbox) explains the idea.

KurrentDB used to be called EventStoreDB, so the code and settings still say `EventStore`. The worker is an ASP.NET
Core app only so that it can answer health checks. It has no other endpoints.

## The three workers

Each worker reads one **category stream**, which KurrentDB builds by itself. For example, `$ce-order` links every
event from every `order-...` stream, so one reader sees all of Cashier's orders in the order they were stored.
[KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html) explains
category streams.

| Worker | Reads | Projects into Redis | Relays to RabbitMQ |
|---|---|---|---|
| `admin-worker` | `$ce-product` | `admin:product`, the menu on the Admin page | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` to Cashier, on exchange `admin` |
| `cashier-worker` | `$ce-order` | `cashier:order`, the Orders list and the Pickup board | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` to Barista, on exchange `cashier` |
| `barista-worker` | `$ce-baristaOrder` | `barista:baristaOrder`, the tickets on the Barista page | `OrderPreparationStartedMessage`, `OrderPreparedMessage` to Cashier, on exchange `barista` |

Each relay reads its stream through a KurrentDB **persistent subscription group**, named `admin-outbox-relay`,
`cashier-outbox-relay` and `barista-outbox-relay`. KurrentDB, not the worker, remembers how far each group got.

Some events never leave their service. Cashier's relay ignores cart, payment and refund events, so money stays inside
Cashier. Barista's relay never sends back the orders, cancels and remakes it received from Cashier.

The diagram shows `cashier-worker`. The other two have the same shape.

```mermaid
flowchart LR
  API[Cashier API] -- "stores events" --> KDB[("KurrentDB: $ce-order")]
  KDB --> P[Projection]
  KDB --> R[Outbox relay]
  P -- "writes" --> RD[("Redis: cashier:order")]
  API -- "reads lists" --> RD
  R -- "publishes" --> MQ[["RabbitMQ: exchange cashier"]]
  MQ --> B[Barista API]
```

Some background work stays in the APIs, because the APIs receive messages. Cashier takes product and order progress
messages. Barista takes order messages and pushes them to screens. Cashier's copy of the menu, `cashier:product`, is written
by the Cashier API as product messages arrive. [Product catalog](/services/cashier/catalog) explains why it has no
projection.

<div class="deeper">

**Go deeper:** the source for each worker is its `Program.cs`:
[admin-worker](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/Program.cs),
[cashier-worker](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Worker/Program.cs),
[barista-worker](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Worker/Program.cs). The
shared code is
[EventStoreProjectionService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreProjectionService.cs)
and
[EventStoreOutboxRelay.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs).

</div>

## Why this work runs outside the APIs

The API's job is to answer people quickly. The worker's job is to follow the event store. Keeping them apart has three
effects in NCafe:

- **An API never publishes a message.** Placing an order only stores `OrderPlaced`. The relay publishes later, so the
  cashier can take orders while RabbitMQ is down. A Cashier API test places an order with no broker to prove it.
- **API copies do not repeat the reading.** Barista runs two API copies. If each copy ran the projection, both would
  read every Barista event and race to write the same read model. With one worker, each event is read once for the
  projection. The comment at the top of each worker's `Program.cs` gives this reason.
- **You can restart one side alone.** Restarting the worker does not affect any HTTP request. Restarting an API does
  not stop the read models from catching up.

The tests hold this line. Each API's test host fails with "The API registered a projection or the outbox relay; they
run in the worker" if someone moves that work back into an API.

## One copy of each, and why an overlap is safe

Aspire and Docker Compose both run exactly one copy of each worker. Compose gives each worker a fixed container name
(`ncafe-admin-worker`, `ncafe-cashier-worker`, `ncafe-barista-worker`). The AppHost, the project that tells Aspire
what to start, asks for no extra copies of a worker.

During a restart, the old copy may still be stopping while the new one starts. For a few seconds both read events.
That is safe, for two reasons.

- **The projection.** Each write to Redis is one small script, which Redis runs in one step. It saves the read model
  and the **checkpoint** together. The checkpoint is the position of the last event applied. The script writes only
  if the stored checkpoint is the one this copy expects. If the other copy got there first, this copy sees the newer checkpoint, takes it, and skips the
  event. The test `TwoInstances_ApplyEachEventOnce` checks this.
- **The relay.** KurrentDB hands each event to one member of the subscription group, and each relay holds one event at
  a time. If a relay stops before it acknowledges an event, KurrentDB gives that event to the other one. At worst a
  message goes out twice with the same `MessageId`, and the second copy changes nothing at the receiving service.

More copies would gain nothing. Each extra projection would only read the same events again.

<div class="deeper">

**Go deeper:** [Projections and read models](/concepts/projections) covers checkpoints and what happens when Redis
goes back in time. [The outbox](/concepts/outbox) covers retries and parking. [Duplicates and idempotency](/concepts/idempotency)
explains why a second copy of a message changes nothing.

</div>

## Settings that must match the API

A worker and its API are two programs that share data, so a few settings must agree. Each worker reads them from its
own `appsettings.json`.

| Setting | Must match | What goes wrong if it does not |
|---|---|---|
| `ReadModels:KeyPrefix` | The API of the same service: `admin`, `cashier` or `barista` | The worker writes under one prefix and the API reads another. Lists stay empty, with no error. |
| `ConnectionStrings:EventStore` and `ConnectionStrings:Redis` | The API of the same service | The worker follows a different database than the one the API writes to. |
| `RabbitMq:ExchangeName` | The exchange the receiving service subscribes to | RabbitMQ has no queue for the message. The relay retries, then parks the event. |
| `EventStore:OutboxRelay:GroupName` | Nothing, but keep it stable | A new name creates a new group that starts from the first event and republishes everything. |

Each API test project checks the first row. Its test `TestHost_ReadsTheKeyPrefixItsWorkerWrites` compares the API's
prefix with the worker's `appsettings.json`. The prefix may only hold lowercase letters, digits and `-`. Anything else stops the
program at startup with "ReadModels:KeyPrefix is required and may contain only lowercase letters, digits and '-'."

[Configuration](/reference/configuration) lists every setting with its default and allowed range.

## Health and ports

A **health check** is an endpoint that a tool can call to ask "are you running?". Workers have two, from
[ASP.NET Core health checks](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks), plus `/healthz`:

- `/alive` answers `Healthy` when the process is up.
- `/health` runs every health check registered in the program.

Both exist only when the program runs in the `Development` environment. The launch profiles and the Compose file
`.env-local` set that. Like the APIs and the gateway, each worker also answers `/healthz` with `OK` in every
environment. [Berthy](/run/berthy) runs the workers in `Production`, so its container health checks call `/healthz`.

| Worker | Run it yourself | Aspire | Docker Compose | Berthy |
|---|---|---|---|---|
| `admin-worker` | http://localhost:5015 | Port on the dashboard, health from `/alive` | Port 8080 inside the container, not published | Port 8080 inside the container, health from `/healthz` |
| `cashier-worker` | http://localhost:5025 | Port on the dashboard, health from `/alive` | Port 8080 inside the container, not published | Port 8080 inside the container, health from `/healthz` |
| `barista-worker` | http://localhost:5035 | Port on the dashboard, health from `/alive` | Port 8080 inside the container, not published | Port 8080 inside the container, health from `/healthz` |

When you run a worker yourself, check it like this:

```sh
curl http://localhost:5025/alive
```

Under Aspire, the AppHost also decides when each worker starts. All three wait for KurrentDB, RabbitMQ and Redis.
`admin-worker` and `barista-worker` also wait for the Cashier API, because their messages go to Cashier's queues and
RabbitMQ sends back a message that has no queue to go to. The Cashier API answers `/alive` only after it has created those
queues. `cashier-worker` does not wait for Barista, because that would mean waiting for both Barista copies. Its relay
retries until a Barista copy has created its queues.

<div class="deeper">

**Go deeper:** [Ports and URLs](/reference/ports) lists every address. The start order is in
[the AppHost's Program.cs](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs).

</div>

## How to watch a worker

### Read its logs

::: code-group
```sh [Aspire]
aspire logs cashier-worker --follow
```
```sh [Docker Compose]
docker logs -f ncafe-cashier-worker
```
:::

The Aspire dashboard shows the same logs under the `cashier-worker` resource. When you run the worker yourself, the
logs go to its terminal. These lines tell you what the worker is doing:

| Log line | Meaning |
|---|---|
| `Subscribing to EventStore stream '$ce-order' after checkpoint {Checkpoint}.` | The projection is starting, or starting again, after its checkpoint. |
| `Caught up with EventStore stream '$ce-order'.` | The projection has applied every event stored so far. |
| `Outbox relay subscribed to $ce-order as cashier-outbox-relay.` | The relay is connected to its group. |
| `Relayed OrderPlaced {EventId} as OrderPlacedMessage.` | RabbitMQ confirmed one message. |
| `Publishing {EventType} {EventId} failed on delivery {RetryCount}; retrying in {Delay}.` | A warning. RabbitMQ is down or has no queue for the message. |
| `Projection of EventStore stream '$ce-order' failed; resubscribing from the last checkpoint in {Delay}.` | An error. KurrentDB or Redis is down, or a handler failed. |
| `Parking {EventType} {EventId} for {CorrelationId} after {Attempts} failed publish attempts. ...` | An error. The relay gave up on an event. |

The last three lines mean something is wrong. [What happens when a part fails](/operations/failures) explains each
case, and [Parked events](/operations/parked-events) covers the last one.

### Follow a message in a trace

Under Aspire, open **Traces** on the dashboard. Each published message has a span named after its event, such as
`OrderPlaced relay`. The span joins the trace of the request that stored the event, so you can follow one order from
the click in Cashier to Barista receiving it. Only Aspire collects traces. [Observability](/concepts/observability)
explains traces and spans.

### Look at the stored positions

The projection keeps its checkpoint in the same Redis hash as its read models, in the field `$checkpoint`. With Docker
Compose:

```sh
docker compose -f infrastructure-compose.yaml exec redis redis-cli HGET cashier:order '$checkpoint'
```

Keep the single quotes. Without them, Bash and PowerShell both treat `$checkpoint` as a variable.

The relay's position lives in KurrentDB. Open the KurrentDB UI, click **Legacy UI**, go to **Persistent Subscriptions**, and open the
`cashier-outbox-relay` group on `$ce-order`. It shows the group's progress and how many events are parked. With Compose
the UI is on http://localhost:2113. Under Aspire, open the `eventstore` endpoint from the dashboard.

<div class="deeper">

**Go deeper:** [Configuration](/reference/configuration) lists the retry and backoff settings for both jobs.
[Reset and rebuild data](/operations/reset) shows how to rebuild one read model on purpose.

</div>

## Learn more

- Microsoft, [Background tasks with hosted services in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services)
- Microsoft, [Worker services in .NET](https://learn.microsoft.com/dotnet/core/extensions/workers)
- Kurrent, [Persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html)
- Aspire, [Health checks](https://aspire.dev/fundamentals/health-checks/)
