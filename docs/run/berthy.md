# Deploy with Berthy

::: tip In short
[Berthy](https://berthy.pages.dev/) deploys NCafe to your own Linux server and publishes it on the internet. The data
stores run as Docker Compose apps, the services as Docker Swarm services, and a Cloudflare Tunnel brings the public
traffic in. The Aspire dashboard runs beside them and shows what the services and Berthy itself report. The manifests
live in the repository's `.berthy/` folder. This page shows what they describe, then how to set up a server, deploy,
ship a new version and look inside. Without a domain, NCafe can run there too, reached through an SSH tunnel.
:::

## What Berthy is

The other pages run NCafe on your own machine. To let other people use it, it has to run on a server that is always on,
with a public address. Someone has to start each program there, in the right order, with the right settings, and
replace it when a new version comes out.

[Berthy](https://github.com/fredimachado/berthy) does that job. It is one program with two halves. On the server it runs
as the **agent**, next to Docker. On your machine, or in a CI job, it is the **CLI**, which talks to the agent over a
private network. You describe what should run in a **manifest**, a YAML file in the repository, and Berthy makes the
server match it.

Berthy also puts what it deploys on the internet. Give an app a hostname, a subdomain of a domain you own on
Cloudflare, such as `ncafe-dev.example.com`, and Berthy creates a
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), runs its
connector on the server, and adds the hostname's route and DNS record once the app is healthy. The app then answers
over HTTPS at that address, and the server opens no port to the internet.

Berthy builds nothing. NCafe's GitHub Actions workflows already build an image of each service and push it to
[GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry),
and Berthy deploys those images. Three words come up in every command:

- The **project** is NCafe, `project: ncafe` in the manifest.
- An **environment** is one place the project runs. The manifests describe three, `dev`, `prod` and `private`, and
  every command names one, such as `-e dev`. Each environment has its own Docker network, such as `ncafe-dev`, and its
  own secrets. The author's copy runs in `dev`. `prod` is there to show what a second environment looks like, and
  `private` runs NCafe without a domain.
- An **app** is one thing Berthy runs. An **image app** runs an image as a
  [Docker Swarm service](https://docs.docker.com/engine/swarm/how-swarm-mode-works/services/), which can replace its
  containers one by one without downtime. A **Compose app** runs a Docker Compose file, which suits the data stores.

## The files in `.berthy/`

| File | What it holds |
|---|---|
| [`berthy.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.yml) | The base manifest: the thirteen apps, their settings, health checks and order, and where Berthy sends its own telemetry |
| [`berthy.dev.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.dev.yml) | The `dev` environment: its public addresses |
| [`berthy.prod.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.prod.yml) | An example `prod` environment: its public addresses, and `protected: true`. Nothing is deployed there. |
| [`berthy.private.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.private.yml) | The `private` environment, with no domain: no tunnel, the proxy, and the addresses an SSH tunnel gives |
| [`compose/`](https://github.com/fredimachado/NCafe/tree/main/.berthy/compose) | One Compose file for each data store, `eventstore.yml`, `rabbitmq.yml` and `redis.yml`, `otel-collector.yml` for the collector, and `proxy.yml` for the proxy |

A file like `berthy.dev.yml` is an **overlay**. Berthy reads `berthy.yml` and lays the overlay of the chosen environment
on top of it. Berthy looks for `berthy.yml` in the current folder and then in `.berthy/`, so run its commands from the
repository's root folder.

Eleven of the thirteen apps are the same programs as in [Docker Compose](/run/docker). The dashboard and the collector
show what the others do, and `private` adds a proxy:

| App | Kind | What it runs | Its name on the network |
|---|---|---|---|
| `eventstore`, `rabbitmq`, `redis` | Compose | KurrentDB, RabbitMQ and Redis | `eventstore`, `rabbitmq`, `redis` |
| `admin`, `cashier`, `barista` | Image | The three APIs, as the role `api`. Barista runs twice. | `admin-api`, `cashier-api`, `barista-api` |
| `admin-worker`, `cashier-worker`, `barista-worker` | Image | The three workers, as the role `worker` | Nothing calls them |
| `gateway` | Image | The gateway, as the role `web`. Public. | `gateway-web` |
| `web-ui` | Image | The web UI, as the role `web`. Public. | `web-ui-web` |
| `aspire-dashboard` | Image | The [Aspire dashboard](https://aspire.dev/dashboard/standalone/) on its own, as the role `web`. Public. | `aspire-dashboard-web` |
| `otel-collector` | Compose | An [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) that passes Berthy's own telemetry to the dashboard | Nothing on the network calls it |
| `proxy` | Compose | Only in `private`: an nginx that puts the web UI, the gateway and the dashboard on the server's loopback | Nothing on the network calls it |

A **role** is one way to run an app's image, with its own replicas and health check. On the environment's network,
Berthy names each role `<app>-<role>`, so the Admin API is `admin-api`. A Compose service gets the name its Compose file
gives it.

```mermaid
flowchart LR
  B["Browser"] --> CF["Cloudflare"]
  CF -- "tunnel" --> C["cloudflared<br/>on the server"]
  C --> UI["web-ui"]
  C --> GW["gateway"]
  C --> D["aspire-dashboard"]
  GW --> API["admin-api<br/>cashier-api<br/>barista-api ×2"]
  API --> S[("eventstore<br/>rabbitmq<br/>redis")]
  W["three workers"] --> S
```

Nothing on the server listens on a public port. Berthy runs `cloudflared`, the connector of a
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), which
dials out to Cloudflare and carries the visitors' requests back in to the web UI, the gateway and the dashboard.

Telemetry takes its own path to the dashboard. Every .NET service sends its own straight there. Berthy's agent runs on
the server, outside the environment's network, so it sends its own through the collector:

```mermaid
flowchart LR
  N["every .NET service"] --> D["aspire-dashboard"]
  A["Berthy's agent<br/>on the server"] --> OC["otel-collector"] --> D
```

::: details Deeper: how the manifest differs from Docker Compose
- **Production settings.** Every .NET service runs with `ASPNETCORE_ENVIRONMENT=Production`. So the APIs show no
  Swagger, `/health` and `/alive` are not mapped, and `appsettings.Development.json` is not read.
- **Health checks.** Each image app's health check calls `/healthz` with `wget`, which the images contain. Every .NET
  service and the web UI's nginx answer it in every environment. A new version takes traffic only once it is healthy.
  The Compose files give each data store a health check too. The dashboard's image has no health check and no shell
  or `wget` to run one. So Berthy counts a copy as started once it has run for 10 seconds (`health.uptime`), then
  calls its `/health` over the network (`readiness`). The collector's image has no health check either, and it runs
  without one.
- **Passwords.** Redis asks for a password, and RabbitMQ's user is `ncafe` with a password of its own. Berthy keeps both
  in its agent, encrypted. The manifest names the secrets and builds the connection strings from them with
  `env.template`: `amqp://ncafe:${RABBITMQ_PASSWORD}@rabbitmq:5672` and `redis:6379,password=${REDIS_PASSWORD}`.
  KurrentDB runs without TLS or users, as in the other setups. Only the environment's network and the server's
  loopback reach it.
- **Data that stays.** The three data stores are `stateful: true`. Berthy never recreates their containers unless a
  command names the app and passes `--allow-recreate`.
- **Telemetry.** Every .NET service sends its logs, traces and metrics over OTLP to the dashboard's port 18889,
  `http://aspire-dashboard-web:18889`, under the name the AppHost gives it, such as `cashier-api`. The two Barista
  copies report themselves as `barista-api-1` and `barista-api-2`, from the slot number Swarm gives each copy. The
  dashboard accepts telemetry only with the key `OTLP_API_KEY` in the `x-otlp-api-key` header, which the services send
  through `OTEL_EXPORTER_OTLP_HEADERS`.
- **Berthy's own telemetry.** The manifest's `telemetry` section makes Berthy's agent send its metrics, the server's and
  each container's, and a log record when each operation starts and ends. The agent runs on the server, outside the
  environment's network: it cannot reach `aspire-dashboard-web` and does not know the key. So it sends to
  `otel-collector` on the server's loopback, port 4318, and the collector passes everything on with the key.
- **Order.** `depends_on` decides the order of a full deploy: the data stores and the dashboard, then the collector and
  the APIs, then the workers, then the gateway, then the web UI. The services do not wait for the dashboard: without
  it, they run and their telemetry is lost. The Admin and Barista workers come after the Cashier API, and the Cashier
  worker after the Barista API, because each worker's relay publishes to queues that those APIs create.
- **Finding the APIs.** The gateway has no service discovery settings here. Service discovery then asks the network for
  the names in the gateway's configuration, such as `http://admin-api:8080`, and Berthy's role names match them.
  [The gateway's page](/services/gateway#how-the-gateway-finds-the-services) explains why.
- **Two Barista copies.** `replicas: 2` runs two copies of the Barista API. Swarm shares the connections between them,
  and the gateway opens a new connection for every request (`Upstream__PooledConnectionLifetime: "00:00:00"`), so each
  request can reach either copy, as under Aspire.
- **Memory limits.** Each .NET service and the dashboard may use 512 MB and the web UI 128 MB, so one service cannot
  starve the others.
- **The data stores' web pages.** The KurrentDB UI listens on port 2113 and RabbitMQ's management UI on port 15672,
  at the addresses in `KURRENTDB_UI_ADDRESS` and `RABBITMQ_UI_ADDRESS`: the server's loopback in `berthy.yml`, and its
  address on the home network, `192.168.0.186`, in the `dev` overlay. KurrentDB's port also serves the database, which
  has no users, so anyone who reaches it can read and change every event. RabbitMQ's page asks for a password. Give
  them only an address on a network you trust, or keep them on the loopback and use an SSH tunnel, as
  [Look inside](#look-inside) shows.
:::

## The public addresses

| Environment | Web UI | Gateway | Aspire dashboard |
|---|---|---|---|
| `dev` | `https://ncafe-dev.skynet.homes` | `https://ncafe-api-dev.skynet.homes` | `https://ncafe-dashboard-dev.skynet.homes` |
| `prod` | `https://ncafe.skynet.homes` | `https://ncafe-api.skynet.homes` | `https://ncafe-dashboard.skynet.homes` |

Only the `dev` addresses answer. The `prod` ones are what its overlay would publish. `private` has none:
[Deploy without a domain](#deploy-without-a-domain) reaches it through an SSH tunnel.

Each public app has one hostname, because a Cloudflare Tunnel sends each hostname to one service. The dashboard needs
nothing else. For the web UI and the gateway, each overlay sets four things that must agree:

- `hostnames` of the `web` roles of `web-ui` and `gateway`.
- The gateway's `Cors__AllowedOrigins__0`, the web UI's address, so the browser lets the page call the gateway.
- The gateway's `AllowedHosts`, the host names it answers to. It refuses any other with `400 Bad Request`.
- The web UI's `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` and `BARISTA_BASE_ADDRESS`, the gateway's address plus
  `/admin`, `/cashier` and `/barista`. The container writes them to `config.json` when it starts.

`skynet.homes` is the domain of NCafe's author, and these pages show it as an example. Your copy needs a domain of your
own: [Make the manifests yours](#make-the-manifests-yours) shows what to change.

## Before you start

You need:

- **A Linux server** with systemd, on amd64 or arm64, with a private address that your machine reaches, for example
  over [WireGuard](https://www.wireguard.com/) or [Tailscale](https://tailscale.com/). You log in with an SSH key, as
  `root` or as a user with `sudo` that asks for no password. Berthy installs Docker there if it is missing.
- **The Berthy CLI**, version 1.0.0 or later, on your machine. Download it from
  [Berthy's releases](https://github.com/fredimachado/berthy/releases) and check it with `berthy version`.
- **A domain of your own, on Cloudflare.** The public addresses are hostnames under a domain you own, and Cloudflare
  must run that domain's DNS, so the tunnel can publish them. If you have no domain, buy one from any registrar, or
  from Cloudflare. Then
  [add it to your Cloudflare account](https://developers.cloudflare.com/fundamentals/manage-domains/add-site/) and, at
  the registrar, replace its nameservers with the two that Cloudflare gives you. Cloudflare calls a domain on your
  account a **zone**.
- **A Cloudflare [API token](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/)** that may
  edit your account's tunnels and your zone's DNS records.

You do not need .NET, Node.js or Docker on your machine. The images are public, so the server pulls them without a
password. Without a domain, you need neither of the last two: [Deploy without a domain](#deploy-without-a-domain)
shows how.

## Make the manifests yours

The manifests in `.berthy/` deploy the author's copy of NCafe. Three things in them belong to the author's domain,
Cloudflare account and server, and a deploy with them fails on yours. Change them before you deploy:

| What | Where | Change it to |
|---|---|---|
| The domain, `skynet.homes` | Both overlays, `berthy.dev.yml` and `berthy.prod.yml`: the `hostnames`, the gateway's `AllowedHosts` and `Cors__AllowedOrigins__0`, and the web UI's three `*_BASE_ADDRESS` settings | Your domain |
| The Cloudflare account | `account_id` under `ingress`, in `berthy.yml` | Your account's ID, which [Cloudflare shows how to find](https://developers.cloudflare.com/fundamentals/account/find-account-and-zone-ids/) |
| The server's address on the home network, `192.168.0.186` | `KURRENTDB_UI_ADDRESS` and `RABBITMQ_UI_ADDRESS`, in `berthy.dev.yml` | Your server's address on a network you trust, or delete both settings to keep the pages on the server's loopback |

Each overlay names the domain ten times, so replace it with one command. From the repository's root folder, with your
domain in place of `example.com`:

::: code-group
```sh [Bash]
perl -pi -e 's/skynet\.homes/example.com/g' \
  .berthy/berthy.dev.yml .berthy/berthy.prod.yml
```
```powershell [PowerShell]
foreach ($file in '.berthy/berthy.dev.yml', '.berthy/berthy.prod.yml') {
  $text = (Get-Content $file) -replace 'skynet\.homes', 'example.com'
  Set-Content $file $text
}
```
:::

The names in front of the domain, such as `ncafe-dev` and `ncafe-api-dev`, can stay. The deploy creates their DNS
records in your zone.

## Step 1: set up the server

`berthy setup` turns a bare server into a Berthy server. It deploys nothing. Preview it first: `--dry-run` connects
over SSH and reports what it would change, without changing anything. Use your own SSH login and private address.

```sh
berthy setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710 --dry-run
berthy setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710
```

Setup installs Docker if it is missing, turns on Swarm mode, installs the agent as a service listening on
`10.0.0.5:7710` and creates the network `ncafe-dev`. It saves an admin token on your machine and a copy of the agent's
encryption key under `~/.berthy/keys`. Keep a second copy of that key in a password manager. Without it, the secrets
are lost if the server is.

NCafe stops there. To try a second environment, set up `prod` the same way with `-e prod`, on the same server or
another one.

## Step 2: set the secrets

The manifest names four secrets. At a terminal, setup already offers to set them, so this step may be done.

| Secret | What it is | Who chooses it |
|---|---|---|
| `REDIS_PASSWORD` | Redis's password | Berthy generates it. Nobody needs to know it. |
| `OTLP_API_KEY` | The key that the services and the collector send with their telemetry, and the dashboard checks | Berthy generates it. Nobody needs to know it. |
| `RABBITMQ_PASSWORD` | The password of RabbitMQ's user `ncafe` | You, because you log in to RabbitMQ's management UI with it. Use letters and digits only: it goes into a URL as it is. |
| `CLOUDFLARE_API_TOKEN` | The Cloudflare API token from [Before you start](#before-you-start) | You |

Set the missing ones. Each `set` asks for the value at a hidden prompt, so it never lands in your shell's history:

```sh
berthy secret generate -e dev
berthy secret set RABBITMQ_PASSWORD -e dev
berthy secret set CLOUDFLARE_API_TOKEN -e dev
berthy secret list -e dev
```

Where the apps already run, Berthy won't generate a missing secret, in case a running app holds an old value. For a
secret the manifest has just added, nothing does, so generate it by name with `--replace`:
`berthy secret generate OTLP_API_KEY -e dev --replace`.

RabbitMQ creates its user only on its first start, while its data volume is empty. Setting a new `RABBITMQ_PASSWORD`
later changes the services' connection strings but not the password RabbitMQ checks. Change both together, or
[start over](#start-over-with-empty-data).

## Step 3: deploy

Check the manifest, start the tunnel, then deploy everything:

::: code-group
```sh [Bash]
berthy config validate -e dev
berthy ingress apply -e dev
berthy deploy -e dev --version aspire-dashboard=17.0.0 \
  --version admin=0.1.1-alpha.132 --version admin-worker=0.1.1-alpha.132 \
  --version cashier=0.1.1-alpha.131 --version cashier-worker=0.1.1-alpha.131 \
  --version barista=0.1.1-alpha.131 --version barista-worker=0.1.1-alpha.131 \
  --version gateway=0.0.0-alpha.280 --version web-ui=0.0.0-alpha.280
```
```powershell [PowerShell]
berthy config validate -e dev
berthy ingress apply -e dev
berthy deploy -e dev --version aspire-dashboard=17.0.0 `
  --version admin=0.1.1-alpha.132 --version admin-worker=0.1.1-alpha.132 `
  --version cashier=0.1.1-alpha.131 --version cashier-worker=0.1.1-alpha.131 `
  --version barista=0.1.1-alpha.131 --version barista-worker=0.1.1-alpha.131 `
  --version gateway=0.0.0-alpha.280 --version web-ui=0.0.0-alpha.280
```
:::

`ingress apply` creates the tunnel `ncafe-dev` and starts its connector. `deploy` with no app deploys all thirteen,
each after the apps it depends on, and waits for each one to be healthy. Once an app with a hostname is healthy, the
deploy adds its route and DNS record, so each of the three hostnames goes live only when its app can answer.

The versions above are examples. Each service's workflow tags its images with a version that
[MinVer](https://github.com/adamralph/minver) computes from the Git history, and a service's API and worker share it.
`berthy versions admin -e dev` lists the tags of the Admin images. The first deploy of an image app needs its version.
After that, an app you leave out keeps the version it runs. The dashboard's version is the version of the Aspire
packages in `Directory.Packages.props`. The Compose apps take no version: their Compose files name their images.

`prod` is protected. A deploy there names each image by its digest, such as `sha256:4f2a…`, which cannot move the way
a tag can. At a terminal you may still give tags: the CLI resolves each one to its digest, shows the plan and asks
before it deploys.

## Step 4: check it

```sh
berthy ps -e dev
berthy ingress status -e dev
```

`ps` lists the apps with their replicas, health and versions. Then open the web UI's address, such as
`https://ncafe-dev.skynet.homes`, and follow [Try it out](/run/try-it). The dashboard has its own address, such as
`https://ncafe-dashboard-dev.skynet.homes`, and [The Aspire dashboard](#the-aspire-dashboard) shows how to log in.

## Deploy without a domain

Without a domain of your own, NCafe can still run on your server, for you alone. The `private` environment puts
nothing on the internet and needs no Cloudflare account. Its overlay, `berthy.private.yml`, takes the tunnel out with
`ingress: null`, gives no app a hostname, and adds one app, `proxy`. An SSH tunnel from your machine then reaches the
web UI, the gateway and the dashboard through the proxy:

```mermaid
flowchart LR
  B["Browser"] --> T["ssh -L<br/>on your machine"]
  T -- "SSH" --> P["proxy<br/>on the server's loopback"]
  P --> UI["web-ui"]
  P --> GW["gateway"]
  P --> D["aspire-dashboard"]
```

The proxy is there because Berthy can't publish an image app's port on the server: a role's `port` is open only on the
environment's network, and only managed ingress takes it further. A Compose app may publish ports, so `proxy` runs
nginx on the network and publishes three ports on the server's loopback: 8080 for the web UI, 8081 for the gateway and
18888 for the dashboard.

Follow the steps above with `-e private` in place of `-e dev`, and with these changes:

- **Make the manifests yours:** skip it. The `private` overlay names no domain, and the Cloudflare account goes with
  the tunnel.
- **Step 1:** on a server that already runs another environment, such as `dev`, leave out `--listen`. Setup adds
  `private` beside it.
- **Step 2:** the manifest names three secrets. There is no `CLOUDFLARE_API_TOKEN`.
- **Step 3:** skip `berthy ingress apply`. The deploy deploys fourteen apps, the proxy after the three it serves.
- **Step 4:** in place of the public addresses, open the SSH tunnel, with your own SSH login and server:

::: code-group
```sh [Bash]
ssh -N -L 8080:127.0.0.1:8080 -L 8081:127.0.0.1:8081 \
  -L 18888:127.0.0.1:18888 -L 2114:127.0.0.1:2114 \
  -L 15673:127.0.0.1:15673 ops@10.0.0.5
```
```powershell [PowerShell]
ssh -N -L 8080:127.0.0.1:8080 -L 8081:127.0.0.1:8081 `
  -L 18888:127.0.0.1:18888 -L 2114:127.0.0.1:2114 `
  -L 15673:127.0.0.1:15673 ops@10.0.0.5
```
:::

While it is open, NCafe is on your machine:

| Address | What it reaches |
|---|---|
| `http://localhost:8080` | The web UI. Follow [Try it out](/run/try-it) from here. |
| `http://localhost:8081` | The gateway |
| `http://localhost:18888` | The Aspire dashboard. The login link in its log works as it is. |
| `http://localhost:2114` | The KurrentDB UI |
| `http://localhost:15673` | RabbitMQ's management UI |

`-N` keeps the tunnel open without a shell on the server, until you press Ctrl+C. The web UI and the gateway know their
addresses as `http://localhost:8080` and `http://localhost:8081`, so keep those ports and the name `localhost`: the
gateway answers only the page at `http://localhost:8080`. If a program on your machine already uses one of the ports,
stop it while the tunnel is open.

Every port that `private` opens on the server differs from `dev`'s, so the two environments can share a server: the
data stores' pages are on 2114 and 15673, and the collector on 4319. The rest of this page works the same with
`-e private`. To stop the apps, add `proxy` to the Compose apps in the second loop. To remove the environment, leave
out `--tunnel` and the Cloudflare token.

## Ship a new version

When a change reaches `main`, the workflow of each service it touches publishes new images. Deploy the new version of
an app by name:

```sh
berthy deploy cashier -e dev --version 0.1.1-alpha.140
berthy deploy cashier-worker -e dev --version 0.1.1-alpha.140
```

Berthy starts the new version beside the old one and moves the traffic once the new one is healthy. If it never
becomes healthy, Berthy puts the old version back by itself. `berthy history cashier -e dev` lists the releases, and
`berthy rollback cashier -e dev` goes back to the one before.

A change to a Compose file or to a data store's settings reaches the server with `berthy deploy <app> -e dev`. If it
would recreate a data store's container, Berthy refuses until you add `--allow-recreate`. The data stays in the volume,
but the store is down while its container is replaced.

[Deploying without downtime](/beyond/deploying) explains what runs side by side during a deploy, and what a real
system does so old and new versions get along.

## Look inside

Berthy shows the apps' logs and the server's numbers, at the command line or in its terminal UI. The Aspire dashboard
keeps the services' logs, traces and metrics. KurrentDB and RabbitMQ have web pages of their own, and `berthy exec`
runs a command in any app's container.

### Read the logs

`berthy logs` prints the last 100 lines an app's containers wrote:

```sh
berthy logs cashier -e dev
berthy logs cashier -e dev --since 10m
berthy logs cashier-worker -e dev --follow
berthy logs barista -e dev --tail 500 --grep "fail|error"
```

Each line starts with the time, in UTC, and its source: the role and the start of the container's ID. Barista runs two
replicas, so its lines come from two sources:

```text
2026-12-05T06:23:18Z api.68c89e083d92       Now listening on: http://[::]:8080
2026-12-05T06:23:18Z api.3032ce1e42f9       Now listening on: http://[::]:8080
```

| Flag | What it does |
|---|---|
| `--since <when>` | Only the lines from a moment on: how long ago, such as `10m` or `2h`, or a time, such as `2026-12-05T06:00:00Z`. |
| `--tail <n>` | Starts with the last `n` lines instead of 100, at most 1000. |
| `--follow`, `-f` | Keeps printing new lines until you press Ctrl+C. |
| `--grep <regex>` | Only the lines that match a regular expression. |
| `--replica <id>` | Only one replica, by the start of its container ID, such as `68c89e`. |
| `--role <name>` | Only one role of an image app, or one service of a Compose app. |

Berthy writes `[redacted]` in place of anything that looks like a secret's value. It keeps no logs of its own: each
command reads them from Docker. To follow one order through several services, use the Aspire dashboard's traces.

### The terminal UI

`berthy ui` opens a full-screen view of the environment that keeps itself up to date:

```sh
berthy ui -e dev
```

It has four tabs. Press `1` to `4`, or Tab, to move between them, `?` to see every key, and `q` to quit.

**Apps** lists the apps with their kind, roles, replicas (running and wanted), health and version. The arrow keys pick
an app, Enter opens its details, such as its containers and its last deploys, and `l` follows its logs.

![Berthy's terminal UI on the Apps tab: the fourteen apps of ncafe/dev with their kind, roles, replicas, health and version](/images/berthy-ui-apps.png)

**Logs** asks for an app, then follows its logs: the last 200 lines, then each new one as it comes. `f` pauses and
resumes, `p` shows one replica's lines at a time, and `/` searches with a regular expression.

![Berthy's terminal UI on the Logs tab, following Barista's API: each line has its time, its source and the message](/images/berthy-ui-logs.png)

**Server** shows the server's CPU, memory, disks, load and network, the space Docker uses, and every container, the
busiest first.

![Berthy's terminal UI on the Server tab: meters for CPU, memory and disks, then the containers sorted by CPU](/images/berthy-ui-server.png)

**Approvals** lists the changes that AI agents asked for and that wait for a person to approve them.

Most keys only look. Two change things: `R` restarts the selected app, and `b` rolls it back to an earlier release,
which you pick from a list.

### The Aspire dashboard

The Aspire dashboard shows the services' logs, traces and metrics, as under Aspire. It runs without the AppHost, so it
has no Resources or Console page. Berthy's agent is there too, as `berthy-agent`: the CPU, memory, disk and network of
the server and of each container, and a log record when each operation, such as a deploy, starts and ends. A deploy
then sits in the same list as the logs of the service it changed.

The dashboard asks for a login token, and prints a link with it each time it starts. Read it from its log:

```sh
berthy logs aspire-dashboard -e dev --tail 1000 --grep login
```

The link starts with `http://localhost:18888`. Put the dashboard's address, such as
`https://ncafe-dashboard-dev.skynet.homes`, in its place and open it. The dashboard keeps everything in memory, so a
restart or a new version of it starts empty, with a new token.

### The KurrentDB and RabbitMQ pages

In `dev`, the data stores' web pages are open to any machine on the server's home network. On the author's server,
the KurrentDB UI is at `http://192.168.0.186:2113`, and RabbitMQ's management UI at `http://192.168.0.186:15672`,
where you log in as `ncafe` with `RABBITMQ_PASSWORD`. The `dev` overlay puts them there with `KURRENTDB_UI_ADDRESS`
and `RABBITMQ_UI_ADDRESS`.

That leaves them open to everyone on that network, and the KurrentDB UI has no login. If you would rather not, leave
both settings out of your overlay. The pages then stay on the server's loopback, as in `prod`, and an SSH tunnel from
your machine reaches them:

```sh
ssh -L 2113:127.0.0.1:2113 -L 15672:127.0.0.1:15672 ops@10.0.0.5
```

While it is open, the KurrentDB UI is on `http://localhost:2113`, and RabbitMQ's on `http://localhost:15672`. If two
environments share one server, their ports would collide: set `KURRENTDB_UI_PORT` and `RABBITMQ_UI_PORT` under the
`eventstore` and `rabbitmq` apps in one overlay, and `OTEL_COLLECTOR_PORT` under `otel-collector` with the same port in
`telemetry`'s `otlp_endpoint`, as `berthy.private.yml` does.

### Run a command in a container

`berthy exec` runs a command in an app's container. Use it where the operations pages use `docker compose exec`. For
example, to list RabbitMQ's queues:

```sh
berthy exec rabbitmq -e dev --service rabbitmq -- rabbitmqctl list_queues
```

Berthy hides the value of every secret in what `berthy exec` prints, so it can't show you a password you have
forgotten. Docker on the server can, over SSH. For example, RabbitMQ's:

```sh
ssh ops@10.0.0.5 sudo docker exec ncafe-dev-rabbitmq-rabbitmq-1 printenv RABBITMQ_DEFAULT_PASS
```

That is the secret as it is now. RabbitMQ checks it unless you changed the secret after RabbitMQ's first start, as
[Step 2](#step-2-set-the-secrets) explains.

## Stop and start again

To free the server for a while, stop every app and keep the data. Berthy has no single command for that, so it takes
two loops: the services first, then the data stores and the collector they use.

::: code-group
```sh [Bash]
for app in aspire-dashboard web-ui gateway admin admin-worker \
    cashier cashier-worker barista barista-worker; do
  berthy scale "$app" -e dev --replicas 0
done
for app in otel-collector redis rabbitmq eventstore; do
  berthy remove "$app" -e dev --allow-recreate
done
```
```powershell [PowerShell]
$apps = 'aspire-dashboard', 'web-ui', 'gateway', 'admin', 'admin-worker',
  'cashier', 'cashier-worker', 'barista', 'barista-worker'
$apps | ForEach-Object { berthy scale $_ -e dev --replicas 0 }
$stores = 'otel-collector', 'redis', 'rabbitmq', 'eventstore'
$stores | ForEach-Object { berthy remove $_ -e dev --allow-recreate }
```
:::

`berthy scale` with `--replicas 0` stops an image app, and the app keeps the version it runs. It works only on image
apps, so the four Compose apps come down with `berthy remove`. Without `--volumes`, `remove` keeps their volumes, so
KurrentDB, RabbitMQ and Redis keep their data. It asks for `--allow-recreate` only because Berthy knows those three
hold data. The tunnel's connector keeps running, and the three hostnames show a Cloudflare error page until the apps
are back.

To start again, deploy everything, with no versions:

```sh
berthy deploy -e dev
```

The Compose apps start on the volumes they kept, and each image app comes back at the version it ran, with the
replicas the manifest gives it. To bring back one image app alone, scale it up to its count again:

```sh
berthy scale barista -e dev --replicas 2
```

## Start over with empty data

`berthy destroy` removes everything Berthy created in an environment, and with `--volumes` the data too. It keeps the
secrets. The three stores must be reset together, as [Reset and rebuild data](/operations/reset) explains, and this
resets all of them. Read the plan before you run it for real, because the data cannot come back:

```sh
berthy destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --dry-run
berthy destroy -e dev --confirm ncafe/dev --volumes --allow-recreate
```

Then repeat [Step 3](#step-3-deploy), versions included. RabbitMQ creates its user again with the stored password.

## Remove the environment

When you no longer need an environment, three steps take it off the server and off Cloudflare.

::: warning This deletes the data
`--volumes` deletes the apps' volumes: every event in KurrentDB, every message in RabbitMQ and everything in Redis.
That is fine for NCafe, whose data is only there to try it out. For a project whose data matters, back it up first.
Berthy can do that: a `backups` entry in the manifest sends a volume, or the output of a command such as a database
dump, to an S3-compatible bucket. `berthy backup run <name> -e dev` runs one, `berthy restore` brings it back, and
`berthy docs` describes the keys.
:::

First, remove everything Berthy created for the environment. Read the plan before you run it for real:

```sh
berthy destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel --dry-run
berthy destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel
```

That removes the thirteen apps and their volumes, the routes and DNS records of the three public hostnames, the
tunnel's connector, and, because of `--tunnel`, the Cloudflare Tunnel itself. It keeps the secrets, Berthy's state and
history, and the shared network.

Then delete the four secrets:

```sh
berthy secret delete REDIS_PASSWORD -e dev
berthy secret delete OTLP_API_KEY -e dev
berthy secret delete RABBITMQ_PASSWORD -e dev
berthy secret delete CLOUDFLARE_API_TOKEN -e dev
```

The Cloudflare API token still works at Cloudflare. If nothing else uses it, delete it on Cloudflare's API Tokens page.

Last, take the environment off the server, with its state:

```sh
berthy setup --remove -e dev --host ops@10.0.0.5 --purge --dry-run
berthy setup --remove -e dev --host ops@10.0.0.5 --purge
```

Berthy refuses this for the last environment on a server, and it has no command that uninstalls its agent. If `dev` is
the only environment there, the agent and its record of `dev` stay on the server.

<div class="deeper">

**Go deeper:** [Try it out](/run/try-it) takes you through an order. Berthy's
[user guide](https://github.com/fredimachado/berthy/blob/main/docs/user-guide.md) explains every command and manifest
key, and `berthy docs` prints the manifest reference.

</div>

## Learn more

- Berthy, [website](https://berthy.pages.dev/) and [user guide](https://github.com/fredimachado/berthy/blob/main/docs/user-guide.md)
- Docker, [Swarm mode overview](https://docs.docker.com/engine/swarm/)
- Cloudflare, [Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/)
