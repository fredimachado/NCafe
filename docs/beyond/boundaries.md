# Where to split services

::: tip In short
A split between services is hard to move once it is made, so it should follow the business, not the code. This page
shows how to find good lines, the signs that a split went wrong and left a "distributed monolith", what services can
safely share, using NCafe's `src/Common` as the example, and two safer ways to get there: a modular monolith first,
and a strangler fig to move out of an old system.
:::

## A café that grew

Picture the café after two good years. It now sells beans online, runs a loyalty card and has a second shop. The owner
hires a developer, who asks where the new code should go. Should loyalty points live in Cashier? Should the online shop
get its own service, or share Cashier's orders?

A wrong answer costs a lot. If the online shop gets its own service but reads Cashier's orders directly, the two can
never change apart. Moving a boundary later means moving data, messages and teams, not just a class.
[Microservices](/concepts/microservices) explains bounded contexts and NCafe's integration rule. This page is about
deciding where those contexts start and end.

## Find the lines in the business

Good boundaries come from how the business works, not from the database tables or the layers of the code. Three
questions help.

**Does a word change its meaning?** To the cashier, an order has a price and a payment. To the barista, it is a ticket
with drinks and a name to call. Where a word changes meaning, there is probably a
[bounded context](/concepts/microservices#bounded-contexts-the-same-word-different-meanings) boundary.

**Who owns the decision?** The manager sets prices. The cashier takes payment. The barista decides when a drink is
ready. The service that holds a decision should belong to the people who make it. NCafe follows this: Admin owns
prices, Cashier owns payment, Barista owns preparation.

**What changes together?** Rules that always change in the same week, for the same reason, belong in the same
service. Rules that change at different speeds, for different people, can live apart. The menu changes when the
manager says so, the bar's routine when the baristas find a better one.

[Event Storming](https://www.eventstorming.com/), a workshop created by Alberto Brandolini, helps answer these
questions. Business people and developers put one note on a wall for each thing that happens, such as "order placed",
then look for where the language and the owners change.

[Conway's law](https://en.wikipedia.org/wiki/Conway%27s_law) adds that a system tends to copy the structure of the
teams that build it, so a boundary that forces two teams to release together will fight you.

## Signs of a distributed monolith

A **distributed monolith** is a system split into services that still cannot change or run apart. It has the costs of
microservices, such as networks, copies and partial failures, without the freedom. These are the usual signs, and
where NCafe stands on each:

| Sign | What it looks like | NCafe today |
|---|---|---|
| Services deploy together | One feature needs three services released in a fixed order | Each service has its own workflow, image and version tag (`adm-`, `cas-`, `bar-`) |
| Chatty synchronous calls | A request waits on a chain of calls to other services, so one slow service slows all | None. Services never call each other. They send messages through RabbitMQ |
| A shared database | Services read and write each other's tables | One KurrentDB, one Redis and one RabbitMQ serve all three, but each service touches only its own streams and keys |
| One change touches many services | Renaming a field means pull requests in every service | A message change touches its sender and receiver, and the [contract test](/concepts/contract-testing) catches a mismatch. A change in `src/Common` reaches all three |
| A shared domain library | One `Order` class used by every service | None. Cashier has `Order`, Barista has `BaristaOrder`, and each side declares its own message records |

NCafe shares database servers, not data. A real system would at least give each service its own credentials, so the
server enforces the integration rule, not only good manners.

## What is safe to share

Sharing code is not wrong in itself. The question is what a change to the shared code forces on the services that
use it.

Technical plumbing is safe to share: logging setup, retry helpers, a wrapper around the broker's client. It changes
for technical reasons and says nothing about cafés. It is safest as a versioned package, such as a
[NuGet](https://learn.microsoft.com/nuget/what-is-nuget) package, so each service upgrades when it is ready.

Domain models are not. A shared `Order` class forces every service to agree on what an order is, which is what bounded
contexts free them from. Contracts as shared classes are risky too. A library of message records looks tidy, but then
no service can add a field until every other service takes the new library, and they end up released together. Share
the shape of a message, written down as a schema or a pact file, not the class.

## `src/Common` as a worked example

NCafe's [src/Common](https://github.com/fredimachado/NCafe/tree/main/src/Common) holds three projects that the services
use. [Project map](/reference/project-map#common) lists what is in them.

- `NCafe.Core` holds base types such as `AggregateRoot`, `Event`, `IRepository`, `IBusMessage` and the exception
  categories. None of them knows about coffee, orders or products.
- `NCafe.Infrastructure` holds the KurrentDB, RabbitMQ and Redis code. Every type in it is internal except
  `DependencyRegistration`, so services can only use it through the Core interfaces.
- `NCafe.Shared` holds the live-update types `Order`, `CompletedOrder` and `CanceledOrder`. Only `NCafe.Barista.Api`
  references it.

So `src/Common` shares no domain types and no message contracts. The messages are declared twice on purpose.

Three things would need work in a real system:

- **Project references, not packages.** Every API and worker references `src/Common` directly. Each service's
  workflow runs on any change under `src/Common/**`, so one change there rebuilds and republishes all three.
- **Plumbing that reaches the data.** The base `Event` record decides part of the JSON that every service stores, such
  as the event's version. A change to it is a change to three services' stored events, even though it looks like a
  small refactor.
- **`NCafe.Shared` belongs to Barista.** It is the shape of Barista's own screen updates. Keeping it in Common
  invites other services to use it.

::: details Deeper: the class name is part of the contract
Sharing no code does not mean sharing nothing. NCafe builds the routing key from the message class name in snake case,
so both copies of `OrderPlacedMessage` must keep that exact name to meet at `order_placed_message`. A consumer's copy
also names the exchange it comes from, with `[Message("cashier")]`. Renaming one copy breaks delivery, and the
[contract test](/concepts/contract-testing) is what notices.
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqWireFormat.cs))
:::

## Start with a modular monolith

You do not have to start with separate services. A **modular monolith** is one program, deployed as one unit, whose code
is split into modules along the same business lines. Each module owns its data, perhaps as its own database schema, and
the others reach it only through its public interface or its events.

You get most of what boundaries are for, without the network, the copies and the partial failures. Moving a boundary
is a refactor in one repository. When a module needs to scale or release on its own, you lift it out, and its
interface becomes its API or its messages. Martin Fowler's
[MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html) makes this case, and
[Which to start with](/concepts/microservices#which-to-start-with) compares the two and gives the author's advice:
start here.

## Move out with a strangler fig

Many teams start from an old monolith that already works. Rewriting it all at once is risky. The
[strangler fig](https://martinfowler.com/bliki/StranglerFigApplication.html) pattern replaces it a piece at a time,
like the fig vine that grows around a tree until it stands on its own.

```mermaid
flowchart LR
  U["Screens"] --> P["Router or gateway"]
  P -- "/loyalty" --> N["New Loyalty service"]
  P -- "everything else" --> M["Old monolith"]
  M -- "events" --> N
```

A router sits in front of the old system. You build one new service and send its routes to it. The old system
publishes events, so the new service can keep the data it needs. Piece by piece, more routes move, until nothing
calls the old code.

NCafe's [gateway](/services/gateway) already does the routing part. It forwards `/admin`, `/cashier` and `/barista` by
path, so a new service could take over a path with one more route.

## Where NCafe stands

NCafe was split from the start, to show the problems of microservices in a small codebase. Its lines follow the café's
roles. If it were a real product, the first changes would be:

1. Give each service its own credentials in KurrentDB, Redis and RabbitMQ, limited to its own streams, keys and queues.
2. Publish `NCafe.Core` and `NCafe.Infrastructure` as versioned packages, so a change there no longer releases every
   service.
3. Move `NCafe.Shared` into Barista.

<div class="deeper">

**Go deeper:** [Contract testing](/concepts/contract-testing) shows how two copies of one message stay in step, and
[Changing events and messages](/beyond/changing-events) covers how to change them without releasing both sides
together.

</div>

## Learn more

- Microsoft, [Identify microservice boundaries](https://learn.microsoft.com/azure/architecture/microservices/model/microservice-boundaries)
- Martin Fowler, [Strangler Fig Application](https://martinfowler.com/bliki/StranglerFigApplication.html)
- Alberto Brandolini, [EventStorming](https://www.eventstorming.com/)
- Shopify Engineering, [Deconstructing the Monolith](https://shopify.engineering/deconstructing-monolith-designing-software-maximizes-developer-productivity)
- Sam Newman, [Monolith to Microservices](https://samnewman.io/books/monolith-to-microservices/)
