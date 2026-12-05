# Microservices

::: tip In short
A microservice is a small program that does one job, owns its own data, and talks to other services only through
agreed messages or APIs. NCafe has three: Admin, Cashier and Barista. This page explains why you would split a
system that way, what it costs, and the rules NCafe follows to keep its services independent.
:::

## One program or many?

The simplest way to build the café would be one program with one database. The menu, the orders and the barista's
queue would all be tables in the same database, and any part of the code could read any table. That is called a
[monolith](https://en.wikipedia.org/wiki/Monolithic_application), and for most small systems it is the right choice.

Problems start when the system and the team grow:

- One change to the menu code means testing and redeploying the whole program, the barista's part included.
- If the barista's screen gets busy, you can only run more copies of the whole program, not just the busy part.
- Any code can read any table, so over time everything depends on everything. Changing one table breaks code you did
  not know existed.

[Microservices](https://en.wikipedia.org/wiki/Microservices) split the system along the lines of the business. Each
service has its own code, its own data and its own deployment. NCafe's split follows the people in the café:

| Service | Owns | Runs as |
|---|---|---|
| [Admin](/services/admin) | The products: name, description, price | One API, one worker |
| [Cashier](/services/cashier/) | Orders as the counter sees them: cart, payment, cancel, refund, remake, pickup. Also its own copy of the menu. | One API, one worker |
| [Barista](/services/barista/) | Tickets to make: what to prepare, started or not, completed or not | Two copies of the API, one worker |

Barista runs as two copies to show how two instances of one service share the work: one queue, one read model, and
live updates passed between them through Redis. Admin and Cashier run one copy each. With microservices, you choose the
number of copies for each service on its own.

## Bounded contexts: the same word, different meanings

To Cashier, an order is a cart that becomes a placed order, gets paid, and is handed over. To Barista, an order is a
ticket: items to make, and a customer name to call. Barista knows nothing about payments, and its board shows no
prices.

[Domain-driven design](https://en.wikipedia.org/wiki/Domain-driven_design) calls each of these areas a
[bounded context](https://martinfowler.com/bliki/BoundedContext.html), a boundary inside which a word has one exact
meaning. In NCafe each service is one bounded context, and each has its own types for the same idea. An
[aggregate](/concepts/event-sourcing#aggregates-the-object-that-guards-one-stream) is the object in the code that
holds one order's rules and history:

- Cashier's aggregate is `Order`
  ([source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Entities/Order.cs)).
- Barista's aggregate is `BaristaOrder`
  ([source](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Entities/BaristaOrder.cs)).

Even the messages are declared twice. Cashier has its own `OrderPlacedMessage` record and Barista has its own, each in
its `Messages` folder. No shared library ties them together. A [contract test](/concepts/contract-testing) checks that
the two still agree.

## The integration rule

NCafe follows one rule strictly:

> A service reads and writes only its own streams and its own Redis keys. Everything between services is an
> integration message on RabbitMQ.

You can see the rule in the data:

- Each service's events live in its own [streams](/concepts/event-sourcing) in KurrentDB: `product-…` for Admin,
  `order-…` for Cashier, `baristaOrder-…` for Barista.
- Each service's read models, the data prepared for its screens, live under its own key prefix in Redis: `admin:`,
  `cashier:` and `barista:`. The prefix is the `ReadModels:KeyPrefix` setting in each API's and worker's
  `appsettings.json`.

So how does Cashier know the menu? It keeps its own copy. Admin publishes `ProductCreatedMessage`,
`ProductChangedMessage` and `ProductDeletedMessage`, and Cashier stores what it needs from them in `cashier:product`.
[Product catalog](/services/cashier/catalog) explains how that copy stays correct.

```mermaid
flowchart LR
  subgraph Admin
    AK[("product streams")]
  end
  subgraph Cashier
    CK[("order streams")]
    CP[("cashier:product")]
  end
  subgraph Barista
    BK[("baristaOrder streams")]
  end
  Admin -- "product messages" --> Cashier
  Cashier -- "order placed, canceled, remake" --> Barista
  Barista -- "preparation started, prepared" --> Cashier
```

::: details Deeper: why not let Cashier read Admin's streams directly?
An earlier version of NCafe did exactly that. Cashier subscribed to Admin's `$ce-product` stream in KurrentDB. It
worked, but it broke the rule. NCafe moved to messages for these reasons:

- Admin's events stay private. Admin's outbox mapper decides what is public, and the contract test pins that shape.
  Admin can rename or split its events without breaking Cashier.
- Each consumer gets its own durable queue, its own dead-letter queue and its own retry policy. A direct stream read
  gives none of that.
- Cashier does not depend on Admin's storage, stream names or event types, so either side can change its event store
  or schema alone.
- Cashier and Barista already talk through RabbitMQ, so all service-to-service traffic uses one transport.
:::

Today only code review enforces this rule. [Security in a real system](/beyond/security) shows how the broker and
Redis could enforce it too.

## Talking without waiting

Services in NCafe never call each other's APIs. They send messages through [RabbitMQ](/concepts/messaging), and the
sender does not wait for an answer. When Cashier places an order, it does not know or care whether Barista is running.
The message waits in Barista's queue until a Barista copy takes it.

This is what Gregor Hohpe's coffee shop does. The cashier writes the order on a cup and moves on. It also means each
service can be stopped, restarted or scaled without the others noticing, apart from messages arriving a little later.

[Sagas](/concepts/sagas) explains how a process that spans services works without a shared transaction.
[Calling another service directly](/beyond/calling-services) covers what to add when a service must wait for an
answer.

## What it costs

Microservices are not free. NCafe shows the costs as clearly as the benefits:

- **More moving parts.** Instead of one program and one database, you run three APIs, three workers, a gateway, a
  web UI, KurrentDB, RabbitMQ and Redis. Tools like [Aspire](/run/aspire) and [observability](/concepts/observability) exist
  to make that manageable.
- **Data is copied and lags.** Cashier's menu is a copy of Admin's, and it is a moment behind. Screens have to cope
  with data that is [eventually consistent](https://en.wikipedia.org/wiki/Eventual_consistency).
- **Messages can arrive twice or out of order.** Every handler has to be
  [idempotent](/concepts/idempotency), and every service has to accept messages in any order.
- **Failures are partial.** One service can be down while the others run. [When things go wrong](/operations/failures)
  describes what NCafe does about each case.

For a real café of this size, a monolith would be simpler. NCafe is split on purpose so you can see these problems
and their solutions in a small codebase.

[Where to split services](/beyond/boundaries) covers how to choose the lines between services, and the signs that
they were drawn in the wrong place.

## Learn more

- Martin Fowler and James Lewis, [Microservices](https://martinfowler.com/articles/microservices.html)
- Martin Fowler, [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html)
- Microsoft, [.NET microservices architecture guide](https://learn.microsoft.com/dotnet/architecture/microservices/)
- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
