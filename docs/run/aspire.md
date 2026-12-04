# Run with Aspire

::: tip In short
One command, `aspire run`, starts all of NCafe: three data stores in containers, three APIs, three workers, the
gateway and the web UI. Aspire starts them in a safe order, wires their addresses together and opens a dashboard where
you can watch every piece. This is the easiest way to run NCafe.
:::

## What Aspire does

NCafe is about a dozen programs. Starting them by hand means opening a dozen terminals, remembering ports and starting
things in the right order. [Aspire](https://aspire.dev/) does that for you.

Think of the person who opens the café in the morning. They switch on the coffee machine and the till before the staff
start, and they tell each person where to find the others. Aspire's **AppHost** is that person. It is a small C#
program, [`NCafe.AppHost`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs), that
lists every piece of NCafe and what each piece needs. Aspire calls each piece a **resource**.

The Aspire CLI finds the AppHost through
[`aspire.config.json`](https://github.com/fredimachado/NCafe/blob/main/aspire.config.json) at the repository root.

## Start it

Make sure Docker is running, then from the repository root run:

```sh
aspire run
```

The CLI builds the code, starts every resource and prints a link to the dashboard. The first run takes longer,
because Docker downloads the KurrentDB, RabbitMQ and Redis images. `aspire run` stays in the foreground. Press
**Ctrl+C** to stop everything.

You have two other ways to start it:

- `aspire start` starts NCafe in the background and gives you your terminal back. `aspire stop` stops it later.
- In an IDE, set `NCafe.AppHost` as the startup project and run it.

## What starts, and in what order

Some pieces must not start before others. A service that sends messages needs the receiving queue to exist first, or
RabbitMQ has nowhere to put the message. The AppHost says this with `WaitFor`. Aspire holds a resource back until the
resources it waits for are running and healthy.

```mermaid
flowchart LR
  I["KurrentDB, RabbitMQ, Redis"]
  CA["cashier-api"]
  AA["admin-api"]
  BA["barista-api<br/>2 copies"]
  CW["cashier-worker"]
  AW["admin-worker"]
  BW["barista-worker"]
  G["gateway"]
  W["web-ui"]

  I --> AA & CA & BA & CW
  CA --> AW & BW
  I --> AW & BW
```

The arrows point from what must be ready to what waits for it. In words:

1. Aspire starts the three containers first: `eventstore` (KurrentDB), `rabbitmq` and `redis`.
2. When they are healthy, it starts the three APIs and `cashier-worker`. `admin-api` waits only for KurrentDB and
   Redis, because the Admin API does not use RabbitMQ.
3. `admin-worker` and `barista-worker` also wait for `cashier-api`. Admin and Barista send messages that only Cashier
   receives, so Cashier's queues must exist before they publish.
4. The `gateway` and `web-ui` wait for nothing. They start right away.

How does Aspire know Cashier's queues exist? It checks `cashier-api` with a health check, a small request to `/alive`
that asks whether the program is up. RabbitMQ keeps messages in queues, and binding a queue tells RabbitMQ which
messages belong in it. The Cashier API creates and binds its queues while it starts, before it answers any request, so
the first good answer from `/alive` means the queues are ready.

::: details Deeper: why cashier-worker does not wait for Barista
`cashier-worker` publishes messages that Barista receives, so you might expect it to wait for `barista-api`. It does
not, because Barista runs as two copies, and waiting for `barista-api` would wait for both. Instead, Cashier's outbox
relay retries a message until either Barista copy has bound the shared queue. A message sent in the first seconds of a
fresh start may need one or two retries. [The outbox](/concepts/outbox) explains the relay and its retries.
:::

## The dashboard

The dashboard is a web page where you watch NCafe run. Open it with the link `aspire run` prints. The link carries a
login token in its `t` parameter, so it logs you in. The address comes from the AppHost's
[launch settings](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Properties/launchSettings.json):

| AppHost profile | Dashboard address |
|---|---|
| `https`, the first profile | `https://localhost:17129` |
| `http` | `http://localhost:15064` |

The **Resources** page lists every resource with its state and its endpoints, the addresses where it listens. Click an
endpoint to open it. Other pages show console output, structured logs, traces and metrics.
[Look inside](/run/look-inside) walks through them.

## Barista runs twice

The AppHost starts the Barista API as two copies with `WithReplicas(2)`. The dashboard lists both copies, each under
its own name. Aspire puts a small proxy in front of them, a program that takes each connection and passes it on. The
proxy picks a copy for each new connection.

The gateway opens a fresh connection for every request it forwards, so its requests spread over both copies. The AppHost
sets this with the gateway setting `Upstream__PooledConnectionLifetime=00:00:00`.
[Gateway](/services/gateway) explains why, and [Two Barista instances](/services/barista/replicas) explains how two
copies share one queue and keep every screen live.

## Open the web UI

Find the `web-ui` resource on the dashboard and click its endpoint. Aspire picks the port, so it can change between
runs. Aspire runs the web UI with `npm run dev` in `src/UI/NCafe.Web` and tells it which port to use.

Two settings connect the web UI and the gateway:

- The web UI's development server answers `/config.json` with the gateway's address, which Aspire gives it. See
  [`vite.config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts).
- The AppHost passes the web UI's address to the gateway as `Cors__AllowedOrigins__0`, so the gateway accepts calls
  from that page.

Then follow [Try it out](/run/try-it) to place your first order.

## Data and passwords

The three containers keep their data in Docker volumes, so your products and orders survive a restart. To start over
with empty data, see [Reset and rebuild data](/operations/reset).

Aspire creates the passwords for RabbitMQ and Redis. They are not in the repository.

| Store | User | Password |
|---|---|---|
| RabbitMQ | `guest` | Random, created by Aspire |
| Redis | none | Random, created by Aspire |

Aspire saves the passwords it creates in the AppHost's [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets),
so they stay the same from run to run. To read them, run this from the repository root:

```sh
aspire secret list
```

The `rabbitmq` resource's details on the dashboard also list its `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS`
environment variables. You need these to log in to the RabbitMQ management page.

::: details Deeper: how the AppHost configures the three containers
- **KurrentDB** is the event store. It used to be called EventStoreDB, which is why its resource is named
  `eventstore`. The AppHost sets `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true`, because KurrentDB's stream browser reads
  streams over that HTTP protocol
  ([EventStore issue #2640](https://github.com/EventStore/EventStore/issues/2640)).
- **RabbitMQ** runs with its management plugin, the web page where you see exchanges and queues.
- **Redis** runs with an append-only file, a log of every change that Redis flushes to disk every second
  (`--appendonly yes --appendfsync everysec`). A crash then loses about one second of read-model writes. Aspire 17 has no option for this, so the AppHost adds the flags to
  the `redis-server` command line itself, in `AppendOnlyPersistence`. Cashier's product catalog depends on it, as
  [Product catalog](/services/cashier/catalog) explains.

Every service gets its connection strings, the address and login of each data store, from Aspire through environment
variables such as `ConnectionStrings__eventstore`. These replace the `localhost` addresses in each service's `appsettings.json`.
:::

## Stop it

- After `aspire run`, press **Ctrl+C**.
- After `aspire start`, run `aspire stop`.

Aspire stops the containers. The volumes, and your data, stay.

<div class="deeper">

**Go deeper:** [Try it out](/run/try-it) takes you through an order, and [Look inside](/run/look-inside) shows how to
follow it in the dashboard. The AppHost's code is in
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs).

</div>

## Learn more

- Aspire, [What is Aspire?](https://aspire.dev/)
- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
- Aspire, [Install the CLI](https://aspire.dev/get-started/install-cli/)
