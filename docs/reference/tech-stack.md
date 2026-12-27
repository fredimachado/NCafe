# Tech stack

::: tip In short
This page lists every tool and library NCafe uses, with the version the repository pins, what the tool is, and what
NCafe does with it. Use it when you upgrade a package, when a version error appears, or when you meet a name in the
code and want to know what it is.
:::

## Where versions are pinned

A version pin is the exact version written down in the repository, so every machine builds with the same parts. NCafe
keeps its pins in a few places:

| Kind | Where the version is written |
|---|---|
| .NET SDK | [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json) |
| [NuGet](https://www.nuget.org/) packages for .NET | [`Directory.Packages.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Packages.props), using [central package management](https://learn.microsoft.com/nuget/consume-packages/central-package-management). Each `.csproj` names a package without a version. |
| npm packages for JavaScript | `package.json` in [`src/UI/NCafe.Web`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/package.json), [`docs`](https://github.com/fredimachado/NCafe/blob/main/docs/package.json), [`tools/demo-gif`](https://github.com/fredimachado/NCafe/blob/main/tools/demo-gif/package.json) and [`tools/icons`](https://github.com/fredimachado/NCafe/blob/main/tools/icons/package.json) |
| Docker images | The `FROM` line of each `Dockerfile`, the `image:` lines of [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml), and the test fixtures in `NCafe.Infrastructure.Tests` |
| Node.js | The `node-version` in the workflows and the `node:24-alpine` image |

The web UI's `package.json` uses version ranges. `^19` means "any 19.x", and `~6.0.0` means "any 6.0.x". The
`package-lock.json` next to it records the exact version of every package, and `npm ci` installs exactly those.

## Backend

| Tool | Version | What it is | What NCafe uses it for |
|---|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/) | `11.0.100`, `rollForward: latestFeature` | The compiler and command-line tools for .NET. | Builds and tests every project. Any 11.0 SDK at or above 11.0.100 is accepted ([global.json](https://learn.microsoft.com/dotnet/core/tools/global-json)). Every project targets `net11.0`. |
| [ASP.NET Core Minimal APIs](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis) | Part of .NET 11 | The .NET web framework, in its short style where each endpoint is one `Map...` call. | The HTTP endpoints of the three APIs, in each `Program.cs`. |
| [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) | Part of .NET 11 | A library that keeps a live connection open between a server and a browser. | Pushes new, started, completed and canceled orders to the Barista screens. See [live updates](/concepts/real-time). |
| [Microsoft.AspNetCore.SignalR.StackExchangeRedis](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane) | 11.0.0 | A SignalR add-on that passes hub messages through Redis. | Lets both Barista API copies reach every open Barista screen. |
| [MediatR](https://github.com/LuckyPennySoftware/MediatR) | 12.5.0 | A library that sends a request object to the one handler for it. | Each endpoint sends a command or query, and MediatR finds its handler in the Domain project. A pipeline step logs each request. NCafe stays on 12.5.0, the last version under the Apache 2.0 license: 13.0.0 and later need a commercial license key, so don't upgrade it. |
| [Ardalis.GuardClauses](https://github.com/ardalis/GuardClauses) | 6.0.0 | One-line checks that throw when a value is wrong. | Input checks in the aggregates, value objects and some command handlers. |
| [ReflectionMagic](https://github.com/ReflectionMagic/ReflectionMagic) | 6.0.0 | A helper for calling private methods through `dynamic`. | `AggregateRoot` in `NCafe.Core` calls the right `Apply` method for each event, both when the aggregate raises a new event and when it is rebuilt from stored events. |
| [Swashbuckle.AspNetCore](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) | 11.0.1 | Generates a Swagger page that lists and tries out an API's endpoints. | The Swagger UI of each API, in the Development environment only. |
| [YARP](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview) (`Yarp.ReverseProxy`) | 2.3.0 | A library for building a [reverse proxy](https://en.wikipedia.org/wiki/Reverse_proxy). | The [gateway](/services/gateway), which forwards `/admin`, `/cashier` and `/barista` to the APIs. |
| [Microsoft.Extensions.ServiceDiscovery.Yarp](https://learn.microsoft.com/dotnet/core/extensions/service-discovery) | 11.0.1 | Lets YARP look up a service's address by name. | The gateway resolves `http://admin-api:8080` and the other two names to real addresses. |

## Data and messaging

| Tool | Version | What it is | What NCafe uses it for |
|---|---|---|---|
| [KurrentDB](https://www.kurrent.io/) | Image `docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1` | An event store, a database that keeps every change as an event. It used to be called EventStoreDB. | Stores every service's events. See [event sourcing](/concepts/event-sourcing). |
| CommunityToolkit.Aspire.KurrentDB | 17.0.0 | An Aspire client package that registers the [KurrentDB .NET client](https://docs.kurrent.io/clients/dotnet/). | How `NCafe.Infrastructure` connects to KurrentDB. |
| [RabbitMQ](https://www.rabbitmq.com/) | Image `rabbitmq:4.4-management-alpine` in Compose, `rabbitmq:4.4-management` in tests | A [message broker](https://en.wikipedia.org/wiki/Message_broker) that holds messages in queues until a receiver takes them. | Carries the messages between services. See [messaging](/concepts/messaging). |
| Aspire.RabbitMQ.Client | 17.0.0 | An Aspire client package that registers the [RabbitMQ .NET client](https://www.rabbitmq.com/client-libraries/dotnet). | How `NCafe.Infrastructure` connects to RabbitMQ to publish and consume. |
| [Redis](https://redis.io/) | Image `redis:8.10` | A fast key-value database that keeps its data in memory and can write it to disk. | Holds the read models and the projection checkpoints, and links the Barista copies for SignalR. See [projections](/concepts/projections). |
| Aspire.StackExchange.Redis | 17.0.0 | An Aspire client package that registers [StackExchange.Redis](https://github.com/StackExchange/StackExchange.Redis). | How `NCafe.Infrastructure` reads and writes Redis. |

Under Aspire, the Aspire hosting packages choose the KurrentDB, RabbitMQ and Redis images, not the repository.

## Hosting

| Tool | Version | What it is | What NCafe uses it for |
|---|---|---|---|
| [.NET Aspire](https://aspire.dev/) | 17.0.0 (`Aspire.Hosting.AppHost`, `.Dotnet`, `.JavaScript`, `.RabbitMQ`, `.Redis`) | A .NET tool that starts a whole system of services and containers with one command, and shows them on a dashboard. | `NCafe.AppHost` starts everything. See [run with Aspire](/run/aspire). |
| CommunityToolkit.Aspire.Hosting.KurrentDB | 17.0.0 | The Aspire hosting package for KurrentDB, from the [Aspire Community Toolkit](https://github.com/CommunityToolkit/Aspire). | Adds the `eventstore` container to the AppHost. |
| YamlDotNet | 18.1.2 | Reads and writes YAML files. Aspire needs it. | Named in the AppHost only to replace the version Aspire brings, which has a [known vulnerability](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). |
| [Aspire CLI](https://aspire.dev/get-started/install-cli/) | Not pinned | The `aspire` command. | Runs the AppHost from a terminal. `aspire.config.json` points it at the AppHost project. |
| [OpenTelemetry](https://opentelemetry.io/docs/languages/dotnet/) | 1.21.0 (`Extensions.Hosting`, `Exporter.OpenTelemetryProtocol`, `Instrumentation.AspNetCore`, `.Http`, `.Runtime`) | A standard for logs, metrics and traces, and the .NET libraries that produce them. | `NCafe.ServiceDefaults` sends telemetry to the Aspire dashboard. See [observability](/concepts/observability). |
| [Microsoft.Extensions.Http.Resilience](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) | 11.0.1 | Retry and timeout rules for outgoing HTTP calls. | Registered by `NCafe.ServiceDefaults` for every `HttpClient`. |
| [Microsoft.Extensions.ServiceDiscovery](https://learn.microsoft.com/dotnet/core/extensions/service-discovery) | 11.0.1 | Finds a service's address from its name and the configuration. | Registered by `NCafe.ServiceDefaults`. |
| [Docker](https://docs.docker.com/) and [Docker Compose](https://docs.docker.com/compose/) | Not pinned | Docker runs programs in containers. Compose starts several containers from one file. | Runs KurrentDB, RabbitMQ and Redis, and the whole app in [Compose mode](/run/docker). Testcontainers and Aspire need it too. |
| `mcr.microsoft.com/dotnet/aspnet` | `11.0-alpine` | The official .NET runtime image, on Alpine Linux. | The base of all seven .NET Dockerfiles. |
| `node` | `24-alpine` | The official Node.js image. | Builds the web UI inside its Dockerfile. |
| [nginx](https://nginx.org/en/docs/) | `1.30-alpine` | A small, fast web server. | Serves the built web UI in its Docker image. |
| [Kedgr](https://kedgr.com/) | 3.3.0 or later, the `min_version` in `.kedgr/kedgr.yml` | A tool that deploys images to your own servers, as Docker Swarm services and Compose apps. | Deploys NCafe to a server. See [Deploy with Kedgr](/run/kedgr). |
| [`cloudflare/cloudflared`](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/) | `2026.11.0` | The connector of a Cloudflare Tunnel. | Brings public traffic to the web UI, the gateway, the Aspire dashboard and the data stores' web pages when Kedgr deploys NCafe. |
| [Aspire dashboard](https://aspire.dev/dashboard/standalone/) | `mcr.microsoft.com/aspire/dashboard:17.0.0` | The Aspire dashboard on its own, without the AppHost. | Shows the services' telemetry when Kedgr deploys NCafe. |
| [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) | `otel/opentelemetry-collector:0.159.0` | A program that receives telemetry and passes it on. | Passes Kedgr's own telemetry to the Aspire dashboard. |
| [Cloudflare Access](https://developers.cloudflare.com/cloudflare-one/access-controls/policies/) | Cloudflare's service, set up by Kedgr | Asks for a login before a visitor reaches a hostname. | Guards the Aspire dashboard and the data stores' web pages when Kedgr deploys NCafe. |
| [Trivy](https://trivy.dev/) | `0.77.0`, the version Kedgr installs | A scanner that finds known vulnerabilities in container images. | Scans the images that run on the server every night, when Kedgr's daily scan is on. |

## Web UI

All versions come from [`src/UI/NCafe.Web/package.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/package.json).

| Tool | Version | What it is | What NCafe uses it for |
|---|---|---|---|
| [Node.js](https://nodejs.org/) | 24 | A JavaScript runtime outside the browser. | Runs the build, the dev server and the tests. The workflows and the Dockerfile use 24; `package.json` does not enforce it. |
| [React](https://react.dev/) (`react`, `react-dom`) | `^19` | A library for building screens from components. | Every screen of the web UI. |
| [TypeScript](https://www.typescriptlang.org/) | `~6.0.0` | JavaScript with types, checked before the code runs. | All web UI code. `npm run build` type-checks first. |
| [Vite](https://vite.dev/) | `^8.4.0` | A dev server and build tool for web apps. | `npm run dev` and `npm run build`. In Aspire it serves `/config.json` with the gateway's address. |
| `@vitejs/plugin-react` | `^6.3.0` | The Vite plugin for React. | Compiles the React code. |
| [React Router](https://reactrouter.com/) | `^7.18.7` | Maps browser addresses to screens. | The routes `/admin`, `/cashier`, `/barista`, `/pickup` and the rest. |
| [TanStack Query](https://tanstack.com/query/latest) | `^5.108.4` | Fetches server data, caches it and refetches it. | Every list on every screen, and the polling of Cashier's Orders list and the Pickup board. |
| [`@microsoft/signalr`](https://learn.microsoft.com/aspnet/core/signalr/javascript-client) | `^11.0.0` | The SignalR client for the browser. | The Barista screen's live connection to `/barista/orderHub`. |
| [Zod](https://zod.dev/) | `^4.6.7` | Checks that data has the expected shape. | Checks `config.json`, API answers and hub messages. |
| [React Hook Form](https://react-hook-form.com/) and `@hookform/resolvers` | `^7.92.0` and `^7.0.10` | Form state and validation for React. | The product dialog in Admin and the place order dialog in Cashier. |
| [Tailwind CSS](https://tailwindcss.com/) and `@tailwindcss/vite` | `^4.3.5` | Styling through small utility classes. | All styles. |
| `tw-animate-css` | `^1.4.0` | Animation classes for Tailwind. | The open and close animations of dialogs, menus, sheets and tooltips. |
| [shadcn](https://ui.shadcn.com/) | `^4.23.1` | A collection of copy-in UI components and the tool that adds them. | The components in `src/components/ui`. |
| [Radix UI](https://www.radix-ui.com/) (`radix-ui`) | `^1.8.1` | Accessible, unstyled UI building blocks. | Under the shadcn dialogs, menus and tooltips. |
| `class-variance-authority` and `cn` | `^0.7.1` and `^0.5.2` | Helpers for building and merging CSS class names. | Button and badge variants, and class merging in the components. |
| [Lucide](https://lucide.dev/) (`lucide-react`) | `^1.85.0` | An icon set. | Every icon. |
| [Sonner](https://sonner.emilkowal.ski/) | `^2.0.8` | Toast notifications. | Every success and error message that pops up. |
| [Geist](https://fontsource.org/fonts/geist) (`@fontsource-variable/geist`, `geist-mono`) | `^5.3.0` | A font family, packaged for self-hosting. | The sans-serif and monospace fonts of the web UI. |

## Testing

| Tool | Version | What it is | What NCafe uses it for |
|---|---|---|---|
| [xUnit](https://xunit.net/) and `xunit.runner.visualstudio` | 2.9.3 and 4.0.1 | A .NET test framework and its runner. | Every .NET test. |
| `Microsoft.NET.Test.Sdk` | 18.12.0 | The base package that lets `dotnet test` run a test project. | Every .NET test project. |
| [Shouldly](https://github.com/shouldly/shouldly) | 4.3.0 | Readable assertions, such as `value.ShouldBe(3)`. | Most .NET tests. |
| [FakeItEasy](https://fakeiteasy.github.io/) | 9.0.1 | Creates fake objects that stand in for real ones in a test. | Fakes for repositories, read models, MediatR and the RabbitMQ connection. |
| [Microsoft.AspNetCore.Mvc.Testing](https://learn.microsoft.com/aspnet/core/test/integration-tests) | 11.0.0 | `WebApplicationFactory`, which runs a real ASP.NET Core app in memory. | API, worker and gateway tests. |
| `Microsoft.AspNetCore.SignalR.Client` | 11.0.0 | The SignalR client for .NET. | Tests that connect to the Barista hub and the Redis backplane. |
| [Microsoft.Extensions.TimeProvider.Testing](https://learn.microsoft.com/dotnet/standard/datetime/timeprovider-overview) | 11.0.1 | `FakeTimeProvider`, a clock a test controls. | Cashier's domain tests. |
| [Testcontainers](https://dotnet.testcontainers.org/) (`Testcontainers.RabbitMq`, `Testcontainers.Redis`) | 4.17.0 | Starts real services in Docker containers for a test and removes them after. | `NCafe.Infrastructure.Tests`, against real KurrentDB, Redis and RabbitMQ. |
| [PactNet](https://github.com/pact-foundation/pact-net) | 5.1.0 | The .NET library for [Pact](https://docs.pact.io/) contract tests. | The message [contract tests](/concepts/contract-testing). |
| [ArchUnitNET](https://archunitnet.readthedocs.io/) (`TngTech.ArchUnitNET.xUnit`) | 0.13.5 | Tests rules about code structure. | Checks that every `NCafe.Infrastructure` type except `DependencyRegistration` is internal. |
| [coverlet](https://github.com/coverlet-coverage/coverlet) (`coverlet.collector`, `coverlet.msbuild`) | 10.1.1 | Measures which lines the tests ran. | `coverlet.collector` writes the coverage files of the service workflows. The Domain test projects also reference `coverlet.msbuild`, which no workflow uses. |
| [Vitest](https://vitest.dev/guide/) | `^5.1.2` | A test runner for code built with Vite. | `npm test` in the web UI. |
| [jsdom](https://github.com/jsdom/jsdom) | `^31.0.1` | A browser page simulated in Node.js. | The page the web UI tests render into. |
| [Testing Library](https://testing-library.com/docs/react-testing-library/intro/) (`@testing-library/react`, `user-event`, `jest-dom`) | `^16.3.3`, `^14.6.14`, `^8.0.0` | Helpers that render React components and click them as a user would. | Every web UI screen test. |

## CI and tooling

| Tool | Version | What it is | What NCafe uses it for |
|---|---|---|---|
| [GitHub Actions](https://docs.github.com/actions) | `actions/checkout@v4`, `actions/setup-dotnet@v4`, `actions/setup-node@v4`, `actions/upload-artifact@v4`, `docker/login-action@v3`, `docker/metadata-action@v5`, `docker/build-push-action@v5` | GitHub's service that runs workflows on its machines. | Every check and every image. See [continuous integration](/contributing/ci). |
| GitHub Actions for the site | `actions/checkout@v7`, `actions/setup-node@v7`, `actions/upload-pages-artifact@v5`, `actions/deploy-pages@v5` | The same, in `docs.yml`. | Builds this site and publishes it to GitHub Pages. |
| [GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry) | Not applicable | GitHub's store for Docker images, at `ghcr.io`. | Holds the published NCafe images. |
| [MinVer](https://github.com/adamralph/minver) and `minver-cli` | 8.0.0 and 5.0.0 | Works out a version number from Git tags. | Versions each published image from its tag prefix. The package is added to every project whose name ends in `.Api`, `.Worker` or `.Gateway`. |
| [GitHubActionsTestLogger](https://github.com/Tyrrrz/GitHubActionsTestLogger) | 3.0.6 | A `dotnet test` logger that writes results into the GitHub Actions run. | The test summary on each workflow run. |
| [ESLint](https://eslint.org/docs/latest/) with `@eslint/js`, [typescript-eslint](https://typescript-eslint.io/), `eslint-plugin-react-hooks`, `eslint-plugin-react-refresh` and `globals` | `^10.16.0`, `^10.0.1`, `^8.74.0`, `^7.1.1`, `^0.5.8`, `^17.15.0` | A [linter](https://en.wikipedia.org/wiki/Lint_(software)) that flags suspicious JavaScript and TypeScript. | `npm run lint` in the web UI. |
| `@types/node`, `@types/react`, `@types/react-dom` | `^26.6.6`, `^19`, `^19` | Type definitions for TypeScript. | Type checks in the web UI. |
| [EditorConfig](https://editorconfig.org/) | Not applicable | A file that tells editors how to format code. | C# style in `.editorconfig`, such as spaces, braces on their own line and file-scoped namespaces. |
| [VitePress](https://vitepress.dev/) | 1.6.4 | A site generator that turns Markdown into a website. | This site. |
| [Mermaid](https://mermaid.js.org/) and [vitepress-plugin-mermaid](https://github.com/emersonbottero/vitepress-plugin-mermaid) | 11.17.2 and 2.0.17 | Draws diagrams from text. | The diagrams on this site. |
| [Playwright](https://playwright.dev/) | 1.65.2 | Drives a real browser from code. | Records the demo GIF in `tools/demo-gif` and draws the web UI's icons in `tools/icons`. |
| [ffmpeg](https://ffmpeg.org/) | Not pinned | A command-line tool that converts video. | Turns the recorded video into `images/ncafe-in-action.gif`. |

The diagram scripts in `tools/diagrams` use only Node.js itself, with no packages.

## Learn more

- Microsoft, [Central package management](https://learn.microsoft.com/nuget/consume-packages/central-package-management)
- Microsoft, [Select the .NET version to use (global.json)](https://learn.microsoft.com/dotnet/core/tools/global-json)
- npm, [`npm ci`](https://docs.npmjs.com/cli/commands/npm-ci)
- [Semantic versioning](https://semver.org/)
