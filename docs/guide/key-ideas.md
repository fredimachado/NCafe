# The ideas in plain words

::: tip In short
NCafe uses about twenty ideas that come up again and again in large systems. This page explains each one in a few
sentences, with a café example, and links to the page that goes deeper. Read it once from top to bottom. Come back
to it when a word on another page is unfamiliar.
:::

## Splitting the café into services

**Service.** A program that does one job and runs on its own. NCafe has three: Admin (the menu), Cashier (the counter)
and Barista (the drinks). Building a system from many small services is called
[microservices](https://en.wikipedia.org/wiki/Microservices).
→ [Microservices](/concepts/microservices)

**Bounded context.** The part of the business one service is responsible for, with its own words and rules. "Order"
means a cart, a payment and a pickup to Cashier, but only a ticket to make to Barista. Each service keeps its own idea of
an order. The term comes from [domain-driven design](https://en.wikipedia.org/wiki/Domain-driven_design).
→ [Microservices](/concepts/microservices)

**API.** The set of web addresses a service answers, such as `POST /orders/place`. The web UI calls them over
[HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview), the same protocol your browser uses to load pages.
→ [HTTP APIs](/concepts/http-apis)

**Gateway.** One front door for all the APIs. The web UI only knows the gateway's address, and the gateway forwards
each request to the right service.
→ [Gateway](/services/gateway)

## Storing what happened

**Event.** A fact about something that already happened, named in the past tense: `OrderPlaced`, `OrderPaid`,
`ProductDeleted`. An event is never changed or deleted after it is stored.
→ [Event sourcing](/concepts/event-sourcing)

**Stream.** The list of events for one thing, in order. Sam's order has its own stream: `OrderCreated`, `OrderItemAdded`,
`OrderPlaced`, `OrderChargeRequested`, `OrderPaid`, and so on.
→ [Event sourcing](/concepts/event-sourcing)

**Event sourcing.** Storing the streams of events as the record of truth, instead of a table row with the latest
values. To know the current state of Sam's order, the service reads the stream and replays the events in order. A bank
statement works the same way. Your balance is the sum of all the lines.
→ [Event sourcing](/concepts/event-sourcing)

**Aggregate.** The object in the code that owns one stream and its rules, for example an `Order`. You ask it to do
something ("place yourself"), it checks the rules ("not if the cart is empty"), and it records new events.
→ [Event sourcing](/concepts/event-sourcing)

## Reading data quickly

**Command and query.** A command asks the system to change something ("place this order"). A query asks a question and
changes nothing ("which orders are open?").
→ [CQRS](/concepts/cqrs)

**CQRS.** Command Query Responsibility Segregation means that commands and queries use different models. Commands
work with aggregates and events. Queries read prepared data that was built for the screen.
→ [CQRS](/concepts/cqrs)

**Read model and projection.** A read model is that prepared data, for example the list of open orders, stored in Redis,
a fast database that keeps its data in memory. A projection is the background code that reads events and keeps the
read model up to date. It remembers how far it has read with a **checkpoint**, like a bookmark.
→ [Projections and read models](/concepts/projections)

**Eventual consistency.** Because the projection runs in the background, a read model can lag a fraction of a second
behind the events. It catches up soon. Software calls this
[eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency). NCafe's screens are written to cope with it.
→ [Projections and read models](/concepts/projections)

## Talking between services

**Message and message broker.** A message is a note one service sends another, such as `OrderPlacedMessage`. A
[message broker](https://en.wikipedia.org/wiki/Message_broker) (NCafe uses RabbitMQ) receives messages, keeps them in
**queues** and hands them to the services that want them, even if those services were down when the message was sent.
→ [Messaging with RabbitMQ](/concepts/messaging)

**Acknowledgement.** When a service has finished handling a message, it tells the broker "done". Until then, the broker
keeps the message and will deliver it again if the service crashes.
→ [Messaging with RabbitMQ](/concepts/messaging)

**At-least-once delivery and idempotency.** Because of retries, a message can arrive twice. A handler is
[idempotent](https://en.wikipedia.org/wiki/Idempotence) when handling the same message twice has the same effect as
handling it once. NCafe's message handlers are written that way.
→ [Duplicates and idempotency](/concepts/idempotency)

**Outbox.** A way to make sure a message is sent if, and only if, the change it describes was saved. NCafe saves only
the event. A separate **relay** in the worker reads saved events and publishes the messages, retrying until the broker
accepts them.
→ [The outbox](/concepts/outbox)

## When two people act at once

**Version and conflict.** Each stream has a version number that goes up by one with every event. Screens send back the
version they saw. If someone else changed the order in the meantime, the versions do not match, the API answers
**409 Conflict**, and the screen reloads. This is called
[optimistic concurrency](https://en.wikipedia.org/wiki/Optimistic_concurrency_control).
→ [Versions and conflicts](/concepts/concurrency)

**Live updates.** Normally a page only learns about changes when it asks. The Barista page also keeps a connection open,
and the server pushes new orders down it the moment they arrive. NCafe uses
[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) over
[WebSockets](https://developer.mozilla.org/docs/Web/API/WebSockets_API) for this.
→ [Live updates](/concepts/real-time)

## Running and watching it

**Container.** A packaged program with everything it needs to run. KurrentDB, RabbitMQ and Redis run in
[Docker](https://docs.docker.com/get-started/docker-overview/) containers, so you do not have to install them.
→ [What to install](/run/prerequisites)

**.NET Aspire.** A tool that starts every piece of NCafe with one command, wires up their addresses and shows a
dashboard with each program's logs and traces.
→ [Run with Aspire](/run/aspire)

**Observability and traces.** Observability means you can tell what a running system is doing from what it reports. A
**trace** follows one request through every service it touches, so you can see Sam's order go from Cashier to Barista
and back on one timeline.
→ [Observability](/concepts/observability)

**Contract test.** A test that checks two services agree on the shape of a message, without running both at the same
time.
→ [Contract testing](/concepts/contract-testing)
