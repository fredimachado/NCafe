# Admin API and events

::: tip In short
This page lists everything Admin exposes and stores: its HTTP endpoints with example requests and answers, its error
texts, its events, the messages it sends, its settings, its Redis key and its product states. Use it to look things up.
The [Admin](/services/admin) page explains why each rule exists.
:::

## Addresses

Admin has two programs. The **Admin API** answers HTTP requests with JSON. The **Admin worker** has no endpoints of its
own beyond health checks. It fills the product list in [Redis](https://redis.io/), a fast in-memory database, and publishes Admin's
messages.

| Program | Run on its own | Docker Compose |
|---|---|---|
| Admin API | `http://localhost:5010` | `http://localhost:5010` |
| Admin worker | `http://localhost:5015` | no port published |

The web UI does not call the API directly. It goes through the [gateway](/services/gateway), the single entry point at
`http://localhost:5050`, which forwards every path that starts with `/admin` and removes that prefix. So
`GET /admin/products` on the gateway reaches `GET /products` on the Admin API. Under [Aspire](/run/aspire), the
dashboard shows each program's address.

In the Development environment, the API also serves Swagger, a page that lists the endpoints and lets you try them, at
`/swagger`.

## Endpoints

Every write that changes an existing product needs the `version` the screen last saw. JSON property names are
camelCase, which means they start with a small letter, as in `isDeleted`.

| Endpoint | Through the gateway | Body | Success |
|---|---|---|---|
| `GET /products` | `GET /admin/products` | none | 200, the products that are not deleted |
| `POST /products` | `POST /admin/products` | `name`, `description`, `price` | 201, `Location: /products`, empty body |
| `PUT /products/{id}` | `PUT /admin/products/{id}` | `name`, `description`, `price`, `version` | 200, `{ version }` |
| `DELETE /products/{id}?version={version}` | `DELETE /admin/products/{id}?version={version}` | none | 204, empty body |
| `GET /healthz` | `GET /admin/healthz` | none | 200, the text `OK` |

`GET /health` and `GET /alive` are health checks, small endpoints that say whether the process works. They exist only
in the Development environment. The worker has them too, and Aspire uses the worker's `/alive` to know when it is up.
The worker also answers `GET /healthz` with `OK` in every environment, for container health checks.

`POST /products` does not return the new product's id. The Admin page reloads the list to see it.

Source: [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api/Program.cs).

## Errors

Every error is a [problem details](https://www.rfc-editor.org/rfc/rfc9457) body, the standard JSON shape for HTTP
errors, with the content type `application/problem+json`. It has `type`, `title`, `status`, `detail` and a `traceId`.
The `traceId` identifies the request, so you can find its logs and its [trace](/concepts/observability).

| Status | When |
|---|---|
| 400 | A value is invalid, `version` is missing, or the JSON cannot be read |
| 404 | The product does not exist, or it was deleted |
| 409 with `type: /problems/version-conflict` | The product has moved past the `version` you sent. Reload and decide again. |
| 500 | Anything else, such as the event store or Redis being unreachable. No detail is given. |

A version conflict looks like this:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Product '3f2504e0-4f89-11d3-9a0c-0305e82c3301' was changed by someone else.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

The `detail` texts Admin writes itself:

| Status | `detail` | Raised by |
|---|---|---|
| 400 | `The product name must not be null or empty.` | create, edit. Also for a name of only spaces. |
| 400 | `The product name must be at most 100 characters.` | create, edit |
| 400 | `The price '{price}' must be greater than zero.` | create, edit |
| 400 | `The product description must be at most 200 characters.` | create, edit |
| 404 | `Product with id '{id}' was not found.` | edit, delete |
| 409 | `Product '{id}' was changed by someone else.` | edit, delete |

A missing description is allowed and stored as an empty text. The API checks the version before any other rule, so an
edit with an old version answers 409 even when the product was deleted meanwhile.

Source: [`Exceptions`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain/Exceptions),
[`Product.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Entities/Product.cs),
[`ProblemDetailsExceptionHandler.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs).

## Request and response examples

These examples follow one product from creation to deletion, so each `version` is the one the previous step produced.
The product id is `3f2504e0-4f89-11d3-9a0c-0305e82c3301`.

### Create a product

```http
POST /products
Content-Type: application/json

{ "name": "Latte", "description": "Espresso and steamed milk", "price": 3.5 }
```

```http
HTTP/1.1 201 Created
Location: /products
```

Admin stored `ProductCreated` as the product's first event, so the product is at version 0.

### List the products

```http
GET /products
```

```http
HTTP/1.1 200 OK

[
  {
    "name": "Latte",
    "description": "Espresso and steamed milk",
    "price": 3.5,
    "isDeleted": false,
    "version": 0,
    "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301"
  }
]
```

`version` is the product stream's version, ready to send back with the next write. `isDeleted` is always `false` here,
because the list leaves deleted products out. The order of the products is not fixed.

### Edit a product

An edit sends the whole product, not only the field that changed.

```http
PUT /products/3f2504e0-4f89-11d3-9a0c-0305e82c3301
Content-Type: application/json

{ "name": "Latte", "description": "Double shot", "price": 4, "version": 0 }
```

```http
HTTP/1.1 200 OK

{ "version": 1 }
```

An edit that changes nothing still stores a `ProductChanged` and answers the next version.

### Delete a product

```http
DELETE /products/3f2504e0-4f89-11d3-9a0c-0305e82c3301?version=1
```

```http
HTTP/1.1 204 No Content
```

A delete is final. A later edit or delete of this product answers 404, or 409 if it sends an older version.

## Events

An event is a record of something that happened to a product. Admin stores these events in
[KurrentDB](https://www.kurrent.io/), the event store that used to be called EventStoreDB. Each product has its own **stream**, an ordered list of events, named `product-{id}`, where the id is
written as 32 hex digits without dashes. The worker reads all products at once through the **category stream**
`$ce-product`, which KurrentDB builds from every stream whose name starts with `product-`. Every event also carries the
product `Id`.

| Event | Fields | Stored when |
|---|---|---|
| `ProductCreated` | `Name`, `Description`, `Price` | A product is created. Always the stream's first event, version 0. |
| `ProductChanged` | `Name`, `Description`, `Price`, the whole product after the edit | A product is edited |
| `ProductDeleted` | none | A product is deleted. Always the stream's last event. |

Source: [`Events`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain/Events).

## Messages

Admin consumes no messages. The Admin API does not connect to [RabbitMQ](https://www.rabbitmq.com/), the message broker
that carries messages between NCafe's services. The worker's [outbox relay](/concepts/outbox), the part that turns
stored events into messages, reads each stored event and publishes one message for it to the `admin` **exchange**,
the named entry point in RabbitMQ that publishers send to. The **routing key**, the label that decides which queues
get a copy, is the message name in snake_case, lowercase words joined by underscores.

| Message | Fields | From event | Routing key | Cashier's queue |
|---|---|---|---|---|
| `ProductCreatedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `ProductCreated` | `product_created_message` | `cashier-service.admin.product_created_message` |
| `ProductChangedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `ProductChanged` | `product_changed_message` | `cashier-service.admin.product_changed_message` |
| `ProductDeletedMessage` | `Id`, `Version` | `ProductDeleted` | `product_deleted_message` | `cashier-service.admin.product_deleted_message` |

`Version` is the event's version in the product's stream. Cashier uses it to ignore a message older than the one it
already applied. Message bodies use PascalCase property names, which start with a capital letter, as in the C# record:

```json
{ "Id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Name": "Latte", "Description": "Double shot", "Price": 4, "Version": 1 }
```

Each message also carries the stored event's id as its message id and the product id as its
[correlation id](/reference/glossary#correlation-id), a label that ties related messages together. The relay publishes
with mandatory routing, so a message that no queue is bound to counts as a failed publish and is tried again.
[Messages between services](/reference/messages) has every message in NCafe.

Source: [`Messages`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain/Messages),
[`Cashier-Admin.json`](https://github.com/fredimachado/NCafe/blob/main/contracts/pacts/Cashier-Admin.json).

## Settings

These are the values in each project's `appsettings.json`, or the built-in default where the file sets none. Under
Aspire, the connection strings come from the AppHost instead.

| Setting | Project | Value | What it does |
|---|---|---|---|
| `ConnectionStrings:EventStore` | API, worker | `esdb://localhost:2113?tls=false` | Where KurrentDB is. The name says EventStore because KurrentDB used to be called EventStoreDB. |
| `ConnectionStrings:Redis` | API, worker | `localhost:6379` | Where Redis is |
| `ConnectionStrings:RabbitMq` | worker | `amqp://myuser:mypassword@localhost:5672` | Where RabbitMQ is. The API has no such setting. |
| `ReadModels:KeyPrefix` | API, worker | `admin` | The start of every Redis key. Lowercase letters, digits and `-` only. The API and the worker must use the same value. |
| `RabbitMq:ExchangeName` | worker | `admin` | The exchange the outbox relay publishes to |
| `EventStore:OutboxRelay:Stream` | worker | `$ce-product` | The stream the outbox relay reads |
| `EventStore:OutboxRelay:GroupName` | worker | `admin-outbox-relay` | The relay's subscription group, the name under which KurrentDB remembers how far the relay got |
| `EventStore:OutboxRelay:InitialRetryDelay` | worker | 1 second | Wait after a failed publish, doubled each time |
| `EventStore:OutboxRelay:MaxRetryDelay` | worker | 30 seconds | The longest wait between publish attempts, at most 30 seconds |
| `EventStore:OutboxRelay:MaxRetryCount` | worker | 60 | Retries of one event before the relay parks it, between 1 and 100. With 60, an event gets 61 deliveries. Applied only when the relay creates its group. |
| `EventStore:Resubscribe:InitialDelay` | worker | 1 second | Wait before the projection subscribes again after a failure, doubled each time |
| `EventStore:Resubscribe:MaxDelay` | worker | 30 seconds | The longest wait before resubscribing. At least `InitialDelay`, at most 5 minutes. |

A program stops at startup if a setting it validates is missing or out of range. A parked event waits in KurrentDB
until someone replays it, as [Parked events](/operations/parked-events) explains. [Configuration](/reference/configuration)
covers the settings of every service.

## Redis key

Admin keeps the product list in one Redis **hash**, a single key that holds many named fields.

| Key | Written by | Fields |
|---|---|---|
| `admin:product` | `admin-worker`, the product [projection](/concepts/projections) | One field per product id, holding the product as JSON, plus `$checkpoint`, the position of the last event applied |

A deleted product stays in the hash with `isDeleted` set to `true`. `GET /products` leaves it out. Only the worker
writes this key. The API only reads it.

Source: [`ProductProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/Projections/ProductProjectionService.cs).

## Product states

| From | Action | Event | To |
|---|---|---|---|
| | Create | `ProductCreated` | Active |
| Active | Edit | `ProductChanged` | Active |
| Active | Delete | `ProductDeleted` | Deleted, final |
| Deleted | Edit or delete | none, 404 | Deleted |

There is no restore. A delete is always the product's last event, which lets Cashier keep a deleted product as a
marker that no older create or edit can overwrite.

## Learn more

- IETF, [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- MDN, [HTTP response status codes](https://developer.mozilla.org/docs/Web/HTTP/Status)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
- RabbitMQ, [Topics tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet)
