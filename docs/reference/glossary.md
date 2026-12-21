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

### Audit trail
A record of who changed what and when. NCafe's events already record every change and when it happened, and nothing
edits them. Without login, they cannot say who made the change. [Wikipedia](https://en.wikipedia.org/wiki/Audit_trail).
See [Security in a real system](/beyond/security#an-audit-trail-for-free).

## B

### Backoff
Waiting a little longer after each failed try before trying again, often doubling the wait each time (exponential
backoff). The outbox relay waits 1, 2, 4, 8 and 16 seconds, then 30 seconds. Retries between services usually add
[jitter](#jitter) to the wait. [Wikipedia](https://en.wikipedia.org/wiki/Exponential_backoff). See
[The outbox](/concepts/outbox) and [Calling another service directly](/beyond/calling-services).

### Backplane
A shared channel that lets several copies of a SignalR server send live updates to each other's clients. NCafe uses
Redis as the backplane for its two Barista copies. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane).
See [Two Barista instances](/services/barista/replicas).

### Backpressure
A signal that flows from a slow consumer back to the producer feeding it, saying "slow down". RabbitMQ does it with
alarms and flow control, which block publishers. In NCafe it reaches only the outbox relays, so the cashier keeps
placing orders. [RabbitMQ: flow control](https://www.rabbitmq.com/docs/flow-control). See
[Load and backpressure](/beyond/load).

### Binding
A RabbitMQ rule that connects a queue to an exchange for a routing key. Messages published to the exchange with that
key are copied into the queue. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-four-dotnet). See
[Messaging with RabbitMQ](/concepts/messaging).

### Bounded context
The part of a business one service is responsible for, inside which each word has one exact meaning. Cashier's "order"
and Barista's "order" are different things. [Martin Fowler](https://martinfowler.com/bliki/BoundedContext.html). See
[Microservices](/concepts/microservices).

### Bulkhead
Giving each dependency its own limited pool of connections or concurrent calls, like the watertight compartments in a
ship. If one dependency hangs, it uses up only its own pool, and other requests keep working.
[Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/bulkhead). See
[Calling another service directly](/beyond/calling-services).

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

### Cascading failure
A failure that spreads from one service to the ones that call it. A hung dependency holds every request that waits on
it, the caller runs out of connections or threads, and then its own callers wait too.
[Google SRE book: addressing cascading failures](https://sre.google/sre-book/addressing-cascading-failures/). See
[Calling another service directly](/beyond/calling-services).

### Category stream
A KurrentDB stream that links every event from all streams of one kind, named `$ce-` plus the kind. `$ce-order` holds
the events of every `order-{id}` stream. A [system projection](#system-projection) builds it. Projections and outbox
relays read category streams.
[KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html). See
[Event sourcing](/concepts/event-sourcing).

### Change data capture
Reading every change a database makes from its own log and turning each one into a message. Tools such as Debezium do
this, which makes them a ready-made outbox relay. NCafe does not need one, because its relay subscribes to the events
themselves. Often shortened to CDC. [Wikipedia](https://en.wikipedia.org/wiki/Change_data_capture). See
[Queues and logs](/beyond/log-brokers).

### Charge request
The `OrderChargeRequested` event Cashier stores before it asks the payment gateway to charge a card. If the answer is
lost, the stored request lets Cashier ask again with the same key. See [Payment](/services/cashier/payment).

### Checkpoint
A projection's bookmark. It is the position of the last event the projection applied, so after a restart it carries on
from there. NCafe stores it in Redis next to the read models, in a `$checkpoint` field, and writes both together. See
[Projections and read models](/concepts/projections).

### Choreography
A way to run a saga with no one in charge. Each service listens for messages, does its own part and announces what
happened. NCafe's order works this way: there is no order coordinator anywhere in the code.
[Microsoft Learn: saga pattern](https://learn.microsoft.com/azure/architecture/patterns/saga). See
[Sagas](/concepts/sagas#choreography-and-orchestration).

### Circuit breaker
A guard around calls to a dependency that stops calling it for a while after too many failures. While the breaker is
open, calls fail at once. After a break, one trial call decides whether it closes again.
[Martin Fowler](https://martinfowler.com/bliki/CircuitBreaker.html). See
[Calling another service directly](/beyond/calling-services).

### Clean Architecture
A way to arrange code in layers so that business rules depend on nothing technical, and technical code depends on the
business rules. [Microsoft Learn](https://learn.microsoft.com/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures#clean-architecture).
See [Clean Architecture](/concepts/clean-architecture).

### Cloudflare Access
A Cloudflare service that asks for a login before a visitor reaches a hostname. A policy lists who may enter, for
example by email address, and Cloudflare emails them a one-time code. Kedgr puts it in front of NCafe's dashboard and
the data stores' web pages. [Cloudflare docs](https://developers.cloudflare.com/cloudflare-one/access-controls/policies/).
See [Deploy with Kedgr](/run/kedgr).

### Cloudflare Tunnel
A connection that a program on your server, `cloudflared`, opens out to Cloudflare. Visitors reach your site through
Cloudflare and the tunnel, so the server opens no public port. Kedgr runs NCafe's.
[Cloudflare docs](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/). See
[Deploy with Kedgr](/run/kedgr).

### Command
A request to change something, such as `PlaceOrder` or `StartOrder`. A **command handler** loads the aggregate, asks it
to act, and saves the new events. [Martin Fowler: CQRS](https://martinfowler.com/bliki/CQRS.html). See
[CQRS](/concepts/cqrs).

### Compensation
Undoing the effect of an earlier step with a new step, instead of rolling it back. A refund compensates a charge. A
[saga](#saga) compensates this way, because its earlier steps are already committed.
[Microsoft Learn: compensating transaction](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction).
See [Cancel and refund](/services/cashier/cancel-and-refund) and [Sagas](/concepts/sagas).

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

### Crypto-shredding
Encrypting each person's data with a key of their own, kept in a separate store. To erase the person, you delete the
key, and every copy of the encrypted data becomes unreadable without touching the event log. NCafe does not encrypt the
customer's name. [Wikipedia](https://en.wikipedia.org/wiki/Crypto-shredding). See
[Personal data in an event log](/beyond/personal-data).

### CVE
Common Vulnerabilities and Exposures: the public list of known security holes in software. Each entry has a number,
such as `CVE-2024-3094`, and says which versions it affects. [CVE Program](https://www.cve.org/). See
[Security in a real system](/beyond/security#scan-the-running-images-every-day).

## D

### Dashboard
The Aspire dashboard, a web page that lists every running piece of NCafe with its address, logs, traces and metrics.
The AppHost prints its link when it starts. Kedgr runs the same dashboard on its own on the server.
[Aspire: dashboard overview](https://aspire.dev/dashboard/overview/). See [Run with Aspire](/run/aspire) and
[Deploy with Kedgr](/run/kedgr).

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

### Distributed monolith
A system split into services that still cannot change or run apart, for example because they deploy together, call
each other in chains or share tables. It has the costs of microservices without the freedom.
[Microsoft Learn: identify microservice boundaries](https://learn.microsoft.com/azure/architecture/microservices/model/microservice-boundaries).
See [Where to split services](/beyond/boundaries).

### Docker Compose
A tool that starts several containers from one YAML file. NCafe has `infrastructure-compose.yaml` and
`services-compose.yaml`. [Docker docs](https://docs.docker.com/compose/). See [Run with Docker Compose](/run/docker).

### Docker Swarm
Docker's mode for running **services**: a service keeps a number of copies of one container running, and replaces them
one by one when its image changes. Kedgr runs NCafe's APIs, workers, gateway and web UI as Swarm services.
[Docker docs](https://docs.docker.com/engine/swarm/). See [Deploy with Kedgr](/run/kedgr).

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

### Event-carried state transfer
Putting the data the receiver needs into the message, so it keeps its own copy and never calls back. Cashier's menu is
built this way from Admin's product messages. The copy is only eventually consistent.
[Martin Fowler: what do you mean by "event-driven"?](https://martinfowler.com/articles/201701-event-driven.html). See
[Messaging with RabbitMQ](/concepts/messaging#what-a-message-carries).

### Event sourcing
Storing the full list of events as the record of truth, and rebuilding the current state by replaying them.
[Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). See
[Event sourcing](/concepts/event-sourcing).

### Event store
A database built to store streams of events. NCafe uses [KurrentDB](#kurrentdb).

### Eventual consistency
A read model or copy may lag a moment behind the latest write, but if writes stop, every copy reaches the same state.
In NCafe everything outside one stream works this way, and the screens are written to cope with the lag.
[Wikipedia](https://en.wikipedia.org/wiki/Eventual_consistency). See [Eventual consistency](/concepts/consistency) and
[Projections and read models](/concepts/projections).

### Exchange
The RabbitMQ object a service publishes to. It routes each message to the queues bound to it. NCafe has one topic
exchange per publishing service: `admin`, `cashier` and `barista`. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet).
See [Messaging with RabbitMQ](/concepts/messaging).

### Expand and contract
Changing a shared shape in three deploys while the old and new versions both run. First add the new form next to the
old one, then move every reader to it, then remove the old form. Also called parallel change.
[Martin Fowler: parallel change](https://martinfowler.com/bliki/ParallelChange.html). See
[Deploying without downtime](/beyond/deploying#expand-and-contract).

## F

### Fake payment gateway
Cashier's built-in pretend card processor. It approves every card except the test tokens `tok_decline` (declined) and
`tok_refund_fail` (approved, but its first refund fails). No money moves. See [Payment](/services/cashier/payment).

### Fallback
What a caller does when a call fails anyway, such as showing a cached value. A payment has no honest fallback answer,
so NCafe's fallback is a different path: **Pay later** in the payment dialog.
[Polly: fallback](https://www.pollydocs.org/strategies/fallback.html). See
[Calling another service directly](/beyond/calling-services).

### Feature flag
A setting that turns a piece of code on or off while the program runs. It lets you deploy new code switched off and
release it later, or turn it off without a new deploy. NCafe has none.
[Martin Fowler: feature toggles](https://martinfowler.com/articles/feature-toggles.html). See
[Deploying without downtime](/beyond/deploying#feature-flags).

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
and `/alive` in Development. Container health checks under Kedgr call `/healthz`. A [liveness check](#liveness-check)
and a [readiness check](#readiness-check) ask different questions. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks).
See [Run with Aspire](/run/aspire) and [What to watch in production](/beyond/monitoring#liveness-readiness-and-startup).

### High availability
Keeping a system running while one server fails, with no restore. Each store runs on several servers, usually three,
and accepts a write only when a majority has it. It is not a backup: a bug that deletes data deletes it on every copy.
NCafe runs every store as a single server. [Wikipedia](https://en.wikipedia.org/wiki/High_availability). See
[Backups and high availability](/beyond/backup#high-availability).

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

### Jitter
A random amount added to each wait between retries. Without it, many clients that failed at the same moment all retry
at the same moment, again and again.
[Amazon Builders' Library: timeouts, retries and backoff with jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/).
See [Calling another service directly](/beyond/calling-services).

### JSON
A text format for data, with names and values in curly braces, such as `{ "orderId": "...", "version": 3 }`. NCafe's
HTTP bodies, messages, events and read models are all JSON. [Wikipedia](https://en.wikipedia.org/wiki/JSON). See
[HTTP APIs](/concepts/http-apis).

## K

### Kedgr
A tool that deploys apps to your own Linux servers: image apps as Docker Swarm services and data stores as Docker Compose
apps, described in a manifest in the repository. NCafe's manifests are in `.kedgr/`. A
package, `Kedgr.Aspire.Hosting`, can write the manifest from an Aspire AppHost. [Kedgr](https://kedgr.com/). See
[Deploy with Kedgr](/run/kedgr).

### KurrentDB
The event store NCafe uses. It used to be called EventStoreDB, which is why the code still says `EventStore` in type
names and settings. [kurrent.io](https://www.kurrent.io/). See [Event sourcing](/concepts/event-sourcing).

## L

### Launch profile
A named way to start a .NET project, kept in its `Properties/launchSettings.json`. It sets the address and environment
variables that `dotnet run` uses, such as `http://localhost:5020` for the Cashier API.
[Microsoft Learn: environments and launchSettings.json](https://learn.microsoft.com/aspnet/core/fundamentals/environments).
See [Run the pieces yourself](/run/standalone).

### Least privilege
Giving each user or service only the rights its job needs. Today every NCafe service logs in to RabbitMQ and Redis as
the same user, and KurrentDB has no users. With one limited user per service, the stores would enforce the integration
rule. [Wikipedia](https://en.wikipedia.org/wiki/Principle_of_least_privilege). See
[Security in a real system](/beyond/security).

### Ledger
On the Barista page, what this screen learned itself, such as announced tickets, starts, completions, cancels and
refused writes. It is kept beside the last fetched list so a lagging GET cannot undo it. See
[How the Barista board stays right](/services/web-ui/barista-board).

### Little's law
In a steady system, the average number of items waiting equals the rate they arrive times the average time each one
waits. Turned around, it gives the wait: the backlog divided by how fast it is worked off.
[Wikipedia](https://en.wikipedia.org/wiki/Little%27s_law). See [Load and backpressure](/beyond/load).

### Liveness check
A health check that answers whether a program is still working. If the answer is no, the platform kills the program
and starts a new one, so the check should look only at the program itself, never at its stores. NCafe's `/alive` is
one. [Kubernetes: liveness, readiness and startup probes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/).
See [What to watch in production](/beyond/monitoring#liveness-readiness-and-startup).

### Load shedding
Refusing some work on purpose when the whole system is overloaded, so the rest still gets served. The service answers
at once with 503, often with a `Retry-After` header. Good shedding drops the least important work first.
[Google SRE book: handling overload](https://sre.google/sre-book/handling-overload/). See
[Load and backpressure](/beyond/load).

### Log broker
A message broker that appends each message to a log and keeps it after it is read. Each reader keeps its own
[offset](#offset), so a new reader can start from the beginning and replay the history. Apache Kafka and RabbitMQ
Streams work this way. NCafe uses queues instead. [Apache Kafka: introduction](https://kafka.apache.org/intro). See
[Queues and logs](/beyond/log-brokers).

### Log compaction
A way to keep a log small by keeping at least the last message for each key and dropping older ones. A compacted topic
keyed by product id holds the latest version of every product. A message with a key and an empty value is a
[tombstone](#tombstone) that deletes the key.
[Confluent: log compaction](https://docs.confluent.io/kafka/design/log_compaction.html). See
[Queues and logs](/beyond/log-brokers#retention-and-compaction).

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

### Modular monolith
One program, deployed as one unit, whose code is split into modules along business lines. Each module owns its data,
and the others reach it only through its public interface or its events. A module can be lifted out into a service
later. [Martin Fowler: MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html). See
[Where to split services](/beyond/boundaries#start-with-a-modular-monolith).

### Monolith
A system built as one program with one database. [Wikipedia](https://en.wikipedia.org/wiki/Monolithic_application). See
[Microservices](/concepts/microservices) and [Where to split services](/beyond/boundaries).

## O

### Observability
Being able to tell what a running system is doing from the logs, metrics and traces it reports.
[OpenTelemetry: observability primer](https://opentelemetry.io/docs/concepts/observability-primer/). See
[Observability](/concepts/observability).

### Offset
A reader's position in a log, like a bookmark. Reading does not remove anything, so a reader can move its offset back
and read old messages again. The checkpoints of NCafe's projections play the same role in KurrentDB.
[RabbitMQ: streams](https://www.rabbitmq.com/docs/streams). See [Queues and logs](/beyond/log-brokers).

### OpenID Connect
A standard login protocol built on OAuth 2.0. An identity provider checks the person's password and gives the app a
signed access token that says who they are and which roles they have. NCafe has no login, and this is the usual way to
add one. [OpenID Foundation: how OpenID Connect works](https://openid.net/developers/how-connect-works/). See
[Security in a real system](/beyond/security).

### OpenTelemetry
An open standard and set of libraries for logs, metrics and traces. NCafe's services report through it, and the Aspire
dashboard shows the result. [opentelemetry.io](https://opentelemetry.io/docs/what-is-opentelemetry/). See
[Observability](/concepts/observability).

### OpenTelemetry Collector
A program that receives telemetry over OTLP and passes it on. When Kedgr deploys NCafe, one carries Kedgr's own
telemetry to the Aspire dashboard, which Kedgr's agent cannot reach by itself.
[OpenTelemetry: Collector](https://opentelemetry.io/docs/collector/). See [Deploy with Kedgr](/run/kedgr).

### Optimistic concurrency
Letting anyone try to write, and rejecting a write if the data changed since the writer read it. NCafe compares versions
and answers 409 Conflict. [Wikipedia](https://en.wikipedia.org/wiki/Optimistic_concurrency_control). See
[Versions and conflicts](/concepts/concurrency).

### Orchestration
A way to run a saga where one component, the orchestrator, knows the whole flow. It sends each service a command, waits
for the answer and decides the next step. NCafe does not use it.
[microservices.io: saga](https://microservices.io/patterns/data/saga.html). See
[Sagas](/concepts/sagas#choreography-and-orchestration).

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
Kedgr, each NCafe program sends OTLP to the dashboard at the address in `OTEL_EXPORTER_OTLP_ENDPOINT`.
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

### Process manager
A component that keeps the state of each running process, receives every message about it, and decides the next step
from that state. An orchestrator is usually built as one. Some frameworks, such as NServiceBus, call such a class a
saga. [Enterprise Integration Patterns](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html).
See [Sagas](/concepts/sagas#choreography-and-orchestration).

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

### Projection lag
How far a read model is behind its events. In NCafe it is the last event number of the category stream minus the
projection's checkpoint. A short lag is normal. Lag that only grows means a projection is stuck. See
[What to watch in production](/beyond/monitoring).

### Published language
A shared, documented format that services use to talk to each other, a term from domain-driven design. NCafe's
integration messages are one. Each service maps its private events to them, so it can change its events freely.
[Domain Language: DDD reference](https://www.domainlanguage.com/ddd/reference/). See
[Messaging with RabbitMQ](/concepts/messaging#what-a-message-carries).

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

### Rate limiting
Capping how many requests a client may make in a period of time. ASP.NET Core and YARP both have rate limiters.
ASP.NET Core answers a rejected request with 503 unless you set it to 429 Too Many Requests. NCafe has no rate limit.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/performance/rate-limit). See
[Load and backpressure](/beyond/load).

### React
A JavaScript library for building user interfaces from components. NCafe's web UI is written in React.
[react.dev](https://react.dev/). See [Web UI](/services/web-ui/).

### Read model
Data prepared for reading, in the shape a screen needs, such as the list of open Barista tickets. NCafe keeps read
models in Redis hashes. [Microsoft Learn: materialized view](https://learn.microsoft.com/azure/architecture/patterns/materialized-view).
See [Projections and read models](/concepts/projections).

### Read-your-writes
The guarantee that after you write, your own reads never show the state before your write. NCafe's read models do not
give it, so each screen keeps the answer to its own change until the read model reaches that version.
[Jepsen](https://jepsen.io/consistency/models/read-your-writes). See
[Eventual consistency](/concepts/consistency#read-your-own-writes).

### Readiness check
A health check that answers whether a program can take work right now. If the answer is no, the platform sends it no
traffic but does not restart it, so the check may look at the program's stores. NCafe's `/health` behaves like one.
[Kubernetes: liveness, readiness and startup probes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/).
See [What to watch in production](/beyond/monitoring#liveness-readiness-and-startup).

### Ready for pickup
A Cashier order that is Completed and Paid, waiting for its customer. See [Pickup](/services/cashier/pickup).

### Reconciliation
Regularly comparing your own records with an outside system's, such as a payment provider's list of charges and
refunds, and fixing each difference. It catches records that are wrong, which no timeout can see. NCafe has none.
[Stripe: payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation). See
[Processes that never finish](/beyond/deadlines#reconciliation) and [Backups and high availability](/beyond/backup).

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

### Retry budget
A cap on retries as a share of all requests, such as 10 percent. When the budget runs out, a call fails at once instead
of retrying, which stops a [retry storm](#retry-storm).
[Google SRE book: handling overload](https://sre.google/sre-book/handling-overload/). See
[Calling another service directly](/beyond/calling-services).

### Retry storm
Retries that multiply across layers at the moment a service struggles. If three layers each try a failing call 3 times,
one click becomes 27 calls, which can keep the service down.
[Microsoft Learn: Retry Storm antipattern](https://learn.microsoft.com/azure/architecture/antipatterns/retry-storm/).
See [Calling another service directly](/beyond/calling-services).

### Reverse proxy
A server that receives requests and forwards them to other servers. NCafe's gateway is one.
[Wikipedia](https://en.wikipedia.org/wiki/Reverse_proxy). See [Gateway](/services/gateway).

### Rolling deploy
Replacing a service's copies one at a time: start a new copy, wait until it is healthy, send it traffic, then stop an
old copy. Old and new versions run side by side meanwhile. Kedgr deploys NCafe's services this way.
[Docker docs: rolling updates](https://docs.docker.com/engine/swarm/swarm-tutorial/rolling-update/). See
[Deploying without downtime](/beyond/deploying).

### Routing key
A label on a RabbitMQ message that the exchange uses to pick queues. NCafe uses the message type name in snake_case,
such as `order_placed_message`. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-four-dotnet). See
[Messaging with RabbitMQ](/concepts/messaging).

### RPO and RTO
Two numbers for a backup plan. The recovery point objective (RPO) is how much recent data you can afford to lose,
measured in time. The recovery time objective (RTO) is how long you can afford to be down while you restore.
[Wikipedia: disaster recovery](https://en.wikipedia.org/wiki/Disaster_recovery). See
[Backups and high availability](/beyond/backup#rpo-and-rto).

## S

### Saga
A business process made of local transactions, one per service, each one triggering the next, usually with a message.
It cannot roll back steps that are already committed, so it runs compensating actions instead. NCafe's order is a saga
across Cashier and Barista. [Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/saga). See
[Sagas](/concepts/sagas).

### Scavenge
A KurrentDB operation that removes deleted and expired events from the database files. Until it runs, those events are
still on disk and readable through `$all`. You start it yourself, on each node of a cluster.
[KurrentDB: scavenging](https://docs.kurrent.io/server/v26.0/operations/scavenge.html). See
[Personal data in an event log](/beyond/personal-data).

### Scheduled message
A message the broker holds back and delivers at a set time, such as "at 10:30, check order 42". Its handler acts only
if the process is still waiting. Also called a delayed message. RabbitMQ 4.4's quorum queues support it, but NCafe does
not use it. [Particular: saga timeouts](https://docs.particular.net/nservicebus/sagas/timeouts). See
[Processes that never finish](/beyond/deadlines#scheduled-messages).

### Service discovery
Finding another service's address by name instead of hard-coding it. Aspire supplies the addresses, and the gateway
looks them up. With no address set, it asks DNS for the name, as under Kedgr. [Microsoft Learn](https://learn.microsoft.com/dotnet/core/extensions/service-discovery). See
[Gateway](/services/gateway).

### SignalR
An ASP.NET Core library for pushing live updates from server to browser. Barista uses it to show new orders at once.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/introduction). See [Live updates](/concepts/real-time).

### Single active consumer
A RabbitMQ queue setting, `x-single-active-consumer`, that delivers to one consumer at a time. If that consumer goes
away, another takes over. Messages keep their order, but the queue loses its parallel work.
[RabbitMQ: consumers](https://www.rabbitmq.com/docs/consumers#single-active-consumer). See
[Messaging with RabbitMQ](/concepts/messaging#messages-can-arrive-out-of-order).

### Single-page application
A website that loads once and then redraws parts of the page in the browser instead of loading new pages.
[MDN](https://developer.mozilla.org/docs/Glossary/SPA). See [Web UI](/services/web-ui/).

### SLO
Short for service level objective. It turns a symptom into a target, such as "99% of orders reach the Barista board
within 5 seconds". The team alerts when the target is at risk, not on every slow order.
[Google SRE book](https://sre.google/sre-book/service-level-objectives/). See
[What to watch in production](/beyond/monitoring).

### Snapshot
An aggregate's state saved after a known version, so a load replays only the events after it. The events stay the
record of truth. NCafe keeps no snapshots, because its streams are short.
[Kurrent: snapshots in event sourcing](https://kurrentdb.kurrent.io/blog/snapshots-in-event-sourcing). See
[Event sourcing](/concepts/event-sourcing#long-streams-and-snapshots).

### Span
One timed step inside a trace, such as "Cashier handled POST /orders/place" or "the relay published OrderPlaced".
[OpenTelemetry: spans](https://opentelemetry.io/docs/concepts/signals/traces/#spans). See
[Observability](/concepts/observability).

### Stale message
A message about an older state than the one the receiver holds, such as a progress message for remake 0 after remake 1
was requested. The receiver acknowledges it and changes nothing. See [Duplicates and idempotency](/concepts/idempotency).

### Strangler fig
Replacing an old system a piece at a time. A router sends some routes to a new service and the rest to the old system,
until nothing calls the old code. NCafe's gateway already routes by path, so it could do the routing part.
[Martin Fowler](https://martinfowler.com/bliki/StranglerFigApplication.html). See
[Where to split services](/beyond/boundaries#move-out-with-a-strangler-fig).

### Stream
The ordered list of events for one thing, such as `order-{id}` for one Cashier order.
[Microsoft Learn: event sourcing](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). See
[Event sourcing](/concepts/event-sourcing).

### Strong consistency
Every read after a write sees that write. In NCafe, each aggregate is strongly consistent, because a command always
loads its whole stream from KurrentDB. Everything outside one stream is only
[eventually consistent](#eventual-consistency). [Wikipedia](https://en.wikipedia.org/wiki/Strong_consistency). See
[Eventual consistency](/concepts/consistency).

### Subscription group
The name under which KurrentDB remembers how far a reader of a persistent subscription got, such as
`cashier-outbox-relay`. See [Persistent subscription](#persistent-subscription).

### Swagger
A web page that lists an API's endpoints and lets you call them from the browser, generated from an
[OpenAPI](https://www.openapis.org/) description. Each NCafe API shows it at `/swagger` in Development. See
[Try it out](/run/try-it).

### Sweeper
A background job that wakes up on a timer, finds work that is overdue and sends a command for each item, such as a
cancel for orders unpaid for 30 minutes. The command must check the aggregate, not trust the read model the sweeper
searched. NCafe has none.
[Microsoft Learn: Scheduler Agent Supervisor](https://learn.microsoft.com/azure/architecture/patterns/scheduler-agent-supervisor).
See [Processes that never finish](/beyond/deadlines#sweeper-jobs).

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

### Timeout
The longest a caller will wait for an answer before it gives up. Every call across a network needs one, and each
layer's timeout should be shorter than its caller's. Between the browser and the APIs, the only one NCafe has is YARP's
default of 100 seconds in the gateway. [Wikipedia](https://en.wikipedia.org/wiki/Timeout_(computing)). See
[Calling another service directly](/beyond/calling-services).

### TLS
Transport Layer Security, the encryption behind `https://`. NCafe's development KurrentDB runs without it, which is why
its connection strings end in `tls=false`. [Wikipedia](https://en.wikipedia.org/wiki/Transport_Layer_Security). See
[Ports and URLs](/reference/ports#development-logins).

### Tolerant reader
A reader that takes only the fields it needs, ignores fields it does not know, and gives a missing field a sensible
meaning. NCafe's System.Text.Json readers work this way by default. Where a default could be wrong, NCafe marks the
field `[JsonRequired]`. [Martin Fowler](https://martinfowler.com/bliki/TolerantReader.html). See
[Changing events and messages](/beyond/changing-events).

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

### Two-phase commit (2PC)
A protocol that makes several databases commit one change together. A coordinator first asks each one to prepare and
hold its locks, then tells them all to commit or roll back. Everyone waits in between, and a crashed coordinator blocks
the rest, so services avoid it. [Wikipedia](https://en.wikipedia.org/wiki/Two-phase_commit_protocol). See
[Sagas](/concepts/sagas#two-phase-commit).

## U

### Unresolved charge
A charge request with no stored answer yet. The next Take payment or Cancel asks the gateway again with the same key
and token. See [Payment](/services/cashier/payment).

### Upcasting
Turning an old event into the current shape while it is read, before other code sees it. The stored JSON stays as it
was. NCafe has no upcasters, and it wipes the data when an event's shape changes.
[Greg Young: Versioning in an Event Sourced System](https://leanpub.com/esversioning). See
[Changing events and messages](/beyond/changing-events#upcasting).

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

### Vulnerability scan
A check of a container image against the list of known security holes, the [CVE](#cve) list. A scan from last week
can miss a hole published since, so Kedgr can scan NCafe's running images every night with Trivy.
[Trivy](https://trivy.dev/). See [Security in a real system](/beyond/security#scan-the-running-images-every-day).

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
