# Admin

::: tip In short
Admin keeps the café's menu. You create, edit and delete products on the Admin page. Admin stores each change as an
event, a worker turns those events into the product list you see, and the same worker sends every change to Cashier so
the counter can sell the product.
:::

## What Admin owns

Think of the manager who writes the menu board. Admin is that manager. It owns every product's name, description and
price, and nobody else changes them. The cashier works from a copy of the menu and never writes on the board.

In NCafe terms:

- Each product is an **aggregate**, a small cluster of data that changes as one unit
  ([Martin Fowler](https://martinfowler.com/bliki/DDD_Aggregate.html)). The class is `Product`.
- Admin never overwrites a product. It adds **events** such as `ProductCreated` to the product's **stream**, the list of
  events that belongs to that one product. Streams live in [KurrentDB](https://www.kurrent.io/), the event store. This
  is [event sourcing](/concepts/event-sourcing).
- A product's stream is called `product-{id}`, where the id is written as 32 hex digits without hyphens.

Admin sends messages but never receives any. The Admin API does not even connect to RabbitMQ. Only its worker does,
to publish.

## The projects

| Project | What it does |
|---|---|
| [`NCafe.Admin.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain) | The rules. The `Product` aggregate, its three events, the create, change and delete commands, the product list query, the read model and the outbox mapper. |
| [`NCafe.Admin.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Api) | The HTTP API. Four endpoints under `/products`, each handing the request to a handler through [MediatR](https://github.com/jbogard/MediatR), a library that routes a request object to the one class that handles it. |
| [`NCafe.Admin.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Worker) | The background program, `admin-worker`. It builds the product list in Redis and publishes product messages to RabbitMQ. |
| `NCafe.Admin.Domain.Tests`, `NCafe.Admin.Api.Tests`, `NCafe.Admin.Worker.Tests` | The tests, described at the end of this page. |

<div class="deeper">

**Go deeper:** [Clean Architecture](/concepts/clean-architecture) explains why the rules live in their own project.
[Workers](/services/workers) explains why the worker is a separate program.

</div>

## The Admin page

The Admin page lists the products in a table with **Name**, **Description** and **Price**.

- **New product** opens the **Create product** dialog. Its button is also called **Create product**.
- The pencil icon (**Edit**) opens **Edit product**. Its **Save changes** button stays disabled until you change a field.
- The bin icon (**Delete**) asks "Delete Latte?" (with the product's name) and offers **Cancel** and **Delete**.

## Create a product

The page sends `POST /admin/products` through the [gateway](/services/gateway), which forwards it to the Admin API as
`POST /products`.

```json
{ "name": "Flat white", "description": "Velvet milk", "price": 4.2 }
```

1. The API hands the body to `CreateProductHandler`.
2. The handler builds a new `Product` with a fresh id. The constructor checks the rules below and raises
   `ProductCreated`.
3. The handler saves the product. KurrentDB creates the stream `product-{id}` with one event in it.
4. The API answers `201 Created`, the [HTTP status code](/concepts/http-apis) for "a new thing was made". The body is
   empty, so the page does not learn the new id from this answer.

| Field | Rule | Answer when it breaks the rule |
|---|---|---|
| `name` | Must not be empty or only spaces | 400, "The product name must not be null or empty." |
| `name` | At most 100 characters, the same limit as the Admin form | 400, "The product name must be at most 100 characters." |
| `price` | Must be greater than zero | 400, "The price '0' must be greater than zero." (with the price sent) |
| `description` | Optional. At most 200 characters. A missing description is stored as empty text. | 400, "The product description must be at most 200 characters." |

The same rules apply to an edit. The code is `Validate` in
[`Product.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Entities/Product.cs).

::: details Deeper: why the new product appears a moment later
The API answers as soon as the event is stored. The list on the page comes from Redis, which `admin-worker` fills a
moment later. So after a create, the page reloads the list up to five times, 600 ms apart, until a product with that
name and a new id shows up. After an edit, it waits the same way until the product's version reaches the one the API
returned. The code is `waitForProducts` in
[`products.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/admin/products.ts).
:::

Admin does not check that a name is unique: two products can both be called `Latte`.
[Eventual consistency](/concepts/consistency) explains why a rule across many aggregates is hard, and the usual ways
to enforce one.

## Versions: proof that you saw the latest

Two people could open the same product at once. If both save, the second save would silently undo the first. NCafe
stops that with a **version**.

A product's version is the number of the last event in its stream. The first event is number 0, so a new product has
version 0, an edited one version 1, and so on. `GET /admin/products` returns the version with each product. Edit and
delete send it back to say "I am changing the product as it was at this version".

Admin loads the product and compares. If the stream has moved on, someone else changed the product in between, and
Admin answers `409 Conflict` with the problem type `/problems/version-conflict`. The problem type is a short label in
the error body that names the kind of error. The page then shows "Latte was changed elsewhere" with "Reloading the
menu." and loads the list again. Nothing is saved. This approach is called
[optimistic concurrency](https://en.wikipedia.org/wiki/Optimistic_concurrency_control).

<div class="deeper">

**Go deeper:** [Versions and conflicts](/concepts/concurrency) explains the version check for every service.

</div>

## Edit a product

The page sends `PUT /admin/products/{id}` with the whole product and the version it showed:

```json
{ "name": "Flat white", "description": "Velvet milk", "price": 4.2, "version": 3 }
```

1. `ChangeProductHandler` loads the product at version 3. A different version is a 409. An unknown id is a 404.
2. `Product.Change` checks that the product is not deleted, checks the rules, and raises `ProductChanged`.
3. The handler saves, and the API answers `200 OK` with the new version, `{"version":4}`.

`ProductChanged` always carries the whole product, not only the fields you changed. One event then describes the
product completely, and Cashier can apply it without knowing what came before.

An edit that changes nothing still stores a `ProductChanged`. The comment in `Product.cs` gives two reasons. The page
disables **Save changes** until a field changes, and an identical state is harmless to Cashier.

The `version` field is required. A body without it gets a `400 Bad Request` instead of being treated as version 0.

## Delete a product

The page sends `DELETE /admin/products/{id}?version=4`. Here the version travels in the address, because a delete has
no body. Without it, the API answers 400.

1. `DeleteProductHandler` loads the product at that version.
2. `Product.Delete` raises `ProductDeleted`.
3. The handler saves, and the API answers `204 No Content`.

A delete is final. After `ProductDeleted`, the product refuses every further change, and an edit or a second delete
answers `404 Not Found` with "Product with id '...' was not found." There is no restore.

This matters to Cashier. `ProductDeleted` is always the last event of a product's stream, so it always has the highest
version. Cashier keeps a **tombstone**, a marker that says "this product was deleted at version N", and ignores any
older create or edit that arrives late. A restore would break that rule.

::: details Deeper: a delete that the screen did not see
Say your screen still shows a product at version 0, but someone else deleted it, so its stream is now at version 1.
If you edit it, Admin compares versions first and answers 409, not 404. The version check runs before any rule about
the product. Your page reloads the menu, and the product is gone from it. `ChangeProductTests` in the API tests pins
this case.
:::

<div class="deeper">

**Go deeper:** [Product catalog](/services/cashier/catalog) shows how Cashier uses each message's version and keeps
tombstones.

</div>

## The list you see: `admin:product`

Admin does not build the product list from events on every request. `admin-worker` keeps a prepared copy in
[Redis](https://redis.io/), a fast in-memory database. This copy is called a **read model**, and the code that keeps
it up to date is a **projection**. Splitting the write side from the read side this way is [CQRS](/concepts/cqrs).

The worker follows `$ce-product`, a stream that KurrentDB fills with every event from every `product-...` stream.
`ProductProjectionService` says what each event does to the list:

| Event | Change to the read model |
|---|---|
| `ProductCreated` | Adds the product with its name, description and price |
| `ProductChanged` | Overwrites name, description and price |
| `ProductDeleted` | Sets `isDeleted` to true. The row stays. |

The list lives in one [Redis hash](https://redis.io/docs/latest/develop/data-types/hashes/), a key that holds many
named fields. The key is `admin:product`. Each field is a product id holding the product as JSON, and one extra field,
`$checkpoint`, records how far the worker has read. The projection also stores each product's `version`, the number of
the last event it applied.

`GET /admin/products` reads that hash and leaves out every product with `isDeleted` set. The API and the worker both
use the key prefix `admin`, set by `ReadModels:KeyPrefix` in their `appsettings.json` files.

<div class="deeper">

**Go deeper:** [Projections and read models](/concepts/projections) explains checkpoints and what happens when Redis
loses data. The source is
[`ProductProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/Projections/ProductProjectionService.cs).

</div>

## Telling Cashier: three messages

Cashier needs the menu to sell products, but it may not read Admin's streams or Redis keys. So Admin sends every change
as a message through [RabbitMQ](/concepts/messaging), the message broker.

The Admin API never publishes. `admin-worker` runs an **outbox relay** that reads the stored events and publishes a
message for each one. If RabbitMQ is down, the events wait safely in KurrentDB and go out later. This is the
[outbox pattern](/concepts/outbox).

```mermaid
flowchart TB
  P["Admin page"] -- "POST, PUT, DELETE" --> A["Admin API"]
  A -- "store events" --> K[("KurrentDB<br/>product streams")]
  K --> W["admin-worker"]
  W -- "projection" --> R[("Redis<br/>admin:product")]
  R -- "GET /admin/products" --> P
  W -- "outbox relay" --> MQ[["RabbitMQ<br/>admin exchange"]]
  MQ --> C["Cashier"]
  C --> CP[("Redis<br/>cashier:product")]
```

The relay asks `AdminOutboxMapper` what each event means for the outside world:

```csharp
// src/Admin/NCafe.Admin.Domain/Messages/AdminOutboxMapper.cs
public OutboxMapping Map(Event @event) => @event switch
{
    ProductCreated created => new OutboxMapping.Publish(
        new ProductCreatedMessage(created.Id, created.Name, created.Description, created.Price, created.Version)),
    ProductChanged changed => new OutboxMapping.Publish(
        new ProductChangedMessage(changed.Id, changed.Name, changed.Description, changed.Price, changed.Version)),
    ProductDeleted deleted => new OutboxMapping.Publish(new ProductDeletedMessage(deleted.Id, deleted.Version)),
    _ => new OutboxMapping.Ignore(),
};
```

| Message | Fields | Routing key |
|---|---|---|
| `ProductCreatedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `product_created_message` |
| `ProductChangedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `product_changed_message` |
| `ProductDeletedMessage` | `Id`, `Version` | `product_deleted_message` |

All three go to the `admin` **exchange**, the named entry point in RabbitMQ that publishers send to. The worker's
`appsettings.json` sets it with `RabbitMq:ExchangeName`. The **routing key** is a label on each message, and RabbitMQ
copies the message into every queue bound to the exchange with that key. Cashier binds one queue per key.

`Version` is the event's number in the product's stream. Cashier uses it to put a product's messages in order, because
the three messages travel on three separate queues and can arrive in any order.

::: details Deeper: why admin-worker waits for Cashier under Aspire
The relay publishes with mandatory routing. RabbitMQ returns a message that no queue is bound to, the publish counts
as failed, and the relay retries later. Cashier's API declares and binds the product queues when it starts. So the
Aspire host starts `admin-worker` only after `cashier-api` is up, in
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs).
:::

<div class="deeper">

**Go deeper:** [Product catalog](/services/cashier/catalog) follows these messages into Cashier.
[Messages between services](/reference/messages) lists every message in NCafe.

</div>

## Tests

| Project | What it checks |
|---|---|
| [`NCafe.Admin.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain.Tests) | The `Product` rules, including that nothing can follow a delete. The handlers load at the version the command carries. The mapper turns each event into the right message after a JSON round trip, at the event's version. The query hides deleted products. |
| [`NCafe.Admin.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Api.Tests) | Each endpoint's status codes and error bodies, run in memory with a fake repository. The API sends no [CORS](https://developer.mozilla.org/en-US/docs/Web/HTTP/CORS) headers, the browser permission headers that only the gateway sends. It uses the same key prefix as its worker and has no RabbitMQ connection. `Contracts/CashierContractTests.cs` checks Admin's real publish against Cashier's expectations in `contracts/pacts/Cashier-Admin.json`. |
| [`NCafe.Admin.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Worker.Tests) | The worker runs the product projection and the relay, on `$ce-product` and the `admin` exchange. The projection handlers set the right fields. |

None of these tests needs a running KurrentDB, RabbitMQ or Redis.

<div class="deeper">

**Go deeper:** [Contract testing](/concepts/contract-testing) explains the pact file.
[Admin API and events](/reference/admin) lists every endpoint, event, message and setting.

</div>

## Learn more

- Martin Fowler, [DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html)
- Microsoft, [Event Sourcing pattern](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
- Wikipedia, [Tombstone (data store)](https://en.wikipedia.org/wiki/Tombstone_(data_store))
