# Cashier API and events

::: tip In short
This page lists what Cashier exposes and stores. It has the HTTP endpoints with example requests and answers, the error
texts, the events, the messages Cashier sends and receives, its settings, its Redis keys and its status rules. Use it to
look things up. The [Cashier](/services/cashier/) pages explain why each rule exists.
:::

## Addresses

Cashier has two programs. The **Cashier API** answers HTTP requests with JSON and consumes the messages from Admin and
Barista. The **Cashier worker** has no endpoints of its own beyond health checks. It fills the order view in
[Redis](https://redis.io/), a fast in-memory database, and publishes Cashier's messages.

| Program | Run on its own | Docker Compose |
|---|---|---|
| Cashier API | `http://localhost:5020` | `http://localhost:5020` |
| Cashier worker | `http://localhost:5025` | no port published |

The web UI does not call the API directly. It goes through the [gateway](/services/gateway), the single entry point
at `http://localhost:5050`, which forwards every path that starts with `/cashier` and removes that prefix. So `GET /cashier/orders` on the gateway reaches
`GET /orders` on the Cashier API. Under [Aspire](/run/aspire), the dashboard shows each program's address.

In the Development environment, the API also serves Swagger, a page that lists the endpoints and lets you try them, at
`/swagger`.

## Endpoints

Every write that changes an existing order needs the `version` the screen last saw. JSON property names are
camelCase, which means they start with a small letter, as in `orderId`.

| Endpoint | Through the gateway | Body | Success |
|---|---|---|---|
| `GET /products` | `GET /cashier/products` | none | 200, the products that are not deleted |
| `GET /orders` | `GET /cashier/orders` | none | 200, the 20 most recently placed orders plus every older order that owes a refund, newest first |
| `GET /orders/ready` | `GET /cashier/orders/ready` | none | 200, the Completed and Paid orders, oldest ready first |
| `POST /orders` | `POST /cashier/orders` | `createdBy` | 201, `{ id, version }` |
| `POST /orders/add-item` | `POST /cashier/orders/add-item` | `orderId`, `productId`, `quantity`, `version` | 202, `{ version, name, unitPrice }` |
| `POST /orders/remove-item` | `POST /cashier/orders/remove-item` | `orderId`, `productId`, `quantity`, `version` | 202, `{ version }` |
| `POST /orders/place` | `POST /cashier/orders/place` | `orderId`, `customer.name`, `version` | 202, `{ version, total }` |
| `POST /orders/pay` | `POST /cashier/orders/pay` | `orderId`, `paymentToken`, `version` | 202, `{ version, payment, declineReason }` |
| `POST /orders/hand-over` | `POST /cashier/orders/hand-over` | `orderId`, `version` | 202, empty body |
| `POST /orders/cancel` | `POST /cashier/orders/cancel` | `orderId`, `version` | 202, `{ version, payment, refundFailureReason }` |
| `POST /orders/refund` | `POST /cashier/orders/refund` | `orderId`, `version` | 202, `{ version, payment, refundFailureReason }` |
| `POST /orders/remake` | `POST /cashier/orders/remake` | `orderId`, `version` | 202, `{ version, remake }` |
| `GET /healthz` | `GET /cashier/healthz` | none | 200, the text `OK` |

Every `POST` sends its body as JSON, with `Content-Type: application/json`. `GET /healthz` at the gateway's root is the
gateway's own check, so use `/cashier/healthz` to check Cashier through the gateway.

`GET /health` and `GET /alive` are health checks, small endpoints that say whether the process works. They exist only in
the Development environment. Aspire waits for `/alive` before it starts the Admin and Barista workers, because those
workers publish to queues that the Cashier API creates when it starts. The Cashier worker answers `GET /healthz` with
`OK` in every environment, for container health checks.

Source: [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Program.cs).

## Errors

Every error is a [problem details](https://www.rfc-editor.org/rfc/rfc9457) body, the standard JSON shape for HTTP
errors, with the content type `application/problem+json`. It has `type`, `title`, `status`, `detail` and a `traceId`.
The `traceId` identifies the request, so you can find its logs and its [trace](/concepts/observability).

| Status | When |
|---|---|
| 400 | A value is invalid, a required field such as `version` is missing, or the JSON cannot be read |
| 404 | The order, the product or the order line does not exist |
| 409 with `type: /problems/version-conflict` | The order has moved past the `version` you sent. Reload and decide again. |
| 409 with the default type | A business rule refused the request. `detail` says which. |
| 500 | Anything else, such as KurrentDB or Redis being unreachable. No detail is given. |

A version conflict looks like this:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Order '6f9619ff-8b86-d011-b42d-00c04fc964ff' was changed by someone else.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

Every other error uses the standard type for its status. For a 409 that is
`https://tools.ietf.org/html/rfc9110#section-15.5.10`. When Cashier's own rules refuse a request, the `detail` is one
of these texts:

| Status | `detail` | Raised by |
|---|---|---|
| 400 | `The order creator must not be null or empty.` | create |
| 400 | `The quantity '{quantity}' must be greater than zero.` | add item, remove item |
| 400 | `The customer name must have at least 2 characters.` | place. Spaces around the name don't count, so a name of only spaces gets this too. |
| 400 | `A payment token of at most 100 characters is required.` | pay |
| 404 | `Order '{id}' was not found.` | any write |
| 404 | `Product '{id}' was not found.` | add item, also for a deleted product |
| 404 | `Order item {productId} was not found in order '{orderId}'.` | remove item |
| 409 | `Cannot add item '{productId}' to order '{orderId}' when status is not New.` | add item |
| 409 | `Cannot remove item '{productId}' from order '{orderId}' when status is not New.` | remove item |
| 409 | `Cannot remove more items ({quantity}) than existing in the order '{orderId}'.` | remove item |
| 409 | `Cannot place order '{id}' when status is not New.` | place |
| 409 | `Cannot place order '{id}' when item list is empty.` | place |
| 409 | `Cannot take payment for order '{id}' when it is not placed.` | pay |
| 409 | `Cannot hand over order '{id}' before it is ready.` | hand over |
| 409 | `Cannot hand over order '{id}' before it is paid.` | hand over |
| 409 | `Cannot cancel order '{id}' after it was handed over.` | cancel |
| 409 | `Cannot refund order '{id}' unless it is canceled.` | refund |
| 409 | `Cannot remake order '{id}' before it is prepared or after it is canceled.` | remake |

Source: [`Exceptions`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain/Exceptions),
[`ProblemDetailsExceptionHandler.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs).

## Request and response examples

These examples follow one order from cart to refund, so each `version` is the one the previous answer returned. The order
id is `6f9619ff-8b86-d011-b42d-00c04fc964ff` and the latte's product id is `3f2504e0-4f89-11d3-9a0c-0305e82c3301`.

### Create a cart

```http
POST /orders
Content-Type: application/json

{ "createdBy": "cashier-1" }
```

```http
HTTP/1.1 201 Created
Location: /orders

{ "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 0 }
```

### Add an item

```http
POST /orders/add-item

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "productId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "quantity": 2,
  "version": 0
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 1, "name": "Latte", "unitPrice": 3.5 }
```

`name` and `unitPrice` are the line as the order stores it. If the product is already on the order, they are the values
from when it was first added.

### Remove an item

`quantity` is how many units to take off: at least 1 and at most the line's quantity. Removing all of them removes
the line.

```http
POST /orders/remove-item

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "productId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "quantity": 1,
  "version": 1
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 2 }
```

### Place the order

```http
POST /orders/place

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "customer": { "name": "Sam" },
  "version": 2
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 3, "total": 3.5 }
```

### Pay

```http
POST /orders/pay

{
  "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff",
  "paymentToken": "tok_approve",
  "version": 3
}
```

```http
HTTP/1.1 202 Accepted

{ "version": 5, "payment": "Paid", "declineReason": null }
```

The version jumps by two because Cashier stores `OrderChargeRequested` and then `OrderPaid`. With `tok_decline` the
answer is:

```json
{ "version": 5, "payment": "Declined", "declineReason": "Card declined (test card)." }
```

Paying an order that is already Paid answers `Paid` at the version you sent and charges nothing.

### Hand over

Barista starts and completes the drink, which adds two events, so the ready list shows the order at version 7.

```http
POST /orders/hand-over

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 7 }
```

```http
HTTP/1.1 202 Accepted
```

### Remake

```http
POST /orders/remake

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 8 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 9, "remake": 1 }
```

### Cancel

```http
POST /orders/cancel

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 9 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 11, "payment": "Refunded", "refundFailureReason": null }
```

Cashier stored `OrderCanceled` and `OrderRefunded`. If the order had been paid with `tok_refund_fail`, the first refund
fails:

```json
{ "version": 11, "payment": "RefundFailed", "refundFailureReason": "Refund failed (test card)." }
```

Canceling a cart answers `{ "version": 1, "payment": "Unpaid", "refundFailureReason": null }` for a cart at version 0,
because Cashier stored `OrderAbandoned`.

### Retry a refund

This step follows the failed refund above, so the order is at version 11 with `RefundFailed`.

```http
POST /orders/refund

