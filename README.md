# <img src="images/logo.svg?raw=true" alt="Logo" width="28" /> NCafe

Minimal .NET microservices implementation in the context of a cafe.

Heavily inspired on the [microcafe](https://github.com/rbanks54/microcafe) project by [Richard Banks](https://github.com/rbanks54).

More information about the application domain, please check the links below:

https://www.slideshare.net/rbanks54/architecting-microservices-in-net
https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html

### How an order flows

![An order goes from the Cashier page through Cashier API, KurrentDB, the outbox relay and RabbitMQ to Barista, then back to Cashier and the Pickup page](images/ncafe-order-to-pickup.svg)

<details>
<summary>Cancel and refund</summary>

![Canceling a paid order stores OrderCanceled and OrderRefunded, and every Barista tab drops the ticket](images/ncafe-cancel-and-refund.svg)

</details>

<details>
<summary>Remake at no charge</summary>

![A remake reopens the ticket in Barista with remake 1, and Cashier ignores stale progress from the first drink](images/ncafe-remake.svg)

</details>

<details>
<summary>When RabbitMQ or a replica fails</summary>

![With RabbitMQ down the APIs still work, the outbox relay retries until the broker is back, and a redelivered message changes nothing](images/ncafe-when-things-fail.svg)

</details>

These animations and the CQRS diagram further down are generated. To change one, edit `tools/diagrams/animations.mjs` or
`tools/diagrams/cqrs.mjs` and run it with Node from the repository root, for example
`node tools/diagrams/animations.mjs`; it rewrites the SVGs in `images/`.

### Tech stack:

- **.NET 11**
- **React 19, Vite, Tailwind CSS v4 and shadcn/ui**
- **ASP.NET Core Minimal APIs**
- **YARP reverse proxy**
- **.NET Aspire**
- **Docker**
- **EventStore**: Database for Event Sourcing where we store events as the source of truth instead of current state
- **RabbitMQ**: Message broker used for asynchronous messaging
- **Redis**: Read model (query) database and projection checkpoints

### Warning

This code should be treated as sample code. It's a sandbox for practicing microservice ideas,
CQRS, Event Sourcing, and related things.

I wrote some documentation below for those who are starting on this journey. I hope it helps! :smile:

### TODO

- [x] Use SignalR to update the Barista page in real time as new orders are placed
- [x] Add observability with OpenTelemetry (Thanks to .NET Aspire)
- [x] Cashier should be able to add the customer name to the order
- [x] Cashier should be able to add multiple products to the same order
- [x] Barista should be able to see the name of the customer and products/quantities
- [x] Add timestamp to orders so barista sees in correct order
- [x] Cashier should be able to remove products from the order
- [x] Admin should be able to delete products
- [x] Cashier should be able to cancel order
- [x] Publish `OrderPlacedMessage` when Cashier places an order
- [x] Use a database for the read models (projections)
- [x] Move projection services to their own microservice so reads and writes are separate
- [x] Admin should be able to edit products

## Content

- [NCafe Solution](#ncafe-solution)
  - [Core (Shared Abstractions)](#core-shared-abstractions)
  - [Application Domain](#application-domain)
  - [Web API](#web-api)
  - [Workers](#workers)
  - [Web UI](#web-ui)
  - [Gateway](#gateway)
  - [Infrastructure](#infrastructure)
- [NCafe's CQRS + Event Sourcing implementation](#ncafes-cqrs--event-sourcing-implementation)
  - [Command](#command)
  - [Query](#query)
  - [Projections](#projections)
- [Running the checks](#running-the-checks)
- [Run with .NET Aspire](#run-with-net-aspire)
- [Run with docker](#run-with-docker)
  - [Starting the infrastructure containers](#starting-the-infrastructure-containers)
  - [Starting the microservices](#starting-the-microservices)
  - [Swagger](#swagger)
- [NCafe in action](#ncafe-in-action)
  - [EventStore](#eventstore)
  - [RabbitMQ](#rabbitmq)
  - [Stopping everything](#stopping-everything)

## NCafe Solution

The NCafe Solution is based on Clean Architecture, so dependencies only point torwards the center.

![Clean Architecture](images/architecture.png?raw=true)

#### Core (Shared Abstractions)

All common interfaces and abstractions are here. For example:

- **AggregateRoot**: Abstract base class for our domain entities
- **IEvent and Event**: Base for events that represent domain entity state changes
- **IRepository**: Contract used to fetch and save domain entities
- **IOutboxMessageMapper**: Contract that tells the outbox relay which stored events become integration messages
- **IBusMessage**: Interface for integration messages. Each bounded context defines its own message records.
- **IProjectionService**: Contract used for building projections based on domain entity events
- **ReadModel**: Base class for read models, with an `Id`
- **IReadModelRepository<T>**: Read-only contract for fetching read models
- **IReadModelWriter**: Contract for a read model kept from integration messages instead of the service's own streams
  (Cashier's product catalog); keeps the highest revision per aggregate; each write returns only once it is durable
- **Basic exceptions**

So, basically, this project is the core of our solution and will only contain the
abstractions used by other layers. This project doesn't have any microservice specific code.

#### Shared

There is a shared project (`NCafe.Shared`), that contains code that don't require any core
abstraction or logic. For example, types that define SignalR objects for real-time functionality.

`NCafe.Barista.Api` uses it for the SignalR hub contract. The React Web UI is not a .NET project, so it mirrors
those types in TypeScript.

### Application Domain

Depends only on the Core project in order to define domain entities (aggregates),
events, commands, queries, their respective handlers and business logic. So it might have:

- **Entities**: Their current state is defined by a stream of events stored in EventStore.
Provide methods to make it do something (ex.: `CompletePreparation`).
These methods will raise events (after doing some validation if necessary), that will be appended
to its event stream in EventStore
- **Events**: Represent something that has happened in the domain (ex.: `OrderPlaced`). These events
will be raised by the entities as described above
- **Commands/Handlers**: Commands and handlers will perform some kind of action. Most probably
changing the state of an entity. Must use
abstractions/interfaces (ex.: `IRepository`) instead of implementations
- **Queries/Handlers**: Used to return data from read models. Must use abstractions/interfaces
(ex.: `IReadModelRepository`) instead of implementations
- **Read Models**: To be used by projection services and query handlers

### Web API

The entry points (runners) of our microservices. They simply register the required dependencies using methods
from the Infrastructure project and map endpoints, which use `MediatR` to invoke a handler (see `Program.cs`).

These projects have a reference to its Domain, which should actually be called Application, to conform with Clean Architecture
since it contains use cases. The APIs also have a reference to the Infrastructure project.

Each context's [worker](#workers) runs the projection and outbox relay.

Register `AddExceptionProblemDetails()` and call `app.UseExceptionHandler()` to return RFC 9457 problem details.
`NotFoundException` returns 404, `ConflictException` and `AggregateConflictException` return 409, and
`InvalidInputException` and unreadable JSON bodies return 400. Other exceptions, including `ArgumentException`,
return 500 without detail. New domain exceptions derive from one of the three categories in
`NCafe.Core/Exceptions`. For guards on request values, use Ardalis' `exceptionCreator` to throw an
`InvalidInputException` subtype.

In case the microservice needs to consume integration events, register the RabbitMQ consumer with
`AddRabbitMqConsumerService` and subscribe to a message type with `app.UseMessageSubscriber().Subscribe<T>(...)`
(see `Program.cs` in `Barista.Api`). The consumer (`RabbitMqConsumerService` in the Infrastructure project) is a hosted
service that invokes the callback for each message, which in this case uses `MediatR` to dispatch a domain command and
notifies the Web UI through SignalR.

Cashier also consumes: it keeps its product catalog from Admin's `ProductCreatedMessage`, `ProductChangedMessage` and
`ProductDeletedMessage` (`ProductMessagesSubscriber`). Admin edits a product with `PUT /products/{id}` (name,
description, price and the version the screen showed; a stale version is a 409), and each edit publishes one
`ProductChangedMessage`. The three messages arrive on three queues, so a product's messages can be handled in any order
and more than once. Each carries Admin's revision of the product (`Version`), and created and changed carry the whole
product, so the handlers are idempotent and order-independent: the catalog keeps the entry with the highest revision
(`PutIfNewer`) and acknowledges an older or repeated message without changing it. Admin refuses any change after a
delete, so the delete is a product's last revision and its tombstone stays. A line already on an open order keeps the
name and price it was first added with; edits apply to new lines. Each write is fsynced to Redis's append-only file
(`WAITAOF`, sent on the same socket as the write) before the message is acknowledged, so Cashier requires Redis with
`appendonly yes`, as the AppHost and compose run it. A write whose fsync check fails is visible in the catalog but not
acknowledged until a redelivery succeeds. A stale message writes the stored entry back, so its fsync covers the entry
that wins. Each product message waits for about one fsync (up to 1 s with
`appendfsync everysec`), so each queue handles about one product message per second.

Cashier also learns how Barista is getting on with each order from Barista's order progress messages
(`BaristaMessagesSubscriber`): `OrderPreparationStartedMessage` moves the order to Preparing and
`OrderPreparedMessage` to Completed. Cashier records each step as an event on its own `order-{id}` stream
(`OrderPreparationStarted` and `OrderCompleted`, with Barista's times). The two messages travel on two queues, so the
completion can arrive first; the order then has no `OrderPreparationStarted`. A message carries no version a screen
saw, so the handler loads the order's latest revision (`IRepository.GetLatest`); if another write lands first, it reloads
and tries again, up to three times, before the consumer's own retries take over. Both messages carry `Remake`, the
remake number of the preparation they report (0 for the original one; see "Remake (retry)" below). A message for an
earlier preparation than the order's current remake is stale: Cashier acknowledges it without changing the order. Within
the current remake, when the order has already reached or passed the reported step, including after hand-over or a
cancel, Cashier acknowledges the message without changing the order; the log says `Order {OrderId} is already {Status}
at remake {Remake}; the message changes nothing.` A message for an unknown order or for an order that was never placed
(a New or Abandoned cart) is dead-lettered on its first attempt, and so is one whose remake number is above the order's
(Cashier never requested that remake, so the handler throws `ArgumentOutOfRangeException`) or one without `Remake` (it
fails deserialization).

Cashier projects its own `order-{id}` streams into an order view with each placed order's current status. `GET /orders`
(`GET /cashier/orders` through the gateway) returns the latest 20, plus every older order that still owes a refund
(Canceled and Paid or RefundFailed) so its Retry refund stays on screen, newest placed first. Abandoned carts never
reach the view. `GET /orders/ready` returns every order that is Completed and Paid, oldest ready first by the later of
`completedAt` and `paidAt`, with placement time breaking ties. A cancel takes an order off that list once
`OrderCanceled` is projected, and a remake once `OrderRemakeRequested` is projected (it sets the view back to Placed and
clears `completedAt`); the remake's own completion puts the order back on the list. The Pickup board sends the order's
`version` from that list to `POST /orders/hand-over`. Only ready orders can advance to HandedOver. Cashier records
`OrderHandedOver` on its own stream and sends no message to Barista. Hand-over and cancel refuse each other: an order is
never canceled while it is handed over, and never handed over once it is canceled. A handed-over order that is remade is
Placed again, so it can then be canceled, and a Paid one is refunded: compensation after a failed retry.

Payment sits beside preparation on the same order. After placing, Cashier takes payment through `POST /orders/pay` with
`{orderId, version, paymentToken}`. Pay stores `OrderChargeRequested` (attempt, amount and the terminal's opaque token)
before it asks the gateway, so a charge whose answer was not stored is found again from its request. An attempt with a
request and no answer is unresolved. The next Take payment or a Cancel replays that stored request under its key
`{orderId:N}-{attempt}` and its stored token, then stores the answer; the token just sent on a second Take payment is
ignored while the attempt is unresolved. An in-process fake gateway approves every token except `tok_decline`, which
returns Declined with reason `Card declined (test card).`, and `tok_refund_fail`, which is approved so its first refund
can fail (see below). Hand-over refuses a Completed order that is not Paid. A canceled or abandoned order refuses pay
with 409. Payment and refund events stay on Cashier's stream.

A cashier cancels through `POST /orders/cancel` with `{orderId, version}`. The response is
`202 {version, payment, refundFailureReason}`. A New cart becomes Abandoned and never appears in `GET /orders`. A
Placed, Preparing or Completed order becomes Canceled (with `canceledAt` on the view). HandedOver refuses with 409 and
detail `Cannot cancel order '{id}' after it was handed over.` Progress for a Canceled order is acknowledged without a
change. A refund that failed or whose answer was lost is retried with `POST /orders/refund` and the same body shape; it
returns the same `202` shape. Only a Canceled order can be refunded.

**Cancel and compensation.** Only the cashier cancels, at the counter. Barista never cancels. A cart cancel stores
`OrderAbandoned` and reaches nobody else. A placed cancel stores `OrderCanceled`, and Cashier's relay publishes
`OrderCanceledMessage` to Barista. Canceling a Paid order refunds the amount paid in the same request under
`{orderId:N}-refund-{attempt}`; Unpaid and Declined need no refund. An unresolved charge is resolved before the cancel
is saved: Cancel replays the stored request, stores the answer with the cancel in one append, then settles any refund.
That replay can be the first charge the gateway ever saw (the process stopped before the call, or the call threw), and
the refund that follows returns it. If that refund fails, the row shows **Refund failed** with the reason and
**Retry refund**. If the gateway cannot be reached while a charge is still unresolved, the cancel fails (500), nothing
is saved, and the cashier tries again later. A refund left due because the process crashed after the cancel, or because
the gateway threw on refund, shows **Refund due** with **Retry refund**; there is no automatic retry. The row keeps its
previous payment status until Cashier stores the charge answer. **Take payment** retries with the stored key and token.
The fake's `tok_refund_fail` is approved with a reference that makes attempt 1 of its refund fail with
`Refund failed (test card).` and attempt 2 onwards succeed. End state, in any order of placement, cancel, Start,
Complete and progress messages: Cashier is Canceled (or Abandoned for a cart); Barista has the cancel recorded and the
order is not open; at most one refund is recorded; the order is never handed over after the cancel; a canceled order
never holds an unresolved charge; an abandoned cart, a charge request and a refund never leave Cashier; Start or
Complete on a canceled Barista ticket is refused.

**Remake (retry).** When a drink comes out wrong, or the customer brings it back, the cashier has it made again at no
charge: the retry from the Starbucks article linked above, next to its write-off and compensation. Only the cashier
requests a remake, from the Orders row of a Completed or HandedOver order, through `POST /orders/remake` with
`{orderId, version}`. The response is `202 {version, remake}`. A Placed, Preparing or Canceled order, or a cart, refuses
with 409 and detail `Cannot remake order '{id}' before it is prepared or after it is canceled.` A stale version is a 409
with `/problems/version-conflict`, a missing version a 400 and an unknown order a 404. Cashier stores
`OrderRemakeRequested` with the next **remake number** (1 for the first remake, 2 for the second, and so on) and puts
the order back to Placed. Payment does not change: a remake raises no charge request, a Paid order stays Paid, and an
Unpaid Completed order can be remade but still needs payment before hand-over. Cashier's relay publishes
`OrderRemakeRequestedMessage` to Barista, which records the request under the same event name and reopens the ticket:
not started, not completed, at the remake's stream revision. Barista announces the reopened ticket with the same
`ReceiveOrder` hub method as a placement, carrying `version` and `remake`, and lists it again in `GET /orders`. A
redelivery of that remake, or of the original placement, announces the ticket's current state while the order is open
(current remake, stream revision, placement time and `preparationStartedAt`), and nothing once it is completed or
canceled. Barista's Start and Complete on the reopened ticket send the remake number back on their progress messages, so
Cashier moves the order through Preparing to Completed again, and once it is Paid it is ready for pickup and can be
handed over again. A progress message from an earlier preparation is acknowledged without a change, so a late completion
of the first drink never completes the remake; one with a remake number Cashier never requested is dead-lettered (see
Barista's order progress messages above). A remade order is Placed, so it can be canceled: a cancel after any number of
remakes refunds the amount paid once. A cancel stays final on Barista's side too: a remake request for a canceled ticket
is ignored (the write-off stands), whichever of the two messages Barista handles first and however often each is
delivered.

If your demo data predates `OrderPlaced.Total`, pickup's completion timestamp, payment on the order view, or remakes,
[reset KurrentDB, RabbitMQ and Redis together](#reset-together) before using the order view. Events and read models
stored before remakes have no remake number, and Cashier dead-letters a queued progress message that lacks `Remake`.

**Exchange and message identity.** The publisher and every consumer declare the service's exchange (topic, durable)
before they use it, so either side can start first on a fresh broker. Publishes are mandatory and confirmed: a publish
returns only after RabbitMQ confirms it, and throws when the message is unroutable (no bound queue), nacked, or not
confirmed within its timeout. The publisher sets the AMQP `MessageId` and `CorrelationId` from the caller, and the
consumer adds both to its log scope and to its `NCafe.MessageBus.Consumer` span (`messaging.message.id`,
`messaging.message.conversation_id`).

**Failure handling.** The consumer retries transient failures in process with exponential backoff, up to
`RabbitMq:Retry:MaxAttempts` total attempts (default 4). The first retry waits `RabbitMq:Retry:InitialDelay`
(default 200 ms) and each subsequent retry doubles the delay. The consumer acknowledges a successful attempt.
It dead-letters the message immediately if the body cannot be deserialized, including JSON `null`, or the handler
throws `DomainException`, `ArgumentException` or `JsonException`. It also dead-letters transient failures that use
up all attempts. If shutdown interrupts backoff or an attempt fails after shutdown starts, RabbitMQ returns the
unacknowledged message for redelivery when the channel closes.

Operators can inspect or replay failed messages from the `{queue}.dead-letter` queue.
RabbitMQ 4.4 quorum queues also dead-letter a message to this queue if repeated failures such as consumer crashes
take its broker-side delivery count above the default limit of 20. Changing the arguments declared for these
queues requires a new queue name or manual deletion of the old queue.

<a id="idempotent-handlers"></a>Handlers must be idempotent because RabbitMQ can deliver a message more than once.
Barista acknowledges a redelivered placement or remake without storing again. While the order is open it announces the
ticket's current state through `ReceiveOrder` so a missed hub send is resent; once the order is completed or canceled,
or was never placed, it announces nothing. For a cancel, Barista handles three cases.

- If a placed ticket's cancel still needs to be recorded, Barista saves it and sends `OrderCanceled`.
- If Barista already canceled a previously placed ticket, it resends `OrderCanceled` without appending another event.
- If the cancel arrived before placement, Barista records it once and sends no hub message on any delivery.

Cashier acknowledges progress it already recorded, progress after a cancel, and progress from an earlier preparation
without storing anything. When Barista finishes a drink
that Cashier has already canceled, the drink is written off: Cashier keeps the cancel, and a Paid order is refunded (or
left **Refund due** for **Retry refund**). A charge answer lost to a crash is found again from its stored request on the
next Take payment or Cancel.

**Dead-lettered catalog messages.** Redis errors, an fsync timeout and a Redis without the append-only file are
transient for Cashier's product consumer, so a Redis outage longer than the retry budget (four attempts, about 20 s)
dead-letters product messages. An invalid create or change (empty id or name, price of zero or less, a negative
version) is dead-lettered at once, and so is a product message without `Version`. Until they are moved back, a
dead-lettered delete leaves the product orderable, a dead-lettered create leaves it missing and a dead-lettered change
leaves its older details, unless the write was already applied before its durability check failed. To recover, fix the
cause, then move each dead-letter queue that has messages back to its main queue, in any order (each product keeps its
highest revision). With Docker Compose:

```sh
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-created '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_created_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_created_message","src-delete-after":"queue-length"}'
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-changed '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_changed_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_changed_message","src-delete-after":"queue-length"}'
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-deleted '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_deleted_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_deleted_message","src-delete-after":"queue-length"}'
```

Under Aspire, replace `docker compose -f infrastructure-compose.yaml exec rabbitmq` with `docker exec <container>`;
`docker ps --filter name=rabbitmq` shows the container's name. Each shovel moves the messages present when it starts,
keeps their properties (`message_id` included), and then deletes itself, so the same command can be run again later.
In the management UI, with `rabbitmq_shovel_management` enabled, a queue's page has "Move messages" for the same move.

#### Several Barista instances

Both Barista instances consume `OrderPlacedMessage`, `OrderCanceledMessage` and `OrderRemakeRequestedMessage` from one
durable, non-exclusive RabbitMQ quorum queue each (`CashierMessagesSubscriber`). RabbitMQ sends each delivery to one
consumer. Each consumer has a prefetch of 1 and manually acknowledges the message after the handler succeeds.
`PlaceOrder` appends with `NoStream`. If the stream already exists on redelivery, it loads the latest revision and
returns `Placed` with that ticket while the order is open, or `Ignored` once it is closed, so Barista acknowledges the
duplicate without another write and announces only while open. `CancelOrder` loads the latest revision and, on a
conflict, reloads and tries again (up to three times) before the consumer's own retries take over. A cancel that
overtakes its placement starts the stream with `OrderCanceledBeforePlaced`; a later placement then meets an existing
stream and is ignored as a duplicate. A cancel on a placed or completed ticket stores `OrderCanceled` (a completed drink
is a write-off). `RemakeOrder` loads the latest revision and retries a conflicting save the same way. It reopens a
ticket under a remake number above the one it holds. A canceled ticket, or a number it already holds or passed, stores
nothing and returns `Reopened` with the current ticket while the order is open, or `Ignored` once it is closed, so a
remake and a cancel handled in either order, any number of times, end with the ticket canceled.
`GET /orders` excludes canceled tickets and lists reopened tickets again. The board sorts by the time Barista first
recorded each ticket. A remake keeps that time. Start or Complete on a canceled order returns 409 with detail
`Order '{id}' was canceled.`

Both API instances serve `GET /orders` from the Redis hash `barista:baristaOrder`. The `barista-worker` projects it
from the KurrentDB category stream `$ce-baristaOrder`. A Redis script updates the order and checkpoint together only
when the stored checkpoint matches the one the projection expects. If another worker instance already applied the
event, the projection takes its checkpoint and skips the event. `TwoInstances_ApplyEachEventOnce` covers this in
`EventStoreProjectionServiceTests`.

Either instance can handle Start or Complete. Barista checks the screen's version when it loads the order, and
KurrentDB checks the expected stream revision on append. A version conflict returns 409 with
`/problems/version-conflict` and the page reloads the order list.

The SignalR Redis backplane uses the `barista` channel prefix. Hub methods are typed on `IOrderHubClient`. When one
instance sends `ReceiveOrder` (a placement, a reopened ticket, or a redelivery of either while the order is open),
`OrderStarted` (the hub order after an appended Start), `OrderCompleted` with `{ id, version }` after an appended
Complete, or `OrderCanceled` with `{ id }`, the backplane passes it to clients connected to either instance. The API
sends `OrderStarted` and `OrderCompleted` through `BoardAnnouncer` after the write: a failed send is logged and the
HTTP answer still succeeds, so other tabs catch up on a later `GET /orders`. In the consumer a failed hub send fails
the attempt. The consumer runs the handler again under the [redelivery rules above](#idempotent-handlers).
If every attempt fails, for example because Redis stays down, the message goes to the dead-letter queue. The order
change is already stored, and boards catch up on their reconcile GET. The web client uses WebSockets only with
`skipNegotiation: true`, so it connects in one request and needs no session affinity. WebSocket handshakes are outside
the browser's CORS rules. `OrderHub` exposes no client-callable methods.

On graceful shutdown, the consumer stops admitting new handler attempts, including retries. It cancels its broker
subscriptions, waits for deliveries in flight to finish and acknowledge on success, then closes its channels.
The host's shutdown token bounds the waits for broker cancel, drain and close. If the deadline cuts a wait short,
the consumer logs one Warning, `Stop deadline reached with {InFlight} message(s) in flight; the broker redelivers them.`
It issues an abort on each channel it still owns and returns while those aborts can still be pending. Each channel
is disposed when its abort finishes. A broker cancel or close failure before the deadline also aborts that channel
and logs a Warning with its consumer tag. Channels the broker reports as already closed take the Debug path.
A repeat stop call shares the first call's task and deadline.

If an instance crashes after `PlaceOrder` saves the order and before SignalR sends `ReceiveOrder`, a redelivery finds
the open ticket and announces its current state. A Redis backplane send failure after a Start or Complete leaves those
tabs to catch up on the board's next reconcile `GET /orders`.

The Barista board reconciles itself. While the page is mounted and visible, a tick every 10 s sends `GET /orders` on a
clock that cache writes (hub messages, the board's own Start or Complete) do not reset. A tick while a GET is already in
flight reuses that GET: it neither cancels it nor sends a second one. Showing a hidden tab sends one GET. A hub
reconnect, or a restart after the connection closed, always sends a fresh GET even while the tab is hidden. After
SignalR's automatic reconnect gives up, the page restarts the connection every 5 s until it unmounts. A GET that read a
lagging projection can hide a fresh announcement until the first successful GET sent after the projection caught up is
stored; that GET goes out within one interval plus the duration of any GET in flight at a tick. While GETs fail, the
"Could not load orders" alert stays even when hub messages arrive; tickets already listed stay, and the next successful
GET clears the alert. The page keeps the GETs it sent and the newest one that failed with its cached list, so leaving
and reopening the page keeps the alert, and a version conflict's automatic reload is sent once even when the page is
reopened.

#### Integration rule

A service reads and writes only its own streams and its own Redis keys. Everything between services is an integration
message on RabbitMQ. The event store is the outbox, with one relay per publishing context, in its worker:

| Service | Stream | Relay group | Publishes | To |
|---|---|---|---|---|
| Cashier | `$ce-order` | `cashier-outbox-relay` | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` | Barista |
| Admin | `$ce-product` | `admin-outbox-relay` | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` | Cashier |
| Barista | `$ce-baristaOrder` | `barista-outbox-relay` | `OrderPreparationStartedMessage`, `OrderPreparedMessage` | Cashier |

Cashier used to build its product list by subscribing to Admin's `$ce-product` stream. The broker is kept instead
because:

- the producer's events stay private: its mapper chooses what is public, and the pact pins that contract;
- each consumer gets its own durable queue and dead-letter queue, competing consumers across instances, and its own
  failure handling, none of which a direct stream read gives;
- a consumer does not depend on the producer's storage, stream names or event types, so either side can change its
  event store or schema alone;
- the broker already carries Cashier to Barista, so all service-to-service traffic uses one transport.

There is no in-place upgrade from a Cashier that read `$ce-product`: reset KurrentDB, RabbitMQ and Redis together
(see [Reset KurrentDB, RabbitMQ and Redis together](#reset-together)). Product messages and Cashier's catalog entries now
carry Admin's revision, and older ones have none to compare, so data from before product revisions needs the same reset.

#### Outbox relay

A service publishes integration messages from its own stored events, not from its command handlers. The event store
is the outbox: there is no outbox table. `EventStoreOutboxRelay` (Infrastructure) is a hosted service that reads the
service's category stream through a KurrentDB persistent subscription, asks the service's `IOutboxMessageMapper`
what each event means, and publishes the result with the confirmed publisher described above. Each worker
registers it with its own mapper: Cashier with `builder.AddEventStoreOutboxRelay<CashierOutboxMapper>("eventstore")`
(`OrderPlaced` becomes `OrderPlacedMessage`, `OrderCanceled` becomes `OrderCanceledMessage`, `OrderRemakeRequested`
becomes `OrderRemakeRequestedMessage`; `OrderAbandoned`,
`OrderChargeRequested` and the refund events are ignored), Admin with
`builder.AddEventStoreOutboxRelay<AdminOutboxMapper>("eventstore")`
(`ProductCreated`, `ProductChanged` and `ProductDeleted` become `ProductCreatedMessage`, `ProductChangedMessage` and
`ProductDeletedMessage`, each at the event's revision), Barista with
`builder.AddEventStoreOutboxRelay<BaristaOutboxMapper>("eventstore")` (`OrderPreparationStarted` and `OrderPrepared`
become `OrderPreparationStartedMessage` and `OrderPreparedMessage`, each with the event's remake number; its
`OrderPlaced`, `OrderCanceled`, `OrderCanceledBeforePlaced` and `OrderRemakeRequested` are Cashier's facts and are never
published back).

Settings (each worker's `appsettings.json`):

- `EventStore:OutboxRelay:Stream` and `GroupName`: `$ce-order` and `cashier-outbox-relay` for Cashier, `$ce-product`
  and `admin-outbox-relay` for Admin, `$ce-baristaOrder` and `barista-outbox-relay` for Barista. The relay creates the group if it is missing, from the start of the stream, with
  the `DispatchToSingle` strategy, `resolveLinkTos`, a message timeout of 60 s and `maxRetryCount` from
  `EventStore:OutboxRelay:MaxRetryCount` (default 60, between 1 and 100).
- `RabbitMq:ExchangeName`: the exchange the service publishes to (`cashier`, `admin` or `barista`).
- `EventStore:OutboxRelay:InitialRetryDelay` and `MaxRetryDelay`: the backoff after a failed publish (defaults 1 s and
  30 s; the maximum may not exceed 30 s). Invalid settings stop the service at startup.

For each event the mapper returns one of three cases. **Publish**: the relay publishes the message, with the stored
event id as `MessageId` and the aggregate id as `CorrelationId`, and acknowledges the event only after RabbitMQ
confirms it. **Skip**: an integration event that must not be published; the relay logs the reason at Information and
acknowledges it. **Ignore**: not an integration event; the relay acknowledges it. An event that cannot be read or
mapped is parked at once with an Error log.

The publish keeps the trace of the request that stored the event. KurrentDB.Client writes `$traceId` and `$spanId`
into the event metadata on append, and the relay starts its `<EventType> relay` span (source
`NCafe.MessageBus.OutboxRelay`) with that context as parent. One trace then runs from the Cashier request through the
relay to Barista's consumer. Missing or malformed trace metadata only starts a new trace; the event is still published.

When a publish fails (broker down, no bound queue, nack, or no confirm within 10 s), the relay logs a Warning, waits,
and asks KurrentDB to redeliver the event. With the defaults it waits 1, 2, 4, 8 and 16 s, then 30 s between
attempts, so an outage of several minutes neither parks the event nor spins. KurrentDB delivers an event at most
`maxRetryCount + 1` times. The default is 61 deliveries, with about 28 minutes of backoff in total, plus time spent
publishing and waiting for redelivery. If the last publish fails, the relay parks the event and logs an Error with
the event type, event id and aggregate id that points to "Parked events" below.
Per delivery the relay holds the event for at most the 10 s publish timeout plus 30 s of backoff, which stays
below the group's 60 s message timeout with a 20 s margin, so KurrentDB never hands a held event to another relay.

**Retry window.** A product message or an order progress message is unroutable until Cashier has declared and bound
its queues. Under Aspire, `admin-worker` and `barista-worker` wait for the Cashier API. If Cashier's queues stay
unavailable through the group's retry window, the relay parks those events. Replay them once Cashier is ready
(see "Parked events" below).
`OrderPlacedMessage`, `OrderCanceledMessage`, and `OrderRemakeRequestedMessage` are unroutable until Barista
has bound their queues. Under Aspire, `cashier-worker` starts as soon as EventStore, RabbitMQ and Redis are
ready, so it retries a message sent in the first seconds after a fresh start if its Barista queue is still
unavailable. Docker Compose and standalone runs have no start order.

Delivery is at least once. A crash between the broker's confirm and the acknowledgement, a lost acknowledgement, a
replay of parked events, a group recreated from the start, or a publish attempt that completes after its timeout
can publish an event again with the same `MessageId`. Barista ignores duplicate orders and cancel or remake requests
it already recorded. Cashier's catalog is unchanged by a duplicate product message, and Cashier ignores progress the
order already reached or progress from an earlier preparation. Each worker runs one instance. During a restart,
both instances can receive events. Each has at most one delivery in flight.

Group settings, `MaxRetryCount` included, apply only when the group is created. The relay reads the group's stored
`maxRetryCount` each time it subscribes and follows it, and logs a Warning when the configured value differs. It
also reads the stored `resolveLinkTos` and `messageTimeout`: if `resolveLinkTos` is off, category links arrive as raw
`$>` events and would be dropped as system events, and if `messageTimeout` is shorter than the publish timeout plus
`MaxRetryDelay` plus a 20 s margin (60 s with the defaults), KurrentDB would redeliver events the relay still holds.
In either case the relay logs an Error and does not consume the group, retrying with backoff until the group is fixed.
The relay also stays off a group whose settings it cannot read.

To change a setting, update the existing group in place: in the KurrentDB UI (Persistent Subscriptions, edit the
`cashier-outbox-relay` group on `$ce-order`, the `admin-outbox-relay` group on `$ce-product` or the
`barista-outbox-relay` group on `$ce-baristaOrder`, and set its message
timeout or max retry count) or with `KurrentDBPersistentSubscriptionsClient.UpdateToStreamAsync`. The relay picks the new values up the next time it
subscribes. Avoid deleting the group: the relay recreates it from `StartFrom` (the start of the stream), so it
republishes every order or product event (Barista ignores the orders, cancels and remake requests as duplicates,
Cashier's catalog ends in the same state, and Cashier ignores progress its orders already reached or that belongs to an
earlier preparation), and the group's parked events are lost.

`OrderPlaced` events stored before the event carried its items have no `Items`. The relay acknowledges them without
publishing ("OrderPlaced was stored before it carried its items; skipped."). The old in-request publish usually sent
them already; an order whose old publish failed stays undelivered.

##### Parked events

Each relay group has its own parked stream:

| Service | Parked stream |
|---|---|
| Cashier | `$persistentsubscription-$ce-order::cashier-outbox-relay-parked` |
| Admin | `$persistentsubscription-$ce-product::admin-outbox-relay-parked` |
| Barista | `$persistentsubscription-$ce-baristaOrder::barista-outbox-relay-parked` |

Inspect a parked event there first (KurrentDB UI, Stream Browser). To replay the parked events, open Persistent
Subscriptions in the KurrentDB UI, then the stream and group (`$ce-order` / `cashier-outbox-relay`, `$ce-product` /
`admin-outbox-relay` or `$ce-baristaOrder` / `barista-outbox-relay`), then "Replay parked messages". You can also run
the command for that group below. The URLs use Compose's KurrentDB port 2113. Under Aspire, use the `eventstore`
endpoint from the dashboard in place of `http://localhost:2113`.

```sh
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-order/cashier-outbox-relay/replayParked
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-product/admin-outbox-relay/replayParked
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-baristaOrder/barista-outbox-relay/replayParked
```

A replay can publish an event twice: Barista ignores a duplicate order, cancel or remake request, Cashier's catalog ends
in the same state, and Cashier ignores progress its order already reached or that belongs to an earlier preparation.

##### Glossary

- **Outbox relay**: the hosted service in a worker that reads its context's own event streams and publishes
  integration messages to RabbitMQ. The event store is the outbox.
- **Integration message**: an `IBusMessage` sent between services through RabbitMQ (for example `OrderPlacedMessage`).
- **Relay group**: the KurrentDB persistent-subscription group the relay consumes. The server keeps its checkpoint.
- **Parked event**: an event the relay gave up on. It is in `$persistentsubscription-<stream>::<group>-parked`, and an
  operator replays it.
- **Legacy `OrderPlaced`**: an `OrderPlaced` stored before the event carried `Items`. The relay skips it.
- **Message contract (pact)** is a file that records what a consumer expects a provider to publish.
- **Consumer test** handles the example message and checks that the generated pact matches the committed one.
- **Provider verification** checks the provider's actual publish against the committed pact.
- **Integration rule**: a service reads and writes only its own streams and Redis keys; everything between services is
  an integration message on RabbitMQ.
- **Product catalog**: Cashier's copy of Admin's products, kept from product messages (`cashier:product` in Redis).
- **Tombstone**: the catalog entry a delete leaves at the delete's revision, so a late or repeated create or edit cannot
  list the product again.
- **Product revision**: Admin's stream revision carried in every product message.
- **Stale product message**: one whose revision is not above the catalog's; it is acknowledged without a change.
- **Applied**: a catalog write that is visible in Cashier.
- **Acknowledged delivery**: a product message whose write is applied, fsynced on the same Redis connection, and then
  acknowledged to RabbitMQ.
- **Order progress message**: Barista's message to Cashier that an order moved on (`OrderPreparationStartedMessage`,
  `OrderPreparedMessage`). It carries the remake number of the preparation it reports. Cashier records it as an event
  on its own order stream.
- **Preparing**: a Cashier order Barista started (`OrderPreparationStarted`). In Barista, the barista clicked Start;
  completing does not require it.
- **Completed** means Barista reported the order prepared (`OrderCompleted`). An order can reach Completed directly from
  Placed. Once it is also Paid it is ready for pickup, and the next step is the hand-over, unless a remake sends the
  order back to Placed.
- **Ready for pickup** describes a Completed and Paid order waiting at the counter for its customer.
- **Handed over** means the customer collected the order (`OrderHandedOver`, status `HandedOver`). Later Barista progress
  messages leave it there, unless a remake reopens it.
- **Pickup board** is the `/pickup` screen. It lists every ready order by customer name, oldest ready first by the later
  of completion and payment, and lets the cashier hand each order over.
- **Payment status** is Unpaid, Declined, Paid, RefundFailed or Refunded. Redis and the API write it by name, beside the
  order's preparation status.
- **Payment attempt**: one try to collect the order's total. Attempt 1 is the first charge; a decline leaves the order
  payable so the next pay is attempt 2.
- **Charge request**: `OrderChargeRequested` on the order's stream (attempt, amount, token), stored before the gateway is
  asked.
- **Unresolved charge**: a charge request with no stored answer yet. The next Take payment or Cancel replays it under its
  stored key and token.
- **Idempotency key**: `{orderId:N}-{attempt}` on each charge, so a gateway that honours keys does not collect twice when
  a save is lost after the charge.
- **Refund idempotency key**: `{orderId:N}-refund-{attempt}` on each refund attempt, so a lost save does not refund
  twice.
- **Payment gateway**: the port Cashier calls to charge and to refund (`IPaymentGateway`). The composition root picks the
  adapter.
- **Fake payment gateway**: the in-process adapter registered for demos and tests. It is stateless: a charge answers from
  the token alone, and a refund of a `tok_refund_fail` charge fails on attempt 1.
- **Declining test card**: the token `tok_decline`. The fake declines it with `Card declined (test card).` The SPA's
  **Use declining test card** sends it.
- **Refund-failing test card**: the token `tok_refund_fail`. The fake approves the charge and fails the first refund with
  `Refund failed (test card).` The SPA's **Use refund-failing test card** sends it.
- **Take payment** is the Cashier dialog and Orders-row action that posts to `/orders/pay`. It opens after placement
  with the total from the place response. It also opens from an Unpaid or Declined order that has not been canceled.
  **Pay later** closes the dialog.
- **Abandoned order**: a New cart the cashier canceled (`OrderAbandoned`). It never reaches the order view, Barista or
  Pickup.
- **Canceled order**: a placed order the cashier canceled (`OrderCanceled`, status `Canceled`). It stays on Cashier's
  order view with `canceledAt`, leaves the ready list, and reaches Barista as `OrderCanceledMessage`.
- **Canceled before placed**: Barista's first event when a cancel overtakes its placement (`OrderCanceledBeforePlaced`).
  No hub announcement is sent, because no client knows that order.
- **Write-off**: Barista recorded a cancel on a ticket it had already completed; the drink is discarded. A remake
  request that reaches Barista after the cancel does not reopen the ticket.
- **Remake**: making a completed or handed-over order again at no charge (the Starbucks article's retry). The cashier
  requests it; the order goes back to Placed and its payment does not change.
- **Remake number**: 0 for the original preparation and n for the nth remake. Cashier assigns it, and every Barista
  progress event and message carries it (`Remake`).
- **Remake request**: `OrderRemakeRequested` on Cashier's order stream, sent to Barista as
  `OrderRemakeRequestedMessage`. Barista records it under the same event name.
- **Ticket**: Barista's view of an open order for the board and the hub: id, stream revision, remake, customer, items,
  placement time and optional `preparationStartedAt`. Built by the aggregate (`ToTicket`) and mapped to the hub `Order`.
- **Reopened ticket**: a Barista ticket a remake made open again: not started, not completed, at the remake's version,
  announced through `ReceiveOrder`. A redelivery announces its current state while the order stays open.
- **Stale progress message**: a progress message whose remake number is below the order's current one. Cashier
  acknowledges it and changes nothing.
- **Refund**: returning the amount paid on a canceled order through `IPaymentGateway.Refund`.
- **Refund attempt**: one try to refund. The attempt advances only when a failure is recorded, so a lost save reuses the
  key.
- **Refund due**: a canceled order that is still Paid (the refund answer was never stored, or the gateway threw). The
  Orders row shows **Refund due** and **Retry refund**.
- **Refund failed**: payment status `RefundFailed` after a recorded failed refund, with `refundFailureReason`.

#### Message contracts

Barista's contract for Cashier's `OrderPlacedMessage`, `OrderCanceledMessage` and `OrderRemakeRequestedMessage` lives in
`contracts/pacts/Barista-Cashier.json` (interactions "an order placed message", "an order canceled message" and "an
order remake requested message"), Cashier's
contract for Admin's `ProductCreatedMessage`, `ProductChangedMessage` and `ProductDeletedMessage` in
`contracts/pacts/Cashier-Admin.json`
(consumer test in `NCafe.Cashier.Api.Tests/Contracts`, provider verification in `NCafe.Admin.Api.Tests/Contracts`),
and Cashier's contract for Barista's `OrderPreparationStartedMessage` and `OrderPreparedMessage`, both with `Remake`, in
`contracts/pacts/Cashier-Barista.json` (consumer test
in `NCafe.Cashier.Api.Tests/Contracts/BaristaContractTests.cs`, provider verification in
`NCafe.Barista.Api.Tests/Contracts/CashierContractTests.cs`).
Each pair uses `contracts/pacts/{Consumer}-{Provider}.json` with PactNet 5 message pacts (Pact V4). The tests are in each
service's `*.Api.Tests/Contracts` directory and run without a RabbitMQ or Pact broker.

The contract requires every property in the consumer's message record by name and JSON type, hyphenated GUIDs, and
at least one element per array. Other values can vary, and the provider can send extra properties. The pact also
checks the exchange and routing key against the real `RabbitMqPublisher` call. Shared infrastructure supplies
AMQP properties and tracing separately from the pact. The provider and infrastructure tests check `MessageId`
and `CorrelationId`, and RabbitMQ.Client supplies `traceparent`.

When changing the consumer, update its record and run the consumer tests. If the expectations changed, regenerate
the pact and run the provider tests from the repository root.

```sh
# Barista-Cashier
dotnet test src/Barista/NCafe.Barista.Api.Tests --environment NCAFE_UPDATE_CONTRACTS=true
dotnet test src/Cashier/NCafe.Cashier.Api.Tests
# Cashier-Admin and Cashier-Barista
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --environment NCAFE_UPDATE_CONTRACTS=true
dotnet test src/Admin/NCafe.Admin.Api.Tests
dotnet test src/Barista/NCafe.Barista.Api.Tests
```

The update flag applies only to that consumer run. Commit the record and pact together. If the provider fails on
a new field, it must start sending that field first.

When changing the provider, run its tests against the committed pact. If a field rename would break the consumer,
keep sending the old field while adding the new one, or change the consumer first.

For another message between the same services, add an `ExpectsToReceive` block to the pair's consumer test and a
provider scenario with the same description. For a new pair, add a consumer test and a provider test in the
respective API test projects, and add `contracts/**` to the provider's workflow paths (as in `admin-api.yml`).

PactNet 5.0.1 needs `WithHttpEndpoint` before `WithMessages` to verify message interactions.
The contract test projects use `contracts/contracts.runsettings` to set `PACT_DO_NOT_TRACK=true` in the test host's
environment before it starts, so PactNet's native library disables anonymous usage reporting.

### Workers

Each bounded context has one worker project. It runs the context's [projection](#projections) and
[outbox relay](#outbox-relay). API replicas can scale independently of the worker. The APIs handle commands and queries.

| Worker | Read model it projects | Other work the API keeps |
|---|---|---|
| `admin-worker` | Product catalog | Product commands and queries |
| `cashier-worker` | Order view | Payment gateway and consumers for product and order progress messages. The product consumer keeps the Cashier catalog. |
| `barista-worker` | Barista order view | Cashier message consumer, SignalR hub and Redis backplane |

Aspire and Docker Compose run one instance of each worker. An overlap during a restart is safe. Redis commits a
projection update only when the checkpoint matches. KurrentDB assigns each in-flight event to one relay in the
persistent subscription group and redelivers an unacknowledged event if that relay stops.

The worker's `appsettings.json` sets `EventStore:OutboxRelay:*` for its stream, group and retry settings,
and `RabbitMq:ExchangeName` for publishing. Its `ReadModels:KeyPrefix` must match the API's so the API queries
the keys written by the worker.

### Web UI

NCafe.Web is a React SPA built with Vite, Tailwind CSS v4 and shadcn/ui. At startup the browser loads `/config.json`,
which contains the gateway URLs for Admin, Cashier and Barista.

With `aspire start`, open the `web-ui` endpoint from the Aspire dashboard. The Vite dev server serves `/config.json`
using the gateway address from Aspire service discovery.

The Docker image builds the SPA and serves it with nginx. Its entrypoint writes `config.json` at container startup
from `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` and `BARISTA_BASE_ADDRESS`. Docker Compose reads the gateway URLs
on `http://localhost:5050` from `.env-local`.

For standalone development, start with
[Starting the infrastructure containers](#starting-the-infrastructure-containers).
Then run the three APIs and the three workers with their default profiles. Start the gateway with
`dotnet run --project src/Gateway/NCafe.Gateway` from the repo root. The default `public/config.json` uses the
gateway on `http://localhost:5050`. With Node.js 24, run the following commands from `src/UI/NCafe.Web` and open
`http://localhost:5173`.

```sh
npm install
npm run dev
```

### Gateway

NCafe.Gateway uses YARP to remove the route prefix and forward the request to the corresponding API. Aspire
service discovery supplies the upstream endpoints.

| Gateway path | Upstream |
| --- | --- |
| `/admin/**` | Admin API |
| `/cashier/**` | Cashier API |
| `/barista/**` | Barista API, including the SignalR hub at `/barista/orderHub` |

The gateway reuses pooled upstream connections by default. `Upstream:PooledConnectionLifetime` bounds how long a
pooled connection stays reusable; unset keeps .NET's default. Aspire sets it to `00:00:00` because its proxy
balances Barista's two replicas per TCP connection, so each forwarded request and hub connection opens a new
connection and spreads across both replicas.

Under Aspire, if every Barista replica is stopped, the Aspire proxy holds the connection open. A request such as
`GET /barista/orders` waits about 100 seconds, YARP's default activity timeout, before the gateway returns 504.
Start a Barista replica and retry.

The gateway owns CORS. Set `Cors:AllowedOrigins` to the exact origins that serve the SPA.

| Environment | Allowed SPA origins |
| --- | --- |
| Aspire | The `web-ui` endpoint from Aspire |
| Standalone development | `http://localhost:5173` |
| Docker Compose | `http://localhost:5000` and `http://localhost:5173` |

Open Swagger on the APIs' own addresses. Swagger UI and API `Location` headers use paths at the API root.

### Infrastructure

Implementations for all external dependencies are defined in this project. Like:

- EventStore Repository and Projection Service
- Outbox relay (`EventStoreOutboxRelay`), which publishes integration messages from stored events
- RabbitMQ publisher (confirmed) and consumer
- Redis read model repository and projection store
- Durable Redis read-model writer (`RedisReadModelWriter`), which returns only after the append-only file is fsynced

There are some other implementations in here as well, like a Logging decorator.

This project also contains methods for registering all the implementations for interfaces defined
in the Core project.

All the implementation types should be marked as internal, because our Application/Domain should only depend on abstractions.
The Application/Domain has no idea about the actual implementations. This is the Dependency Inversion Principle in action.

## NCafe's CQRS + Event Sourcing implementation

![CQRS and Event Sourcing in NCafe: commands append events to KurrentDB, a projection fills Redis for queries](images/ncafe-cqrs-event-sourcing.svg)

Inspired by https://codeopinion.com/cqrs-event-sourcing-code-walk-through/.

### Command

Depending on the command, the handler will instantiate the domain model (entity/aggregate), for example in `PlaceOrderHandler`.
Then the entity will be saved using `IRepository`.

For other commands, the handler will first fetch the entity by id from the repository,
then tell it to do something (ex.: `StartPreparation` or `CompletePreparation`) and then save it using the repository.

When fetching an entity, the repository will actually get all events for the specific aggregate and apply them in order. This will
re-build the current state of the entity based on the events.

The Save method in the repository sends pending events to EventStore, for example, the `OrderPrepared` event
after `CompletePreparation` is called (see the Barista.Domain project).

Commands that change an existing aggregate carry the version the screen showed, so two screens that saw the same data
cannot both write. The repository loads the aggregate at that version, or answers `409` with the problem type
`/problems/version-conflict` and "… was changed by someone else"; the screen then reloads (or, in Cashier, starts the
order again) and never re-sends the write by itself. Domain conflicts, such as placing an empty order, are also `409`
but keep the default problem type and their own reason. A command without a version is a `400`. The reads that carry a
version are Admin's `GET /products`, Barista's and Cashier's `GET /orders`, and Cashier's `GET /orders/ready`. Barista's
live `ReceiveOrder` message carries it too, with the ticket's `remake`. The cart gets the order's version from the
`POST /orders`, `/orders/add-item` and `/orders/remove-item` responses. Add-item also returns the line's name and unit
price as the order stores them. The Pickup board sends the version from `GET /orders/ready` with the hand-over.
Cashier's `POST /orders/remake` returns `202` with the order's next version and its remake number.
`GET /cashier/products` shows each product's Admin revision, which no Cashier command sends back. Barista's
`POST /orders/started` returns `202` with the version the screen sends with Complete.
A write with no screen version uses `IRepository.GetLatest`: Cashier records Barista's order progress that way, and also
records a payment answer after `PayForOrder` already charged at the screen's version. The append still fails if another
write landed first.

The Barista screen shows `GET /orders` corrected by its ledger, because a GET can read the projection before it applied a
write the screen already saw. Hub copies include placements, remakes, redelivered announcements while the order is open,
and starts (`OrderStarted`). Completions come from the page's own Complete or from `OrderCompleted` on the hub; a copy
at or below that completion revision is never shown again, and a remake reopens the ticket at a higher version so that
copy is shown again. A failed own Complete re-stamps only an announcement of the same preparation (version at or below
the one sent), so a later remake completed elsewhere is not brought back. A start the screen saw confirmed is never
undone within the same preparation; a remake opens the next preparation unstarted, at a higher version. An order the hub
said was canceled is never shown again, a remake announcement included. An order a GET lacks is shown only if the hub
announced it after that GET was sent. Starting or completing a ticket never cancels a reload. The ledger and the GET log
last as long as the screen's cached list: until the tab reloads, or 5 minutes after leaving the page.

The Pickup board keeps the versions it handed over or saw refused as stale in its cached query so a GET that reads a
lagging projection cannot bring a name back.

Command handlers never publish to RabbitMQ. The [outbox relay](#outbox-relay) publishes integration messages from the
stored events, so placing an order succeeds even while the broker is down.

### Query

This is the simplest part of the system. The handlers will use a read model repository (`IReadModelRepository<T>`, which is
read-only) to return one or more items from the query database, Redis. The data in this database comes from a projection
service, described below.

### Projections

Each context's worker runs a projection service (a .NET `BackgroundService`) for its read model. It subscribes
to the service's own EventStore category stream, such as `$ce-baristaOrder`, and applies mapped events to the read model
in Redis. Cashier's order view starts at `OrderPlaced` and skips cart events. Cashier keeps its product catalog from
Admin's product messages (see "Web API" above), with no checkpoint, so it cannot rebuild itself.

**Checkpoints.** A projection stores the position of the last event it applied, its checkpoint, next to its read models. A
commit is one Redis script that writes the changed read model and the new checkpoint together, and only if the stored
checkpoint is still the one the projection expects. So a read model change and its checkpoint are saved together or not at
all.

**Restart and resubscribe.** On start, a projection reads its checkpoint and subscribes to the stream after it, so a restart
resumes where it stopped and does not replay the whole stream. When anything fails (EventStore or Redis goes away, a handler
throws), the projection logs an Error, waits, and subscribes again after the stored checkpoint. The wait starts at
`EventStore:Resubscribe:InitialDelay` (default 1 second), doubles after each further failure and stops growing at
`EventStore:Resubscribe:MaxDelay` (default 30 seconds).

**A failing handler stalls its projection.** The checkpoint never moves past an event whose handler fails, so the projection
retries that event, with an Error in the log each time, and never skips to later events. Someone has to fix the handler or the
data. This is by design: a read model that silently skips an event is wrong without anyone knowing.

**Two instances are safe.** Several instances of one worker can share the same read models. Each event is applied once, and the
checkpoint never moves backwards: an instance that finds a stored checkpoint at or past its event skips that event.
See [Several Barista instances](#several-barista-instances).

**Keys.** Each projection keeps its read models and its checkpoint in one Redis hash. `ReadModels:KeyPrefix` (lowercase letters,
digits and `-`) names each service's part of Redis, so services can share one Redis without sharing keys.

| Key | Fields |
|---|---|
| `admin:product` | one field per product id, holding the product as JSON, plus `$checkpoint` |
| `cashier:product` | one field per product id, holding the product as JSON with Admin's revision; deleted products stay as tombstones at the delete's revision; written by the product consumer, no checkpoint |
| `cashier:order` | one field per placed order id, holding the order view as JSON, plus `$checkpoint` |
| `barista:baristaOrder` | one field per order id, holding the order as JSON, plus `$checkpoint` |

**When Redis goes back in time.** Redis writes an append-only file every second (`appendonly yes`, `appendfsync everysec`),
so a crash or kill loses about one second of commits. A lost commit, a deleted key or a Redis restored from an older backup
moves a projection's read models and its checkpoint back together, so the read side stays consistent, only older. A projection
notices at its next mapped event: it finds a checkpoint other than the one it expects, logs an Error saying the read side changed,
subscribes again from the stored checkpoint (from the start if the key is gone) and rebuilds what was lost. Until that next
event, an idle projection does not notice and the API serves the older read side. To rebuild a projected read side on
purpose, delete its key and trigger a mapped event or restart the worker. For example, run `DEL cashier:order`, then place
an order or restart `cashier-worker`. The `cashier:product` catalog needs the recovery described below.

Cashier's catalog has no checkpoint and cannot rebuild automatically. Its acknowledged writes survive a crash because
Cashier fsyncs each write before acknowledging the message. If only the catalog is lost and Admin's product history
survives, wait until Cashier's product queues are bound. Run the Admin relay with a fresh
`EventStore:OutboxRelay:GroupName` on `$ce-product` to replay creates, edits and deletes from the start. Keep the
existing relay group and its parked events. Cashier keeps the highest revision of each product, including tombstones.

<a id="reset-together"></a>**Reset KurrentDB, RabbitMQ and Redis together.** The checkpoints are positions in KurrentDB's
streams: if you delete KurrentDB's data but keep Redis, the projections skip new events up to their old positions. The stores
are linked in more ways: each outbox relay's checkpoint in KurrentDB moves past an event once RabbitMQ has confirmed its
message, so it is past messages that only RabbitMQ or Cashier's catalog in Redis now holds. Losing Redis does not rewind
Admin's relay, and the relay does not replay products it already acknowledged. Barista's queue and Cashier's order
progress queues hold messages for orders that live in KurrentDB, and Cashier's product queues hold messages for products
that live in KurrentDB. To start the demo with empty data, reset all three stores together. With Docker Compose, use
the [full reset](#full-reset). Under Aspire, stop the AppHost and delete its three volumes together
(`ncafe.apphost-<hash>-eventstore-data`, `ncafe.apphost-<hash>-rabbitmq-data` and `ncafe.apphost-<hash>-redis-data`).

Glossary:

- **Worker**: the host that runs a bounded context's projection and outbox relay.
- **Checkpoint**: the position (in the `$ce-` stream) of the last event whose change is committed to the read side, stored in
  the projection's hash under `$checkpoint`.
- **Known checkpoint**: the checkpoint a running subscription believes Redis holds: the one it subscribed after, moved forward
  by each commit or skip.
- **Key prefix**: the per-service namespace of the read side in Redis (`ReadModels:KeyPrefix`).
- **Commit**: one Redis script that writes a read model and its checkpoint together, only if the stored checkpoint equals
  the known checkpoint.
- **Version**: the stream revision of an aggregate's last event (the first event is 0). Admin products, Barista orders,
  and Cashier's order view show it. Cashier's write responses return it except for hand-over, which returns an empty
  `202`. Commands send the version back. Admin's product messages carry it, and Cashier's catalog keeps the highest
  per product.
- **Order view**: Cashier's read model of a placed order (`cashier:order`). It starts when the cart becomes a placed
  order and uses the total carried by `OrderPlaced`. It also holds `payment`, `paidAt`, `paymentDeclineReason`,
  `canceledAt`, `refundFailureReason` and `remake`. Abandoned carts never appear.
- **Order status** is Placed, Preparing, Completed, HandedOver or Canceled. Redis and the API write the status by name.
- **Ledger (Barista page)**: what one Barista screen learned itself (announced orders including redelivered copies and
  pushed starts, completions from its own Complete or from `OrderCompleted`, cancels from the hub, and writes refused
  with a version conflict), kept beside the last fetched list so a GET that read a lagging projection cannot undo it.
- **GET log (Barista page)**: the orders GETs one Barista screen sent (the newest one's send order and the ledger clock
  it covers) and the newest that failed, kept with the ledger; it decides the load alert and whether a version conflict
  still needs its reload.
- **Board reconcile**: the Barista page's own reload of `GET /orders` every 10 s while visible, on show, and on hub
  reconnect or restart after close, so a missed hub message or a lagging projection is corrected without a click.
- **Latest load (`GetLatest`)**: loading an aggregate at its current revision, for a write no screen made at this
  revision: an integration message, or a payment gateway's answer recorded after `PayForOrder` checked the screen's
  version. `Save` still appends at the loaded revision, so a write that raced in is rejected, not lost.

## Running the checks

The [PR workflow](.github/workflows/pr.yml) runs the .NET checks from the repository root. Start Docker first so
Testcontainers can launch the backend test dependencies. Run these commands from the root in a shell such as Git Bash.

```sh
dotnet restore
dotnet build -c Release --no-restore -p:CopyLocalLockFileAssemblies=true
dotnet test -c Release --no-build \
  --logger console --logger trx --logger html \
  --logger "GitHubActions;summary.includePassedTests=true;summary.includeSkippedTests=true" \
  --results-directory ./TestResults --blame \
  -- RunConfiguration.CollectSourceInformation=true
```

Run the web checks from `src/UI/NCafe.Web`.

```sh
npm ci
npm run lint
npm test
npm run build
```

## Run with .NET Aspire

.NET Aspire is an opinionated, cloud ready stack for building observable, production ready, distributed applications.

You need the .NET 11 SDK, Node.js 24 and Docker. Set `NCafe.AppHost` as the startup project in your IDE and run it,
or run it from the repo's root folder with the Aspire CLI:

    aspire run

Aspire starts EventStore, RabbitMQ, Redis, the three APIs, the three workers (one instance each), the gateway and the
Web UI (`web-ui`, a Vite dev server).
It prints a link to the dashboard. Barista runs as two replicas, each with its own dashboard row and
`service.instance.id`. For `aspire wait`, use the replica's name from the dashboard.

## Run with docker

In order to run the solution, you need the following:

- .NET 11 SDK
- Docker

### Starting the infrastructure containers

The infrastructure Compose file runs KurrentDB 26.1.1 (the event store), RabbitMQ 4.4 and Redis.

If you're upgrading an existing Compose setup from RabbitMQ 3.9 or EventStoreDB 20.10, do the [full reset](#full-reset)
below once. The stores hold linked state (see [Projections](#projections)). The full reset discards stored products
and orders.

Run the following command (repo's root folder):

    docker compose -f infrastructure-compose.yaml up -d

This starts EventStore, RabbitMQ and Redis. Redis has no password, so it listens on `127.0.0.1:6379` only.

<a id="full-reset"></a>To start over with empty data, remove the containers together with this Compose project's volumes. This resets
KurrentDB, RabbitMQ and Redis together, as they must be: Redis's checkpoints are positions in KurrentDB, the outbox
relays' checkpoints in KurrentDB have moved past messages that only RabbitMQ or Cashier's product catalog in Redis holds,
and Barista's and Cashier's queues hold messages for orders and products that live in KurrentDB. A partial reset either
loses orders (RabbitMQ alone: orders the relay already published but Barista never received) or creates orders without
a Cashier history (KurrentDB and Redis alone: Barista still receives the queued messages). Compose finds the project's own volumes itself. If you started Compose with `-p`, pass the same option
to every Compose command here. The commands are the same in bash and PowerShell.

    docker compose -f infrastructure-compose.yaml down -v
    docker compose -f infrastructure-compose.yaml up -d

Emptying Redis alone (`redis-cli FLUSHALL`) clears every read model. The projections replay their events on restart.
Cashier's product catalog stays empty until product messages arrive. See the [catalog recovery](#projections) above.

### Starting the microservices

You can start the microservices via the dotnet CLI or your favorite IDE/code editor.
If you're using Visual Studio you can also set multiple startup projects by going to solution properties.

For Docker, run the build script in the root folder to publish the three APIs, the three workers and the gateway.

    chmod +x build.sh
    ./build.sh

If you're on Windows:

    .\Build.ps1

Build and start the containers with both Compose files:

    docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build

Open the Web UI at `http://localhost:5000`. It calls the gateway on `http://localhost:5050`.

### Starting the Web UI with Vite

To develop the Web UI with Vite and run the APIs, workers and gateway in Docker, publish the .NET projects as above, then run:

    docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build --scale web-ui=0

Run the npm commands in [Web UI](#web-ui). Vite on `http://localhost:5173` uses the same gateway on port 5050.

### Swagger

- **Admin**: [http://localhost:5010/swagger/index.html](http://localhost:5010/swagger/index.html)
- **Cashier**: [http://localhost:5020/swagger/index.html](http://localhost:5020/swagger/index.html)
- **Barista** in Compose uses [port 5030](http://localhost:5030/swagger/index.html) and [port 5031](http://localhost:5031/swagger/index.html).

## NCafe in action

1. Start the React SPA as described in [Web UI](#web-ui)
2. Create a new product in the Admin page
3. Place an order in the Cashier page
4. Take payment in the dialog that opens. To try a decline, choose **Use declining test card**, then **Charge** in the
   same dialog. To retry later, choose **Pay later** and reopen the dialog with **Take payment** from the Orders row.
   To try a failed refund, pay with **Use refund-failing test card** (`tok_refund_fail`).
5. Start the order in the Barista page (optional), then complete it
6. Choose what to try with the completed order. Hand it over on the Pickup page, leave it Completed for a remake,
   or choose **Cancel** on its Orders row and confirm. Canceling a Paid order shows **Refunded**. With the
   refund-failing card, it shows **Refund failed** and **Retry refund**. Every open Barista tab drops a canceled ticket.
   To empty a separate cart, choose **Cancel order** on the Current order card.
7. To try a remake, use a Completed or Handed over order. On its Orders row, **Remake** asks "Remake {name}'s order?"
   ("Barista makes it again at no charge. It leaves the pickup board until it is ready again."). Choose **Remake order**
   to confirm or **Keep order** to close the dialog. The toast says "{name}'s order is being remade". The row shows
   Placed with a **Remake** badge (**Remake 2** for a second remake) and keeps its payment badge. Open Barista tabs show
   the ticket again with a **Remake** mark and the toast `Remake · {name}`. Start and complete it, then hand it over
   on the Pickup page. To try a refund on the remade order, cancel it before that hand-over.

![NCafe in action: create and edit a product, place and pay for Sam's order, start and complete it in Barista, hand it over at Pickup](images/ncafe-in-action.gif?raw=true)

The GIF is recorded by `tools/demo-gif/record.mjs` with Playwright, against the running app with empty data. The
comment at the top of the script says how to run it.

Or, you can use Swagger for example:

1. Create a product via the POST `/products` endpoint in **Admin**
2. Get the product ID from GET `/products` in **Cashier** once the product appears in Cashier's catalog.
3. Create an order via the POST `/orders` endpoint in **Cashier**, it will return the order's `id` and `version`
4. Add item(s) to the order via the POST `/orders/add-item` in **Cashier**, sending the `version` the last Cashier
   response returned; each response returns the next one
5. Place the order via the POST `/orders/place` endpoint in **Cashier**, again with the last returned `version`; the
   response is `{version, total}`
6. Take payment via POST `/orders/pay` in **Cashier** with that `version` and a `paymentToken` (optional: first
   `tok_decline`, then pay again with the returned `version` and any other token; or use `tok_refund_fail`); the response
   is `{version, payment, declineReason}`
7. Optionally start the order via the POST `/orders/started` endpoint in **Barista**, with the `version` from
   Barista's GET `/orders`. Start returns the `version` to use for Complete
8. Complete the order via the POST `/orders/prepared` endpoint in **Barista**, with the last `version`
9. In **Cashier**, leave the order Completed for a remake, hand it over, or cancel it. To hand it over, POST to
   `/orders/hand-over` with the `version` from GET `/orders/ready`. To cancel, use the row from GET `/orders`.
   Copy its `id` into `orderId` and send it with the row's `version` to POST `/orders/cancel`. The response is
   `202 {version, payment, refundFailureReason}`. If payment is `RefundFailed`, POST to `/orders/refund` with the same
   `orderId` and the `version` from the cancel response.
10. To remake a completed or handed-over order, copy the row's `id` from Cashier's GET `/orders` into `orderId`.
    Send it with the row's `version` to POST `/orders/remake` in **Cashier**. The response is `202 {version, remake}`.
    The order is Placed again, and Barista's GET `/orders` lists it with its `remake`. Start and complete it as in
    steps 7 and 8, using the `version` Barista shows. To try a refund, cancel the paid order before its next hand-over.

### EventStore

Open KurrentDB's Stream Browser to inspect events. With Compose, use [port 2113](http://localhost:2113/).
With Aspire, open the `eventstore` endpoint from the dashboard.

![EventStore Screenshot](images/eventstore.png?raw=true)

### RabbitMQ

Open the RabbitMQ management UI to inspect queues. With Compose, use [port 15672](http://localhost:15672/).
The login is set by `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS` in
[infrastructure-compose.yaml](infrastructure-compose.yaml).
With Aspire, open the RabbitMQ management endpoint from the dashboard.

### Stopping everything

Run the following command:

    docker compose -f services-compose.yaml -f infrastructure-compose.yaml down
