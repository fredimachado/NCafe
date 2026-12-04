# Live updates

::: tip In short
A web page normally learns about a change only when it asks the server. The Barista board should show a new order the
moment it arrives, without anyone clicking. This page explains how NCafe pushes changes to the Barista board with
SignalR, why the two Barista copies need Redis between them, and why the board still asks for the full list every
10 seconds.
:::

## Asking versus being told

Picture the barista walking to the counter every few seconds to ask "any new orders?". That is **polling**. The page
sends the same request on a timer, whether or not anything changed. It is simple, but it wastes requests when nothing
happens, and news waits up to one full interval. [Polling](https://en.wikipedia.org/wiki/Polling_(computer_science))
is the oldest way to keep a screen fresh.

Now picture the cashier ringing a bell each time an order goes up. That is **push**. The server tells the page the
moment something happens. Push needs a connection that stays open, so the server has a way to reach the page.
Wikipedia calls this [push technology](https://en.wikipedia.org/wiki/Push_technology).

NCafe uses both, page by page:

| Page | How it learns about changes |
|---|---|
| Barista board | Push through SignalR, plus a full reload of `GET /barista/orders` every 10 s while the tab is visible |
| Cashier Orders list | Polls `GET /cashier/orders` every 3 s |
| Pickup board | Polls `GET /cashier/orders/ready` every 3 s |

Cashier and Pickup poll because nothing pushes to them. Barista's progress reaches Cashier as a message through
[RabbitMQ](/concepts/messaging), the message broker, and then lands in Cashier's [read model](/concepts/projections),
the prepared copy of the data that the screens read. The Cashier API has no live connection to push from. The 3 s
interval is `ordersRefreshInterval` in
[`features/cashier/orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/orders.ts),
and the Pickup board reuses it.

## WebSockets: a line that stays open

Ordinary [HTTP](/concepts/http-apis) is question and answer. The browser asks, the server answers, and the exchange is
over. The server cannot speak first.

A [WebSocket](https://developer.mozilla.org/docs/Web/API/WebSockets_API) starts as an HTTP request and then turns into a
two-way connection that stays open. Either side can send a message at any time. That open line is what lets a server
push.

## SignalR

[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) is a library for push in
[ASP.NET Core](https://learn.microsoft.com/aspnet/core/introduction-to-aspnet-core), Microsoft's framework for web
servers. It opens
the connection, reconnects when it drops, and turns a method call on the server into a message in the browser. NCafe
uses it only in the Barista API.

Three SignalR terms come up in the code:

- A **hub** is the server-side endpoint that browsers connect to. NCafe's hub is `OrderHub`, mapped at `/orderHub` in
  the Barista API, which is `/barista/orderHub` through the [gateway](/services/gateway). The class is empty, because
  browsers only listen. They never call the server through it.
- A **client method** is a name the browser listens for, such as `ReceiveOrder`. When the server "calls" it, SignalR
  sends a message with that name and a JSON payload to the connected browsers.
- A **typed client** is an interface that lists the client methods, so the compiler checks every name and payload type.
  NCafe's is `IOrderHubClient`, described in Microsoft's page on
  [strongly typed hubs](https://learn.microsoft.com/aspnet/core/signalr/hubs#strongly-typed-hubs).

```csharp
// src/Barista/NCafe.Barista.Api/Hubs/IOrderHubClient.cs
public interface IOrderHubClient
{
    Task ReceiveOrder(Order order);
    Task OrderCanceled(CanceledOrder order);
    Task OrderStarted(Order order);
    Task OrderCompleted(CompletedOrder order);
}
```

The code that sends is not inside the hub. `CashierMessagesSubscriber` and `BoardAnnouncer` get an
[`IHubContext<OrderHub, IOrderHubClient>`](https://learn.microsoft.com/aspnet/core/signalr/hubcontext) and call
`Clients.All`, which reaches every connected Barista tab. In the browser,
[`use-order-hub.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/use-order-hub.ts)
registers a listener for each of the four names with `connection.on(...)`.

## What NCafe pushes

| Client method | Payload | Sent when |
|---|---|---|
| `ReceiveOrder` | The ticket: `id`, `orderItems` (each `name` and `quantity`), `customer`, `orderPlacedAt`, `version`, `remake`, `preparationStartedAt` | Barista stored a new order, reopened one for a remake, or saw a repeated delivery of either while the order is still open |
| `OrderStarted` | The same ticket shape, after the start | A barista clicked **Start** and Barista stored the start |
| `OrderCompleted` | `id` and `version` | A barista clicked **Complete** and Barista stored the completion |
| `OrderCanceled` | `id` | Barista recorded a cancel for a placed order, or saw a repeated cancel for one |

The payload types are C# records in
[`NCafe.Shared/Hubs`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared/Hubs). The web UI is not
a .NET project, so it repeats the same shapes in TypeScript in
[`features/barista/orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/orders.ts).
`OrderHubWireTests` pins the JSON property names, so a rename on the server fails a test before it breaks the page.

## Two Barista copies need a backplane

Barista runs as two copies of the same API. Each copy knows only the browsers connected to it. Suppose copy 1 takes Sam's
order off the queue, but your tab is connected to copy 2. If copy 1 sent `ReceiveOrder` only to its own browsers, your
tab would never hear about Sam.

A **backplane** fixes this. It is a shared channel that every copy listens to. NCafe uses
[Redis](https://redis.io/), a fast in-memory database it already runs for read models. Redis has a
[publish and subscribe](https://redis.io/docs/latest/develop/interact/pubsub/) feature that sends one message to every
listener. When a copy calls
`Clients.All.ReceiveOrder(...)`, SignalR publishes the message to Redis. Every copy receives it from Redis and passes it
to its own browsers.

```mermaid
flowchart LR
  MQ[["RabbitMQ"]] -- "OrderPlacedMessage" --> B1["Barista copy 1"]
  B1 -- "publish" --> R[("Redis")]
  R -- "deliver" --> B1
  R -- "deliver" --> B2["Barista copy 2"]
  B1 -- "ReceiveOrder" --> T1["Tab A"]
  B2 -- "ReceiveOrder" --> T2["Tab B"]
```

The Barista API turns it on in
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Program.cs):

```csharp
builder.Services.AddSignalR()
                .AddRedisBackplane(builder.Configuration, "redis", channelPrefix: "barista");
```

`AddRedisBackplane` in
[`DependencyRegistration.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/DependencyRegistration.cs)
reads the Redis connection string and gives every channel the prefix `barista`, so these messages never mix with
anything else that uses the same Redis. Microsoft explains the setup in
[Redis backplane for SignalR](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane).

<div class="deeper">

**Go deeper:** [Two Barista instances](/services/barista/replicas) shows the backplane next to the shared queue and the
shared read model.

</div>

## Why the browser skips negotiation

A SignalR browser client normally makes two requests. First it sends a **negotiate** request over plain HTTP to learn
which transports the server supports and to get a connection id. Then it opens the WebSocket with that id.

With two Barista copies, those two requests can land on different copies. The negotiate request might reach copy 1 and
the WebSocket copy 2, which has never seen that connection id. The usual fix is
[sticky sessions](https://learn.microsoft.com/aspnet/core/signalr/scale), where a load balancer, the program that
spreads requests over the copies, sends one browser to the same copy every time. NCafe does not set up sticky sessions.

Instead, the browser skips negotiation and opens the WebSocket straight away, in one request:

```ts
// src/UI/NCafe.Web/src/features/barista/use-order-hub.ts
.withUrl(`${baseAddress}/orderHub`, {
  // With AddRedisBackplane and no affinity, negotiate and the WebSocket could reach different instances.
  skipNegotiation: true,
  transport: HttpTransportType.WebSockets,
  withCredentials: false,
})
```

SignalR only allows `skipNegotiation` when WebSockets is the only transport, which is why the code sets `transport` too.
The option is listed in Microsoft's
[SignalR configuration](https://learn.microsoft.com/aspnet/core/signalr/configuration#configure-additional-options) page.

## The connection badge

The header of the Barista page shows the state of its hub connection. It reads **Connecting…**, **Live**,
**Reconnecting…** or **Offline**. Hovering it says "New orders arrive in real time while connected."

SignalR's automatic reconnect tries a few times when the connection drops. If it gives up, the page starts the
connection again every 5 seconds until you leave the page. Each time the connection comes back, the page reloads the
order list, because it may have missed messages while it was away.

## Why the board still reloads the list

Push is fast, but a pushed message can be lost:

- The tab was asleep or offline when the message went out.
- The send through Redis failed. After a Start or Complete, `BoardAnnouncer` logs a Warning and still answers the HTTP
  request with success, because the write is already stored. Its comment says "Screens that miss its broadcast catch up
  on their next GET."
- A Barista copy crashed after it stored an order and before it announced it.

There is also the opposite problem. A reload reads Barista's read model in Redis, which `barista-worker` fills from
Barista's stored events. The reload can run before the worker has applied the newest event, so the list can be a
moment behind what the hub already said.

So the Barista board uses push for speed and a full reload for correctness. While the tab is visible, it sends
`GET /barista/orders` every 10 seconds. It also reloads when you show a hidden tab and after every reconnect. Its own
bookkeeping stops a reload that read old data from undoing what the hub already said.

<div class="deeper">

**Go deeper:** [How the Barista board stays right](/services/web-ui/barista-board) explains the reload timer and the
page's bookkeeping.

</div>

::: details Deeper: when a push fails inside a message handler
The two places that send behave differently on purpose.

`BoardAnnouncer` sends after an HTTP Start or Complete. It catches every exception from the send, logs a Warning and
lets the request succeed. The write is stored, so failing the request would only make the barista click again.

`CashierMessagesSubscriber` sends while it handles a RabbitMQ message. There, a failed send fails the whole attempt.
The consumer, the code that takes messages off the queue, runs the handler again. The handler is
[idempotent](/concepts/idempotency), which means a second run has the same effect as the first. So it stores nothing
new and announces the change again. If every attempt fails, for example because Redis stays down, the message goes to
its [dead-letter queue](/operations/dead-letters). The order change is already stored, so the boards still catch up
on their next reload.
:::

## Learn more

- Microsoft, [Overview of ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction)
- Microsoft, [Redis backplane for ASP.NET Core SignalR scale-out](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane)
- MDN, [The WebSocket API](https://developer.mozilla.org/docs/Web/API/WebSockets_API)
- Redis, [Pub/Sub](https://redis.io/docs/latest/develop/interact/pubsub/)
