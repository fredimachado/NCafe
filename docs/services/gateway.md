# Gateway

::: tip In short
The gateway is the one address the web UI talks to. It looks at the start of each request's path and forwards the
request to the Admin, Cashier or Barista API. It also decides which web pages may call NCafe at all, and it spreads
Barista requests over Barista's two copies. This page explains what a gateway is, then each of those jobs.
:::

## What a gateway is

Picture the café's counter. Customers hand everything to the person at the counter, who passes each slip to the right
person in the back. Customers never need to know who works where, or that two baristas share the drinks.

A [reverse proxy](https://en.wikipedia.org/wiki/Reverse_proxy) does that for web requests. It is a server that receives
requests and forwards each one to another server behind it, then passes the answer back. When a reverse proxy is the
single front door to a set of services, it is often called an **API gateway**.

NCafe's gateway is a small [ASP.NET Core](https://learn.microsoft.com/aspnet/core/introduction-to-aspnet-core) app,
the same kind of .NET web server as the APIs. It is built with
[YARP](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview), Microsoft's reverse proxy
library. Its code is in
[`src/Gateway/NCafe.Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway).

With a gateway in front:

- The web UI needs one address, the gateway's, instead of one per service.
- The rules about which web pages may call NCafe live in one place.
- The web UI does not need to know that Barista runs as two copies.

## The routes

```mermaid
flowchart LR
  UI["Web UI<br/>in the browser"] --> GW["Gateway"]
  GW -- "/admin/..." --> A["Admin API"]
  GW -- "/cashier/..." --> C["Cashier API"]
  GW -- "/barista/..." --> B["Barista API<br/>2 copies"]
```

The gateway reads its routes from the `ReverseProxy` section of its
[`appsettings.json`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/appsettings.json):

| Request path | Forwarded to | Path the API sees |
|---|---|---|
| `/admin/{**catch-all}` | Admin API | The same path without `/admin` |
| `/cashier/{**catch-all}` | Cashier API | The same path without `/cashier` |
| `/barista/{**catch-all}` | Barista API | The same path without `/barista` |

For example, the web UI sends `POST /cashier/orders/place` to the gateway, and the Cashier API receives
`POST /orders/place`. Each route does this with a `PathRemovePrefix` transform. The query string goes through
unchanged. A path that starts with none of the three prefixes gets `404 Not Found`.

The Barista board's live connection goes through the gateway too. The web UI opens a
[WebSocket](https://en.wikipedia.org/wiki/WebSocket), a connection that stays open in both directions, to
`/barista/orderHub`, and the gateway forwards it to the Barista API's [SignalR](/concepts/real-time) hub at
`/orderHub`.

## How the gateway finds the services

The routes do not contain real addresses. They send requests to the names `http://admin-api:8080`,
`http://cashier-api:8080` and `http://barista-api:8080`.
[Service discovery](https://learn.microsoft.com/dotnet/core/extensions/service-discovery) turns each name into an
address when the gateway forwards a request. It reads the address from a setting named after the service, such as
`services:cashier-api:http:0`. When that setting is missing, it asks
[DNS](https://en.wikipedia.org/wiki/Domain_Name_System), the network's name lookup, for the name itself, and keeps the
port in the route: `8080`, the port each API listens on inside its container.

Each way of running NCafe fills in those settings differently:

| Setup | Where the addresses come from | Example |
|---|---|---|
| [Aspire](/run/aspire) | The AppHost, the project that tells Aspire what to start, references the three APIs, and Aspire passes their addresses | Chosen by Aspire |
| [Docker Compose](/run/docker) | The `environment` block of the `gateway` service in `services-compose.yaml` | `http://cashier:8080` |
| [Standalone](/run/standalone) | The `NCafe.Gateway` profile in the gateway's `launchSettings.json` | `http://localhost:5020` |
| [Kedgr](/run/kedgr) | No setting. DNS answers, because Kedgr calls the Cashier API `cashier-api` on its network | `http://cashier-api:8080` |

Environment variables write the setting with `__` in place of `:`, as `services__cashier-api__http__0`, because `:`
cannot appear in environment variable names on every platform. The Kedgr manifest sets no such variable, because the
DNS fallback needs none.

## CORS: which pages may call the gateway

**The browser rule.** A web page's **origin** is its scheme, host and port, for example `http://localhost:5173`. By
default a browser does not let a page read answers from a different origin. That protects you from a page on one site
quietly using your session on another. [CORS](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS), short for
cross-origin resource sharing, is how a server tells the browser "this other origin may call me".

NCafe needs it because the web UI and the gateway never share an origin. The web UI runs on port 5173, 5000 or a port
Aspire picks, and the gateway runs on port 5050. Before some requests, such as a `DELETE` or a `POST` with a JSON body,
the browser first sends a **preflight** request, an `OPTIONS` request that asks whether the real one is allowed.

**NCafe's rules.** The gateway owns CORS for all of NCafe. It has one policy:

- Allow only the origins listed in the `Cors:AllowedOrigins` setting.
- Allow any HTTP method and any request header from those origins.
- Send no CORS headers to any other origin, so the browser blocks that page from reading the answer.

| Setup | Allowed origins | Set in |
|---|---|---|
| Aspire | The `web-ui` endpoint, whatever port Aspire picks | The AppHost passes `Cors__AllowedOrigins__0` |
| Docker Compose | `http://localhost:5000` and `http://localhost:5173` | `services-compose.yaml` |
| Standalone | `http://localhost:5173` | The gateway's `launchSettings.json` |
| Kedgr | The web UI's public address, such as `https://ncafe-dev.skynet.homes` | The environment's overlay, such as `.kedgr/kedgr.dev.yml` |

The gateway also removes any `Access-Control-*` header an API sends back, so only the gateway's policy reaches the
browser. A code comment says older API images could still send wildcard CORS headers during a rollout.

::: details Deeper: the gateway checks the origins when it starts
The gateway refuses to start if `Cors:AllowedOrigins` is wrong, so a typo shows up at once instead of as a blocked
call later. The rules are in
[`GatewayCorsOptions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/GatewayCorsOptions.cs).
The list must have at least one entry, and every entry must be an exact origin:

- an absolute `http` or `https` address,
- with no path and no trailing slash,
- in plain ASCII with no `@`,
- written exactly as a browser sends it, so the host in lowercase.

The tests reject, among others, `*`, `http://localhost:5173/`, `http://localhost:5173/app`, `localhost:5173`,
`ftp://localhost:5173`, `http://LOCALHOST:5173` and `http://user@localhost:5173`. A wrong value stops the gateway with
this message:

```text
Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with no path or trailing slash, for example http://localhost:5173.
```
:::

## Connections and Barista's two copies

Opening a network connection takes time, so an HTTP client keeps a **connection pool**, the connections it already
opened and can reuse for the next request. By default the gateway does the same with the APIs. It reuses a connection for as
long as .NET's default allows.

Under Aspire that would defeat Barista's second copy. Aspire puts a proxy in front of Barista's two copies, and that
proxy picks a copy once per connection. If the gateway kept reusing one connection, every request would land on the
same copy.

So the AppHost sets `Upstream__PooledConnectionLifetime=00:00:00` on the gateway. With a lifetime of zero, the gateway
opens a new connection for each request it forwards, and Aspire's proxy spreads those connections over both copies.
Each Barista board's WebSocket is one long connection, so one tab stays with one copy, and
[Two Barista instances](/services/barista/replicas) explains how both copies still reach every tab.

```mermaid
sequenceDiagram
  participant GW as Gateway
  participant P as Aspire proxy
  participant B1 as Barista copy 1
  participant B2 as Barista copy 2
  GW->>P: new connection, GET /orders
  P->>B1: forward
  GW->>P: new connection, GET /orders
  P->>B2: forward
```

::: details Deeper: how the setting is applied
`Upstream:PooledConnectionLifetime` is a time span in
[`UpstreamConnectionOptions`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/UpstreamConnectionOptions.cs).
If you leave it unset, the gateway keeps .NET's default. YARP builds the HTTP client the gateway forwards with, so
NCafe replaces YARP's client factory with
[`UpstreamForwarderHttpClientFactory`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/UpstreamForwarderHttpClientFactory.cs),
which copies the setting onto
[`SocketsHttpHandler.PooledConnectionLifetime`](https://learn.microsoft.com/dotnet/api/system.net.http.socketshttphandler.pooledconnectionlifetime).

A negative value stops the gateway at startup with `Upstream:PooledConnectionLifetime must be zero or positive, for
example 00:00:00.` Docker Compose does not set this value.
:::

## When no Barista copy is running

If you stop both Barista copies under Aspire, Aspire's proxy still accepts the gateway's connection and holds it open.
A request such as `GET /barista/orders` then waits. The gateway sets no timeout of its own, so YARP's default applies.
A request may sit idle for 100 seconds before YARP cancels it. The gateway then answers `504 Gateway Timeout`.

Start a Barista copy from the dashboard and try again.

## Health endpoints

| Path | Answer | When |
|---|---|---|
| `/healthz` | `OK` | Always |
| `/health` | The result of every health check | `Development` only |
| `/alive` | Whether the gateway responds | `Development` only |

`/health` and `/alive` come from NCafe's shared service defaults, which [Observability](/concepts/observability)
describes. Aspire, Docker Compose and the launch profile run the gateway in `Development`. The
[Kedgr](/run/kedgr) manifest runs it in `Production`, so only `/healthz` answers there.

## Tests

[`NCafe.Gateway.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway.Tests) runs the real
gateway in memory against three tiny fake APIs, so it needs no Docker. `FakeUpstreams` starts the fakes on free ports,
and `GatewayWebApplicationFactory` points the gateway's service discovery and CORS settings at them.

| Test class | What it checks |
|---|---|
| `RoutingTests` | Each prefix reaches its API without the prefix and with its query string. Other paths get 404. A WebSocket to `/barista/orderHub` reaches Barista. |
| `CorsTests` | An allowed origin gets its CORS headers, another origin gets none, preflights pass, an API's error body reaches the page intact, and API CORS headers are removed. |
| `AllowedOriginsTests` | Bad or missing origins stop the gateway at startup. |
| `UpstreamConnectionTests` | A zero lifetime opens a new connection per request, the default reuses one, and a negative value stops the gateway. |

Run them from the repository root:

```sh
dotnet test src/Gateway/NCafe.Gateway.Tests
```

::: details Deeper: the gateway's startup, in order
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/Program.cs) does this:

1. Adds the shared service defaults for telemetry, health checks and service discovery.
2. Binds and checks `Cors` and `Upstream`.
3. Registers YARP from the `ReverseProxy` section, with service discovery and the transform that removes API CORS
   headers, and swaps in `UpstreamForwarderHttpClientFactory`.
4. Maps the health endpoints, turns on CORS, maps the proxy routes, then maps `/healthz`.
:::

<div class="deeper">

**Go deeper:** [Two Barista instances](/services/barista/replicas) shows what happens behind the gateway when two
copies share the work. The source is in
[`src/Gateway/NCafe.Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway).

</div>

## Learn more

- Microsoft, [YARP overview](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview)
- MDN, [Cross-Origin Resource Sharing (CORS)](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS)
- Microsoft, [Enable CORS in ASP.NET Core](https://learn.microsoft.com/aspnet/core/security/cors)
- Microsoft, [Service discovery in .NET](https://learn.microsoft.com/dotnet/core/extensions/service-discovery)
