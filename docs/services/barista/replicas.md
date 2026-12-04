# Two Barista instances

::: tip In short
The Barista API runs as two copies of the same program. They share one queue per message, one list of tickets and one
channel for live updates, so it does not matter which copy takes a message or a click. This page shows how that sharing
works, what happens when two copies change the same ticket at once, and what happens when a copy stops or crashes.
:::

## Two baristas, one rail

Picture two baristas working from one ticket rail. Each takes the next ticket. They never both make the same drink, and
if one goes on a break mid-drink, the ticket goes back on the rail for the other.

The Barista API works like that. Running more copies of a busy part is called
[scaling out](https://en.wikipedia.org/wiki/Scalability). NCafe runs two copies to show how a service stays correct
when it does:

- Under [Aspire](/run/aspire), the .NET tool that starts all of NCafe on your machine, the host program asks for two
  with `WithReplicas(2)` in
  [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs). The comment above
  it reads "Two competing instances: one shared queue, one read model, hub messages through Redis".
- Under [Docker Compose](/run/docker), which runs each part in a container,
  [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) sets
  `deploy: { replicas: 2 }` and publishes the two copies on ports 5030 and 5031.
- Under [Berthy](/run/berthy), which deploys NCafe to a server,
  [`.berthy/berthy.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.yml) sets `replicas: 2` on the
  `barista` app's `api` role.

Only the API runs twice. `barista-worker`, which builds the ticket list and publishes progress to Cashier, runs once.

## What the two copies share

```mermaid
flowchart LR
  MQ[["RabbitMQ<br/>one queue per message"]] -- "each message to one copy" --> B1["Barista copy 1"]
  MQ -- "each message to one copy" --> B2["Barista copy 2"]
  B1 -- "hub messages" --> BP[("Redis<br/>backplane")]
  B2 -- "hub messages" --> BP
  BW["barista-worker"] -- "projection" --> RM[("Redis<br/>barista:baristaOrder")]
  RM -- "GET /orders" --> B1
  RM -- "GET /orders" --> B2
  B1 -- "WebSocket" --> T1["Tab A"]
  B2 -- "WebSocket" --> T2["Tab B"]
```

The backplane and the ticket list live in the same Redis server. They are drawn apart because they do different jobs.

## One queue, competing consumers

[RabbitMQ](/concepts/messaging) is the message broker that carries messages between NCafe's services. Both copies read
the same settings, including `RabbitMq:QueuePrefix`, which is `barista-service`. So both declare and
read the same three queues, such as `barista-service.cashier.order_placed_message`. They do not get a queue each.

RabbitMQ gives each message in a queue to one consumer only. Two programs taking turns at one queue is the
[competing consumers](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers) pattern. Each copy
asks for one message at a time (a **prefetch** of 1) and tells RabbitMQ it is done only after its handler succeeds.
If a copy dies while it holds a message, RabbitMQ gives the message to the other copy.

That second delivery is safe because every handler is [idempotent](/concepts/idempotency). A repeated placement, cancel
or remake stores nothing new.

<div class="deeper">

**Go deeper:** [Messaging with RabbitMQ](/concepts/messaging) explains queues and acknowledgements.

</div>

## One list of tickets

Both copies answer `GET /orders` from the same Redis hash, `barista:baristaOrder`. [Redis](https://redis.io/) is a fast
in-memory database, and a hash is one Redis key that holds many fields, here one per ticket. Neither copy writes to it.
Only `barista-worker` does, from the events in KurrentDB, the event store where Barista saves every change. So both
copies always return the same list, whichever one the gateway picks.

The worker's **projection** turns events into the list, and its **checkpoint** records the last event it applied. The
worker runs once, but its code notes that an old and a new worker can overlap during a restart. The projection commits
a change only if the stored checkpoint is still the one it expects. So an event changes the list at most once, "even
with several instances of the service sharing the store", as the code comment puts it.

<div class="deeper">

**Go deeper:** [Projections and read models](/concepts/projections) explains checkpoints.

</div>

## One channel for live updates

Each browser tab keeps a [WebSocket](https://developer.mozilla.org/docs/Web/API/WebSockets_API), a connection that
stays open, to one copy. The copy pushes **hub messages** down it, such as `ReceiveOrder` for a new ticket. Each copy
pushes only to the browsers connected to it. A copy that takes Sam's order from the queue may not be
the copy your tab is connected to. The **Redis backplane** solves that. A copy publishes each hub message to Redis, and
both copies pass it on to their own browsers. The channels use the prefix `barista`.

The live connection uses [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction), Microsoft's library
for server-to-browser messages. A SignalR browser normally sends a negotiate request first and opens the WebSocket
second. Those two requests could reach different copies, so NCafe's page skips the negotiate step and opens the
WebSocket straight away.

<div class="deeper">

**Go deeper:** [Live updates](/concepts/real-time) explains the backplane and why the browser skips negotiation.

</div>

## Two screens, one ticket

Two baristas click **Start** on Sam's ticket at the same moment. The gateway sends one click to each copy. Both screens
showed version 0.

```mermaid
sequenceDiagram
  actor A as Tab A
  actor B as Tab B
  participant B1 as Barista copy 1
  participant B2 as Barista copy 2
  participant K as KurrentDB
  A->>B1: Start Sam, version 0
  B->>B2: Start Sam, version 0
  B1->>K: append, expecting version 0
  K-->>B1: stored as version 1
  B2->>K: append, expecting version 0
  K-->>B2: refused, the stream is at version 1
  B1-->>A: 202, version 1
  B2-->>B: 409 version conflict
```

Each copy loads the ticket at the version the screen sent. Both loads succeed, because neither write has happened yet.
Then both try to append `OrderPreparationStarted`. KurrentDB checks the expected version on every append, so it accepts
the first and refuses the second.

Tab A gets its answer. Tab B gets the [HTTP status code](/concepts/http-apis) `409 Conflict` with the problem type
`/problems/version-conflict`, shows "Sam's order was changed elsewhere" with "Reloading the orders.", and loads the
list again. Copy 1's `OrderStarted` also reaches
tab B through the backplane. Only one `OrderPreparationStarted` is stored, so Cashier hears about one start.

<div class="deeper">

**Go deeper:** [Versions and conflicts](/concepts/concurrency) explains the version check.

</div>

## The gateway spreads the requests

The browser talks to the [gateway](/services/gateway), and the gateway forwards each request to a Barista copy.

Under Aspire, a [proxy](https://en.wikipedia.org/wiki/Proxy_server), a program that passes traffic on, sits in front
of the two copies. It picks a copy for each new TCP connection, the network link that HTTP requests travel over, not for
each request. The gateway normally keeps its connections open and reuses them, a technique called
[connection pooling](https://en.wikipedia.org/wiki/Connection_pool). With reuse, most requests would travel down the
same connection to the same copy.

So the Aspire host tells the gateway not to reuse connections:

```csharp
// src/Aspire/NCafe.AppHost/Program.cs
// Aspire's proxy spreads Barista's replicas per TCP connection; without reuse every forwarded request picks a replica.
gateway.WithEnvironment("Upstream__PooledConnectionLifetime", "00:00:00");
```

Each forwarded request and each hub connection then opens a new connection, and the proxy spreads them across both
copies.

Under Berthy, Docker Swarm puts one virtual address in front of the two copies, and it too picks a copy per
connection. So the Berthy manifest gives the gateway the same setting.

## Starting up

The copies need their tools before they can work, so the Aspire host starts `barista-api` only after Redis, KurrentDB
and RabbitMQ are ready.

Messages need a bound queue too. RabbitMQ delivers a message only to queues that are bound to its **exchange**, the named
entry point that publishers send to. NCafe publishes with **mandatory routing**. If no queue is bound, RabbitMQ returns
the message and the publish counts as failed. Both the publisher and the consumers declare the exchange, so either side
can start first on an empty broker.

- `cashier-worker` publishes the orders that Barista consumes. It does not wait for Barista. The comment in the host
  says "Waiting for Barista would block on both replicas." Instead, its relay retries a message whose queue is not
  bound yet, until either copy has started and bound the shared queues.
- `barista-worker` publishes progress that Cashier consumes, so the host starts it only after `cashier-api` is up.

<div class="deeper">

**Go deeper:** [The outbox](/concepts/outbox) explains how the relay retries a publish.

</div>

## Shutting down cleanly

When a copy stops, for a restart or a redeploy, its message consumer finishes what it holds before it lets go:

1. It stops starting new attempts, retries included.
2. It cancels its subscriptions, so RabbitMQ sends it nothing new.
3. It waits for the messages it is handling to finish and be acknowledged.
4. It closes its channels, the lightweight lanes it uses inside its one RabbitMQ connection.

The host's shutdown deadline limits each wait. If the deadline arrives first, the consumer logs one Warning,
"Stop deadline reached with {InFlight} message(s) in flight; the broker redelivers them.", and aborts its channels.
RabbitMQ puts every message that was not acknowledged back in the queue, and the other copy takes it. A message whose
retry was interrupted by the shutdown goes back the same way.

::: details Deeper: why stopping is careful
A message acknowledged too early could be lost if the copy then died. A message never acknowledged is safe, because
RabbitMQ redelivers it, and the handlers are idempotent. So on every doubtful path the consumer leaves the message
unacknowledged. The code is `StopAsync` in
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
:::

## A crash between saving and announcing

Sometimes a copy dies at the worst moment, after it stored a change and before it told the screens.

**While handling a message.** Copy 1 stores Sam's `OrderPlaced`, then crashes before it sends `ReceiveOrder` and before
it acknowledges the message. RabbitMQ gives the message to copy 2. Copy 2 tries to create the ticket, finds it already
stored, and loads it. The ticket is open, so copy 2 stores nothing, sends `ReceiveOrder` with the ticket's current
state, and acknowledges. Every screen sees Sam's order.

**While answering a click.** Copy 1 stores `OrderPreparationStarted`, then crashes before it sends `OrderStarted` and
before it answers. The clicking tab gets no success answer, but the start is stored. `barista-worker` reads the stored
event, so Cashier still hears about the start. Every Barista screen sees the ticket as started on its next reload of
the list, within about 10 seconds while the tab is visible.

<div class="deeper">

**Go deeper:** [How the Barista board stays right](/services/web-ui/barista-board) explains those reloads.
[What happens when a part fails](/operations/failures) covers Redis, KurrentDB and the workers.

</div>

## Learn more

- Microsoft, [Competing Consumers pattern](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers)
- Microsoft, [ASP.NET Core SignalR hosting and scaling](https://learn.microsoft.com/aspnet/core/signalr/scale)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- Microsoft, [.NET Aspire orchestration overview](https://learn.microsoft.com/dotnet/aspire/fundamentals/app-host-overview)
