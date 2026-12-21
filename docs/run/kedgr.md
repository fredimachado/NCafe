# Deploy with Kedgr

::: tip In short
[Kedgr](https://kedgr.com/) deploys NCafe to your own Linux server and publishes it on the internet. The data
stores run as Docker Compose apps, the services as Docker Swarm services, and a Cloudflare Tunnel brings the public
traffic in. The Aspire dashboard runs beside them and shows what the services and Kedgr itself report. Cloudflare
Access asks for a login before anyone opens the dashboard or the data stores' web pages. The manifests live in the
repository's `.kedgr/` folder. This page shows what they describe, then how to set up a server, deploy, ship a new
version and look inside. Without a domain, NCafe can run there too, reached through an SSH tunnel. The last section
shows `Kedgr.Aspire.Hosting`, a package that writes the manifest from the Aspire AppHost instead.
:::

## What Kedgr is

The other pages run NCafe on your own machine. To let other people use it, it has to run on a server that is always on,
with a public address. Someone has to start each program there, in the right order, with the right settings, and
replace it when a new version comes out.

[Kedgr](https://github.com/fredimachado/kedgr) does that job. It is one program with two halves. On the server it runs
as the **agent**, next to Docker. On your machine, or in a CI job, it is the **CLI**, which talks to the agent over a
private network. You describe what should run in a **manifest**, a YAML file in the repository, and Kedgr makes the
server match it.

Kedgr also puts what it deploys on the internet. Give an app a hostname, a subdomain of a domain you own on
Cloudflare, such as `ncafe-dev.example.com`, and Kedgr creates a
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), runs its
connector on the server, and adds the hostname's route and DNS record once the app is healthy. The app then answers
over HTTPS at that address, and the server opens no port to the internet. A hostname can also ask for a login first,
with [Cloudflare Access](https://developers.cloudflare.com/cloudflare-one/access-controls/policies/): Cloudflare lets
the visitor in only after they prove they own an email address on a list.

Kedgr builds nothing. NCafe's GitHub Actions workflows already build an image of each service and push it to
[GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry),
and Kedgr deploys those images. Three words come up in every command:

- The **project** is NCafe, `project: ncafe` in the manifest.
- An **environment** is one place the project runs. The manifests describe three, `dev`, `prod` and `private`, and
  every command names one, such as `-e dev`. Each environment has its own Docker network, such as `ncafe-dev`, and its
  own secrets. The author's copy runs in `dev`. `prod` is there to show what a second environment looks like, and
  `private` runs NCafe without a domain.
- An **app** is one thing Kedgr runs. An **image app** runs an image as a
  [Docker Swarm service](https://docs.docker.com/engine/swarm/how-swarm-mode-works/services/), which can replace its
  containers one by one without downtime. A **Compose app** runs a Docker Compose file, which suits the data stores.

## The files in `.kedgr/`

| File | What it holds |
|---|---|
| [`kedgr.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.yml) | The base manifest: the thirteen apps, their settings, health checks and order, where Kedgr sends its own telemetry, and who may log in through Cloudflare Access |
| [`kedgr.dev.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.dev.yml) | The `dev` environment: its public addresses, and which of them ask for a login |
| [`kedgr.prod.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.prod.yml) | An example `prod` environment: the same as `dev`, with its own addresses and `protected: true`. Nothing is deployed there. |
| [`kedgr.private.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.private.yml) | The `private` environment, with no domain: no tunnel, the proxy, and the addresses an SSH tunnel gives |
| [`compose/`](https://github.com/fredimachado/NCafe/tree/main/.kedgr/compose) | One Compose file for each data store, `eventstore.yml`, `rabbitmq.yml` and `redis.yml`, `otel-collector.yml` for the collector, and `proxy.yml` for the proxy |

A file like `kedgr.dev.yml` is an **overlay**. Kedgr reads `kedgr.yml` and lays the overlay of the chosen environment
on top of it. Kedgr looks for `kedgr.yml` in the current folder and then in `.kedgr/`, so run its commands from the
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
| `aspire-dashboard` | Image | The [Aspire dashboard](https://aspire.dev/dashboard/standalone/) on its own, as the role `web`. Public, behind a login. | `aspire-dashboard-web` |
| `otel-collector` | Compose | An [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) that passes Kedgr's own telemetry to the dashboard | Nothing on the network calls it |
| `proxy` | Compose | Only in `private`: an nginx that puts the web UI, the gateway and the dashboard on the server's loopback | Nothing on the network calls it |

A **role** is one way to run an app's image, with its own replicas and health check. On the environment's network,
Kedgr names each role `<app>-<role>`, so the Admin API is `admin-api`. A Compose service gets the name its Compose file
gives it.

```mermaid
flowchart LR
  B["Browser"] --> CF["Cloudflare"]
  CF -- "tunnel" --> C["cloudflared<br/>on the server"]
  C --> UI["web-ui"]
  C --> GW["gateway"]
  C --> D["aspire-dashboard"]
  C -- "web pages" --> S
  GW --> API["admin-api<br/>cashier-api<br/>barista-api ×2"]
  API --> S[("eventstore<br/>rabbitmq<br/>redis")]
  W["three workers"] --> S
```

Nothing on the server listens on a public port. Kedgr runs `cloudflared`, the connector of a
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), which
dials out to Cloudflare and carries the visitors' requests back in to the web UI, the gateway, the dashboard, and the
web pages of KurrentDB and RabbitMQ. Cloudflare asks for a login before it lets anyone reach the last three.

Telemetry takes its own path to the dashboard. Every .NET service sends its own straight there. Kedgr's agent runs on
the server, outside the environment's network, so it sends its own through the collector:

```mermaid
flowchart LR
  N["every .NET service"] --> D["aspire-dashboard"]
  A["Kedgr's agent<br/>on the server"] --> OC["otel-collector"] --> D
```

::: details Deeper: how the manifest differs from Docker Compose
- **Production settings.** Every .NET service runs with `ASPNETCORE_ENVIRONMENT=Production`. So the APIs show no
  Swagger, `/health` and `/alive` are not mapped, and `appsettings.Development.json` is not read.
- **Health checks.** Each image app's health check calls `/healthz` with `wget`, which the images contain. Every .NET
  service and the web UI's nginx answer it in every environment. A new version takes traffic only once it is healthy.
  The Compose files give each data store a health check too. The dashboard's image has no health check and no shell
  or `wget` to run one. So Kedgr counts a copy as started once it has run for 10 seconds (`health.uptime`), then
  calls its `/health` over the network (`readiness`). The collector's image has no health check either, and it runs
  without one.
- **Passwords.** Redis asks for a password, and RabbitMQ's user is `ncafe` with a password of its own. Kedgr keeps both
  in its agent, encrypted. The manifest names the secrets and builds the connection strings from them with
  `env.template`: `amqp://ncafe:${RABBITMQ_PASSWORD}@rabbitmq:5672` and `redis:6379,password=${REDIS_PASSWORD}`.
  KurrentDB runs without TLS or users, as in the other setups. Only the environment's network and the server's
  loopback reach it.
- **Data that stays.** The three data stores are `stateful: true`. Kedgr never recreates their containers unless a
  command names the app and passes `--allow-recreate`.
- **Telemetry.** Every .NET service sends its logs, traces and metrics over OTLP to the dashboard's port 18889,
  `http://aspire-dashboard-web:18889`, under the name the AppHost gives it, such as `cashier-api`. The two Barista
  copies report themselves as `barista-api-1` and `barista-api-2`, from the slot number Swarm gives each copy. The
  dashboard accepts telemetry only with the key `OTLP_API_KEY` in the `x-otlp-api-key` header, which the services send
  through `OTEL_EXPORTER_OTLP_HEADERS`.
- **Kedgr's own telemetry.** The manifest's `telemetry` section makes Kedgr's agent send its metrics, the server's and
  each container's, and a log record when each operation starts and ends. The agent runs on the server, outside the
  environment's network: it cannot reach `aspire-dashboard-web` and does not know the key. So it sends to
  `otel-collector` on the server's loopback, port 4318, and the collector passes everything on with the key.
- **Order.** `depends_on` decides the order of a full deploy: the data stores and the dashboard, then the collector and
  the APIs, then the workers, then the gateway, then the web UI. The services do not wait for the dashboard: without
  it, they run and their telemetry is lost. The Admin and Barista workers come after the Cashier API, and the Cashier
  worker after the Barista API, because each worker's relay publishes to queues that those APIs create.
- **Finding the APIs.** The gateway has no service discovery settings here. Service discovery then asks the network for
  the names in the gateway's configuration, such as `http://admin-api:8080`, and Kedgr's role names match them.
  [The gateway's page](/services/gateway#how-the-gateway-finds-the-services) explains why.
- **Two Barista copies.** `replicas: 2` runs two copies of the Barista API. Swarm shares the connections between them,
  and the gateway opens a new connection for every request (`Upstream__PooledConnectionLifetime: "00:00:00"`), so each
  request can reach either copy, as under Aspire.
- **Memory limits.** Each .NET service and the dashboard may use 512 MB and the web UI 128 MB, so one service cannot
  starve the others. On a Raspberry Pi, Docker cannot enforce the limits until the memory cgroup is turned on.
  `kedgr doctor` warns about it with `memory_limit`, and
  [Kedgr's user guide](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md#step-1-prepare-a-server-and-set-it-up) shows the fix.
- **The data stores' web pages.** The KurrentDB UI is on port 2113 and RabbitMQ's management UI on port 15672. The
  `dev` and `prod` overlays give each a hostname of its own, behind Cloudflare Access. On the server, the two ports
  also listen at the addresses in `KURRENTDB_UI_ADDRESS` and `RABBITMQ_UI_ADDRESS`, the server's loopback, which an
  SSH tunnel reaches. KurrentDB's port also serves the database, which has no users, so anyone who reaches it can read
  and change every event. RabbitMQ's page asks for a password too. [Look inside](#look-inside) shows the three ways to
  open them.
- **Logins in front of three apps.** NCafe has no logins of its own, so the manifest puts Cloudflare's in front of
  what only its operators should see: the dashboard, the KurrentDB UI and RabbitMQ's management UI. `kedgr.yml`
  defines one Access policy, `team`, a list of email addresses, and the overlays name it with `access: team` on those
  hostnames. A visitor types their email address, and Cloudflare sends a one-time code to it only if it is on the
  list. The login lasts a week (`session: 168h`). The web UI and the gateway stay open to everyone, so anyone can try
  the café.
:::

## The public addresses

| App | `dev` | `prod` | Login |
|---|---|---|---|
| Web UI | `ncafe-dev.skynet.homes` | `ncafe.skynet.homes` | None |
| Gateway | `ncafe-api-dev.skynet.homes` | `ncafe-api.skynet.homes` | None |
| Aspire dashboard | `ncafe-dashboard-dev.skynet.homes` | `ncafe-dashboard.skynet.homes` | Access, then the dashboard's token |
| KurrentDB UI | `ncafe-kurrentdb-dev.skynet.homes` | `ncafe-kurrentdb.skynet.homes` | Access |
| RabbitMQ's UI | `ncafe-rabbitmq-dev.skynet.homes` | `ncafe-rabbitmq.skynet.homes` | Access, then RabbitMQ's password |

Each address is `https://` and the hostname. Only the `dev` addresses answer. The `prod` ones are what its overlay
would publish. `private` has none: [Deploy without a domain](#deploy-without-a-domain) reaches it through an SSH
tunnel.

Each public app has one hostname, because a Cloudflare Tunnel sends each hostname to one service. The dashboard and
the data stores' pages need nothing else. For the web UI and the gateway, each overlay sets four things that must
agree:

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
  `root` or as a user with `sudo` that asks for no password. Kedgr's user guide shows
  [how to set up both](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md#log-in-with-a-key-and-sudo-without-a-password). Kedgr installs Docker there if it is
  missing.
- **The Kedgr CLI**, version 3.3.0 or later, on your machine. [Kedgr's website](https://kedgr.com/) shows how to
  install it. Check it with `kedgr version`. Setup installs the same version on the server.
- **A domain of your own, on Cloudflare.** The public addresses are hostnames under a domain you own, and Cloudflare
  must run that domain's DNS, so the tunnel can publish them. If you have no domain, buy one from any registrar, or
  from Cloudflare. Then
  [add it to your Cloudflare account](https://developers.cloudflare.com/fundamentals/manage-domains/add-site/) and, at
  the registrar, replace its nameservers with the two that Cloudflare gives you. Cloudflare calls a domain on your
  account a **zone**.
- **Cloudflare Zero Trust, turned on.** Cloudflare Access is part of it. On Cloudflare's dashboard, open
  **Zero Trust** once and follow its first steps: choose a **team domain**, such as `ncafe.cloudflareaccess.com`, and
  a plan. The free plan is enough. [Cloudflare's guide](https://developers.cloudflare.com/cloudflare-one/setup/) shows
  the steps. Kedgr creates everything else that Access needs.

There is no Cloudflare API token to make by hand: in [Step 2](#step-2-set-the-secrets), Kedgr signs in to Cloudflare in
your browser and creates one. You do not need .NET, Node.js or Docker on your machine. The images are public, so the
server pulls them without a password. Without a domain, you need neither of the last two:
[Deploy without a domain](#deploy-without-a-domain) shows how.

## Make the manifests yours

The manifests in `.kedgr/` deploy the author's copy of NCafe. Three things in them belong to the author: the domain,
the Cloudflare account, and the list of people who may log in. A deploy with them fails on yours, or locks you out.
Change them before you deploy:

| What | Where | Change it to |
|---|---|---|
| The domain, `skynet.homes` | Both overlays, `kedgr.dev.yml` and `kedgr.prod.yml`: the five `hostnames`, the gateway's `AllowedHosts` and `Cors__AllowedOrigins__0`, and the web UI's three `*_BASE_ADDRESS` settings | Your domain |
| The Cloudflare account | `account_id` under `ingress`, in `kedgr.yml` | Your account's ID, which [Cloudflare shows how to find](https://developers.cloudflare.com/fundamentals/account/find-account-and-zone-ids/) |
| Who may log in, `you@example.com` | `emails` of the policy `team`, under `ingress.cloudflare.access`, in `kedgr.yml` | Your email address, and those of anyone else who should open the dashboard and the data stores' pages |

Each overlay names the domain fifteen times, so replace it with one command. From the repository's root folder, with your
domain in place of `example.com`:

::: code-group
```sh [Bash]
perl -pi -e 's/skynet\.homes/example.com/g' \
  .kedgr/kedgr.dev.yml .kedgr/kedgr.prod.yml
```
```powershell [PowerShell]
foreach ($file in '.kedgr/kedgr.dev.yml', '.kedgr/kedgr.prod.yml') {
  $text = (Get-Content $file) -replace 'skynet\.homes', 'example.com'
  Set-Content $file $text
}
```
:::

The names in front of the domain, such as `ncafe-dev` and `ncafe-api-dev`, can stay. The deploy creates their DNS
records in your zone. A policy may also list whole domains, such as `email_domains: [example.org]`, to let in everyone
with an address there.

## Step 1: set up the server

`kedgr setup` turns a bare server into a Kedgr server. It deploys nothing. Preview it first: `--dry-run` connects
over SSH and reports what it would change, without changing anything. Use your own SSH login and private address.

```sh
kedgr setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710 --dry-run
kedgr setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710
```

Setup installs Docker if it is missing, turns on Swarm mode, installs the agent as a service listening on
`10.0.0.5:7710` and creates the network `ncafe-dev`. It saves an admin token on your machine and a copy of the agent's
encryption key under `~/.kedgr/keys`. Keep a second copy of that key in a password manager. Without it, the secrets
are lost if the server is. Kedgr's repository has a script that
[copies the key to a Bitwarden vault](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md#copy-the-key-to-a-bitwarden-vault).

Turn on the daily scan of the running images for known security holes too. It is one flag, and
[Security in a real system](/beyond/security#scan-the-running-images-every-day) explains why it matters:

```sh
kedgr setup -e dev --host ops@10.0.0.5 --enable-trivy
```

Every night at 02:00, server time, Kedgr scans each image that runs with [Trivy](https://trivy.dev/), one at a time
and at the lowest priority. [Look inside](#see-what-the-scan-found) shows what it found.

NCafe stops there. To try a second environment, set up `prod` the same way with `-e prod`, on the same server or
another one.

## Step 2: set the secrets

The manifest names four secrets. At a terminal, setup already offers to set them, and to sign in to Cloudflare, so
this step may be done.

| Secret | What it is | Who chooses it |
|---|---|---|
| `REDIS_PASSWORD` | Redis's password | Kedgr generates it. Nobody needs to know it. |
| `OTLP_API_KEY` | The key that the services and the collector send with their telemetry, and the dashboard checks | Kedgr generates it. Nobody needs to know it. |
| `RABBITMQ_PASSWORD` | The password of RabbitMQ's user `ncafe` | You, because you log in to RabbitMQ's management UI with it. Use letters and digits only: it goes into a URL as it is. |
| `CLOUDFLARE_API_TOKEN` | The token Kedgr uses to manage the tunnel, the DNS records and Access | Kedgr creates it at Cloudflare when you sign in. Nobody needs to know it. |

Set the missing ones. `set` asks for the value at a hidden prompt, so it never lands in your shell's history:

```sh
kedgr secret generate -e dev
kedgr secret set RABBITMQ_PASSWORD -e dev
```

Then let Kedgr make the Cloudflare token:

```sh
kedgr cloudflare login
kedgr cloudflare connect -e dev --dry-run
kedgr cloudflare connect -e dev
kedgr secret list -e dev
```

`cloudflare login` opens your browser at Cloudflare, where you sign in and allow Kedgr to manage your tunnels and DNS.
Kedgr keeps that session in your system's credential store, such as Windows Credential Manager or the macOS
Keychain. It never sends it to the server. `cloudflare connect` reads the manifest, then uses the session to create a
token for this environment alone: it may edit the account's tunnels, the DNS records of the zone that holds the
hostnames, and Access, because the manifest uses it. The first time, it asks you once more in the browser for the
Access permissions. `--dry-run` shows the token's permissions before anything is created. Kedgr installs the token on
the agent as `CLOUDFLARE_API_TOKEN`, and `kedgr cloudflare rotate -e dev` replaces it later.

::: details Deeper: make the Cloudflare token by hand instead
Create an [API token](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/) on Cloudflare's
dashboard with four permissions: *Cloudflare Tunnel: Edit*, *Access: Apps and Policies: Edit* and *Access:
Organizations, Identity Providers, and Groups: Edit* on the account, and *DNS: Edit* on your zone. Then store it:

```sh
kedgr secret set CLOUDFLARE_API_TOKEN -e dev
```

At its prompt, Kedgr prints a link to Cloudflare's token form with those permissions filled in, and checks the token
before it stores it. A token you made yourself is yours to replace and to delete:
[Remove the environment](#remove-the-environment) says when.
:::

Where the apps already run, Kedgr won't generate a missing secret, in case a running app holds an old value. For a
secret the manifest has just added, nothing does, so generate it by name with `--replace`:
`kedgr secret generate OTLP_API_KEY -e dev --replace`.

RabbitMQ creates its user only on its first start, while its data volume is empty. Setting a new `RABBITMQ_PASSWORD`
later changes the services' connection strings but not the password RabbitMQ checks. Change both together, or
[start over](#start-over-with-empty-data).

## Step 3: deploy

Check the manifest, start the tunnel, then deploy everything:

::: code-group
```sh [Bash]
kedgr config validate -e dev
kedgr ingress apply -e dev
kedgr deploy -e dev --version aspire-dashboard=17.0.0 \
  --version admin=0.1.1-alpha.157 --version admin-worker=0.1.1-alpha.157 \
  --version cashier=0.1.1-alpha.140 --version cashier-worker=0.1.1-alpha.140 \
  --version barista=0.1.1-alpha.156 --version barista-worker=0.1.1-alpha.156 \
  --version gateway=0.0.0-alpha.289 --version web-ui=0.0.0-alpha.304
```
```powershell [PowerShell]
kedgr config validate -e dev
kedgr ingress apply -e dev
kedgr deploy -e dev --version aspire-dashboard=17.0.0 `
  --version admin=0.1.1-alpha.157 --version admin-worker=0.1.1-alpha.157 `
  --version cashier=0.1.1-alpha.140 --version cashier-worker=0.1.1-alpha.140 `
  --version barista=0.1.1-alpha.156 --version barista-worker=0.1.1-alpha.156 `
  --version gateway=0.0.0-alpha.289 --version web-ui=0.0.0-alpha.304
```
:::

`ingress apply` creates the tunnel `ncafe-dev` and starts its connector. `deploy` with no app deploys all thirteen,
each after the apps it depends on, and waits for each one to be healthy. Once an app with a hostname is healthy, the
deploy adds its route and DNS record, so each of the five hostnames goes live only when its app can answer. For the
three behind a login, Kedgr creates the Access application first, then the route, so they are never open, even for a
moment.

A deploy that runs before `ingress apply` doesn't fail. It deploys the apps, publishes no hostname and says so, and the
next `ingress apply` publishes them.

The versions above are examples. Each service's workflow tags its images with a version that
[MinVer](https://github.com/adamralph/minver) computes from the Git history, and a service's API and worker share it.
`kedgr versions admin -e dev` lists the tags of the Admin images. The first deploy of an image app needs its version.
After that, an app you leave out keeps the version it runs. The dashboard's version is the version of the Aspire
packages in `Directory.Packages.props`. The Compose apps take no version: their Compose files name their images.

`prod` is protected. A deploy there names each image by its digest, such as `sha256:4f2a…`, which cannot move the way
a tag can. At a terminal you may still give tags: the CLI resolves each one to its digest, shows the plan and asks
before it deploys.

## Step 4: check it

```sh
kedgr ps -e dev
kedgr ingress status -e dev
```

`ps` lists the apps with their replicas, health and versions. `ingress status` lists each hostname with where it
leads and, for the three behind a login, its Access application. Then open the web UI's address, such as
`https://ncafe-dev.skynet.homes`, and follow [Try it out](/run/try-it). The dashboard has its own address, such as
`https://ncafe-dashboard-dev.skynet.homes`, and [The Aspire dashboard](#the-aspire-dashboard) shows how to log in.

## Deploy without a domain

Without a domain of your own, NCafe can still run on your server, for you alone. The `private` environment puts
nothing on the internet and needs no Cloudflare account. Its overlay, `kedgr.private.yml`, takes the tunnel out with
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

The proxy is there because Kedgr can't publish an image app's port on the server: a role's `port` is open only on the
environment's network, and only managed ingress takes it further. A Compose app may publish ports, so `proxy` runs
nginx on the network and publishes three ports on the server's loopback: 8080 for the web UI, 8081 for the gateway and
18888 for the dashboard.

Follow the steps above with `-e private` in place of `-e dev`, and with these changes:

- **Before you start:** skip the domain and Zero Trust.
- **Make the manifests yours:** skip it. The `private` overlay names no domain, and the Cloudflare account and the
  Access policy go with the tunnel.
- **Step 1:** on a server that already runs another environment, such as `dev`, leave out `--listen`. Setup adds
  `private` beside it.
- **Step 2:** the manifest names three secrets. There is no `CLOUDFLARE_API_TOKEN`, so skip the Cloudflare sign-in.
- **Step 3:** skip `kedgr ingress apply`. The deploy deploys fourteen apps, the proxy after the three it serves.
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
out `--tunnel` and everything about Cloudflare.

## Ship a new version

When a change reaches `main`, the workflow of each service it touches publishes new images. Deploy the new version of
an app by name:

```sh
kedgr deploy cashier -e dev --version 0.1.1-alpha.156
kedgr deploy cashier-worker -e dev --version 0.1.1-alpha.156
```

Kedgr starts the new version beside the old one and moves the traffic once the new one is healthy. If it never
becomes healthy, Kedgr puts the old version back by itself. For Barista's two copies, the update stops at the first
new copy that fails to start, so the old copies keep serving until the old version is back. Whenever you choose,
`kedgr rollback cashier -e dev` goes back to the release before.

`kedgr history cashier -e dev` lists the releases, and the deploys that failed, each with a one-line reason, such as
`role api: container never became healthy (last check: exit 1)`. A failed deploy prints the same reason and the
command that shows what Kedgr kept about it:

```sh
kedgr diagnostics <operation> -e dev
```

For each new copy that failed, it shows the exit code, whether it ran out of memory, its last health checks and the
last 200 lines it wrote, with every secret's value replaced by `[redacted]`.

A change to a Compose file or to a data store's settings reaches the server with `kedgr deploy <app> -e dev`. If it
would recreate a data store's container, Kedgr refuses until you add `--allow-recreate`. The data stays in the volume,
but the store is down while its container is replaced.

[Deploying without downtime](/beyond/deploying) explains what runs side by side during a deploy, and what a real
system does so old and new versions get along.

## Look inside

Kedgr shows the apps' logs and the server's numbers, at the command line or in its terminal UI, and what the daily
scan found. The Aspire dashboard keeps the services' logs, traces and metrics. KurrentDB and RabbitMQ have web pages
of their own, and `kedgr exec` runs a command in any app's container.

### Read the logs

`kedgr logs` prints the last 100 lines an app's containers wrote, for an image app and for a Compose app alike:

```sh
kedgr logs cashier -e dev
kedgr logs cashier -e dev --since 10m
kedgr logs cashier-worker -e dev --follow
kedgr logs barista -e dev --tail 500 --grep "fail|error"
kedgr logs rabbitmq -e dev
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

Kedgr writes `[redacted]` in place of anything that looks like a secret's value. It keeps no logs of its own: each
command reads them from Docker. To follow one order through several services, use the Aspire dashboard's traces.

### The terminal UI

`kedgr ui` opens a full-screen view of the environment that keeps itself up to date:

```sh
kedgr ui -e dev
```

Without `-e`, it lists the environments your CLI knows, with each one's health and last operation, and opens the one
you pick. `c` comes back to that list.

It has four tabs. Press `1` to `4`, or Tab, to move between them, `?` to see every key, and `q` to quit.

**Apps** lists the apps with their kind, roles, replicas (running and wanted), health and version. When some copies
of an app are unhealthy, health counts them, such as `✖ 1/2 unhealthy` for Barista's API. The arrow keys pick an app,
Enter opens its details, and `l` follows its logs. The details show its containers, how long each has been up, such as
`up 3h`, its last deploys and what the daily scan found in it.

![Kedgr's terminal UI on the Apps tab: the apps of ncafe/dev with their kind, roles, replicas, health and version](/images/kedgr-ui-apps.png)

**Logs** asks for an app, then follows its logs: the last 200 lines, then each new one as it comes. `f` pauses and
resumes, `p` shows one replica's lines at a time, and `/` searches with a regular expression.

![Kedgr's terminal UI on the Logs tab, following Barista's API: each line has its time, its source and the message](/images/kedgr-ui-logs.png)

**Server** shows the server's CPU, memory, disks, load and network, the CPU's temperature on a server with a sensor,
the number of cores, how long the server has been up, and the space Docker uses. Below come the containers, the
busiest first, each with how long it has run, its health and how many times it has restarted.

![Kedgr's terminal UI on the Server tab: meters for CPU, memory and disks, then the containers sorted by CPU](/images/kedgr-ui-server.png)

**Approvals** lists the changes that AI agents asked for and that wait for a person to approve them.

Most keys only look. Two change things: `R` restarts the selected app, and `b` rolls it back to an earlier release,
which you pick from a list.

### See what the scan found

With the daily scan on ([Step 1](#step-1-set-up-the-server)), each app gets a check named after it and its role, such
as `vulnerabilities:cashier/api`, or after its Compose service, such as `vulnerabilities:rabbitmq/rabbitmq`:

```sh
kedgr checks -e dev
kedgr checks -e dev --cluster
```

A check is critical when an image holds a critical vulnerability, even one with no fix yet. It warns when a high one
has a fix: a newer version of the package that closes it. Otherwise it is OK. Its details name each finding's
advisory, usually a [CVE](https://www.cve.org/) number, the package, the version installed and the version that fixes
it. The terminal UI
shows the same in an app's details. `--cluster` shows the scanner itself on each server: when it last ran and when it
runs next.

A finding in a .NET service usually comes from its base image or from a NuGet package. Fix it in the repository: move
to the newer base image or package, let the workflow publish a new image, and deploy it as in
[Ship a new version](#ship-a-new-version). The next night's scan checks the new image.

### The Aspire dashboard

The Aspire dashboard shows the services' logs, traces and metrics, as under Aspire. It runs without the AppHost, so it
has no Resources or Console page. Kedgr's agent is there too, as `kedgr-agent`: the CPU, memory, disk and network of
the server and of each container, and a log record when each operation, such as a deploy, starts and ends. A deploy
then sits in the same list as the logs of the service it changed.

Two logins guard it. When you open its address, Cloudflare Access asks for your email address first and, if it is
on the list in `kedgr.yml`, emails you a code. Type the code, and you stay logged in for a week. Then the dashboard
asks for its own login token, and prints a link with it each time it starts. Read it from its log:

```sh
kedgr logs aspire-dashboard -e dev --tail 1000 --grep login
```

The link starts with `http://localhost:18888`. Put the dashboard's address, such as
`https://ncafe-dashboard-dev.skynet.homes`, in its place and open it. The dashboard keeps everything in memory, so a
restart or a new version of it starts empty, with a new token.

### The KurrentDB and RabbitMQ pages

The data stores' web pages have public addresses, behind the same Cloudflare Access login as the dashboard. In
`dev`, the KurrentDB UI is at `https://ncafe-kurrentdb-dev.skynet.homes`, and RabbitMQ's management UI at
`https://ncafe-rabbitmq-dev.skynet.homes`, where you then log in as `ncafe` with `RABBITMQ_PASSWORD`. The overlay
gives each Compose app a `hostnames` entry that names its service, its port and the policy:

```yaml
eventstore:
  hostnames:
    - hostname: ncafe-kurrentdb-dev.skynet.homes
      service: eventstore
      port: 2113
      access: team
```

The login matters most for KurrentDB: its UI has none of its own, and its port also serves the database, with no
users. Anyone who gets past Access can read and change every event, so keep the list short.

You can also keep the pages private, with no public address at all. Leave their `hostnames` out of your overlay, and
use one of two other ways in.

**From your home network.** Set `KURRENTDB_UI_ADDRESS` and `RABBITMQ_UI_ADDRESS` under the two apps' `env.plain` in
the overlay to the server's address on that network, such as `192.168.0.186`. The pages then open from any machine
there, at `http://192.168.0.186:2113` and `http://192.168.0.186:15672`. That leaves them open to everyone on that
network, and the KurrentDB UI has no login, so do it only on a network you trust.

**Through an SSH tunnel.** By default, the two ports listen on the server's loopback, and an SSH tunnel from your
machine reaches them:

```sh
ssh -L 2113:127.0.0.1:2113 -L 15672:127.0.0.1:15672 ops@10.0.0.5
```

While it is open, the KurrentDB UI is on `http://localhost:2113`, and RabbitMQ's on `http://localhost:15672`. If two
environments share one server, their ports would collide: set `KURRENTDB_UI_PORT` and `RABBITMQ_UI_PORT` under the
`eventstore` and `rabbitmq` apps in one overlay, and `OTEL_COLLECTOR_PORT` under `otel-collector` with the same port in
`telemetry`'s `otlp_endpoint`, as `kedgr.private.yml` does.

### Run a command in a container

`kedgr exec` runs a command in an app's container. Use it where the operations pages use `docker compose exec`. For
example, to list RabbitMQ's queues:

```sh
kedgr exec rabbitmq -e dev --service rabbitmq -- rabbitmqctl list_queues
```

Kedgr hides the value of every secret in what `kedgr exec` prints, so it can't show you a password you have
forgotten. Docker on the server can, over SSH. For example, RabbitMQ's:

```sh
ssh ops@10.0.0.5 sudo docker exec ncafe-dev-rabbitmq-rabbitmq-1 printenv RABBITMQ_DEFAULT_PASS
```

That is the secret as it is now. RabbitMQ checks it unless you changed the secret after RabbitMQ's first start, as
[Step 2](#step-2-set-the-secrets) explains.

## Stop and start again

To free the server for a while, stop every app and keep the data. Kedgr has no single command for that, so it takes
two loops: the services first, then the data stores and the collector they use.

::: code-group
```sh [Bash]
for app in aspire-dashboard web-ui gateway admin admin-worker \
    cashier cashier-worker barista barista-worker; do
  kedgr scale "$app" -e dev --replicas 0
done
for app in otel-collector redis rabbitmq eventstore; do
  kedgr remove "$app" -e dev --allow-recreate
done
```
```powershell [PowerShell]
$apps = 'aspire-dashboard', 'web-ui', 'gateway', 'admin', 'admin-worker',
  'cashier', 'cashier-worker', 'barista', 'barista-worker'
$apps | ForEach-Object { kedgr scale $_ -e dev --replicas 0 }
$stores = 'otel-collector', 'redis', 'rabbitmq', 'eventstore'
$stores | ForEach-Object { kedgr remove $_ -e dev --allow-recreate }
```
:::

`kedgr scale` with `--replicas 0` stops an image app, and the app keeps the version it runs. It works only on image
apps, so the four Compose apps come down with `kedgr remove`. Without `--volumes`, `remove` keeps their volumes, so
KurrentDB, RabbitMQ and Redis keep their data. It asks for `--allow-recreate` only because Kedgr knows those three
hold data. The tunnel's connector keeps running, and the five hostnames show a Cloudflare error page until the apps
are back.

To start again, deploy everything, with no versions:

```sh
kedgr deploy -e dev
```

The Compose apps start on the volumes they kept, and each image app comes back at the version it ran, with the
replicas the manifest gives it. To bring back one image app alone, scale it up to its count again:

```sh
kedgr scale barista -e dev --replicas 2
```

## Start over with empty data

`kedgr destroy` removes everything Kedgr created in an environment, and with `--volumes` the data too. It keeps the
secrets. The three stores must be reset together, as [Reset and rebuild data](/operations/reset) explains, and this
resets all of them. Read the plan before you run it for real, because the data cannot come back:

```sh
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --dry-run
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate
```

Then repeat [Step 3](#step-3-deploy), versions included. RabbitMQ creates its user again with the stored password.

## Remove the environment

When you no longer need an environment, a few steps take it off the server and off Cloudflare.

::: warning This deletes the data
`--volumes` deletes the apps' volumes: every event in KurrentDB, every message in RabbitMQ and everything in Redis.
That is fine for NCafe, whose data is only there to try it out. For a project whose data matters, back it up first.
Kedgr can do that: a `backups` entry in the manifest sends a volume, or the output of a command such as a database
dump, to an S3-compatible bucket. `kedgr backup run <name> -e dev` runs one, `kedgr restore` brings it back, and
`kedgr docs` describes the keys.
:::

First, remove everything Kedgr created for the environment. Read the plan before you run it for real:

```sh
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel --dry-run
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel
```

That removes the thirteen apps and their volumes, the routes and DNS records of the five public hostnames, their
Access applications and the policy `team`, and the tunnel's connector. It keeps the secrets, Kedgr's state and
history, and the shared network.

It keeps the Cloudflare Tunnel too. The token Kedgr made can see only your zone, so Kedgr can't prove that no DNS
record in another zone still points at the tunnel. It renames the tunnel `ncafe-dev-<id>-kept-by-kedgr`, with the
start of the tunnel's ID, so it stands out in Cloudflare's list of tunnels. Delete it there, on the dashboard, then run
the same `destroy` again, so Kedgr sees that it is gone and forgets it:

```sh
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel
```

Then delete the token Kedgr made, at Cloudflare and on the agent, and the other three secrets:

```sh
kedgr cloudflare disconnect -e dev
kedgr secret delete REDIS_PASSWORD -e dev
kedgr secret delete OTLP_API_KEY -e dev
kedgr secret delete RABBITMQ_PASSWORD -e dev
```

If you made the Cloudflare token yourself, there is nothing to disconnect. `destroy --tunnel` deletes the tunnel when
the token lets Kedgr see that nothing else uses it, and its result says why when it keeps it. Delete the token like
the others, with `kedgr secret delete CLOUDFLARE_API_TOKEN -e dev`. It still works at Cloudflare, so if nothing else
uses it, delete it on Cloudflare's API Tokens page too.

Last, take the environment off the server, with its state:

```sh
kedgr setup --remove -e dev --host ops@10.0.0.5 --purge --dry-run
kedgr setup --remove -e dev --host ops@10.0.0.5 --purge
```

Kedgr refuses this for the last environment on a server, and it has no command that uninstalls its agent. If `dev` is
the only environment there, the agent and its record of `dev` stay on the server.

## Generate the manifest from the AppHost

NCafe is described twice. The [AppHost](/run/aspire) says in C# which programs run on your machine, which data stores
each one needs and in which order they start. `.kedgr/kedgr.yml` says the same things again, by hand, for the server.
When a service is added, both must change, and only a reviewer notices if they drift apart.

[`Kedgr.Aspire.Hosting`](https://github.com/fredimachado/kedgr-aspire) is a NuGet package for the AppHost that removes
the second description. It writes the base manifest from the Aspire app model, and lets Aspire's own commands deploy
it through the Kedgr CLI. NCafe does not use it: its manifests are written by hand, and its images come from each
service's workflow. This section shows what the package does and what would change with it.

### What it adds

The package needs Aspire 17, which NCafe uses, and the Kedgr CLI. It teaches three commands of the
[Aspire CLI](https://aspire.dev/get-started/install-cli/) about Kedgr:

| Command | What it does |
|---|---|
| `aspire publish -o .kedgr` | Writes `kedgr.yml` and one `compose/<app>.yml` for each Compose app into the folder. It never calls Kedgr. |
| `aspire deploy -o .kedgr` | Builds and pushes the image of every image app, then runs `kedgr deploy` with the digest of each image it pushed. |
| `aspire destroy` | Shows the plan of `kedgr destroy`, asks, and then removes the environment's apps. The volumes stay unless the AppHost calls `WithDestroyVolumes()`. |

Everything else stays with the Kedgr CLI: setup, secrets, ingress, logs, rollback, the terminal UI, and a deploy of
one app alone.

### How you use it

Add the package to the AppHost project:

```sh
dotnet add package Kedgr.Aspire.Hosting
```

Then name the registry the images go to, the Kedgr project and the environment to deploy to. For NCafe it would be:

```csharp
#pragma warning disable ASPIRECOMPUTE003 // experimental in Aspire 17
builder.AddContainerRegistry("registry", "ghcr.io", "fredimachado");
#pragma warning restore ASPIRECOMPUTE003

builder.AddKedgrProject("ncafe")
    .WithDeployment(builder.Configuration["Kedgr:Environment"] ?? "dev");
```

The rest of the AppHost stays as it is. From the AppHost's folder, publish and check the result:

```sh
aspire publish -o .kedgr
kedgr config validate -e dev --manifest-dir .kedgr
```

Each generated file starts with a comment that says so, and the next publish overwrites it, so you never edit one.
You commit them, like any other manifest. The overlays, `kedgr.<environment>.yml`, are still yours to write, and the
package never touches a file without that comment. A deploy stops if the environment's overlay is missing.

### How the AppHost becomes a manifest

| In the AppHost | In the generated manifest |
|---|---|
| `AddKedgrProject("ncafe")` | `project: ncafe` |
| A resource that Aspire builds, such as a .NET project | An image app with one role: `web` when it has an HTTP endpoint, `worker` when it has none |
| A resource that Aspire pulls, such as `AddRabbitMQ` or `AddRedis` | A Compose app with a generated Compose file, marked `stateful: true` when it mounts a volume |
| A secret parameter | A Kedgr secret. One that Aspire generates becomes a secret that `kedgr setup` generates. |
| A connection string built from a secret | An `env.template` entry with `${SECRET}` in it |
| A reference to another resource's endpoint | Its address on the environment's network: `<app>-<role>` for an image app, the app's name for a Compose app |
| `WaitFor` | `depends_on` |
| `WithHttpHealthCheck` or a readiness probe | The role's `readiness.path` |
| `PublishAsKedgrApp(configure: app => app.Migrations = …)` | The image app's `migrations`: the commands that read, apply and revert a database's schema during a deploy |

Some keys are never generated, because they differ from one environment to the next: `protected`, `replicas`,
`resources`, `hostnames`, `ingress`, `backups`, `destinations`, alerts, probes, jobs and hooks. They go in the
overlays. NCafe would declare no migrations: its events need no schema.

Kedgr refuses to deploy an image role with no health check. The images .NET builds have none, and the package writes
none by itself. You set one in the AppHost, for example:

```csharp
builder.AddKedgrProject("ncafe")
    .WithDeployment(builder.Configuration["Kedgr:Environment"] ?? "dev")
    .ConfigureManifest(manifest =>
        manifest.Apps["gateway"].Roles["web"].Health = new() { Uptime = "20s" });
```

### With and without the package

| | By hand, as NCafe does | With `Kedgr.Aspire.Hosting` |
|---|---|---|
| Where the apps are described | Twice: the AppHost for your machine, `kedgr.yml` for the server | Once, in the AppHost. `kedgr.yml` is generated from it. |
| Adding a service or a data store | Change both, and keep them in step by review | Change the AppHost and publish again |
| A stale manifest | Nothing notices | An optional CI step, `aspire do publish-and-diff`, fails when the committed files no longer match the AppHost |
| The data stores' Compose files | Written by hand, in `.kedgr/compose/` | Generated from the Aspire resources |
| Hostnames, replicas, memory limits, ingress | In `kedgr.yml` and the overlays | In the overlays only, by hand as before |
| Health checks | A `health` block on each role | Set in the AppHost with `ConfigureManifest` |
| Who builds the images | Each service's GitHub workflow, tagged with its MinVer version | `aspire deploy`, on the machine or CI job that runs it |
| What a deploy names | The version tag you choose for each app | The digest of each image just pushed, for every image app at once |
| Deploying one app, or a dry run | `kedgr deploy cashier -e dev --version …` | Not through `aspire deploy`. Use the Kedgr CLI. |

The package fits best when the AppHost is already the place where the system is described, and when one pipeline may
build and deploy everything together. Writing the manifest by hand keeps every key in sight and lets each service
ship on its own, at the cost of saying things twice.

### What would change in NCafe

Moving NCafe to the package would be more than a new package reference:

- **App names.** Each project becomes an image app with the same name. Its role is `web`, because every NCafe
  program, the workers included, has an HTTP endpoint. Today's app `admin` with the role `api` would be the app
  `admin-api` with the role `web`, known on the network as `admin-api-web`. The
  gateway finds the APIs by the names `admin-api`, `cashier-api` and `barista-api` today, through
  [DNS](/services/gateway#how-the-gateway-finds-the-services). It would get their new addresses from the references in
  the AppHost instead, as it does under Aspire. `PublishAsKedgrApp(role: …)` gives a role another name.
- **Health checks.** The AppHost's `WithHttpHealthCheck("/alive")` would become `readiness.path: /alive`. The services
  answer `/alive` only in `Development`, and the manifest runs them in `Production`, where the checks call `/healthz`.
  One of the two would have to change.
- **Two Barista copies.** `WithReplicas(2)` is not carried over, because `replicas` is never generated. It would move
  to the overlays.
- **The dashboard, the collector and the proxy.** None of them is in the AppHost, because Aspire brings its own
  dashboard. They would be added to the AppHost as containers, or stay in hand-written files.
- **Images and versions.** `aspire deploy` builds and pushes the images itself and deploys them by digest. The images
  and version tags that the services' workflows publish would no longer be what the server runs.

<div class="deeper">

**Go deeper:** [Try it out](/run/try-it) takes you through an order. Kedgr's
[user guide](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md) explains every command and manifest
key, and `kedgr docs` prints the manifest reference.

</div>

## Learn more

- Kedgr, [website](https://kedgr.com/) and [user guide](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md)
- Kedgr, [Kedgr.Aspire.Hosting](https://github.com/fredimachado/kedgr-aspire), the package on [NuGet](https://www.nuget.org/packages/Kedgr.Aspire.Hosting)
- Docker, [Swarm mode overview](https://docs.docker.com/engine/swarm/)
- Cloudflare, [Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/)
- Cloudflare, [Access policies](https://developers.cloudflare.com/cloudflare-one/access-controls/policies/) and [one-time PIN login](https://developers.cloudflare.com/cloudflare-one/integrations/identity-providers/one-time-pin/)
- Aqua Security, [Trivy](https://trivy.dev/)
