---
outline: 2
---

# Glossary

::: tip In short
Every term this site uses, in alphabetical order, with a plain definition, a link to a good outside explanation, and
the page on this site that goes deeper. Use your browser's search (Ctrl+F or Cmd+F) or the site search to jump to a
word.
:::

## A

### Abandoned order
A cart the cashier canceled before placing it. Cashier stores `OrderAbandoned`. The order never reaches the order view,
Barista or Pickup. See [Cancel and refund](/services/cashier/cancel-and-refund).

### Acknowledgement
A consumer's message to the broker that says "I have finished with this message, you can delete it". Until the broker
gets it, the message stays in the queue and is delivered again if the consumer disconnects. Often shortened to **ack**;
the opposite is a **nack**. [RabbitMQ: consumer acknowledgements](https://www.rabbitmq.com/docs/confirms). See
[Messaging with RabbitMQ](/concepts/messaging).

### Aggregate
The object in the code that owns one stream of events and the rules for changing it. You ask it to do something, it
checks its rules, and it records new events. NCafe's aggregates are `Product` (Admin), `Order` (Cashier) and
`BaristaOrder` (Barista). [Martin Fowler: DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html). See
[Event sourcing](/concepts/event-sourcing).

### AMQP
Advanced Message Queuing Protocol, the network protocol programs use to talk to RabbitMQ. It is why RabbitMQ
connection strings start with `amqp://`. [RabbitMQ: AMQP concepts](https://www.rabbitmq.com/tutorials/amqp-concepts).
See [Messaging with RabbitMQ](/concepts/messaging).

### API
Short for application programming interface. It is the set of requests a program answers. In NCafe it means the HTTP
endpoints each service offers, such as `POST /orders/place`. [Wikipedia](https://en.wikipedia.org/wiki/API). See
[HTTP APIs](/concepts/http-apis).

### Append-only file (AOF)
Redis's log of every write, saved to disk. NCafe runs Redis with `appendonly yes` and `appendfsync everysec`, so a crash
loses at most about one second of writes. [Redis persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/).
See [Projections and read models](/concepts/projections).

### AppHost
The Aspire project that describes the whole app, in `src/Aspire/NCafe.AppHost`. Its `Program.cs` lists every program
and store, how they connect, and in what order they start. [aspire.dev](https://aspire.dev). See
[Run with Aspire](/run/aspire).

### Aspire
A set of tools, formerly called .NET Aspire, that starts a distributed app for development. You run NCafe's
[AppHost](#apphost), Aspire starts every piece in order and shows a [dashboard](#dashboard).
[aspire.dev](https://aspire.dev). See [Run with Aspire](/run/aspire).

### Asynchronous messaging
Sending a message without waiting for the receiver to handle it. The cashier does not wait for the barista; Cashier
does not wait for Barista. [Wikipedia](https://en.wikipedia.org/wiki/Asynchronous_communication). See
[Microservices](/concepts/microservices).

### At-least-once delivery
A promise that a message is delivered one or more times, never zero. Duplicates are possible, so receivers must be
idempotent. Both NCafe's outbox relays and its RabbitMQ consumers work this way.
[RabbitMQ: reliability](https://www.rabbitmq.com/docs/reliability). See
[Duplicates and idempotency](/concepts/idempotency).

## B

### Backoff
Waiting a little longer after each failed try before trying again, often doubling the wait each time (exponential
backoff). The outbox relay waits 1, 2, 4, 8 and 16 seconds, then 30 seconds. [Wikipedia](https://en.wikipedia.org/wiki/Exponential_backoff).
See [The outbox](/concepts/outbox).

### Backplane
A shared channel that lets several copies of a SignalR server send live updates to each other's clients. NCafe uses
Redis as the backplane for its two Barista copies. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane).
See [Two Barista instances](/services/barista/replicas).

### Berthy
A tool that deploys apps to your own Linux servers: image apps as Docker Swarm services and data stores as Docker Compose
apps, described in a manifest in the repository. NCafe's manifests are in `.berthy/`.
[Berthy](https://berthy.pages.dev/). See [Deploy with Berthy](/run/berthy).

### Binding
A RabbitMQ rule that connects a queue to an exchange for a routing key. Messages published to the exchange with that
key are copied into the queue. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-four-dotnet). See
[Messaging with RabbitMQ](/concepts/messaging).

### Bounded context
The part of a business one service is responsible for, inside which each word has one exact meaning. Cashier's "order"
and Barista's "order" are different things. [Martin Fowler](https://martinfowler.com/bliki/BoundedContext.html). See
[Microservices](/concepts/microservices).

## C

### camelCase, PascalCase and snake_case
Three ways to join words in a name. camelCase starts with a small letter (`orderId`), PascalCase with a capital
(`OrderId`), and snake_case uses small letters and underscores (`order_placed_message`). NCafe's HTTP JSON is
camelCase, its message bodies are PascalCase, and its routing keys are snake_case.
[Wikipedia: naming conventions](https://en.wikipedia.org/wiki/Naming_convention_(programming)). See
[Messages between services](/reference/messages#naming-rules).

### Canceled before placed
Barista's record of a cancel that arrived before the order it cancels. Barista stores `OrderCanceledBeforePlaced`, and
the late placement is then ignored. See [Barista](/services/barista/).

### Canceled order
A placed order the cashier canceled. Cashier stores `OrderCanceled`, refunds the payment if there was one, and tells
Barista. A cancel is final. See [Cancel and refund](/services/cashier/cancel-and-refund).

### Category stream
A KurrentDB stream that links every event from all streams of one kind, named `$ce-` plus the kind. `$ce-order` holds
the events of every `order-{id}` stream. A [system projection](#system-projection) builds it. Projections and outbox
relays read category streams.
[KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html). See
[Event sourcing](/concepts/event-sourcing).

### Charge request
The `OrderChargeRequested` event Cashier stores before it asks the payment gateway to charge a card. If the answer is
lost, the stored request lets Cashier ask again with the same key. See [Payment](/services/cashier/payment).

### Checkpoint
A projection's bookmark. It is the position of the last event the projection applied, so after a restart it carries on
from there. NCafe stores it in Redis next to the read models, in a `$checkpoint` field, and writes both together. See
[Projections and read models](/concepts/projections).

### Clean Architecture
A way to arrange code in layers so that business rules depend on nothing technical, and technical code depends on the
business rules. [Microsoft Learn](https://learn.microsoft.com/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures#clean-architecture).
See [Clean Architecture](/concepts/clean-architecture).

### Cloudflare Tunnel
A connection that a program on your server, `cloudflared`, opens out to Cloudflare. Visitors reach your site through
Cloudflare and the tunnel, so the server opens no public port. Berthy runs NCafe's.
[Cloudflare docs](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/). See
[Deploy with Berthy](/run/berthy).

### Command
A request to change something, such as `PlaceOrder` or `StartOrder`. A **command handler** loads the aggregate, asks it
to act, and saves the new events. [Martin Fowler: CQRS](https://martinfowler.com/bliki/CQRS.html). See
[CQRS](/concepts/cqrs).

### Compensation
Undoing the effect of an earlier step with a new step, instead of rolling it back. A refund compensates a charge.
[Microsoft Learn: compensating transaction](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction).
See [Cancel and refund](/services/cashier/cancel-and-refund).

### Competing consumers
Several copies of a service reading from one queue, so each message goes to exactly one of them. NCafe's two Barista
copies share their queues this way. [Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers).
See [Two Barista instances](/services/barista/replicas).

### Connection string
One line of text that tells a program where a store is and how to log in, such as
`amqp://myuser:mypassword@localhost:5672` for RabbitMQ. NCafe reads three, `EventStore`, `RabbitMq` and `Redis`.
[Wikipedia](https://en.wikipedia.org/wiki/Connection_string). See
[Configuration](/reference/configuration#connection-strings).

### Consumer
The code that receives messages from a queue. In NCafe, `RabbitMqConsumerService` runs inside the Cashier and Barista
APIs. See [Messaging with RabbitMQ](/concepts/messaging).

### Container
A packaged program with everything it needs to run, isolated from the rest of the machine. NCafe runs KurrentDB,
RabbitMQ and Redis in [Docker](https://docs.docker.com/get-started/docker-overview/) containers. See
[What to install](/run/prerequisites).

### Contract test
A test that checks two services agree on the shape of a message, without running both. NCafe uses
[Pact](https://docs.pact.io/) message pacts stored in `contracts/pacts`. The **consumer test** records what the receiver
expects; the **provider verification** checks the sender's real output against it. See
[Contract testing](/concepts/contract-testing).

### Correlation id
An id that ties related messages together, like the name on a coffee cup. NCafe sets each message's `CorrelationId` to
the order or product id. [Enterprise Integration Patterns](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CorrelationIdentifier.html).
See [Messaging with RabbitMQ](/concepts/messaging).

### CORS
Short for cross-origin resource sharing. These browser rules stop a page from one address calling an API on another
address unless the API allows it. NCafe's gateway lists the web UI's address in `Cors:AllowedOrigins`.
[MDN](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS). See [Gateway](/services/gateway).

### CQRS
Short for command query responsibility segregation. It means using one model to change data and a different model to
read it. In NCafe, commands work with aggregates in KurrentDB and queries read prepared data in Redis.
[Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/cqrs). See [CQRS](/concepts/cqrs).

## D

### Dashboard
The Aspire dashboard, a web page that lists every running piece of NCafe with its address, logs, traces and metrics.
The AppHost prints its link when it starts. Berthy runs the same dashboard on its own on the server.
[Aspire: dashboard overview](https://aspire.dev/dashboard/overview/). See [Run with Aspire](/run/aspire) and
[Deploy with Berthy](/run/berthy).

### Dead-letter queue
A queue that holds messages that could not be handled, so they are kept for a person to look at instead of being lost
or retried forever. Each NCafe queue has one named `{queue}.dead-letter`. [RabbitMQ](https://www.rabbitmq.com/docs/dlx).
See [Dead-lettered messages](/operations/dead-letters).

### Dependency injection
Giving an object the things it needs from outside, instead of letting it create them. ASP.NET Core does this for every
service in NCafe. [Microsoft Learn](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection). See
[Clean Architecture](/concepts/clean-architecture).

### Dependency inversion
Making business code depend on interfaces (such as `IRepository`) and letting technical code implement them, so the
business code never depends on KurrentDB or Redis directly. [Wikipedia](https://en.wikipedia.org/wiki/Dependency_inversion_principle).
See [Clean Architecture](/concepts/clean-architecture).

### Docker Compose
A tool that starts several containers from one YAML file. NCafe has `infrastructure-compose.yaml` and
`services-compose.yaml`. [Docker docs](https://docs.docker.com/compose/). See [Run with Docker Compose](/run/docker).

### Docker Swarm
Docker's mode for running **services**: a service keeps a number of copies of one container running, and replaces them
one by one when its image changes. Berthy runs NCafe's APIs, workers, gateway and web UI as Swarm services.
[Docker docs](https://docs.docker.com/engine/swarm/). See [Deploy with Berthy](/run/berthy).

### Dual-write problem
Writing the same change to two systems, such as a database and a message broker, with nothing to make both succeed or
both fail. A crash between the two writes leaves them disagreeing. The outbox avoids it.
[microservices.io: transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html). See
[The outbox](/concepts/outbox).

### Durable
Kept across a restart. A durable RabbitMQ exchange or queue still exists after the broker restarts, and a persistent
message in a durable queue is still there too. All of NCafe's exchanges and queues are durable.
[RabbitMQ: queues](https://www.rabbitmq.com/docs/queues#durability). See [Messaging with RabbitMQ](/concepts/messaging).

## E

### Endpoint
One address a program answers, such as `POST /orders/place` on the Cashier API or `/orderHub` on the Barista API.
[MDN: an overview of HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview). See [HTTP APIs](/concepts/http-apis).

### Environment variable
A named value the operating system hands to a program when it starts. .NET reads them as settings, with `__` in place
of `:`, so `ConnectionStrings__Redis` sets `ConnectionStrings:Redis`.
[Wikipedia](https://en.wikipedia.org/wiki/Environment_variable). See [Configuration](/reference/configuration).

### Event
A fact about something that already happened, named in the past tense, such as `OrderPlaced`. Once stored, an event is
never changed. [Martin Fowler: domain event](https://martinfowler.com/eaaDev/DomainEvent.html). See
[Event sourcing](/concepts/event-sourcing).

### Event sourcing
Storing the full list of events as the record of truth, and rebuilding the current state by replaying them.
[Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). See
[Event sourcing](/concepts/event-sourcing).

### Event store
A database built to store streams of events. NCafe uses [KurrentDB](#kurrentdb).

### Eventual consistency
A read model or copy may lag a moment behind the latest write, but it catches up. NCafe's screens are written to cope
with that lag. [Wikipedia](https://en.wikipedia.org/wiki/Eventual_consistency). See
[Projections and read models](/concepts/projections).

### Exchange
The RabbitMQ object a service publishes to. It routes each message to the queues bound to it. NCafe has one topic
exchange per publishing service: `admin`, `cashier` and `barista`. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet).
See [Messaging with RabbitMQ](/concepts/messaging).

## F

### Fake payment gateway
Cashier's built-in pretend card processor. It approves every card except the test tokens `tok_decline` (declined) and
`tok_refund_fail` (approved, but its first refund fails). No money moves. See [Payment](/services/cashier/payment).

### fsync
Forcing data that a program wrote to actually reach the disk, so it survives a crash. Cashier's catalog writes wait for
Redis to fsync (`WAITAOF`) before acknowledging a message. [Wikipedia](https://en.wikipedia.org/wiki/Sync_(Unix)). See
[Product catalog](/services/cashier/catalog).

## G

### Gateway
One front door for several APIs. NCafe's gateway uses YARP to forward `/admin/…`, `/cashier/…` and `/barista/…` to the
right service. [Wikipedia: reverse proxy](https://en.wikipedia.org/wiki/Reverse_proxy). See [Gateway](/services/gateway).

### GET log
On the Barista page, the list of `GET /orders` requests this screen sent and the newest one that failed. It decides
whether to show the load alert and whether a conflict still needs its reload. See
[How the Barista board stays right](/services/web-ui/barista-board).

### GetLatest
Loading an aggregate at whatever version it is now, for a write that no screen made at a known version, such as a
message from another service. The save still fails if another write lands first. See
[Versions and conflicts](/concepts/concurrency).

## H

### Handed over
The order's status after the customer collected it (`OrderHandedOver`). Only a ready order can be handed over. See
[Pickup](/services/cashier/pickup).

### Hash
A Redis value that holds many named fields under one key, like a small table. NCafe keeps each read model in one hash,
such as `cashier:order`, with one field per order id. [Redis: hashes](https://redis.io/docs/latest/develop/data-types/hashes/).
See [Projections and read models](/concepts/projections).

### Health check
An endpoint that says whether a service is alive. Every NCafe .NET service answers `/healthz`, and also `/health`
and `/alive` in Development. Container health checks under Berthy call `/healthz`. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks).
See [Run with Aspire](/run/aspire).

### Hosted service
Code that ASP.NET Core starts with the app and runs in the background, such as a projection, an outbox relay or a
message consumer. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services). See
[Workers](/services/workers).

### HTTP status code
The three-digit number in every HTTP answer. NCafe uses 200 OK, 201 Created, 202 Accepted, 204 No Content, 400 Bad
Request, 404 Not Found, 409 Conflict and 500 Internal Server Error. [MDN](https://developer.mozilla.org/docs/Web/HTTP/Status).
See [HTTP APIs](/concepts/http-apis).

### Hub
A SignalR class that clients connect to for live updates. Barista's hub is `OrderHub` at `/orderHub` (through the
gateway, `/barista/orderHub`). [Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/hubs). See
[Live updates](/concepts/real-time).

## I

### Idempotency
Handling the same request or message twice has the same effect as handling it once. Every NCafe message handler is
idempotent. [Wikipedia](https://en.wikipedia.org/wiki/Idempotence). See [Duplicates and idempotency](/concepts/idempotency).

### Idempotency key
A key sent with a charge or refund so that a gateway that sees the same key twice does the work once. Cashier uses
`{orderId}-{attempt}` for charges and `{orderId}-refund-{attempt}` for refunds, with the order id written as 32 hex
digits. [Stripe: idempotent requests](https://docs.stripe.com/api/idempotent_requests). See
[Payment](/services/cashier/payment).

### Integration message
A message one service sends another through RabbitMQ, such as `OrderPlacedMessage`. It is built from a stored event by
an outbox relay.
[Microsoft Learn: integration events](https://learn.microsoft.com/dotnet/architecture/microservices/multi-container-microservice-net-applications/integration-event-based-microservice-communications).
Every message is listed in [Messages between services](/reference/messages).

### Integration rule
NCafe's rule that a service reads and writes only its own streams and Redis keys, and everything between services is
an integration message on RabbitMQ. See [Microservices](/concepts/microservices).

## J

### JSON
A text format for data, with names and values in curly braces, such as `{ "orderId": "...", "version": 3 }`. NCafe's
HTTP bodies, messages, events and read models are all JSON. [Wikipedia](https://en.wikipedia.org/wiki/JSON). See
[HTTP APIs](/concepts/http-apis).

## K

### KurrentDB
The event store NCafe uses. It used to be called EventStoreDB, which is why the code still says `EventStore` in type
names and settings. [kurrent.io](https://www.kurrent.io/). See [Event sourcing](/concepts/event-sourcing).

## L

### Launch profile
A named way to start a .NET project, kept in its `Properties/launchSettings.json`. It sets the address and environment
variables that `dotnet run` uses, such as `http://localhost:5020` for the Cashier API.
[Microsoft Learn: environments and launchSettings.json](https://learn.microsoft.com/aspnet/core/fundamentals/environments).
See [Run the pieces yourself](/run/standalone).

### Ledger
On the Barista page, what this screen learned itself, such as announced tickets, starts, completions, cancels and
refused writes. It is kept beside the last fetched list so a lagging GET cannot undo it. See
[How the Barista board stays right](/services/web-ui/barista-board).

### Lua script
A small program Redis runs as one step, with no other command in between. NCafe uses Lua scripts to write a read model
and its checkpoint together, and to keep the highest product revision.
[Redis docs](https://redis.io/docs/latest/develop/interact/programmability/eval-intro/). See
[Projections and read models](/concepts/projections).

## M

### Mandatory routing
A flag on a published message that asks RabbitMQ to hand the message back if no queue is bound to receive it, instead
of dropping it. NCafe's outbox relays publish with it, so an unroutable message counts as a failed publish and is tried
again. [RabbitMQ: unroutable messages](https://www.rabbitmq.com/docs/publishers#unroutable). See
[Messaging with RabbitMQ](/concepts/messaging).

### MediatR
A .NET library that passes a command or query object to the one handler that handles it. NCafe's endpoints call
`mediator.Send(...)`. [GitHub](https://github.com/jbogard/MediatR). See [HTTP APIs](/concepts/http-apis).

### Message broker
A program that receives messages, stores them in queues and delivers them to the services that want them. NCafe uses
RabbitMQ. [Wikipedia](https://en.wikipedia.org/wiki/Message_broker). See [Messaging with RabbitMQ](/concepts/messaging).

### MessageId
A message's unique id. NCafe sets it to the id of the stored event the message came from, so a message published twice
keeps the same id. See [The outbox](/concepts/outbox).

### Microservices
Building one system as several small services that each own their data and talk through APIs or messages.
[Wikipedia](https://en.wikipedia.org/wiki/Microservices). See [Microservices](/concepts/microservices).

### Minimal API
ASP.NET Core's short way to declare HTTP endpoints in `Program.cs`, such as `app.MapPost("/orders/place", ...)`.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis). See [HTTP APIs](/concepts/http-apis).

### Monolith
A system built as one program with one database. [Wikipedia](https://en.wikipedia.org/wiki/Monolithic_application). See
[Microservices](/concepts/microservices).

## O

### Observability
Being able to tell what a running system is doing from the logs, metrics and traces it reports.
[OpenTelemetry: observability primer](https://opentelemetry.io/docs/concepts/observability-primer/). See
[Observability](/concepts/observability).

### OpenTelemetry
An open standard and set of libraries for logs, metrics and traces. NCafe's services report through it, and the Aspire
dashboard shows the result. [opentelemetry.io](https://opentelemetry.io/docs/what-is-opentelemetry/). See
[Observability](/concepts/observability).

### OpenTelemetry Collector
A program that receives telemetry over OTLP and passes it on. When Berthy deploys NCafe, one carries Berthy's own
telemetry to the Aspire dashboard, which Berthy's agent cannot reach by itself.
[OpenTelemetry: Collector](https://opentelemetry.io/docs/collector/). See [Deploy with Berthy](/run/berthy).

### Optimistic concurrency
Letting anyone try to write, and rejecting a write if the data changed since the writer read it. NCafe compares versions
and answers 409 Conflict. [Wikipedia](https://en.wikipedia.org/wiki/Optimistic_concurrency_control). See
[Versions and conflicts](/concepts/concurrency).

### Order progress message
Barista's message to Cashier that an order moved on: `OrderPreparationStartedMessage` or `OrderPreparedMessage`. Each
carries the remake number. See [Cashier](/services/cashier/).

### Order status
Where a Cashier order is: Placed, Preparing, Completed, HandedOver or Canceled. A cart is New or Abandoned and never
shows in the order view. See [Cashier](/services/cashier/).

### Order view
Cashier's read model of placed orders, in the Redis hash `cashier:order`. The Orders list and the Pickup board read it.
See [Cashier](/services/cashier/).

### OTLP
The OpenTelemetry protocol, the format programs use to send logs, traces and metrics to a collector. Under Aspire and
Berthy, each NCafe program sends OTLP to the dashboard at the address in `OTEL_EXPORTER_OTLP_ENDPOINT`.
[OpenTelemetry: OTLP](https://opentelemetry.io/docs/specs/otlp/). See [Observability](/concepts/observability).

### Outbox
A way to make sure a message is sent if, and only if, the change it describes was saved. NCafe uses the event store
itself as the outbox. [microservices.io](https://microservices.io/patterns/data/transactional-outbox.html). See
[The outbox](/concepts/outbox).

### Outbox relay
The code in each worker that reads its service's stored events and publishes the matching integration messages to
RabbitMQ, retrying until RabbitMQ confirms. See [The outbox](/concepts/outbox).

## P

### Pact
A contract testing tool. The receiver's tests write what it expects into a pact file, and the sender's tests check
their real messages against that file. NCafe's pact files are in `contracts/pacts`. [docs.pact.io](https://docs.pact.io/).
See [Contract testing](/concepts/contract-testing).

### Parked event
An event the outbox relay gave up on after its retries, moved to a separate "parked" stream for a person to inspect and
replay. [KurrentDB: parked messages](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html#parked-messages).
See [Parked events](/operations/parked-events).

### Payment status
Unpaid, Declined, Paid, RefundFailed or Refunded. It sits beside the order status. See [Payment](/services/cashier/payment).

### Persistent subscription
A KurrentDB subscription whose position the server remembers, shared by a named **group** of readers. Each outbox relay
reads through one: `cashier-outbox-relay`, `admin-outbox-relay` and `barista-outbox-relay`.
[KurrentDB: persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html). See
[The outbox](/concepts/outbox).

### Pickup board
The web UI's `/pickup` page. It lists every ready order by customer name and lets the cashier hand each one over. See
[Pickup](/services/cashier/pickup).

### Polling
Asking a server for fresh data on a timer. The Cashier Orders list and the Pickup board poll every 3 seconds.
[Wikipedia](https://en.wikipedia.org/wiki/Polling_(computer_science)). See [Live updates](/concepts/real-time).

### Prefetch
How many unacknowledged messages RabbitMQ hands one consumer at a time. NCafe sets it to 1, so a busy consumer does not
hoard messages. [RabbitMQ](https://www.rabbitmq.com/docs/consumer-prefetch). See [Messaging with RabbitMQ](/concepts/messaging).

### Problem details
A standard JSON shape for HTTP errors, defined in RFC 9457, with `type`, `title`, `status` and `detail`. NCafe uses the type
`/problems/version-conflict` for version conflicts. [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457). See
[HTTP APIs](/concepts/http-apis).

### Product catalog
Cashier's own copy of Admin's products, kept from product messages in the Redis hash `cashier:product`. See
[Product catalog](/services/cashier/catalog).

### Product revision
The version of a product in Admin's stream, carried in every product message. Cashier keeps the highest one it has
seen. See [Product catalog](/services/cashier/catalog).

### Projection
Background code that reads events and keeps a read model up to date. Each worker runs one.
[Microsoft Learn: materialized view](https://learn.microsoft.com/azure/architecture/patterns/materialized-view). See
[Projections and read models](/concepts/projections).

### Publisher confirms
RabbitMQ telling the publisher "I have safely received your message". NCafe's relay acknowledges an event only after
this confirm. [RabbitMQ](https://www.rabbitmq.com/docs/confirms). See [The outbox](/concepts/outbox).

## Q

### Query
A request for data that changes nothing, such as `GET /orders`. A **query handler** reads a read model in Redis.
[Martin Fowler: CQRS](https://martinfowler.com/bliki/CQRS.html). See [CQRS](/concepts/cqrs).

### Queue
A RabbitMQ list of messages waiting for a consumer. NCafe's queues are named `{QueuePrefix}.{exchange}.{routingKey}`,
for example `barista-service.cashier.order_placed_message`. [RabbitMQ: queues](https://www.rabbitmq.com/docs/queues).
See [Messaging with RabbitMQ](/concepts/messaging).

### Quorum queue
A durable RabbitMQ queue type built for data safety, with its own limit on how often a message can be redelivered. All
NCafe queues are quorum queues. [RabbitMQ](https://www.rabbitmq.com/docs/quorum-queues). See [Messaging with RabbitMQ](/concepts/messaging).

## R

### RabbitMQ
The message broker NCafe uses. [rabbitmq.com](https://www.rabbitmq.com/). See [Messaging with RabbitMQ](/concepts/messaging).

### React
A JavaScript library for building user interfaces from components. NCafe's web UI is written in React.
[react.dev](https://react.dev/). See [Web UI](/services/web-ui/).

### Read model
Data prepared for reading, in the shape a screen needs, such as the list of open Barista tickets. NCafe keeps read
models in Redis hashes. [Microsoft Learn: materialized view](https://learn.microsoft.com/azure/architecture/patterns/materialized-view).
See [Projections and read models](/concepts/projections).

### Ready for pickup
A Cashier order that is Completed and Paid, waiting for its customer. See [Pickup](/services/cashier/pickup).

### Redelivery
The broker sending a message again because it was not acknowledged, for example after a crash. Handlers must be
idempotent to cope. [RabbitMQ: acknowledgements](https://www.rabbitmq.com/docs/confirms). See
[Duplicates and idempotency](/concepts/idempotency).

### Redis
A fast in-memory database that saves to disk. NCafe uses it for read models, checkpoints and the SignalR backplane.
[redis.io](https://redis.io/). See [Projections and read models](/concepts/projections).

### Refund
Giving back the amount paid on a canceled order through the payment gateway. **Refund failed** means the gateway said no
(Retry refund tries again). **Refund due** means the order is canceled and still Paid because the refund answer was
never stored. See [Cancel and refund](/services/cashier/cancel-and-refund).

### Remake
Making a Completed or Handed-over order again at no charge. The cashier asks for it, the order goes back to Placed, and
the payment does not change. See [Remake](/services/cashier/remake).

### Remake number
0 for the original preparation and n for the nth remake. Cashier assigns it, and every Barista progress message carries
it, so a late message about an older drink is ignored. See [Remake](/services/cashier/remake).

### Replica
One of several running copies of the same service. Barista runs two. See [Two Barista instances](/services/barista/replicas).

### Reverse proxy
A server that receives requests and forwards them to other servers. NCafe's gateway is one.
[Wikipedia](https://en.wikipedia.org/wiki/Reverse_proxy). See [Gateway](/services/gateway).

### Routing key
A label on a RabbitMQ message that the exchange uses to pick queues. NCafe uses the message type name in snake_case,
such as `order_placed_message`. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-four-dotnet). See
[Messaging with RabbitMQ](/concepts/messaging).

## S

### Service discovery
Finding another service's address by name instead of hard-coding it. Aspire supplies the addresses, and the gateway
looks them up. With no address set, it asks DNS for the name, as under Berthy. [Microsoft Learn](https://learn.microsoft.com/dotnet/core/extensions/service-discovery). See
[Gateway](/services/gateway).

### SignalR
An ASP.NET Core library for pushing live updates from server to browser. Barista uses it to show new orders at once.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/introduction). See [Live updates](/concepts/real-time).

### Single-page application
A website that loads once and then redraws parts of the page in the browser instead of loading new pages.
[MDN](https://developer.mozilla.org/docs/Glossary/SPA). See [Web UI](/services/web-ui/).

### Span
One timed step inside a trace, such as "Cashier handled POST /orders/place" or "the relay published OrderPlaced".
[OpenTelemetry: spans](https://opentelemetry.io/docs/concepts/signals/traces/#spans). See
[Observability](/concepts/observability).

### Stale message
A message about an older state than the one the receiver holds, such as a progress message for remake 0 after remake 1
was requested. The receiver acknowledges it and changes nothing. See [Duplicates and idempotency](/concepts/idempotency).

### Stream
The ordered list of events for one thing, such as `order-{id}` for one Cashier order.
[Microsoft Learn: event sourcing](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). See
[Event sourcing](/concepts/event-sourcing).

### Subscription group
The name under which KurrentDB remembers how far a reader of a persistent subscription got, such as
`cashier-outbox-relay`. See [Persistent subscription](#persistent-subscription).

### Swagger
A web page that lists an API's endpoints and lets you call them from the browser, generated from an
[OpenAPI](https://www.openapis.org/) description. Each NCafe API shows it at `/swagger` in Development. See
[Try it out](/run/try-it).

### System projection
A projection that comes with KurrentDB. One of them builds the `$ce-` category streams NCafe's workers read, so it must
be running. Docker Compose turns it on with `KURRENTDB_START_STANDARD_PROJECTIONS=true`.
[KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html). See
[Event sourcing](/concepts/event-sourcing).

## T

### Testcontainers
A library that starts real databases in Docker containers for a test and removes them after. NCafe's infrastructure
tests use it for KurrentDB, RabbitMQ and Redis. [dotnet.testcontainers.org](https://dotnet.testcontainers.org/). See
[Run the checks](/contributing/checks).

### Ticket
Barista's view of an open order: customer, items, remake number, version and whether it was started. See
[Barista](/services/barista/).

### TLS
Transport Layer Security, the encryption behind `https://`. NCafe's development KurrentDB runs without it, which is why
its connection strings end in `tls=false`. [Wikipedia](https://en.wikipedia.org/wiki/Transport_Layer_Security). See
[Ports and URLs](/reference/ports#development-logins).

### Tombstone
A record that something was deleted, kept so a late message cannot bring it back. Cashier keeps a tombstone for each
deleted product. [Wikipedia](https://en.wikipedia.org/wiki/Tombstone_(data_store)). See
[Product catalog](/services/cashier/catalog).

### Topic exchange
A RabbitMQ exchange that copies a message into every queue whose binding matches the message's routing key. All of
NCafe's exchanges are topic exchanges, and each binding uses one exact routing key.
[RabbitMQ: topics tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet). See
[Messages between services](/reference/messages#naming-rules).

### Trace
The record of one request as it moves through several services, made of spans on one timeline.
[OpenTelemetry](https://opentelemetry.io/docs/concepts/signals/traces/). See [Observability](/concepts/observability).

### Transient and permanent failures
A transient failure might work if tried again, such as a timeout. A permanent one never will, such as a message that
cannot be read. NCafe's consumer retries transient failures and dead-letters permanent ones at once.
[Microsoft Learn: transient faults](https://learn.microsoft.com/azure/architecture/best-practices/transient-faults). See
[Messaging with RabbitMQ](/concepts/messaging).

## U

### Unresolved charge
A charge request with no stored answer yet. The next Take payment or Cancel asks the gateway again with the same key
and token. See [Payment](/services/cashier/payment).

## V

### Version
The position of an aggregate's last event in its stream, starting at 0 for the first event. Screens send it back with
every change. See [Versions and conflicts](/concepts/concurrency).

### Version conflict
The 409 answer when the version a screen sent no longer matches the stored one. Its problem type is
`/problems/version-conflict`, and the screen reloads. [MDN: 409 Conflict](https://developer.mozilla.org/docs/Web/HTTP/Status/409).
See [Versions and conflicts](/concepts/concurrency).

### Vite
The tool that serves the web UI during development and bundles it for production. [vite.dev](https://vite.dev/guide/).
See [Web UI](/services/web-ui/).

## W

### WebSocket
A connection between browser and server that stays open, so either side can send at any time.
[MDN](https://developer.mozilla.org/docs/Web/API/WebSockets_API). See [Live updates](/concepts/real-time).

### Worker
The background program that runs one service's projection and outbox relay. NCafe has three, `admin-worker`,
`cashier-worker` and `barista-worker`. [Microsoft Learn: worker services](https://learn.microsoft.com/dotnet/core/extensions/workers).
See [Workers](/services/workers).

### Write-off
Throwing away a drink that was made for an order that was then canceled. Barista keeps the cancel even when it arrives
after the drink is complete. See [Cancel and refund](/services/cashier/cancel-and-refund).

## Y

### YARP
Yet Another Reverse Proxy, Microsoft's library for building gateways in .NET. NCafe's gateway is built with it.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview). See
[Gateway](/services/gateway).
