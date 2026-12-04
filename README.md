# <img src="images/logo.svg?raw=true" alt="Logo" width="28" /> NCafe

<img src="docs/public/flags/us.svg" alt="" width="21" height="15" /> **English** | <img src="docs/public/flags/br.svg" alt="" width="21" height="15" /> [Português (Brasil)](README.pt-BR.md)

A small café built as .NET microservices, for learning. Orders go from the cashier to the barista to the pickup
counter, and each step shows an idea that large systems use: event sourcing, CQRS, messaging with RabbitMQ, the outbox
pattern, idempotent handlers and optimistic concurrency.

**Read the documentation: [fredimachado.github.io/NCafe](https://fredimachado.github.io/NCafe/)**

The site starts with the big picture in plain words, then goes as deep as you want: one page per concept, one page per
service, and a full reference. It assumes no prior knowledge of these ideas. It is also in Brazilian Portuguese:
[fredimachado.github.io/NCafe/pt-BR](https://fredimachado.github.io/NCafe/pt-BR/).

The same pages also come as a PDF book, to read offline or from start to end:
[download the latest book in English](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-en.pdf), or
[in Brazilian Portuguese](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-pt-BR.pdf).

## How an order flows

![An order goes from the Cashier page through Cashier API, KurrentDB, the outbox relay and RabbitMQ to Barista, then back to Cashier and the Pickup page](images/ncafe-order-to-pickup.svg)

[Follow one order](https://fredimachado.github.io/NCafe/guide/order-flow) walks through it step by step, and shows
what happens on a cancel, a remake and a broken broker.

## Run it

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), [Node.js 24](https://nodejs.org/),
[Docker](https://docs.docker.com/get-started/get-docker/) and the [Aspire CLI](https://aspire.dev). With Docker running,
from the repository root:

```sh
aspire run
```

Aspire starts KurrentDB, RabbitMQ, Redis, the three APIs (Barista runs twice), the three workers, the gateway and the
web UI, and prints a link to its dashboard. Open the `web-ui` endpoint from there. Press Ctrl+C to stop everything.

[Run with Aspire](https://fredimachado.github.io/NCafe/run/aspire) explains what starts and in what order. To run with
Docker Compose instead, or to start each piece yourself, begin at
[What to install](https://fredimachado.github.io/NCafe/run/prerequisites). To deploy NCafe to your own server,
see [Deploy with Berthy](https://fredimachado.github.io/NCafe/run/berthy).
[Try it out](https://fredimachado.github.io/NCafe/run/try-it) is a guided tour of the screens.

![NCafe in action: create and edit a product, place and pay for Sam's order, start and complete it in Barista, hand it over at Pickup](images/ncafe-in-action.gif?raw=true)

## Tech stack

.NET 11 with ASP.NET Core minimal APIs, .NET Aspire, YARP, KurrentDB (the event store), RabbitMQ, Redis, SignalR,
OpenTelemetry, and a React 19 web UI built with Vite, Tailwind CSS and shadcn/ui. Tests use xUnit, Testcontainers, Pact
and Vitest. The [tech stack page](https://fredimachado.github.io/NCafe/reference/tech-stack) lists every version.

## Where to go next

| If you want to | Read |
|---|---|
| Understand what NCafe is and how the pieces fit | [Start here](https://fredimachado.github.io/NCafe/guide/what-is-ncafe) |
| Learn one idea at a time | [Concepts](https://fredimachado.github.io/NCafe/concepts/microservices) |
| See how a service works in the code | [The services](https://fredimachado.github.io/NCafe/services/admin) |
| Find an endpoint, message, setting or port | [Reference](https://fredimachado.github.io/NCafe/reference/messages) |
| Recover from a failure or reset the data | [When things go wrong](https://fredimachado.github.io/NCafe/operations/failures) |
| Run the tests and checks, or change a message contract | [Contributing](https://fredimachado.github.io/NCafe/contributing/checks) |

The site's source is in [`docs/`](docs). To preview it locally, run `npm ci` and `npm run dev` in that folder.

## Credits

NCafe is heavily inspired by Richard Banks' [microcafe](https://github.com/rbanks54/microcafe) and his talk
[Architecting Microservices in .NET](https://www.slideshare.net/rbanks54/architecting-microservices-in-net). The café
itself comes from Gregor Hohpe's article
[Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html).

This is sample code: a sandbox for practising microservice ideas. There is no login, payments are fake, and data can be
wiped at any time.
