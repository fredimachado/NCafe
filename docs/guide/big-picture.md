# The big picture

::: tip In short
NCafe is about a dozen programs that run at the same time. Your browser talks to one front door, the gateway. Behind
it, three services handle the café's jobs, three workers do background work for them, and three data tools store events,
carry messages and hold ready-to-read data. This page names each piece and shows how they connect.
:::

## The pieces

```mermaid
flowchart TB
  UI["Web UI<br/>in your browser"]
  GW["Gateway"]
  A["Admin API"]
  C["Cashier API"]
  B["Barista API<br/>2 copies"]
  W["Workers<br/>one per service"]
  K[("KurrentDB<br/>events")]
  R[["RabbitMQ<br/>messages"]]
  D[("Redis<br/>read models")]

  UI --> GW
  GW --> A & C & B
  A & C & B -- "store events" --> K
  K -- "read events" --> W
  W -- "write read models" --> D
  W -- "publish messages" --> R
  R -- "deliver messages" --> C & B
  A & C & B -- "answer queries" --> D
  B -. "live updates" .-> UI
```

| Piece | What it is | What it does in NCafe |
|---|---|---|
| [Web UI](/services/web-ui/) | A [single-page application](https://en.wikipedia.org/wiki/Single-page_application) written in [React](https://react.dev/) | The screens you click: Admin, Cashier, Barista and Pickup. |
| [Gateway](/services/gateway) | A [reverse proxy](https://en.wikipedia.org/wiki/Reverse_proxy) built with [YARP](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview) | The one address the web UI talks to. It forwards `/admin/...`, `/cashier/...` and `/barista/...` to the right service. |
| [Admin API](/services/admin) | A .NET web service | Keeps the menu: creates, edits and deletes products. |
| [Cashier API](/services/cashier/) | A .NET web service | Runs the counter: orders, payment, cancel, refund, remake and pickup. |
| [Barista API](/services/barista/) | A .NET web service, running as two copies | Shows open orders to the baristas and records Start and Complete. Pushes new orders to every open Barista screen. |
| [Workers](/services/workers) | Three .NET background programs | Read each service's stored events, keep its read models up to date and publish its messages. |
| [KurrentDB](https://www.kurrent.io/) | An event store, a database made for events | Stores every change as an event, for example `OrderPlaced` or `OrderPaid`. This is the record of truth. |
| [RabbitMQ](https://www.rabbitmq.com/) | A [message broker](https://en.wikipedia.org/wiki/Message_broker) | Carries messages between services, such as "an order was placed" from Cashier to Barista. |
| [Redis](https://redis.io/) | A fast key-value database | Holds the read models, data shaped for the screens, such as the list of open orders. It also links the two Barista copies so both can push live updates. |

A tool called [.NET Aspire](/run/aspire) starts all of these with one command and gives you a dashboard to watch them.

## Three rules that shape everything

Most of NCafe's design follows from three rules. Each has its own concept page.

### 1. Each service owns its data

Admin, Cashier and Barista each keep their own events and their own read models. No service reads another service's
data. When Cashier needs to know about products, it does not look in Admin's storage. It waits for Admin to send a
message. This keeps the services independent. You can change one service's storage without breaking another.

<div class="deeper">

**Go deeper:** [Microservices](/concepts/microservices) explains why services own their data.

</div>

### 2. Writes store events, reads use prepared data

When you place an order, Cashier does not update an "orders" table. It stores an event, `OrderPlaced`, in KurrentDB.
Every change is a new event added to the end of a list, and nothing is overwritten. A worker reads those events and
builds a separate copy of the data in Redis, shaped for the screens. The screens read only that copy.

Splitting writes from reads this way is called [CQRS](/concepts/cqrs). Storing events as the source of truth is called
[event sourcing](/concepts/event-sourcing).

### 3. Services talk through messages, sent from stored events

When Cashier places an order, the request does not call Barista, and it does not even send a message to RabbitMQ. It
only stores the event. A worker then reads the stored event and publishes a message to RabbitMQ, and RabbitMQ delivers
it to Barista. If RabbitMQ is down, the event waits safely in KurrentDB and goes out later.

This is the [outbox pattern](/concepts/outbox). It means a placed order is never lost between two systems.

## Where each piece lives in the code

The code is split by service, and each service is split into layers. The [project map](/reference/project-map) lists
every folder. In short:

| Folder | Contents |
|---|---|
| `src/Admin`, `src/Cashier`, `src/Barista` | One folder per service, each with a `Domain` (business rules), an `Api` and a `Worker` project, plus tests |
| `src/Common` | Code all services share: base types, the KurrentDB, RabbitMQ and Redis code, and the live-update types |
| `src/Gateway` | The gateway |
| `src/UI/NCafe.Web` | The React web UI |
| `src/Aspire` | The Aspire app that starts everything, and shared service defaults such as [telemetry](/concepts/observability), the logs, metrics and traces each program sends out |
| `contracts/pacts` | The agreed shape of every message between services |

## Where to go next

- [Follow one order](/guide/order-flow) shows these pieces working together, step by step.
- [The ideas in plain words](/guide/key-ideas) explains every idea on this page in a paragraph each.