{ "orderId": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "version": 11 }
```

```http
HTTP/1.1 202 Accepted

{ "version": 12, "payment": "Refunded", "refundFailureReason": null }
```

If nothing is owed, the answer comes back at the version you sent, with the current payment status, and the gateway is
not called.

## What the reads return

`GET /orders` and `GET /orders/ready` return orders from the order view. That is the copy of each placed order that
`cashier-worker` keeps in Redis for the screens. Each order looks like this:

```json
{
  "customerName": "Sam",
  "items": [
    { "productId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "name": "Latte", "quantity": 1, "unitPrice": 3.5 }
  ],
  "total": 3.5,
  "status": "Completed",
  "payment": "Paid",
  "paidAt": "2026-12-03T10:01:00+00:00",
  "paymentDeclineReason": null,
  "placedAt": "2026-12-03T10:00:00+00:00",
  "completedAt": "2026-12-03T10:04:00+00:00",
  "canceledAt": null,
  "refundFailureReason": null,
  "remake": 0,
  "version": 7,
  "id": "6f9619ff-8b86-d011-b42d-00c04fc964ff"
}
```

`status` and `payment` are written as names, never as numbers. `version` is the order stream's version, ready to send
back with the next write.

`GET /products` returns entries with `id`, `version`, `name`, `description`, `price` and `isDeleted`. Here `version` is
Admin's revision of the product. No Cashier command sends it back.

## Events

An event is a record of something that happened to an order. Cashier stores its events in
[KurrentDB](https://docs.kurrent.io/), a database that keeps every event in order and never changes them. The code
still calls it EventStore, its old name.

Each order has its own **stream**, an ordered list of events, named `order-{id}`, where the id is written as 32 hex
digits without dashes. The worker reads all of them through the **category stream** `$ce-order`, which KurrentDB
builds from every stream whose name starts with `order-`. Every event also carries the order `Id`.

| Event | Fields | Stored when |
|---|---|---|
| `OrderCreated` | `CreatedBy`, `CreatedAt` | A cart is created |
| `OrderItemAdded` | `ProductId`, `Quantity`, `Name`, `Price` | A product is added to the cart |
| `OrderItemRemoved` | `ProductId`, `Quantity` | Units are taken off a cart line |
| `OrderPlaced` | `Customer`, `PlacedAt`, `Items` (each `ProductId`, `Name`, `Quantity`, `Price`), `Total` | The cart is placed |
| `OrderAbandoned` | `AbandonedAt` | A cart is canceled |
| `OrderCanceled` | `CanceledAt` | A placed order is canceled |
| `OrderChargeRequested` | `Attempt`, `Amount`, `PaymentToken`, `RequestedAt` | Before the gateway is asked to charge |
| `OrderPaid` | `Attempt`, `Amount`, `Reference`, `PaidAt` | The gateway approved the charge |
| `OrderPaymentDeclined` | `Attempt`, `Amount`, `Reason`, `DeclinedAt` | The gateway declined the charge |
| `OrderRefunded` | `Attempt`, `Amount`, `Reference`, `RefundedAt` | The gateway refunded a canceled order |
| `OrderRefundFailed` | `Attempt`, `Amount`, `Reason`, `FailedAt` | The gateway refused the refund |
| `OrderPreparationStarted` | `StartedAt` | Barista reported the start of the current preparation |
| `OrderCompleted` | `CompletedAt` | Barista reported the current preparation done |
| `OrderHandedOver` | `HandedOverAt` | The order was handed over |
| `OrderRemakeRequested` | `Remake`, `RequestedAt` | A remake was requested |

Source: [`Events`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain/Events).

## Messages

The services send each other messages through [RabbitMQ](https://www.rabbitmq.com/), a message broker. A sender
publishes to an **exchange**, and RabbitMQ copies the message into every queue bound to it. Cashier's worker publishes
to the `cashier` exchange. Each message carries the stored event's id as its message id and the order id as its
[correlation id](/reference/glossary#correlation-id). The Cashier API consumes from queues on the `admin` and `barista`
exchanges, one message at a time per queue. [Messages between services](/reference/messages) has every field, queue
and routing key.

| Direction | Message | Cause or effect in Cashier |
|---|---|---|
| Out, to Barista | `OrderPlacedMessage` | From `OrderPlaced` |
| Out, to Barista | `OrderCanceledMessage` | From `OrderCanceled` |
| Out, to Barista | `OrderRemakeRequestedMessage` | From `OrderRemakeRequested` |
| In, from Admin | `ProductCreatedMessage`, `ProductChangedMessage` | Stores the product in `cashier:product`, if its revision is higher than the stored one |
| In, from Admin | `ProductDeletedMessage` | Stores a tombstone, an entry marked deleted, if its revision is higher than the stored one |
| In, from Barista | `OrderPreparationStartedMessage` | Stores `OrderPreparationStarted`, if the order is Placed in that preparation |
| In, from Barista | `OrderPreparedMessage` | Stores `OrderCompleted`, if the order is Placed or Preparing in that preparation |

A product message without `Version`, or with an empty name, no description or a price of 0 or less, goes to the
**dead-letter queue**, a side queue where it waits for a person. So does a progress message without `Remake`, for an
order Cashier does not have, for a cart, or with a remake number higher than the order's own.

## Settings

These are the values in each project's `appsettings.json`, or the built-in default where the file sets none. Under
Aspire, the connection strings come from the AppHost instead. The **outbox relay** is the part of the worker that turns
stored events into messages. The **projection** is the part that keeps the order view in Redis up to date.

| Setting | Project | Value | What it does |
|---|---|---|---|
| `ConnectionStrings:EventStore` | API, worker | `esdb://localhost:2113?tls=false` | Where KurrentDB is. The name says EventStore because KurrentDB used to be called EventStoreDB. |
| `ConnectionStrings:RabbitMq` | API, worker | `amqp://myuser:mypassword@localhost:5672` | Where RabbitMQ is |
| `ConnectionStrings:Redis` | API, worker | `localhost:6379` | Where Redis is. The catalog writer needs exactly one server here. |
| `ReadModels:KeyPrefix` | API, worker | `cashier` | The start of every Redis key. The API and the worker must use the same value. |
| `RabbitMq:QueuePrefix` | API | `cashier-service` | The start of every queue Cashier consumes from |
| `RabbitMq:Retry:MaxAttempts` | API | 4 | Attempts per message before a failure that may pass is moved to the dead-letter queue, between 1 and 10 |
| `RabbitMq:Retry:InitialDelay` | API | 200 ms | Wait before the first retry, doubled for each further one. Between 0 and 1 second. |
| `RabbitMq:ExchangeName` | worker | `cashier` | The exchange the outbox relay publishes to |
| `EventStore:OutboxRelay:Stream` | worker | `$ce-order` | The stream the outbox relay reads |
| `EventStore:OutboxRelay:GroupName` | worker | `cashier-outbox-relay` | The relay's subscription group, the name under which KurrentDB remembers how far the relay got |
| `EventStore:OutboxRelay:InitialRetryDelay` | worker | 1 second | Wait after a failed publish, doubled each time |
| `EventStore:OutboxRelay:MaxRetryDelay` | worker | 30 seconds | The longest wait between publish attempts, at most 30 seconds |
| `EventStore:OutboxRelay:MaxRetryCount` | worker | 60 | Retries of one event before the relay parks it, between 1 and 100. With 60, an event gets 61 deliveries. Applied only when the relay creates its group. |
| `EventStore:Resubscribe:InitialDelay` | worker | 1 second | Wait before the projection subscribes again after a failure, doubled each time |
| `EventStore:Resubscribe:MaxDelay` | worker | 30 seconds | The longest wait before resubscribing. At least `InitialDelay`, at most 5 minutes. |

A message Cashier cannot handle goes to a dead-letter queue.
[Dead-lettered messages](/operations/dead-letters) shows what to do with it. An event the relay cannot publish is
**parked**, set aside in KurrentDB, and [Parked events](/operations/parked-events) covers that case.

Both projects stop at startup if a setting they check is missing or out of range. `ReadModels:KeyPrefix` may hold only
lowercase letters, digits and `-`. [Configuration](/reference/configuration) covers the settings of every service.

## Redis keys

[Redis](https://redis.io/docs/latest/) is an in-memory data store. Cashier keeps the screens' data there, in two hashes.
A hash is one Redis key that holds many named fields.

| Key | Written by | Fields |
|---|---|---|
| `cashier:order` | `cashier-worker`, the order projection | One field per placed order id, holding the order view as JSON, plus `$checkpoint`, the position of the last event applied |
| `cashier:product` | Cashier API, the product consumer | One field per product id, holding the product as JSON with Admin's revision. Deleted products stay as tombstones. No checkpoint. |

## Order status

| From | Action | Event | To |
|---|---|---|---|
| | Create the cart | `OrderCreated` | New |
| New | Add or remove an item | `OrderItemAdded`, `OrderItemRemoved` | New |
| New | Place | `OrderPlaced` | Placed |
| New | Cancel | `OrderAbandoned` | Abandoned, final |
| Placed | Barista starts | `OrderPreparationStarted` | Preparing |
| Placed or Preparing | Barista completes | `OrderCompleted` | Completed |
| Completed, and Paid | Hand over | `OrderHandedOver` | HandedOver |
| Placed, Preparing or Completed | Cancel | `OrderCanceled` | Canceled, final |
| Completed or HandedOver | Remake | `OrderRemakeRequested` | Placed, with the next remake number |

Requests that change nothing:

- Cancel on an order that is already Abandoned or Canceled. A Canceled order that still owes a refund tries the refund
  again.
- Pay on an order that is already Paid and not canceled. The answer is `Paid` at the version you sent.
- Refund on a Canceled order that owes nothing. The answer has the version you sent.
- Hand over on an order that is already HandedOver.
- Barista's progress for a step the order already reached or passed, for an earlier preparation, or for a Canceled
  order.

The order view only knows Placed, Preparing, Completed, HandedOver and Canceled, because carts never reach it.

## Payment status

| From | Action | Event | To |
|---|---|---|---|
| Unpaid or Declined, order Placed, Preparing or Completed | Pay | `OrderChargeRequested` | Unchanged, the charge is unresolved |
| Unresolved charge | Gateway approves | `OrderPaid` | Paid |
| Unresolved charge | Gateway declines | `OrderPaymentDeclined` | Declined |
| Paid or RefundFailed, order Canceled | Gateway refunds | `OrderRefunded` | Refunded |
| Paid or RefundFailed, order Canceled | Gateway refuses the refund | `OrderRefundFailed` | RefundFailed |

An order owes a refund when it is Canceled and its payment is Paid or RefundFailed.

## Idempotency keys

Cashier sends an idempotency key with every gateway call. A gateway that receives the same request with the same
key again returns its first answer and moves no more money. [Payment](/services/cashier/payment) explains why.

| Gateway call | Key |
|---|---|
| Charge | `{orderId}-{attempt}`, with the order id as 32 hex digits without dashes |
| Refund | `{orderId}-refund-{attempt}` |

## Learn more

- IETF, [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- MDN, [HTTP response status codes](https://developer.mozilla.org/docs/Web/HTTP/Status)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
