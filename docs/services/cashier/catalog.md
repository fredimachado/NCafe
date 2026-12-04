# Product catalog

::: tip In short
Cashier keeps its own copy of Admin's menu in Redis, built only from the messages Admin sends. Those messages can
arrive late, twice or in the wrong order. This page explains the two rules that keep the copy right anyway, and why a
line already on an order keeps the price it was added at.
:::

## Why Cashier keeps a copy

In a café, the office decides the menu and the till prints its own price list. When the office changes a price, it
sends the till an update. The till never walks into the office to read the master list.

NCafe works the same way. Admin owns the products. Cashier needs them to build carts, but NCafe's
[integration rule](/concepts/microservices) says a service never reads another service's data. So Admin publishes a
message for every change, and Cashier keeps what it needs from those messages in Redis, under the key
`cashier:product`.

`cashier:product` is a Redis [hash](https://redis.io/docs/latest/develop/data-types/hashes/), a key that holds many
fields. Cashier stores one field per product id. The value is the product as JSON, with Admin's revision of it:

```json
{
  "name": "Latte",
  "description": "Double shot",
  "price": 4,
  "isDeleted": false,
  "version": 1,
  "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301"
}
```

`GET /products` on the Cashier API returns every entry that is not deleted. The Cashier page shows that list as its
menu.

## Three messages, three queues

Admin's worker publishes three kinds of message to the `admin` **exchange**, the named entry point in
[RabbitMQ](/concepts/messaging) that publishers send to:

| Message | Sent when | Carries |
|---|---|---|
| `ProductCreatedMessage` | A product is created | `Id`, `Name`, `Description`, `Price`, `Version` |
| `ProductChangedMessage` | A product is edited | `Id`, `Name`, `Description`, `Price`, `Version` |
| `ProductDeletedMessage` | A product is deleted | `Id`, `Version` |

Cashier listens on a separate queue for each kind:

```mermaid
flowchart LR
  AW["admin-worker"] --> X{{"admin exchange"}}
  X --> Q1["cashier-service.admin.product_created_message"]
  X --> Q2["cashier-service.admin.product_changed_message"]
  X --> Q3["cashier-service.admin.product_deleted_message"]
  Q1 & Q2 & Q3 --> C["Cashier API"]
  C --> R[("cashier:product")]
```

Three queues means three lines of messages that do not wait for each other. An edit can reach Cashier before the
create it follows. RabbitMQ also delivers each message at least once, so the same message can arrive twice. Cashier
has to end with the right menu whatever the order and however many copies arrive.

## Highest revision wins

Every product message carries `Version`, Admin's revision of that product. Admin's create is revision 0, each edit adds
one, and the delete is the last revision. A create or an edit always carries the whole product, every field, even
those the edit left alone.

That lets Cashier use one simple rule, called `PutIfNewer`. Store the product from the message only if its `Version` is
higher than the one already stored. Otherwise keep the stored entry.

Here is a latte created at 3.50 and edited to 4.00, with the messages arriving badly:

| Arrives | Stored before | Result |
|---|---|---|
| `ProductChangedMessage`, version 1, price 4.00 | nothing | Stores version 1, price 4.00 |
| `ProductCreatedMessage`, version 0, price 3.50 | version 1 | Keeps version 1. The create is older. |
| `ProductChangedMessage`, version 1, price 4.00, again | version 1 | Keeps version 1. Same revision. |

Any order of arrival ends at the highest revision, so the menu always settles on Admin's latest product. A message
that changes nothing is still acknowledged, which tells RabbitMQ the message is done, so RabbitMQ does not send it
again.

<div class="deeper">

**Go deeper:** [Duplicates and idempotency](/concepts/idempotency) explains why a handler that gives the same result
twice is safe to retry.

</div>

## Deletes leave a tombstone

When a product is deleted, Cashier does not remove its field. It writes a **tombstone**, an entry that says "deleted"
at the delete's revision:

```json
{
  "name": null,
  "description": null,
  "price": 0,
  "isDeleted": true,
  "version": 2,
  "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301"
}
```

Admin refuses any change after a delete, so the delete is always a product's last revision. A late create or edit has
a lower version and cannot bring the product back. `GET /products` hides tombstones, and adding a deleted product to a
cart fails with 404 and `Product '{id}' was not found.`

## Written to disk before the message is acknowledged

The catalog has no other source. If Redis lost a write after Cashier told RabbitMQ the message was handled, nothing
would ever send it again. So each write must be safely on disk first.

Redis can log every write to an [append-only file](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
on disk. NCafe runs Redis with `appendonly yes` and `appendfsync everysec`, in both the Aspire AppHost and Docker
Compose, so Redis flushes that file to disk once a second. After each catalog write, Cashier sends Redis the
[`WAITAOF`](https://redis.io/docs/latest/commands/waitaof/) command, which waits until the write is flushed. Only then
does the handler finish, and only then does the consumer acknowledge the message.

The cost is speed. Each product message waits for about one flush, so each queue handles about one product message per
second. Admin changes products rarely, so that is fine.

::: details Deeper: how the write and the check work
`IReadModelWriter<Product>.PutIfNewer` runs one [Lua script](https://redis.io/docs/latest/develop/programmability/eval-intro/)
in Redis, a small program that Redis runs as one uninterrupted step. The script reads the stored entry, compares its
`version` with the message's, and writes either the new entry or the stored one back unchanged. Writing the kept entry
back matters. `WAITAOF` only waits for writes sent on the same connection. If a stale message wrote nothing, its
`WAITAOF` could return while another instance's newer write was not yet on disk.

Then the writer sends `WAITAOF 1 0 2000`, which asks for one local flush and no replicas, and waits up to 2 seconds. If
Redis does not confirm the flush in time, or the connection changed between the write and the check, the writer
throws. The consumer treats that as a passing problem and tries the message again. The Cashier API also refuses to
start unless the Redis connection string names exactly one server.

Source: [`RedisReadModelWriter.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisReadModelWriter.cs),
[`RecordProductInCatalog.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RecordProductInCatalog.cs),
[`RemoveProductFromCatalog.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RemoveProductFromCatalog.cs).
:::

## Messages Cashier refuses

Cashier checks each create and edit before storing it. An empty id or name, a missing description, a price of zero or
less, or a negative version means the message is broken. Retrying would not fix it, so the consumer moves it straight to
the queue's **dead-letter queue**, a side queue for messages that could not be handled, for example
`cashier-service.admin.product_created_message.dead-letter`.

A message without `Version` fails earlier, when Cashier reads the JSON. Without that check, a missing version would read
as 0 and be treated as Admin's first revision.

A Redis error or a flush that times out is different. That is a passing problem, so the consumer retries the message,
up to 4 attempts in total, before it dead-letters it.

<div class="deeper">

**Go deeper:** [Dead-lettered messages](/operations/dead-letters) shows how to inspect and replay them.

</div>

## A line on an order keeps its first price

When the cashier taps a product, Cashier copies the product's name and price from the catalog into the order, as part
of the `OrderItemAdded` event. From then on the order uses its own copy.

Say Sam's cart has one latte at 3.50, and Admin changes the latte to 4.00. Once Cashier applies that edit:

- If the cashier adds another latte to Sam's cart, the line becomes two lattes at 3.50. A line keeps the name and price
  it was first added with.
- A new cart gets lattes at 4.00.
- If Admin deletes the latte, Sam's line stays, but no cart can add a latte any more.

When the order is placed, `OrderPlaced` stores a copy of every line, and Barista receives exactly those lines.

## If the catalog is lost

The catalog has no checkpoint, so Cashier cannot rebuild it by itself. If `cashier:product` is lost, follow
[Reset and rebuild data](/operations/reset).

<div class="deeper">

**Go deeper:** [Cashier](/services/cashier/) shows where the catalog fits.
[Admin](/services/admin) explains how products and their revisions are made.

</div>

## Learn more

- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
- Redis, [WAITAOF](https://redis.io/docs/latest/commands/waitaof/)
- Wikipedia, [Tombstone (data store)](https://en.wikipedia.org/wiki/Tombstone_(data_store))
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
