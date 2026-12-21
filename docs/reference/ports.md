# Ports and URLs

::: tip In short
This page lists where every part of NCafe listens in each way of running it, plus the development logins for RabbitMQ,
Redis and KurrentDB. Use it as a lookup table. [Run it](/run/prerequisites) explains each setup.
:::

A **port** is the number that picks one program on a machine, the `5050` in `http://localhost:5050`. `localhost` means
your own machine. Under [Aspire](/run/aspire), the APIs, workers and gateway keep the ports from their launch
profiles, while the web UI and the three stores get new ports on each run. Read the current addresses from the
**Resources** page of the dashboard, or run `aspire describe`.

## NCafe's programs

| Program | [Docker Compose](/run/docker) | [Standalone](/run/standalone) | Aspire |
|---|---|---|---|
| Web UI | `http://localhost:5000` | `http://localhost:5173` | New port each run, resource `web-ui` |
| Gateway | `http://localhost:5050` | `http://localhost:5050` | `http://localhost:5050`, resource `gateway`. The AppHost starts it with its `aspire` launch profile. |
| Admin API | `http://localhost:5010` | `http://localhost:5010` | `http://localhost:5010`, resource `admin-api` |
| Cashier API | `http://localhost:5020` | `http://localhost:5020` | `http://localhost:5020`, resource `cashier-api` |
| Barista API | `http://localhost:5030` and `http://localhost:5031`, one per copy | `http://localhost:5030` | `http://localhost:5030`, resource `barista-api`. Aspire's proxy on that port spreads requests over the two copies. |
| Admin worker | Not published | `http://localhost:5015` | `http://localhost:5015`, resource `admin-worker` |
| Cashier worker | Not published | `http://localhost:5025` | `http://localhost:5025`, resource `cashier-worker` |
| Barista worker | Not published | `http://localhost:5035` | `http://localhost:5035`, resource `barista-worker` |

Sources: [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) for Compose,
and each project's `Properties/launchSettings.json` for standalone runs. A **launch profile** in that file tells
`dotnet run` how to start the project, including its address. The web UI's standalone port is Vite's default,
`5173`, set in
[`vite.config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts). Under Aspire,
Vite takes the port Aspire passes in `PORT`.

The web UI finds the gateway through `/config.json`. In Compose and standalone runs it points at
`http://localhost:5050/admin`, `/cashier` and `/barista`.

## Data stores

Docker Compose and standalone runs both use the containers from
[`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml).

| Store | Address on your machine | Used for |
|---|---|---|
| KurrentDB | `http://localhost:2113` | Client connections (`esdb://localhost:2113?tls=false`) and the [web UI](https://docs.kurrent.io/server/v26.1/features/admin-ui). The legacy web UI is at `/web`. |
| RabbitMQ | `localhost:5672` | Messages, over AMQP |
| RabbitMQ management | `http://localhost:15672` | The management web page |
| Redis | `127.0.0.1:6379` | Read models. Published on `127.0.0.1` only, because it has no password. |

Under Aspire, the same stores are the resources `eventstore`, `rabbitmq` and `redis`. The `rabbitmq` resource has a
separate endpoint for the management page.

## Inside Docker Compose

Containers on the `ncafe` network call each other by name. These are the addresses the containers use, not the ones you
open on your machine.

| Name | Port inside the network | Who calls it |
|---|---|---|
| `eventstore` | `2113` | APIs and workers |
| `rabbitmq` | `5672` | APIs and workers |
| `redis` | `6379` | APIs and workers |
| `admin`, `cashier`, `barista` | `8080` | The gateway |

The .NET containers listen on `8080`, and the web UI's nginx listens on `80`. Compose maps them to the host ports in the
first table.

## The Aspire dashboard

The AppHost's
[`launchSettings.json`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Properties/launchSettings.json)
sets the dashboard's own addresses. `aspire run` prints the dashboard link with a login token.

| AppHost profile | Dashboard | OTLP endpoint, where services send telemetry | Resource service, where the dashboard reads the resources' state |
|---|---|---|---|
| `https` | `https://localhost:17129` | `https://localhost:21182` | `https://localhost:22264` |
| `http` | `http://localhost:15064` | `http://localhost:19224` | `http://localhost:20043` |

Under [Kedgr](/run/kedgr), the dashboard runs as the app `aspire-dashboard`. Its page listens on `18888`, which the
tunnel publishes behind a Cloudflare Access login, and the services send OTLP over gRPC to `aspire-dashboard-web:18889`. Kedgr's agent sends its own
telemetry to the `otel-collector` app on the server's loopback, port `4318`.

## Paths every service answers

| Path | Answered by | When |
|---|---|---|
| `/swagger` | Admin, Cashier and Barista APIs | `Development` only |
| `/health` | APIs, workers and the gateway | `Development` only. Runs every health check. |
| `/alive` | APIs, workers and the gateway | `Development` only. Runs only the `live` check, which says the process is running. |
| `/healthz` | APIs, workers and the gateway (`OK`), the web UI container's nginx (`Ok`) | Always |
| `/config.json` | The web UI | Always. It tells the page the gateway's address for each service. |

The setups on your machine run the services in `Development`. Open Swagger on each API's own address, not through the
gateway. [Kedgr](/run/kedgr) runs them in `Production`, so its health checks call `/healthz`.

## Gateway paths

| Path on the gateway | Forwarded to |
|---|---|
| `/admin/...` | Admin API, without `/admin` |
| `/cashier/...` | Cashier API, without `/cashier` |
| `/barista/...` | Barista API, without `/barista`, including the SignalR hub at `/barista/orderHub` |

[Gateway](/services/gateway) explains the routes.

## Development logins

These logins are for running NCafe on your own machine. They are not secret, and NCafe has no logins of its own.

| Store | Docker Compose and standalone | Aspire |
|---|---|---|
| RabbitMQ | User `myuser`, password `mypassword` | User `guest`, password created by Aspire |
| Redis | No password | Password created by Aspire |
| KurrentDB | No login, no TLS | No login, no TLS |

- The Compose values are in
  [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml),
  [`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local) and each service's `appsettings.json`.
- Under Aspire, run `aspire secret list` from the repository root to read the passwords Aspire created.
  [Data and passwords](/run/aspire#data-and-passwords) explains where Aspire keeps them.
- KurrentDB runs in insecure mode (`KURRENTDB_INSECURE=true` in Compose), which turns off TLS, authentication and
  authorization. Its connection strings end in `tls=false` and carry no user.
- A [Kedgr](/run/kedgr) deployment runs on a server, so it does not use these logins. RabbitMQ's user is `ncafe`, with
  the password stored in `RABBITMQ_PASSWORD`, and Redis asks for `REDIS_PASSWORD`, which Kedgr generates. Nothing has a
  port on the server's public address: the web UI and the gateway have public hostnames, and the KurrentDB and RabbitMQ
  UIs listen on the server's loopback.

<div class="deeper">

**Go deeper:** [Look inside](/run/look-inside) shows what to open at each of these addresses.

</div>
