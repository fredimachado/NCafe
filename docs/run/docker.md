# Run with Docker Compose

::: tip In short
Docker Compose runs all of NCafe in containers without Aspire. You start the data stores, publish the .NET services
with a build script, then start the services. The web UI opens on `http://localhost:5000`. This setup has no
dashboard, so it suits a quick demo more than debugging.
:::

## What Docker Compose is

A [container](https://docs.docker.com/get-started/docker-overview/) is a program packed with everything it needs, run
isolated from the rest of your machine. An **image** is the package a container starts from.
[Docker Compose](https://docs.docker.com/compose/) starts several containers from one YAML file that lists them, their
ports and their settings.

NCafe has two Compose files. You always start the first one, and add the second one when you want the services in
containers too.

| File | What it starts |
|---|---|
| [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) | The three data stores: KurrentDB (`eventstore`), RabbitMQ (`rabbitmq`) and Redis (`redis`) |
| [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) | The three APIs, the three workers, the gateway and the web UI |

Both files put their containers on one Docker network named `ncafe`. On that network the containers find each other by
name, for example `rabbitmq:5672`.

## Step 1: start the data stores

From the repository root:

```sh
docker compose -f infrastructure-compose.yaml up -d
```

`up -d` starts the containers in the background. Docker downloads the images the first time.

| Container | Image | Ports on your machine |
|---|---|---|
| `eventstore` | `docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1` | `2113`, for the client connection and the web UI |
| `rabbitmq` | `rabbitmq:4.4-management-alpine` | `5672` for messages, `15672` for the management page |
| `redis` | `redis:8.10` | `6379`, on `127.0.0.1` only |

Redis has no password here, so the Compose file publishes its port on `127.0.0.1` only. Other machines on your network
cannot reach it.

::: details Deeper: how the Compose file configures the data stores
- **KurrentDB** is the event store. It used to be called EventStoreDB, so the code and the container still say
  `eventstore`. It runs as a single node with `KURRENTDB_INSECURE=true`, which turns off TLS, the encryption of its
  connections. That is why every connection string ends in `tls=false`. It runs all projections and starts the
  standard ones (`KURRENTDB_RUN_PROJECTIONS=All`, `KURRENTDB_START_STANDARD_PROJECTIONS=true`). The standard projections build the
  `$ce-` category streams that NCafe's workers read. `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true` keeps the web UI's
  stream browser working.
- **RabbitMQ** creates the user `myuser` with password `mypassword`.
- **Redis** runs `redis-server --save 60 1 --appendonly yes --appendfsync everysec`. It writes an append-only file, a log of
  every change, and flushes it to disk every second. It also saves a snapshot every 60 seconds when at least one key
  changed.
- Each store keeps its data in named Docker volumes, so the data survives `down` and `up`.
:::

## Step 2: publish the .NET services

The Dockerfiles of the .NET services do not compile code. Each one copies a ready-made `output` folder into the
`mcr.microsoft.com/dotnet/aspnet:11.0-alpine` image. The build script fills those folders. It restores packages,
builds in Release mode and publishes the three APIs, the three workers and the gateway, each into its own `output`
folder.

::: code-group
```sh [Bash]
chmod +x build.sh
./build.sh
```
```powershell [PowerShell]
.\Build.ps1
```
:::

Run the script again after every code change. Otherwise Docker builds the images from the old `output` folders. Git
ignores these folders.

## Step 3: start the services

Pass both Compose files, so Compose knows about the data stores and the services together:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build
```

`--build` builds the images before starting them. This command is the same in Bash and PowerShell.

| Service | Container | Port on your machine |
|---|---|---|
| Web UI | `ncafe-ui` | `5000` |
| Gateway | `ncafe-gateway` | `5050` |
| Admin API | `ncafe-admin` | `5010` |
| Cashier API | `ncafe-cashier` | `5020` |
| Barista API | two copies, named by Compose | `5030` and `5031` |
| Admin, Cashier and Barista workers | `ncafe-admin-worker`, `ncafe-cashier-worker`, `ncafe-barista-worker` | none |

Compose runs two copies of the Barista API (`deploy: { replicas: 2 }`) and gives them the host ports `5030` and `5031`.
The workers publish no port, because nothing outside Docker needs to call them.

Compose has no start order for NCafe. Every service restarts by itself if it stops (`restart: unless-stopped`), and the
workers' outbox relays retry a message until its queue exists.

::: details Deeper: how the containers find each other
Every service container except the gateway reads its settings from
[`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local):

- `ASPNETCORE_ENVIRONMENT=Development`, which turns on Swagger and the `/health` and `/alive` endpoints.
- The connection strings, using container names: `esdb://eventstore:2113?tls=false`,
  `amqp://myuser:mypassword@rabbitmq:5672` and `redis:6379`.
- `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` and `BARISTA_BASE_ADDRESS`, all on `http://localhost:5050`. The web UI
  container writes them into `config.json` when it starts
  ([`40-write-config.sh`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/docker-entrypoint.d/40-write-config.sh)),
  and the page reads that file to find the gateway.

The gateway has its own settings in `services-compose.yaml`. It reaches the APIs at `http://admin:8080`,
`http://cashier:8080` and `http://barista:8080`, and it accepts calls from pages served on `http://localhost:5000` and
`http://localhost:5173`. Inside their containers, the .NET services listen on port `8080` and run as a non-root user.

The web UI image is built in two stages. A `node:24-alpine` stage installs the packages and builds the app, then an
`nginx:1.30-alpine` stage serves the built files on port `80`.
:::

## Open the app

Open `http://localhost:5000`. The page calls the gateway on `http://localhost:5050`. Then follow
[Try it out](/run/try-it).

Each API also serves [Swagger](https://swagger.io/tools/swagger-ui/), a page that lists its endpoints and lets you call
them:

- Admin: `http://localhost:5010/swagger`
- Cashier: `http://localhost:5020/swagger`
- Barista: `http://localhost:5030/swagger` and `http://localhost:5031/swagger`

To read a container's output, for example the Cashier API's:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml logs -f cashier
```

This setup sends no traces or metrics anywhere. [Run the pieces yourself](/run/standalone#why-there-is-no-telemetry-here)
explains why.

## Variant: the web UI with Vite

If you are changing the web UI, run it with its development server, [Vite](https://vite.dev/), and keep everything else
in Docker. Vite reloads the page as soon as you save a file.

First start everything except the `web-ui` container:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build --scale web-ui=0
```

Then start Vite. You need Node.js 24 for this. These commands are the same in Bash and PowerShell.

```sh
cd src/UI/NCafe.Web
npm install
npm run dev
```

Open `http://localhost:5173`. The page uses the same gateway on port `5050`, which the web UI's
[`public/config.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json) names, and
the gateway in Compose already accepts this address.

## Stop it

```sh
docker compose -f services-compose.yaml -f infrastructure-compose.yaml down
```

`down` removes the containers and keeps the volumes, so your products and orders are still there next time. To start
over with empty data, see [Reset and rebuild data](/operations/reset). The three stores must be reset together.

<div class="deeper">

**Go deeper:** [Try it out](/run/try-it) takes you through an order. [Ports and URLs](/reference/ports) lists every
address in one table.

</div>

## Learn more

- Docker, [Docker Compose overview](https://docs.docker.com/compose/)
- Docker, [Volumes](https://docs.docker.com/engine/storage/volumes/)
- Docker, [Networking overview](https://docs.docker.com/engine/network/)
