# Security in a real system

::: tip In short
NCafe has no login, on purpose. Its services share one login to RabbitMQ and one to Redis, and KurrentDB has none.
This page explains what a real NCafe would add: users and roles at the gateway, one identity per service, stores that
let each service touch only its own data, encryption on every connection, and proper handling of secrets. It explains
why the images that run on a server must be scanned for known security holes every day, and how Kedgr does that for
NCafe. It also shows two more things NCafe already does well: it never sees a card number, and its events are an audit
trail.
:::

## A café with no locks

Picture a café where anyone who walks in can step behind the counter, open the till and change the menu board. That
is NCafe today.

A real café gives the cashier a till key, lets only the manager change prices, and locks the stockroom. Software
security works the same way. First you find out who is asking, which is **authentication**. Then you decide what they
may do, which is **authorisation**.

## Why NCafe has no login

[What is NCafe?](/guide/what-is-ncafe#what-ncafe-is-not) says it plainly: anyone who can open the pages can use every
screen. Login would add a lot of code, an identity provider to run and test users to manage, and it would teach nothing
about events, messages or projections. The rest of this page is what it would take to add it.

On a server, [Kedgr](/run/kedgr) does lock the back room. Cloudflare Access asks for a login before anyone opens the
Aspire dashboard or the KurrentDB and RabbitMQ pages, as
[Deploy with Kedgr](/run/kedgr#the-kurrentdb-and-rabbitmq-pages) shows. That keeps strangers away from the tools that
see every event and message. It does nothing for the café itself: the web UI and the gateway stay open to everyone.

## Who is calling: login at the gateway

The usual approach today is [OpenID Connect](https://openid.net/developers/how-connect-works/), a standard built on
OAuth 2.0. NCafe would not store passwords itself. An **identity provider**, such as Microsoft Entra ID, Keycloak or
Auth0, checks the person's password and gives the web UI an **access token**. This is a signed piece of data, often a
[JSON Web Token](https://jwt.io/introduction), that says who the person is and which roles they have. The web UI sends
it with every request in an `Authorization: Bearer` header.

The roles follow the café's jobs:

| Role | May use |
|---|---|
| `cashier` | `/cashier/...`, which covers taking orders, payments and the Pickup board |
| `barista` | `/barista/...` |
| `admin` | `/admin/...`, the menu |

The [gateway](/services/gateway) is the natural place to check the token, because every request passes through it.
YARP, the library it is built on, can require an authorisation policy on each route. The APIs should check the token
too, so a request that reaches an API without the gateway is not trusted just because it arrived.

One detail matters for the Barista board. A browser cannot add headers to a WebSocket, so SignalR sends the token in the
address as `access_token`. The servers must keep that address out of their logs.

::: details Deeper: CORS is not a lock
The gateway allows only the web UI's origin, as [Gateway](/services/gateway#cors-which-pages-may-call-the-gateway)
explains. That stops another web page in a browser from reading NCafe's answers. It does not stop anyone who calls the
gateway with `curl` or a script, because only browsers apply CORS. Without login, the gateway answers everyone.
:::

## One identity per service

Services need identities too. NCafe's services never call each other over HTTP, so a service's identity is the user it
logs in to RabbitMQ, KurrentDB and Redis with.

Today every service logs in as the same user. Under [Kedgr](/run/kedgr) that is the RabbitMQ user `ncafe` and the one
`REDIS_PASSWORD`. KurrentDB runs with no users at all. A bug in the Admin worker, or an attacker inside it, could read
and change every order.

A real system gives each service, and often each API and worker separately, its own user with only the rights its job
needs. This is the [principle of least privilege](https://en.wikipedia.org/wiki/Principle_of_least_privilege).

## Least privilege in the stores

Each store has its own way to limit a user.

**RabbitMQ.** A user's [permissions](https://www.rabbitmq.com/docs/access-control) are three regular expressions per
virtual host: which exchanges and queues it may **configure** (create and delete), **write** to and **read** from.
Publishing needs write on the exchange. Consuming needs read on the queue. Binding a queue needs write on the queue and
read on the exchange. A Cashier user would get:

| Right | Names |
|---|---|
| configure | its own queues, `cashier-service.*` |
| write | its exchange `cashier`, and its own queues for binding |
| read | its own queues, and the exchanges `admin` and `barista` it binds to |

Cashier could then never publish as Barista or read Barista's queues. Today each consumer also declares the sender's
exchange, so either side can start first. With limited users, an operator would create the exchanges up front.

**Redis.** [ACLs](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/) give each user a set of
allowed commands and key patterns. The Cashier user would get `~cashier:*`, so it could not read `barista:baristaOrder`.
The Barista API also needs its SignalR channels, which start with `barista`.

**KurrentDB.** It has [users and per-stream ACLs](https://docs.kurrent.io/server/v26.0/security/user-authorization.html)
that say who may read, write and delete each stream. Plain ACLs are set stream by stream, and rules by stream prefix,
such as all `order-` streams, need KurrentDB's licensed stream policies. Category streams such as `$ce-order` are system
streams, which only admins can read by default, so each worker's user needs read granted on its own one.

## The integration rule, enforced

NCafe's [integration rule](/concepts/microservices#the-integration-rule) says a service reads and writes only its own
streams and its own Redis keys, and everything between services is a message on RabbitMQ. Today nothing outside the code
enforces it. Code review and the key prefix setting keep services apart. Nothing at the broker, in Redis or in KurrentDB
would refuse a service that broke the rule.

With one user per service and the rights above, the stores would enforce it. A mistake would fail with an access error
instead of quietly coupling two services.

## Encryption on every connection

[TLS](https://en.wikipedia.org/wiki/Transport_Layer_Security) encrypts a connection and proves the server is who it
says it is. Under Kedgr, visitors reach NCafe over HTTPS through a Cloudflare Tunnel. Inside the server, every other
connection is plain text: KurrentDB runs with `KURRENTDB_INSECURE` and the connection string says `tls=false`, RabbitMQ
uses `amqp://`, not `amqps://`, and Redis has no TLS. Only the private Docker network protects them.

A real system turns on TLS everywhere, so a program that gets onto the network cannot read or fake the traffic. With
**mutual TLS**, each service also proves its own identity with a certificate.

## Secrets

A **secret** is a value that grants access, such as a password or an API key. NCafe keeps them in three ways:

- Aspire creates the RabbitMQ and Redis passwords and saves them in the AppHost's user secrets, as
  [Run with Aspire](/run/aspire#data-and-passwords) explains.
- Kedgr generates or asks for them and passes them to the apps as environment variables. It also creates its own
  Cloudflare token, allowed only what the environment needs.
- `infrastructure-compose.yaml` and the `appsettings.json` of each service that uses RabbitMQ contain `myuser` and
  `mypassword`, in the repository. That is fine on your own machine only.

A real system keeps secrets in a store built for them, such as Azure Key Vault or HashiCorp Vault, gives each service its
own, changes them on a schedule, and never commits one to a repository.

## Scan the running images every day

Picture the café's back door. When it was fitted, its lock was a good one. A year later, a burglar finds that a bent
paperclip opens that model, and the trick spreads. Nobody touched the door, yet it is no longer locked. A careful owner
reads the warnings about locks and checks their own doors against them, often.

Software ages the same way. Each NCafe image holds far more than NCafe's code: a small Linux system (Alpine), the .NET
runtime, the NuGet packages, and in the web UI's case nginx. The data stores' images hold KurrentDB, RabbitMQ and
Redis. Every day, people find new **vulnerabilities**, mistakes that let an attacker in, in programs like these. Each
one that becomes public gets a number in the [CVE](https://www.cve.org/) list, such as `CVE-2024-3094`, with the
versions it affects and, often, the version that fixes it.

So an image that had no known hole when it was built can have one today, without a single byte of it changing. A scan
at build time only says what was known that day. The image keeps running, and the list keeps growing.

### Why every day, and why now

The time between a hole becoming known and attackers using it has fallen fast. Mandiant, which investigates attacks,
measured an average of 63 days in 2018 and 2019, 32 days in 2021 and 2022, and just five days in 2023, in its
[time-to-exploit study](https://cloud.google.com/blog/topics/threat-intelligence/time-to-exploit-trends-2023). A
check once a month is weeks too late. A check every day leaves at most one day.

AI agents shorten that time again. They read code, find mistakes and write programs, the same skills a vulnerability
hunter uses. In 2024, Google's Big Sleep agent found an exploitable bug in SQLite, a database built into phones,
browsers and countless other programs, that the project's automated testing had missed, as
[Google's Project Zero describes](https://projectzero.google/2024/10/from-naptime-to-big-sleep.html). Defenders use
such agents to find holes before release. Attackers can use them too: to search popular programs for new holes, and
to read a published fix and work out how to attack the versions that lack it. More holes are found, and they are
found and used faster. Every one of them is a new entry on the list that your running images are measured against.

```mermaid
flowchart LR
  A["Image built<br/>scan: no known holes"] --> B["Weeks later<br/>a CVE is published"]
  B --> C["Days, or hours, later<br/>attacks start"]
  B --> D["That night<br/>the daily scan alerts"]
  D --> E["New image<br/>deployed"]
```

The daily scan does not stop the attack. It tells you about the hole while there is still time to close it.

### How NCafe does it under Kedgr

[Kedgr](/run/kedgr) scans with [Trivy](https://trivy.dev/), an open-source scanner, when setup turns it on:

```sh
kedgr setup -e dev --host ops@10.0.0.5 --enable-trivy
```

- **What it scans.** Every image that runs in the environment, the services' and the data stores', on the server
  itself. It scans what runs, not what a registry holds, so it checks exactly the image a deploy put there.
- **When.** Every night at 02:00, server time, or the hour `--trivy-hour` gives. Each run first downloads the latest
  list of known vulnerabilities, so a new CVE shows up against an image that has not changed.
- **Gently.** One image at a time, at the lowest CPU and disk priority, so the café keeps serving while it runs.
- **What it reports.** One check per app, such as `vulnerabilities:cashier/api`. It turns critical when an image holds
  a critical vulnerability, even one with no fix yet, and warns when a high one has a fix. `kedgr checks -e dev` and
  the terminal UI show each finding: its CVE, the package, the version installed and the version that fixes it.
  [Deploy with Kedgr](/run/kedgr#see-what-the-scan-found) shows them.

A finding is fixed in the repository, not on the server. Most come from the base image, such as
`mcr.microsoft.com/dotnet/aspnet:11.0-alpine`, or from a NuGet package. NCafe's Dockerfiles name the base image by a
tag that moves to each patched release, so running the service's workflow again, from GitHub's Actions tab, builds an
image on the patched base.
A package needs a newer version in `Directory.Packages.props`. Then deploy the new image, and the next night's scan
checks it.

A scan sees only holes that are already public. It cannot see one in NCafe's own code, nor one that attackers know and
nobody has published yet. It is one lock among several, not the whole door.

::: details Deeper: what a real system adds around the daily scan
- **Alerts that reach a person.** Kedgr sends a check's changes to Telegram or a webhook when the manifest has an
  `alerts` section. NCafe's has none, so its findings wait until someone runs `kedgr checks`. A real system sends a
  critical finding to whoever is on call, the same day.
- **A deadline for each severity.** For example: critical within two days, high within two weeks. The daily scan then
  shows which findings are late.
- **A scan before deploying, too.** A scan in CI stops an image with a known critical hole before it reaches a server.
  It complements the daily scan, which catches what becomes known later.
- **Automatic updates.** A bot such as [Dependabot](https://docs.github.com/code-security/dependabot) opens pull
  requests for new versions of packages and base images, so a fix is often waiting when the scan reports a hole.
- **Smaller images.** Every package that is not in an image is one that can't hold a hole. NCafe's images are already
  based on Alpine, which is small.
:::

## Input and payment tokens

Every API checks what it receives. Broken JSON and missing required fields get `400 Bad Request`, and the domain
refuses values that break its rules, as [HTTP APIs](/concepts/http-apis#missing-or-broken-request-data) shows. A payment
token, for example, must be present and at most 100 characters.

NCafe never sees a card number. The card reader turns the card into a [payment token](/services/cashier/payment), and
only the token travels through NCafe. Cashier stores it in `OrderChargeRequested`, so a retry can send the same one. A
café that handles card numbers itself must meet [PCI DSS](https://www.pcisecuritystandards.org/), a strict set of card
security rules. Using tokens keeps almost all of that with the payment company.

## An audit trail for free

An **audit trail** is a record of who changed what and when. With [event sourcing](/concepts/event-sourcing), NCafe
already keeps every change as an event that is never edited. You can see when a price changed, when an order was
canceled and when a refund failed.

The missing part is "who". Without login there is nobody to record. A real NCafe would put the user's id in each
event's metadata, next to the trace ids that the KurrentDB client already writes there.

## What NCafe would add first

1. Alerts for the daily scan, so a critical finding reaches a person the day it appears.
2. One user per service in RabbitMQ, Redis and KurrentDB, so the stores enforce the integration rule.
3. Login through an identity provider, with roles checked at the gateway and again in each API.
4. TLS on every connection to the stores, and secrets in a secret store.
5. The user's id in every event's metadata.

<div class="deeper">

**Go deeper:** [Microservices](/concepts/microservices#the-integration-rule) explains the integration rule, and
[Deploy with Kedgr](/run/kedgr) shows how the stores and their passwords are set up on a server.

</div>

## Learn more

- OpenID Foundation, [How OpenID Connect works](https://openid.net/developers/how-connect-works/)
- OWASP, [Top Ten](https://owasp.org/www-project-top-ten/)
- Mandiant, [How long it takes to exploit a vulnerability](https://cloud.google.com/blog/topics/threat-intelligence/time-to-exploit-trends-2023)
- Google Project Zero, [From Naptime to Big Sleep](https://projectzero.google/2024/10/from-naptime-to-big-sleep.html)
- Aqua Security, [Trivy](https://trivy.dev/)
- CVE Program, [the CVE list](https://www.cve.org/)
- RabbitMQ, [Authentication, authorisation, access control](https://www.rabbitmq.com/docs/access-control)
- Redis, [ACL](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/)
- Microsoft, [Overview of ASP.NET Core authentication](https://learn.microsoft.com/aspnet/core/security/authentication/)
