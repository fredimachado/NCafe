# Configuration

::: tip In short
Every setting NCafe reads, in one place. For each one you get its key, its default, the values it accepts, which
programs use it and what it changes. The page starts with how .NET reads settings, so you know where to change one.
:::

## How .NET reads settings

ASP.NET Core [configuration](https://learn.microsoft.com/aspnet/core/fundamentals/configuration/) treats settings as
key and value pairs. A key can have parts, joined with a colon, such as `ReadModels:KeyPrefix`. In a JSON file each part
is one level of nesting:

```json
{
  "ReadModels": {
    "KeyPrefix": "cashier"
  }
}
```

A program reads its settings from several **sources**. When two sources set the same key, the later one wins:

1. `appsettings.json` in the project's folder.
2. `appsettings.{Environment}.json`, for example `appsettings.Development.json`. The environment comes from the
   `ASPNETCORE_ENVIRONMENT` variable. [Environments](https://learn.microsoft.com/aspnet/core/fundamentals/environments)
   explains it.
3. Environment variables. Not every system allows a colon in a variable's name, so you write two underscores instead:
   `ReadModels__KeyPrefix=cashier`. A list item takes its position as the last part, as in `Cors__AllowedOrigins__0`.
4. Command-line arguments, such as `--ReadModels:KeyPrefix=cashier`.

Keys ignore upper and lower case. That is why Barista's `appsettings.json` can spell `queuePrefix` with a small `q` and
still set `RabbitMq:QueuePrefix`.

### Where each way of running NCafe sets them

- **Running a project yourself.** The program reads its `appsettings.json`. Its launch profile in
  `Properties/launchSettings.json` sets `ASPNETCORE_ENVIRONMENT=Development` and the port. The gateway's profile also
  sets its CORS origin and the API addresses.
- **Docker Compose.** [`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local) sets environment
  variables for every container in
  [services-compose.yaml](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) except the gateway.
  They hold the environment, the three connection strings and the web UI's gateway addresses. The gateway reads none
  of them. It has its own `environment:` block in the same file.
- **Aspire.** The [AppHost](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs)
  starts the stores itself and gives each program their addresses. Each `WithReference(...)` call adds an environment
  variable such as `ConnectionStrings__redis`, which overrides the `localhost` value in `appsettings.json`. Aspire also
  adds `services__{name}__http__0` variables with the addresses of the programs it references.
  Aspire's page on [environment variables](https://aspire.dev/fundamentals/environment-variables/) lists the naming
  rules.

Most NCafe settings are checked when the program starts, with
[options validation](https://learn.microsoft.com/dotnet/core/extensions/options#options-validation). A wrong value stops
the program at once, with a message that names the setting. The messages are quoted in each section below.

Durations use the .NET `TimeSpan` format `hh:mm:ss`. For example `00:00:30` is 30 seconds and `00:00:00.2` is 200
milliseconds. [TimeSpan format strings](https://learn.microsoft.com/dotnet/standard/base-types/standard-timespan-format-strings)
has the full format.

## Connection strings

A connection string is the address and login a program uses to reach a store. The code asks for the names
`eventstore`, `rabbitmq` and `redis`. The `appsettings.json` files spell them `EventStore`, `RabbitMq` and `Redis`,
which is the same key.

| Key | Value in `appsettings.json` | Used by |
|---|---|---|
| `ConnectionStrings:EventStore` | `esdb://localhost:2113?tls=false` | All three APIs and all three workers |
| `ConnectionStrings:RabbitMq` | `amqp://myuser:mypassword@localhost:5672` | The Cashier and Barista APIs, and all three workers. The Admin API does not use RabbitMQ. |
| `ConnectionStrings:Redis` | `localhost:6379` | All three APIs and all three workers |

- KurrentDB is the event store. It used to be called EventStoreDB, which is why the key says `EventStore`.
  `tls=false` is there because the Compose KurrentDB runs in insecure mode, without TLS.
- RabbitMQ is the message broker. `myuser` and `mypassword` match the login in `infrastructure-compose.yaml`.
- Redis holds the read models. The Barista API also uses it to share live updates between its two copies. The
  Cashier API writes its menu through a second connection that must point at exactly one Redis server.

With Docker Compose, `.env-local` replaces them with `esdb://eventstore:2113?tls=false`,
`amqp://myuser:mypassword@rabbitmq:5672` and `redis:6379`. These use the container names on Compose's network. Under
Aspire, the AppHost supplies all three, with the ports it picks for its own containers.

A missing connection string stops the program with a message such as
"Invalid Redis configuration: ConnectionStrings:redis is required." The worker's relay says
"Invalid EventStore configuration: ConnectionStrings:eventstore is required." or "Invalid RabbitMq configuration." The
Cashier API stops with "Invalid Redis configuration: the read-model writer needs exactly one endpoint in
ConnectionStrings:redis." if the Redis string lists several servers.

## ReadModels

| Key | Default | Allowed values | Set by |
|---|---|---|---|
| `ReadModels:KeyPrefix` | None, it is required | Lowercase letters, digits and `-` | Every API and worker: `admin`, `cashier` or `barista` |

The prefix is the first part of every Redis key the service owns. A **read model** is data kept in the shape a screen
reads, such as the list of open Barista tickets. A read model's key is `{prefix}:{model}`, for example
`cashier:order` or `barista:baristaOrder`. The prefix keeps each service's data apart in one shared Redis.

The API and the worker of the same service must use the same prefix, because the worker writes the keys the API reads.
If they differ, the API's lists stay empty without any error. A test in each API project compares the two files. A bad
value stops the program with "ReadModels:KeyPrefix is required and may contain only lowercase letters, digits and '-'."

[Workers](/services/workers) has more on the settings a worker shares with its API.

## EventStore:Resubscribe

A worker's **projection** is the part that reads the service's events and keeps its read models in Redis up to date.
These settings control how it retries after a failure, for example when KurrentDB or Redis is down.
The projection waits, then subscribes again from its last checkpoint. The wait doubles after each further failure, up
to the maximum. No `appsettings.json` sets them, so the defaults apply.

| Key | Default | Allowed values | Used by |
|---|---|---|---|
| `EventStore:Resubscribe:InitialDelay` | `00:00:01` | More than zero | All three workers |
| `EventStore:Resubscribe:MaxDelay` | `00:00:30` | At least `InitialDelay`, at most 5 minutes | All three workers |

With the defaults the waits are 1, 2, 4, 8 and 16 seconds, then 30 seconds each time. The validation messages are
"EventStore:Resubscribe:InitialDelay must be greater than zero.", "EventStore:Resubscribe:MaxDelay must not be less than
InitialDelay." and "EventStore:Resubscribe:MaxDelay must not exceed 5 minutes."

[Projections and read models](/concepts/projections) explains checkpoints and resubscribing.

## EventStore:OutboxRelay

These settings control each worker's outbox relay, which reads stored events and publishes messages to RabbitMQ. Only
the workers use them.

| Key | Default | Allowed values | Effect |
|---|---|---|---|
| `EventStore:OutboxRelay:Stream` | None, it is required | Any stream name | The stream the relay reads. |
| `EventStore:OutboxRelay:GroupName` | None, it is required | Any group name | The KurrentDB subscription group that remembers the relay's position. |
| `EventStore:OutboxRelay:InitialRetryDelay` | `00:00:01` | More than zero, at most `MaxRetryDelay` | The wait after the first failed publish. It doubles after each further failure. |
| `EventStore:OutboxRelay:MaxRetryDelay` | `00:00:30` | At most 30 seconds | The longest wait between publish attempts. |
| `EventStore:OutboxRelay:MaxRetryCount` | `60` | 1 to 100 | How many retries an event gets before the relay parks it, which sets it aside in KurrentDB for a person to look at. Used only when the relay creates the group. |

Each worker's `appsettings.json` sets the stream and the group:

| Worker | `Stream` | `GroupName` |
|---|---|---|
| `admin-worker` | `$ce-product` | `admin-outbox-relay` |
| `cashier-worker` | `$ce-order` | `cashier-outbox-relay` |
| `barista-worker` | `$ce-baristaOrder` | `barista-outbox-relay` |

Two of these need care:

- `GroupName`. A name the relay has never used creates a new group that starts at the first event, so the relay
  republishes everything. [Reset and rebuild data](/operations/reset) uses this on purpose to refill Cashier's menu.
- `MaxRetryCount`. KurrentDB stores it with the group when the group is created. Changing the setting later does
  nothing except log a warning. To change it, update the group itself, as
  [Parked events](/operations/parked-events) shows.

The validation messages are "EventStore:OutboxRelay:Stream is required.", "EventStore:OutboxRelay:GroupName is
required.", "EventStore:OutboxRelay:InitialRetryDelay must be greater than zero and at most MaxRetryDelay.",
"EventStore:OutboxRelay:MaxRetryDelay must be at most 30 seconds." and "EventStore:OutboxRelay:MaxRetryCount must be
between 1 and 100."

::: details Deeper: why the delay stops at 30 seconds
The relay holds one event at a time. For each delivery it allows 10 seconds to publish, then waits at most
`MaxRetryDelay`, then answers KurrentDB. The group's message timeout is 60 seconds, which is 10 plus 30 plus a 20-second
margin. If the relay held an event longer than the timeout, KurrentDB would assume it was lost and hand it out again.
So `MaxRetryDelay` may not go above 30 seconds, and the relay refuses to read from a group whose stored timeout is too
short for the configured delay. With the defaults an event gets 61 deliveries and about 28 minutes of waiting before it
is parked.
:::

## RabbitMq

| Key | Default | Allowed values | Used by |
|---|---|---|---|
| `RabbitMq:ExchangeName` | The program's own name, such as `NCafe.Cashier.Worker` | Any name | The workers, set to `admin`, `cashier` and `barista` |
| `RabbitMq:QueuePrefix` | None, it is required for a program that receives messages | Any name | The Cashier API, `cashier-service`, and the Barista API, `barista-service` |
| `RabbitMq:Retry:MaxAttempts` | `4` | 1 to 10 | The Cashier and Barista APIs |
| `RabbitMq:Retry:InitialDelay` | `00:00:00.2`, which is 200 milliseconds | 0 to 1 second | The Cashier and Barista APIs |

- `ExchangeName` is the RabbitMQ exchange the relay publishes to. An exchange is the entry point that routes each
  message to the right queues. The receiving service picks its exchange from the `[Message("...")]` attribute on its
  copy of the message, such as `[Message("cashier")]` on Barista's `OrderPlacedMessage`. The two must match, or
  RabbitMQ has no queue for the message and the relay finally parks it.
- `QueuePrefix` is the first part of every queue name the API creates. A queue is named
  `{QueuePrefix}.{exchange}.{routing key}`, and the routing key is the message type in snake case.
  [Dead-lettered messages](/operations/dead-letters#queue-names) lists the names.
- `Retry:MaxAttempts` is how many times the API tries one message in total before it moves it to the dead-letter
  queue, a side queue where the message waits for a person.
- `Retry:InitialDelay` is the wait before the second try. Each further wait doubles. With the defaults the waits are
  200, 400 and 800 milliseconds. Even at the largest settings the waits add up to 511 seconds, which stays below
  RabbitMQ's default acknowledgement timeout.

A program that receives messages checks these at startup. The messages are "RabbitMq:QueuePrefix is required for
RabbitMQ consumers.", "RabbitMq:Retry:MaxAttempts must be between 1 and 10." and "RabbitMq:Retry:InitialDelay must be
between 0 and 1 second."

## Gateway

The gateway is the single address the browser talks to. It forwards each request to the right API.
[Gateway](/services/gateway) explains it.

### Cors:AllowedOrigins

[CORS](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS) is the browser rule that stops a page from calling a
server on another origin unless that server allows it. An [origin](https://developer.mozilla.org/docs/Glossary/Origin) is
the scheme, host and port of a page, such as `http://localhost:5173`. The web UI and the gateway have different origins,
so the gateway must list the web UI's origin.

| Key | Default | Allowed values |
|---|---|---|
| `Cors:AllowedOrigins` | Empty, which fails at startup | A list of one or more exact origins |

Each origin must be written the way the browser writes it:

- It starts with `http://` or `https://`.
- It has no path and no trailing slash, so `http://localhost:5173/` is refused.
- The scheme and host are in lowercase, and only plain ASCII characters are allowed.
- It leaves out the port when the port is the scheme's default, 80 for `http` and 443 for `https`.
- It names one origin. A bare `*` that would allow every site is refused.

The gateway checks this by asking .NET to rebuild the origin from the value. If the result is not exactly the value
you wrote, the gateway refuses it, because the browser would never send that spelling and no request would match.

| Way of running | Allowed origins | Set in |
|---|---|---|
| Running the gateway yourself | `http://localhost:5173` | The gateway's launch profile |
| Docker Compose | `http://localhost:5000` and `http://localhost:5173` | `services-compose.yaml` |
| Aspire | The `web-ui` endpoint | The AppHost, as `Cors__AllowedOrigins__0` |
| Berthy | The web UI's public address, such as `https://ncafe-dev.skynet.homes` | The environment's overlay, such as `.berthy/berthy.dev.yml` |

A wrong value stops the gateway with "Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with
no path or trailing slash, for example http://localhost:5173."

### Upstream:PooledConnectionLifetime

| Key | Default | Allowed values |
|---|---|---|
| `Upstream:PooledConnectionLifetime` | Not set, which keeps .NET's default and reuses connections | A duration of zero or more |

The gateway keeps its connections to the APIs open and reuses them, which is called a
[connection pool](https://en.wikipedia.org/wiki/Connection_pool). This setting caps how long one connection may be
reused. Aspire sets it to `00:00:00`, so the gateway opens a new connection for every request. Aspire's own proxy in
front of the two Barista copies picks a copy per connection, so new connections spread the requests over both copies.
The Berthy manifest sets it too, because Docker Swarm also picks a copy per connection. Compose and the launch profile
leave it unset.

A negative value stops the gateway with "Upstream:PooledConnectionLifetime must be zero or positive, for example
00:00:00." See
[PooledConnectionLifetime](https://learn.microsoft.com/dotnet/api/system.net.http.socketshttphandler.pooledconnectionlifetime)
for what .NET does with it.

### The API addresses

The gateway's routes live in the `ReverseProxy` section of its
[appsettings.json](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/appsettings.json). They
send `/admin/...`, `/cashier/...` and `/barista/...` to `http://admin-api:8080`, `http://cashier-api:8080` and
`http://barista-api:8080`. Those names are looked up at run time in three settings:

| Key | Running it yourself | Docker Compose | Aspire |
|---|---|---|---|
| `services:admin-api:http:0` | `http://localhost:5010` | `http://admin:8080` | Set by `WithReference` |
| `services:cashier-api:http:0` | `http://localhost:5020` | `http://cashier:8080` | Set by `WithReference` |
| `services:barista-api:http:0` | `http://localhost:5030` | `http://barista:8080` | Set by `WithReference` |

As environment variables they are written `services__admin-api__http__0` and so on. When a setting is missing, the
gateway asks DNS for the name and uses the port in the route, `8080`. The Berthy manifest sets none of the three and
relies on that, because Berthy's network already knows the APIs as `admin-api`, `cashier-api` and `barista-api`.

## The web UI's config.json

The web UI is a single-page app that runs in the browser, so it cannot read environment variables. Instead it loads
`/config.json` when it starts, before it shows anything.

| Key | Value when you run it yourself |
|---|---|
| `adminBaseAddress` | `http://localhost:5050/admin` |
| `cashierBaseAddress` | `http://localhost:5050/cashier` |
| `baristaBaseAddress` | `http://localhost:5050/barista` |

All three are required and point at the gateway, one per service. The app removes trailing slashes. If the file is
missing or a key is empty, the page shows "NCafe could not start" with `config.json: request failed ({status})` or
`config.json: missing or invalid "{key}"`.

Where the file comes from depends on how you run the web UI:

- **`npm run dev` on its own.** Vite serves
  [public/config.json](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json), which
  points at the gateway on port 5050.
- **Aspire.** The Vite dev server answers `/config.json` itself, from the gateway address Aspire passes in
  `services__gateway__https__0` or `services__gateway__http__0`. See
  [vite.config.ts](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts).
- **The Docker image.** A script writes the file each time the container starts, from the variables
  `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` and `BARISTA_BASE_ADDRESS`. Compose sets them in `.env-local`, and
  Berthy in the environment's overlay. If one is missing, the container stops with a message such as "Set
  ADMIN_BASE_ADDRESS to the Admin API base address". The script is
  [40-write-config.sh](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/docker-entrypoint.d/40-write-config.sh).

## Other settings you may meet

| Key | Where it is set | Effect |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` in every launch profile and in `.env-local`, `Production` in the Berthy manifest | In `Development`, the APIs show Swagger, every program maps `/health` and `/alive`, and `appsettings.Development.json` is read. |
| `Logging:LogLevel:NCafe.Infrastructure` | `Trace` in every `appsettings.Development.json` | The shared infrastructure logs every step, which helps when you follow a message. |
| `AllowedHosts` | `*` in every `appsettings.json`. The Berthy overlays set the gateway's to its public hostname (none in `private`), its network name and `localhost`. | ASP.NET Core's [host filtering](https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel/host-filtering). `*` accepts a request for any host name. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Aspire sets it. The Berthy manifest sets it to `http://aspire-dashboard-web:18889`, with the dashboard's key in `OTEL_EXPORTER_OTLP_HEADERS`. | When it is set, each program sends its logs, traces and metrics there. Without it, nothing is sent. [Observability](/concepts/observability) explains this. |
| `PORT` | Aspire sets it for the web UI | The port the Vite dev server listens on. Without it, Vite uses 5173. |

::: details Deeper: fixed values you cannot configure
Some numbers are constants in the code, because other numbers depend on them:

- The relay allows 10 seconds for one publish, creates its group with a 60-second message timeout, and keeps a 20-second
  margin. It holds one event at a time.
  ([OutboxRelaySettings.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/OutboxRelaySettings.cs))
- Each API receives one message at a time per queue. RabbitMQ calls this a prefetch of 1.
- Cashier's menu writer waits at most 2 seconds for Redis to write a change to disk.
  ([RedisReadModelWriter.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisReadModelWriter.cs))
- The Barista API shares live updates through Redis channels that start with `barista`.
:::

## The stores' own settings

KurrentDB, RabbitMQ and Redis run in containers, and the containers have settings of their own. NCafe's code does not
read them, but it depends on them. Compose sets them in
[`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml).

| Store | Setting in Compose | Effect |
|---|---|---|
| KurrentDB | `KURRENTDB_INSECURE=true` | Turns off TLS and logins, which is why the connection strings end in `tls=false` |
| KurrentDB | `KURRENTDB_RUN_PROJECTIONS=All`, `KURRENTDB_START_STANDARD_PROJECTIONS=true` | Runs KurrentDB's built-in projections, which build the `$ce-` category streams the workers read |
| KurrentDB | `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true` | Turns on the HTTP protocol that KurrentDB's stream browser reads streams with |
| KurrentDB | `KURRENTDB_CLUSTER_SIZE=1`, `KURRENTDB_NODE_PORT=2113` | One node, listening on port 2113 |
| RabbitMQ | `RABBITMQ_DEFAULT_USER=myuser`, `RABBITMQ_DEFAULT_PASS=mypassword` | The login in every `ConnectionStrings:RabbitMq` |
| Redis | `--appendonly yes --appendfsync everysec` | Writes every change to an append-only file and saves it to disk every second |
| Redis | `--save 60 1` | Also saves a snapshot every 60 seconds when at least one key changed |

Under Aspire, the AppHost sets `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true` on `eventstore` and passes
`--appendonly yes --appendfsync everysec` to `redis`. [Run with Docker Compose](/run/docker) and
[Run with Aspire](/run/aspire) say more about each container.

<div class="deeper">

**Go deeper:** the programs register each setting with its checks in
[DependencyRegistration.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/DependencyRegistration.cs)
and the gateway's
[Program.cs](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/Program.cs).
[Ports and URLs](/reference/ports) lists every address.

</div>

## Learn more

- Microsoft, [Configuration in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/configuration/)
- Microsoft, [Options pattern in .NET](https://learn.microsoft.com/dotnet/core/extensions/options)
- Aspire, [Environment variables](https://aspire.dev/fundamentals/environment-variables/)
- Docker, [Set environment variables in Compose](https://docs.docker.com/compose/how-tos/environment-variables/)
