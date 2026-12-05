# Look inside

::: tip In short
NCafe comes with tools to watch it work: the Aspire dashboard for logs and traces, KurrentDB's web UI for stored
events, RabbitMQ's management page for queues, `redis-cli` for read models, and Swagger for each API. This page shows
where each one is and what to look for, including how to follow one order from the Cashier screen to the Barista
board in a single trace.
:::

## Why look inside

When you place an order, a lot happens out of sight. Cashier stores an event, a worker publishes a message, Barista
receives it and every Barista screen updates. If something goes wrong, the web page only shows the end result.

These tools let you see each step. Think of them as the café's back office: the order book, the ticket rail and the
shelf of ready drinks, all open for you to read.

| Tool | What you see | Available with |
|---|---|---|
| [Aspire dashboard](#the-aspire-dashboard) | Every program, its logs, traces and metrics | Aspire and Berthy |
| [KurrentDB web UI](#kurrentdb-stored-events) | Every stored event | All setups |
| [RabbitMQ management page](#rabbitmq-exchanges-and-queues) | Exchanges, queues and waiting messages | All setups |
| [Redis](#redis-read-models) | The read models the screens show | All setups |
| [Swagger](#swagger) | Each API's endpoints, which you can call by hand | All setups |

## The Aspire dashboard

The dashboard opens from the link `aspire run` prints. [Run with Aspire](/run/aspire#the-dashboard) has its address.
On a server, Berthy runs the dashboard on its own, without the Resources and Console pages:
[Deploy with Berthy](/run/berthy#the-aspire-dashboard) shows how to open it.

- **Resources** lists every piece of NCafe: the three containers, the APIs, the workers, the gateway and `web-ui`. Each
  row shows the resource's state and its endpoints. Select a resource to see its details, including its environment
  variables. The Barista API shows two copies, each under its own name.
- **Console** shows what each program prints, as it would in a terminal. For the Barista API you can pick one copy or
  all of them.
- **Structured logs** shows the same log entries as records with fields. Every service sends its logs with their
  message, their values and their [scopes](https://learn.microsoft.com/dotnet/core/extensions/logging#log-scopes). The
  message consumer adds `MessageId` and `CorrelationId` to the scope, so each log line about a message carries the
  message's id and the id of its order or product.
- **Traces** shows each request and the work it caused, across programs. The next section follows one.
- **Metrics** shows numbers over time. NCafe's services send ASP.NET Core request metrics, HTTP client metrics and
  .NET runtime metrics such as memory use.

Docker Compose and `dotnet run` have no dashboard.
[Run the pieces yourself](/run/standalone#why-there-is-no-telemetry-here) explains why they send no telemetry.

## Follow one order in a trace

A **trace** is the record of one piece of work as it moves through the system. Each step inside it is a **span**, with
a name, a start time and a duration. [Observability](/concepts/observability) explains both from zero.

Placing an order produces one trace that runs from the Cashier request to Barista's message consumer, even though the
work happens in four programs and at different times. To find it:

1. Place an order in the web UI, as [Try it out](/run/try-it) shows.
2. Open **Traces** in the dashboard.
3. Type `OrderPlaced relay` in the filter box. That is the name of the span Cashier's worker creates when it
   publishes the order.
4. Open the newest trace in the list.

You should see spans from these resources, in this order:

| Resource | Span | Created by |
|---|---|---|
| `gateway` | The browser's `POST` to `/cashier/orders/place`, and the call it forwards | ASP.NET Core and HTTP client instrumentation |
| `cashier-api` | The `POST /orders/place` request, and the append of `OrderPlaced` to KurrentDB | ASP.NET Core instrumentation and the KurrentDB client |
| `cashier-worker` | `OrderPlaced relay`, and the publish to RabbitMQ inside it | Source `NCafe.MessageBus.OutboxRelay`, and the RabbitMQ client |
| `barista-api` | `order_placed_message receive`, on one of the two copies | Source `NCafe.MessageBus.Consumer` |

The two NCafe spans carry tags you can read in the span's details:

| Tag | On `OrderPlaced relay` | On `order_placed_message receive` |
|---|---|---|
| `messaging.message.id` | The event's id in KurrentDB | The same id, read from the message |
| `messaging.message.conversation_id` | The order's id | The same order id |
| `messaging.destination` | `cashier`, the exchange | `cashier` |
| `messaging.rabbitmq.routing_key` | `order_placed_message` | `order_placed_message` |

There can be a gap in the timeline between the Cashier request and the relay span. The request ends as soon as the
event is stored. The worker picks the event up a moment later.

<div class="deeper">

**Go deeper:** [Observability](/concepts/observability#how-one-trace-crosses-three-programs) explains how the trace id
travels through the event's metadata in KurrentDB and the message's headers in RabbitMQ.

</div>

## KurrentDB: stored events

KurrentDB is the event store. It used to be called EventStoreDB, which is why its Aspire resource is named
`eventstore`. It has a web UI on its HTTP port:

- **Docker Compose and standalone runs:** `http://localhost:2113`.
- **Aspire:** the `eventstore` resource's endpoint on the dashboard.
- **Berthy:** `http://192.168.0.186:2113` in `dev`, from any machine on the server's home network, or
  `http://localhost:2113` through an SSH tunnel to the server.
  [Deploy with Berthy](/run/berthy#the-kurrentdb-and-rabbitmq-pages) shows both.

KurrentDB 26.1 has two web UIs. The page at the root is the newer embedded UI. The legacy UI, at `/web` on the same
address, has the **Stream Browser** and **Persistent Subscriptions** tabs this section uses. NCafe turns on AtomPub
over HTTP (`KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true`) in both Aspire and Compose, because the stream browser reads
streams through it.

**Streams.** A stream is an ordered list of events about one thing. NCafe names each stream after the aggregate type
and its id, without dashes in the id:

| Service | Stream name | Category stream |
|---|---|---|
| Admin | `product-<id>` | `$ce-product` |
| Cashier | `order-<id>` | `$ce-order` |
| Barista | `baristaOrder-<id>` | `$ce-baristaOrder` |

A **category stream** such as `$ce-order` holds links to the events of every stream in that category, here every
Cashier order. KurrentDB's standard projections build them, and NCafe's workers read them. Open an event to see its
data and its metadata. The metadata holds `EventClrTypeName`, the .NET type of the event, and usually `$traceId` and
`$spanId`, the trace the event was stored in.

**Persistent subscriptions.** Each worker's outbox relay reads its category stream through a persistent subscription
group. KurrentDB keeps track, on the server, of which events the group has handled:

| Stream | Group |
|---|---|
| `$ce-product` | `admin-outbox-relay` |
| `$ce-order` | `cashier-outbox-relay` |
| `$ce-baristaOrder` | `barista-outbox-relay` |

The Persistent Subscriptions tab shows each group's progress and its parked messages, the events the relay gave up on.
[Parked events](/operations/parked-events) explains when that happens and how to replay them.

## RabbitMQ: exchanges and queues

RabbitMQ's management page shows how messages move between services.

| Setup | Address | Login |
|---|---|---|
| Docker Compose and standalone runs | `http://localhost:15672` | `myuser` / `mypassword` |
| Aspire | The `rabbitmq` resource's management endpoint on the dashboard | `guest` and the password Aspire created, see [Data and passwords](/run/aspire#data-and-passwords) |
| Berthy | In `dev`, `http://192.168.0.186:15672`. Through an SSH tunnel, `http://localhost:15672`. See [Deploy with Berthy](/run/berthy#the-kurrentdb-and-rabbitmq-pages) | `ncafe` and the password you stored in `RABBITMQ_PASSWORD` |

**Exchanges.** An exchange is where a publisher sends messages. Each service that publishes has one topic exchange,
named after it: `admin`, `cashier` and `barista`.

**Queues.** A queue holds messages until a consumer takes them. Each subscription in NCafe has its own queue, named
`<prefix>.<exchange>.<routing key>`:

| Queue | Consumer | Messages |
|---|---|---|
| `barista-service.cashier.order_placed_message` | Barista API | `OrderPlacedMessage` |
| `barista-service.cashier.order_canceled_message` | Barista API | `OrderCanceledMessage` |
| `barista-service.cashier.order_remake_requested_message` | Barista API | `OrderRemakeRequestedMessage` |
| `cashier-service.admin.product_created_message` | Cashier API | `ProductCreatedMessage` |
| `cashier-service.admin.product_changed_message` | Cashier API | `ProductChangedMessage` |
| `cashier-service.admin.product_deleted_message` | Cashier API | `ProductDeletedMessage` |
| `cashier-service.barista.order_preparation_started_message` | Cashier API | `OrderPreparationStartedMessage` |
| `cashier-service.barista.order_prepared_message` | Cashier API | `OrderPreparedMessage` |

Every queue has a partner named `<queue>.dead-letter`. A message that keeps failing ends up there instead of being
lost. [Dead-lettered messages](/operations/dead-letters) explains what to do with it. All of them are durable
[quorum queues](https://www.rabbitmq.com/docs/quorum-queues).

Open a Barista queue under Aspire or Compose and you see two consumers, one for each Barista copy. RabbitMQ gives each
message to one of them. Most of the time the queues are empty, because a consumer takes each message as soon as it
arrives.

## Redis: read models

Redis holds the read models, the data shaped for the screens. Each projection keeps its data in one Redis
[hash](https://redis.io/docs/latest/develop/data-types/hashes/), a key with many fields. Each field is one product or
order stored as JSON, plus a `$checkpoint` field that records how far the projection has read.

| Key | Holds |
|---|---|
| `admin:product` | Admin's products |
| `cashier:product` | Cashier's own copy of the menu, kept from Admin's messages, with no `$checkpoint` |
| `cashier:order` | The orders Cashier's screens show |
| `barista:baristaOrder` | The tickets on the Barista board |

Use `redis-cli`, Redis's command-line tool, inside the Redis container. With Docker Compose, the container is named
`redis` and has no password:

```sh
docker exec -it redis redis-cli HGETALL cashier:order
docker exec -it redis redis-cli --scan
```

`HGETALL` prints every field of the hash and its value. `--scan` lists every key.

Under Aspire, Redis has a password and the container has a generated name. Find the name, then pass the password with
`-a`:

```sh
docker ps --filter name=redis
docker exec -it <container> redis-cli -a <password> HGETALL cashier:order
```

[Data and passwords](/run/aspire#data-and-passwords) shows how to read the password.

## Swagger

Each API serves [Swagger](https://swagger.io/tools/swagger-ui/), a page that lists its endpoints and lets you send
requests by hand. Swagger is on only in the `Development` environment, which every setup on your machine uses. A
[Berthy](/run/berthy) deployment runs in `Production`, so it has no Swagger.

| Setup | Admin | Cashier | Barista |
|---|---|---|---|
| Docker Compose | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` and `http://localhost:5031/swagger` |
| Standalone | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` |
| Aspire | The API's endpoint on the dashboard, plus `/swagger` | same | same |

Open Swagger on each API's own address, not through the gateway. The Swagger page loads its files from the root of the
API's address, and the gateway forwards only paths that start with `/admin`, `/cashier` or `/barista`.

## Health endpoints

Each program also answers small health requests. Under Aspire, the Cashier API and the three workers are checked on
`/alive`, as [Run with Aspire](/run/aspire#what-starts-and-in-what-order) explains. You can open these paths yourself
too:

| Path | Who answers | When |
|---|---|---|
| `/health` | APIs, workers and the gateway | `Development` only. Runs every health check. |
| `/alive` | APIs, workers and the gateway | `Development` only. Answers as long as the program responds. |
| `/healthz` | APIs, workers and the gateway answer `OK`, the web UI's nginx answers `Ok` | Always |

<div class="deeper">

**Go deeper:** [Observability](/concepts/observability) explains logs, metrics and traces, and
[When things go wrong](/operations/failures) uses these tools to follow failures.

</div>

## Learn more

- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
- Kurrent, [KurrentDB embedded web UI](https://docs.kurrent.io/server/v26.1/features/admin-ui)
- RabbitMQ, [Management plugin](https://www.rabbitmq.com/docs/management)
- Redis, [redis-cli](https://redis.io/docs/latest/develop/tools/cli/)
