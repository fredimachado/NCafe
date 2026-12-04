# Run the pieces yourself

::: tip In short
You can run each NCafe program yourself, with `dotnet run` or from your IDE, while KurrentDB, RabbitMQ and Redis run
in Docker. It takes more terminals than Aspire, but you can stop, change and debug one service while the rest keep
running. This page lists what to start, where each piece listens and why you get no traces in this setup.
:::

## When to use this

Use this setup when you want to put a [breakpoint](https://learn.microsoft.com/visualstudio/debugger/using-breakpoints)
in one service, or restart one service many times while you change it. If you only want to see NCafe working,
[Run with Aspire](/run/aspire) is quicker.

You will start eight programs: three APIs, three workers, the gateway and the web UI. Each runs in its own terminal or
IDE window.

## Step 1: start the data stores

The services expect KurrentDB, RabbitMQ and Redis on your machine at their usual ports. Start them with Docker Compose
from the repository root:

```sh
docker compose -f infrastructure-compose.yaml up -d
```

Each service's `appsettings.json` already points at these containers:

| Setting | Value |
|---|---|
| `ConnectionStrings:EventStore` | `esdb://localhost:2113?tls=false` |
| `ConnectionStrings:RabbitMq` | `amqp://myuser:mypassword@localhost:5672` |
| `ConnectionStrings:Redis` | `localhost:6379` |

KurrentDB used to be called EventStoreDB, which is why the setting is still named `EventStore`. The Admin API has no
RabbitMQ setting, because it sends no messages itself. Its worker does.

[Run with Docker Compose](/run/docker#step-1-start-the-data-stores) describes the three containers.

## Step 2: start the APIs, then the workers

Run each command from the repository root, in its own terminal. Each project's
[launch profile](https://learn.microsoft.com/aspnet/core/fundamentals/environments#development-and-launchsettingsjson)
in `Properties/launchSettings.json` sets its port and the `Development` environment.

| Program | Command | Address |
|---|---|---|
| Admin API | `dotnet run --project src/Admin/NCafe.Admin.Api` | `http://localhost:5010` |
| Cashier API | `dotnet run --project src/Cashier/NCafe.Cashier.Api` | `http://localhost:5020` |
| Barista API | `dotnet run --project src/Barista/NCafe.Barista.Api` | `http://localhost:5030` |
| Admin worker | `dotnet run --project src/Admin/NCafe.Admin.Worker` | `http://localhost:5015` |
| Cashier worker | `dotnet run --project src/Cashier/NCafe.Cashier.Worker` | `http://localhost:5025` |
| Barista worker | `dotnet run --project src/Barista/NCafe.Barista.Worker` | `http://localhost:5035` |

Start the APIs first. The Cashier and Barista APIs create their RabbitMQ queues when they start. The workers publish
messages to those queues, so with the APIs already up, the workers' first messages find their queues. If you start a
worker first, nothing breaks. Its outbox relay retries each message until the queue exists. Aspire uses the same order,
as [Run with Aspire](/run/aspire#what-starts-and-in-what-order) shows.

The workers have no pages of their own. Their address answers only the health endpoints `/health` and `/alive`, small
pages that report whether the program is working.

In Visual Studio you can start several projects at once. Open the solution's properties and choose multiple startup
projects. Other IDEs can run each project's launch profile the same way.

## Step 3: start the gateway

```sh
dotnet run --project src/Gateway/NCafe.Gateway
```

The gateway listens on `http://localhost:5050`. `dotnet run` uses the first profile in the gateway's
[`launchSettings.json`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/Properties/launchSettings.json),
named `NCafe.Gateway`. That profile tells the gateway where the APIs are and which page may call it:

| Setting | Value |
|---|---|
| `services__admin-api__http__0` | `http://localhost:5010` |
| `services__cashier-api__http__0` | `http://localhost:5020` |
| `services__barista-api__http__0` | `http://localhost:5030` |
| `Cors__AllowedOrigins__0` | `http://localhost:5173` |

Each `__` marks a level in .NET [configuration](https://learn.microsoft.com/aspnet/core/fundamentals/configuration/).
`Cors__AllowedOrigins__0` is the first entry of the `Cors:AllowedOrigins` list. [Gateway](/services/gateway) explains
both settings.

## Step 4: start the web UI

You need Node.js 24. From the repository root:

```sh
cd src/UI/NCafe.Web
npm install
npm run dev
```

Open `http://localhost:5173`. The page reads the gateway's address from
[`public/config.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json), which
points at `http://localhost:5050`. Then follow [Try it out](/run/try-it).

::: warning Port 5173 must be free
If something else already uses port 5173, Vite starts on the next free port instead, for example 5174. The gateway
accepts calls only from `http://localhost:5173`, so every call from that page fails. The development server of this
documentation site also uses 5173 by default, so stop it first or start it after the web UI.
:::

This setup runs one Barista API. To see two copies share the work, use [Aspire](/run/aspire) or
[Docker Compose](/run/docker).

## Swagger

Each API serves [Swagger](https://swagger.io/tools/swagger-ui/), a page that lists its endpoints and lets you call
them. It is on only in the `Development` environment, which the launch profiles set.

- Admin: `http://localhost:5010/swagger`
- Cashier: `http://localhost:5020/swagger`
- Barista: `http://localhost:5030/swagger`

## Why there is no telemetry here

Telemetry is the logs, metrics and traces a program sends out so you can see what it does.
[Observability](/concepts/observability) explains it from zero. NCafe's shared setup,
[`NCafe.ServiceDefaults`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs),
sends telemetry only when the environment variable `OTEL_EXPORTER_OTLP_ENDPOINT` names a place to send it.

Aspire sets that variable for every service and points it at its dashboard. `dotnet run` and Docker Compose do not set
it, so the services send nothing. You still see each service's log lines in its terminal.

::: tip See traces without Aspire
Aspire's dashboard can also run on its own. Start it as the
[standalone dashboard guide](https://aspire.dev/dashboard/standalone/) shows, then set
`OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` for each service before you start it.
:::

<div class="deeper">

**Go deeper:** [Look inside](/run/look-inside) shows the KurrentDB, RabbitMQ and Redis pages that also work in this
setup. [Ports and URLs](/reference/ports) lists every address.

</div>

## Learn more

- Microsoft, [`dotnet run`](https://learn.microsoft.com/dotnet/core/tools/dotnet-run)
- Microsoft, [Use multiple environments in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/environments)
- Vite, [Getting started](https://vite.dev/guide/)
