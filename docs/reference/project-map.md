# Project map

::: tip In short
NCafe is one Git repository that holds 27 .NET projects, a React app, message contracts, two small tools and this
site. This page lists every folder with a one-line role, so you can find where a piece of NCafe lives. It also shows
which kind of code goes in which folder inside a service.
:::

## How the repository is laid out

A [repository](https://en.wikipedia.org/wiki/Repository_(version_control)) is the folder that Git tracks, with its
full history. NCafe keeps everything in one repository. That includes the three services, the shared code, the web UI, the tests,
the build scripts and the docs. One commit can change a service and its tests together.

The .NET code is split into [projects](https://learn.microsoft.com/dotnet/core/project-sdk/overview). A project is a
`.csproj` file plus the code next to it, and it builds into one assembly (a `.dll`). The solution file `NCafe.slnx`
lists every .NET project so that `dotnet build` and `dotnet test` at the root reach all of them. The web UI is not a
.NET project, so the solution does not list it.

This page names many tools. If one is new to you, the [tech stack](/reference/tech-stack) says what it is and what
NCafe does with it.

```mermaid
flowchart LR
  root["Repository root"]
  src["src/<br/>all the code"]
  contracts["contracts/<br/>message pacts"]
  tools["tools/<br/>diagram, GIF and icon scripts"]
  images["images/<br/>diagrams and screenshots"]
  docs["docs/<br/>this site"]
  gh[".github/workflows/<br/>CI"]
  root --> src & contracts & tools & images & docs & gh
```

## Files at the root

| File | Role |
|---|---|
| [`NCafe.slnx`](https://github.com/fredimachado/NCafe/blob/main/NCafe.slnx) | The solution file. It lists every .NET project, grouped by service. |
| [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json) | Pins the .NET SDK version that builds the code. |
| [`Directory.Build.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Build.props) | Settings for every project: `net11.0`, warnings as errors, and [MinVer](/contributing/ci#versions-and-tags), which takes version numbers from Git tags, for the projects that become images. |
| [`Directory.Packages.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Packages.props) | Every [NuGet](https://www.nuget.org/) package version, in one place. See the [tech stack](/reference/tech-stack). |
| [`aspire.config.json`](https://github.com/fredimachado/NCafe/blob/main/aspire.config.json) | Tells the [Aspire](/run/aspire) CLI where the AppHost project is. |
| [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) | [Docker Compose](/run/docker) file for KurrentDB, RabbitMQ and Redis. |
| [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) | Docker Compose file for the three APIs, three workers, the gateway and the web UI. |
| [`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local) | Connection strings and gateway URLs for the Compose containers. |
| [`.berthy/`](https://github.com/fredimachado/NCafe/tree/main/.berthy) | The [Berthy](/run/berthy) manifests and the data stores' Compose files, which deploy NCafe to a server. |
| [`Build.ps1`](https://github.com/fredimachado/NCafe/blob/main/Build.ps1), [`build.sh`](https://github.com/fredimachado/NCafe/blob/main/build.sh) | Publish the APIs, workers and gateway into `output/` folders before a Compose build. |
| [`.editorconfig`](https://github.com/fredimachado/NCafe/blob/main/.editorconfig) | C# code style for editors. |
| [`.gitignore`](https://github.com/fredimachado/NCafe/blob/main/.gitignore) | Files Git ignores, such as build output and `node_modules/`. |
| [`README.md`](https://github.com/fredimachado/NCafe/blob/main/README.md) | The page GitHub shows on the repository's home page. |

## The services

[`src/Admin`](https://github.com/fredimachado/NCafe/tree/main/src/Admin),
[`src/Cashier`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier) and
[`src/Barista`](https://github.com/fredimachado/NCafe/tree/main/src/Barista) each hold one service. All three have
the same six projects. Here they are for Cashier. Swap the name for the other two.

| Project | Role |
|---|---|
| [`NCafe.Cashier.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain) | The business rules: the aggregate, its events, the commands and queries, and the message records. It knows nothing about KurrentDB, RabbitMQ or Redis. |
| [`NCafe.Cashier.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api) | The web service. It maps HTTP endpoints to commands and queries. In Cashier and Barista it also consumes messages from other services. |
| [`NCafe.Cashier.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker) | The background program. It keeps the read models in Redis up to date and publishes the service's messages. |
| [`NCafe.Cashier.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain.Tests) | Unit tests for the Domain project. Its folders mirror the Domain folders. |
| [`NCafe.Cashier.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api.Tests) | Tests that run the real API in memory, plus the `Contracts` folder with the [contract tests](/concepts/contract-testing). |
| [`NCafe.Cashier.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker.Tests) | Tests for what the worker registers and for its projection mappings. |

The split follows [Clean Architecture](/concepts/clean-architecture). The Domain sits in the middle, and the Api and
Worker depend on it, never the other way round. The arrows below mean "references".

```mermaid
flowchart LR
  Api["NCafe.Cashier.Api"] --> Domain["NCafe.Cashier.Domain"]
  Worker["NCafe.Cashier.Worker"] --> Domain
  Api --> Infra["NCafe.Infrastructure"]
  Worker --> Infra
  Api --> SD["NCafe.ServiceDefaults"]
  Worker --> SD
  Domain --> Core["NCafe.Core"]
  Infra --> Core
```

`NCafe.Barista.Api` also references `NCafe.Shared`, for the types it sends to the Barista screen.

### Inside a Domain project

Each folder holds one kind of code. A folder only exists in a service that needs it.

| Folder | What goes in it | Example |
|---|---|---|
| `Entities` | The [aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html), the object whose methods check the rules and raise events. | `Order.cs` in Cashier, `BaristaOrder.cs` in Barista, `Product.cs` in Admin |
| `Events` | One record per [event](/concepts/event-sourcing), the facts the aggregate stores in KurrentDB. | `OrderPlaced.cs`, `ProductChanged.cs` |
| `Commands` | One file per command. It holds the request record and its handler, which usually loads the aggregate, calls it and saves it. | `PlaceOrder.cs` holds `PlaceOrder` and `PlaceOrderHandler` |
| `Queries` | One file per query. It holds the request record and the handler that reads a read model. | `GetOrders.cs`, `GetReadyOrders.cs` |
| `ReadModels` | The data shapes the screens read from Redis. See [projections](/concepts/projections). | `ReadModels/Order.cs` in Cashier |
| `Messages` | The [integration messages](/concepts/messaging) this service sends, its own copies of the ones it receives, and the outbox mapper that turns stored events into messages. | `OrderPlacedMessage.cs`, `CashierOutboxMapper.cs` |
| `Exceptions` | Domain errors. Each one derives from a category in `NCafe.Core` that decides the HTTP status. | `CannotPlaceEmptyOrderException.cs` |
| `ValueObjects` | Small immutable values with their own checks. Barista and Cashier have them. | `Customer.cs`, `PaymentToken.cs` |
| `Payments` | Only in Cashier. The payment gateway interface and the charge and refund records. | `IPaymentGateway.cs` |
| `Projections` | Only in Cashier. The list of which event changes which field of the order view. The worker runs it, and the Domain tests replay it. | `OrderProjection.cs` |

### Inside an Api project

| Path | What goes in it |
|---|---|
| `Program.cs` | The endpoints, the dependency registrations and the message subscriptions. |
| `Messaging/` | Subscribers for messages from other services. Cashier has `ProductMessagesSubscriber` and `BaristaMessagesSubscriber`, Barista has `CashierMessagesSubscriber`. Admin receives no messages, so it has none. |
| `Hubs/` | Only in Barista. The [SignalR](/concepts/real-time) hub that pushes orders to the Barista screens. |
| `Payments/` | Only in Cashier. `FakePaymentGateway`, the demo payment provider. |
| `Properties/launchSettings.json` | The local port and environment for `dotnet run`. |
| `appsettings.json` | Connection strings, the Redis key prefix and, in Cashier and Barista, the RabbitMQ queue prefix. |
| `Dockerfile` | Builds the container image from the published `output/` folder. |

### Inside a Worker project

| Path | What goes in it |
|---|---|
| `Program.cs` | Registers the projection and the [outbox relay](/concepts/outbox) for this service. |
| `Projections/` | The background service that maps events to read models, for example `ProductProjectionService`. |
| `appsettings.json` | The stream and group the relay reads, and the RabbitMQ exchange it publishes to. |

<div class="deeper">

**Go deeper:** [Workers](/services/workers) explains what each worker does.

</div>

## Common

[`src/Common`](https://github.com/fredimachado/NCafe/tree/main/src/Common) holds the code all services share.

| Project or folder | Role |
|---|---|
| [`NCafe.Core`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Core) | The base types every service codes against. It has no database or network code. |
| `NCafe.Core/Domain` | `AggregateRoot`, the base `Event` record and `IEvent`. |
| `NCafe.Core/Exceptions` | The error categories `NotFoundException`, `ConflictException` and `InvalidInputException`, plus `AggregateConflictException` and `InvalidVersionException`. |
| `NCafe.Core/MessageBus` | `IBusMessage`, the `[Message]` attribute, `IMessageSubscriber` and `IOutboxMessageMapper`. |
| `NCafe.Core/Projections` | `IProjectionService`, the contract a projection is written against. |
| `NCafe.Core/ReadModels` | `ReadModel`, `AggregateReadModel`, `IReadModelRepository` and `IReadModelWriter`. |
| `NCafe.Core/Repositories` | `IRepository`, which loads and saves aggregates. |
| [`NCafe.Infrastructure`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Infrastructure) | The real implementations on KurrentDB, RabbitMQ, Redis, MediatR and ASP.NET Core. Only `DependencyRegistration` is public. |
| `NCafe.Infrastructure/EventStore` | The KurrentDB repository, the projection service and the outbox relay. |
| `NCafe.Infrastructure/MessageBrokers/RabbitMQ` | The publisher, the consumer, the wire format and the retry rules. |
| `NCafe.Infrastructure/ReadModels` | The Redis read model store, repository and writer. |
| `NCafe.Infrastructure/Http` | `ProblemDetailsExceptionHandler`, which turns exceptions into HTTP errors. |
| `NCafe.Infrastructure/Behaviors` | A MediatR step that logs each request. |
| [`NCafe.Shared`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared) | The SignalR hub types `Order`, `CompletedOrder` and `CanceledOrder`, in `Hubs/`. |
| [`NCafe.Infrastructure.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Infrastructure.Tests) | Tests for the Infrastructure code, mostly in folders that mirror it, plus `Fixtures`. Many start real KurrentDB, Redis and RabbitMQ containers. |
| [`NCafe.Common.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Common.Tests) | The architecture test in `Architecture/`. |

## Gateway

[`src/Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway)

| Project | Role |
|---|---|
| [`NCafe.Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway) | The [gateway](/services/gateway). It forwards `/admin`, `/cashier` and `/barista` to the right API and owns CORS. |
| [`NCafe.Gateway.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway.Tests) | Routing, CORS, origin checks and connection reuse, tested against fake upstream services. |

## Aspire

[`src/Aspire`](https://github.com/fredimachado/NCafe/tree/main/src/Aspire)

| Project | Role |
|---|---|
| [`NCafe.AppHost`](https://github.com/fredimachado/NCafe/tree/main/src/Aspire/NCafe.AppHost) | The [Aspire](/run/aspire) app. It starts KurrentDB, RabbitMQ, Redis, every .NET service and the web UI. Each API and worker waits until the stores it uses are ready. |
| [`NCafe.ServiceDefaults`](https://github.com/fredimachado/NCafe/tree/main/src/Aspire/NCafe.ServiceDefaults) | Shared setup for every API, every worker and the gateway. It adds telemetry, health checks, service discovery and HTTP resilience. |

## Web UI

[`src/UI/NCafe.Web`](https://github.com/fredimachado/NCafe/tree/main/src/UI/NCafe.Web) is the
[React](https://react.dev/) app. See [Web UI](/services/web-ui/).

| Folder | Role |
|---|---|
| `src/features/` | One folder per screen: `home`, `admin`, `cashier`, `barista` and `pickup`, with their tests next to them. |
| `src/components/` | The page layout, sidebar, header and theme switch. |
| `src/components/ui/` | The [shadcn/ui](https://ui.shadcn.com/) building blocks, such as buttons, dialogs and tables. |
| `src/lib/` | Shared code, such as the API client, the `config.json` loader, formatting and station names. |
| `src/hooks/` | Small React hooks, such as the mobile breakpoint. |
| `src/test/` | The test setup file for [Vitest](https://vitest.dev/guide/), the web UI's test runner. |
| `src/assets/` | The image on the home page. |
| `public/` | Files served as they are, including the default `config.json`. |
| `docker-entrypoint.d/` | The script that writes `config.json` when the Docker container starts. |

## Contracts

[`contracts`](https://github.com/fredimachado/NCafe/tree/main/contracts) holds the agreed shape of every message
between services. See [contract testing](/concepts/contract-testing).

| Path | Role |
|---|---|
| [`contracts/pacts/`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts) | The three pact files, named `{Consumer}-{Provider}.json`. |
| `contracts/PactFiles.cs` | Helpers the contract tests share. They compare a pact with the committed one, capture a real publish and take the verifier mutex. |
| `contracts/RepositoryFiles.cs` | Finds the repository root and reads a worker's `appsettings.json`. |
| `contracts/contracts.runsettings` | Test settings that turn off Pact's usage tracking. |

The two `.cs` files are not a project. The three `*.Api.Tests` projects compile them in as linked files.

## Tools

[`tools`](https://github.com/fredimachado/NCafe/tree/main/tools) holds scripts that draw the pictures in `images/`
and the web UI's icons. See [diagrams and the demo GIF](/contributing/diagrams).

| Folder | Role |
|---|---|
| [`tools/diagrams`](https://github.com/fredimachado/NCafe/tree/main/tools/diagrams) | `animations.mjs` draws the four animated flow diagrams, `cqrs.mjs` draws the CQRS diagram. |
| [`tools/demo-gif`](https://github.com/fredimachado/NCafe/tree/main/tools/demo-gif) | `record.mjs` records the demo GIF with [Playwright](https://playwright.dev/), a library that drives a real browser. It has its own `package.json`. |
| [`tools/icons`](https://github.com/fredimachado/NCafe/tree/main/tools/icons) | `render.mjs` draws the web UI's favicon and manifest icons with Playwright. It has its own `package.json`. |

## Images

[`images`](https://github.com/fredimachado/NCafe/tree/main/images) holds the diagrams, screenshots and the demo GIF
that this site shows. The `ncafe-*.svg` files and `ncafe-in-action.gif` are generated by the tools
above, so change the scripts, not the files.

## Docs

[`docs`](https://github.com/fredimachado/NCafe/tree/main/docs) is this site, built with
[VitePress](https://vitepress.dev/). See [edit this site](/contributing/docs).

## GitHub workflows

[`.github/workflows`](https://github.com/fredimachado/NCafe/tree/main/.github/workflows) holds the
[continuous integration](/contributing/ci) workflows.

| File | Role |
|---|---|
| `pr.yml` | Builds and tests the .NET solution and the web UI on pull requests to `main`. |
| `admin-api.yml`, `cashier-api.yml`, `barista-api.yml` | On a push to `main`, test the service and the shared code in `src/Common`, and publish its API and worker images. |
| `gateway.yml` | On a push to `main`, tests and publishes the gateway image. |
| `web-ui.yml` | On a push to `main`, tests and publishes the web UI image. |
| `docs.yml` | Builds this site on pull requests and publishes it to GitHub Pages from `main`. |
