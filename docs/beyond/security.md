# Security in a real system

::: tip In short
NCafe has no login, on purpose. Its services share one login to RabbitMQ and one to Redis, and KurrentDB has none.
This page explains what a real NCafe would add: users and roles at the gateway, one identity per service, stores that
let each service touch only its own data, encryption on every connection, and proper handling of secrets. It also shows
two things NCafe already does well: it never sees a card number, and its events are an audit trail.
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

Today every service logs in as the same user. Under [Berthy](/run/berthy) that is the RabbitMQ user `ncafe` and the one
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
says it is. Under Berthy, visitors reach NCafe over HTTPS through a Cloudflare Tunnel. Inside the server, every other
connection is plain text: KurrentDB runs with `KURRENTDB_INSECURE` and the connection string says `tls=false`, RabbitMQ
uses `amqp://`, not `amqps://`, and Redis has no TLS. Only the private Docker network protects them.

A real system turns on TLS everywhere, so a program that gets onto the network cannot read or fake the traffic. With
**mutual TLS**, each service also proves its own identity with a certificate.

## Secrets

A **secret** is a value that grants access, such as a password or an API key. NCafe keeps them in three ways:

- Aspire creates the RabbitMQ and Redis passwords and saves them in the AppHost's user secrets, as
  [Run with Aspire](/run/aspire#data-and-passwords) explains.
- Berthy generates or asks for them and passes them to the apps as environment variables.
- `infrastructure-compose.yaml` and the `appsettings.json` of each service that uses RabbitMQ contain `myuser` and
  `mypassword`, in the repository. That is fine on your own machine only.

A real system keeps secrets in a store built for them, such as Azure Key Vault or HashiCorp Vault, gives each service its
own, changes them on a schedule, and never commits one to a repository.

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

1. One user per service in RabbitMQ, Redis and KurrentDB, so the stores enforce the integration rule.
2. Login through an identity provider, with roles checked at the gateway and again in each API.
3. TLS on every connection to the stores, and secrets in a secret store.
4. The user's id in every event's metadata.

<div class="deeper">

**Go deeper:** [Microservices](/concepts/microservices#the-integration-rule) explains the integration rule, and
[Deploy with Berthy](/run/berthy) shows how the stores and their passwords are set up on a server.

</div>

## Learn more

- OpenID Foundation, [How OpenID Connect works](https://openid.net/developers/how-connect-works/)
- OWASP, [Top Ten](https://owasp.org/www-project-top-ten/)
- RabbitMQ, [Authentication, authorisation, access control](https://www.rabbitmq.com/docs/access-control)
- Redis, [ACL](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/)
- Microsoft, [Overview of ASP.NET Core authentication](https://learn.microsoft.com/aspnet/core/security/authentication/)
