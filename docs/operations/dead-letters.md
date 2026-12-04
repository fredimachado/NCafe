# Dead-lettered messages

::: tip In short
When a service cannot handle a message from RabbitMQ, it does not throw the message away. It moves it to a
dead-letter queue, where you can look at it and send it back later. This page explains which failures end up there,
how to find and read a dead-lettered message, how to move it back, and what each one means for the café.
:::

## What a dead-letter queue is

Imagine a ticket the barista cannot read. Throwing it in the bin loses a customer's order. Leaving it at the top of the
pile blocks every ticket behind it. So the barista pins it on a separate board, makes the other drinks, and the manager
sorts it out later. That separate board is a dead-letter queue.

In RabbitMQ, a **queue** is a line of messages waiting for a program to take them. The program takes one, handles it,
and sends an **acknowledgement** that tells RabbitMQ it can delete the message. A
[dead-letter queue](https://en.wikipedia.org/wiki/Dead_letter_queue) is a second queue where RabbitMQ moves a message
that the program gave up on. Nothing reads it automatically. It waits there until a person decides what to do.

Every queue NCafe reads has its own dead-letter queue. [Messaging with RabbitMQ](/concepts/messaging) explains queues
and acknowledgements in more detail.

## Which failures go there

The code that receives messages is the same in every service:
[RabbitMqConsumerService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
It sorts each failure into one of two kinds.

- **Permanent.** Trying again cannot help. The message body cannot be read as the expected message, or the handler
  throws one of NCafe's business errors (`DomainException`), an `ArgumentException` or a `JsonException`. The consumer
  moves the message to the dead-letter queue at once.
- **Transient.** The failure might pass, for example a database that is away for a moment, or another change that
  landed on the same order first. Every other error counts as transient. The consumer tries again, up to its
  **retry budget**, and only then moves the message to the dead-letter queue.

```mermaid
flowchart LR
  M[Message arrives] --> R{Body readable?}
  R -- no --> DL[(Dead-letter queue)]
  R -- yes --> H[Run the handler]
  H -- works --> A[Acknowledge]
  H -- permanent error --> DL
  H -- transient error --> T{Tries left?}
  T -- "yes, wait" --> H
  T -- no --> DL
```

The retry budget is four tries in total. Between tries the consumer waits 200, then 400, then 800 milliseconds, so the
waiting adds up to 1.4 seconds, plus the time each try takes. The budget is short on purpose. While a message is being
retried, the next message in the same queue waits behind it.

These are the cases you are most likely to meet in NCafe:

| Queue owner | Dead-lettered at once | Dead-lettered after the retry budget |
|---|---|---|
| Cashier, product messages | A product with an empty id or name, a price of zero or less, or a negative version. A message without `Version`. | Redis is down, Redis did not write the change to disk within 2 seconds, or Redis runs without its append-only file. |
| Cashier, progress messages | An order Cashier does not know, an order that was never placed, a remake number higher than the order's, or a message without `Remake`. | KurrentDB is down. |
| Barista, order messages | A remake message without `Remake`, or a cancel without an id or a time. | KurrentDB is down, or Redis is down so the live push to screens fails. |

The log says why. The consumer writes one of these errors, with the message's id:

- `Dead-lettering message {MessageId} because the body could not be deserialized as {MessageType}.`
- `Dead-lettering message {MessageId} after {Attempt} attempt(s).`

::: details Deeper: when RabbitMQ dead-letters a message by itself
NCafe's queues are [quorum queues](https://www.rabbitmq.com/docs/quorum-queues), a RabbitMQ queue type that keeps
copies of every message safe on disk. A quorum queue counts how often it delivered a message that was never
acknowledged, for example because the program crashed while handling it. In RabbitMQ 4, the default limit is 20
deliveries. After that, RabbitMQ moves the message to the dead-letter queue itself, so one message that crashes a
program every time cannot keep it down forever. This happens without any NCafe log line.

You can tell the two kinds apart. RabbitMQ adds an `x-death` header to every dead-lettered message. Its `reason` is
`rejected` when NCafe gave up on the message, and `delivery_limit` when RabbitMQ did.
:::

::: details Deeper: how the queues are set up
Each API declares its queues when it starts, before it answers its health check. The main queue gets these arguments:

- `x-queue-type: quorum`
- `x-dead-letter-exchange` set to the empty string, RabbitMQ's default exchange, which delivers straight to the queue
  named by the routing key
- `x-dead-letter-routing-key` set to the dead-letter queue's name
- `x-dead-letter-strategy: at-least-once`, so RabbitMQ does not lose the message on its way to the dead-letter queue
- `x-overflow: reject-publish`, because with any other setting RabbitMQ quietly falls back to at-most-once
  dead-lettering

RabbitMQ does not let a program change the arguments of a queue that already exists. If they differ, the API stops at
startup with a `PRECONDITION_FAILED` error. To change them, use a new queue name or delete the old queue first.
[RabbitMQ: dead letter exchanges](https://www.rabbitmq.com/docs/dlx) has the details.
:::

## Queue names

Every queue name follows one pattern:

```text
{QueuePrefix}.{exchange}.{routing key}
```

- `QueuePrefix` is the `RabbitMq:QueuePrefix` setting of the receiving API: `cashier-service` or `barista-service`.
- `exchange` is the sending service's exchange: `admin`, `cashier` or `barista`.
- `routing key` is the message's type name in snake_case, for example `order_placed_message` for `OrderPlacedMessage`.

The dead-letter queue has the same name with `.dead-letter` at the end. NCafe has eight queues, so it has eight
dead-letter queues:

| Queue | Read by |
|---|---|
| `cashier-service.admin.product_created_message` | Cashier API |
| `cashier-service.admin.product_changed_message` | Cashier API |
| `cashier-service.admin.product_deleted_message` | Cashier API |
| `cashier-service.barista.order_preparation_started_message` | Cashier API |
| `cashier-service.barista.order_prepared_message` | Cashier API |
| `barista-service.cashier.order_placed_message` | Both Barista copies |
| `barista-service.cashier.order_canceled_message` | Both Barista copies |
| `barista-service.cashier.order_remake_requested_message` | Both Barista copies |

## Look inside a dead-letter queue

RabbitMQ has a web page for this, the [management UI](https://www.rabbitmq.com/docs/management).

1. Open the management UI.
   - With Docker Compose, open http://localhost:15672. The login is `myuser` with password `mypassword`, from
     `infrastructure-compose.yaml`.
   - Under [Aspire](/run/aspire), open the RabbitMQ management endpoint from the dashboard. Aspire generates the
     login. The user name and password are in the address in `ConnectionStrings__rabbitmq`, which the dashboard lists
     with the environment variables of `cashier-api`.
2. Go to **Queues and Streams** and type `dead-letter` in the filter. The **Ready** column shows how many messages each
   dead-letter queue holds.
3. Open a queue that has messages. Under **Get messages**, set **Ack Mode** to **Nack message requeue true**, then click
   **Get Message(s)**. With that mode RabbitMQ shows the message and leaves it in the queue.

Each message shows its body as JSON and these properties:

- `message_id` is the id of the stored event in KurrentDB, the event store, that the message came from.
- `correlation_id` is the id of the order or the product.
- `x-death` says when and why the message was dead-lettered.

Search the logs for the `message_id` to find the error. Under Aspire, the structured logs on the dashboard carry
`MessageId` on every line the consumer wrote for that message.

## What a dead-lettered message means for the café

A message in a dead-letter queue is a piece of news that one service never took in. Until you move it back, the two
services disagree.

| Message | Until it is moved back |
|---|---|
| `ProductCreatedMessage` | The product is missing from the Cashier menu, so nobody can order it. |
| `ProductChangedMessage` | The Cashier menu shows the product's older name, description or price. |
| `ProductDeletedMessage` | The product can still be ordered at the counter. |
| `OrderPlacedMessage` | The order never reaches the Barista page, unless Barista had already stored it before the failure. The customer waits. |
| `OrderCanceledMessage` | The ticket stays on the Barista page, so a barista may make a drink nobody wants. Cashier has already canceled the order and asked for the refund of a paid one. |
| `OrderRemakeRequestedMessage` | The remake never reaches the Barista page. Cashier shows the order as Placed with a **Remake** badge, and it never returns to Pickup. |
| `OrderPreparationStartedMessage` | Cashier shows the order as Placed instead of Preparing. Nothing else is affected. |
| `OrderPreparedMessage` | Cashier never marks the order Completed, so it never appears on Pickup and cannot be handed over. |

A product message that failed its durability check may already be visible in the menu, because Redis applied the write
before the check failed. Moving it back is still right. Cashier keeps the highest revision of each product, so an old
or repeated message changes nothing.

## Move messages back

First fix the cause. A message that failed because it is invalid, such as a remake number Cashier never issued, fails
again the moment it comes back. A message that failed because Redis or KurrentDB was down can go back as soon as the
store is up.

The order of the moves does not matter, because every NCafe handler accepts messages in any order and more than once.
The menu keeps each product's highest revision. Cashier never moves an order backwards. Barista handles a cancel that
arrives before its order.

### With the shovel plugin

A **shovel** is a RabbitMQ plugin that moves messages from one queue to another. Enable it once, then create one shovel
per dead-letter queue. These commands move Cashier's three product queues back with Docker Compose. Run them from the
repository's root folder in Bash.

```sh
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-created '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_created_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_created_message","src-delete-after":"queue-length"}'
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-changed '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_changed_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_changed_message","src-delete-after":"queue-length"}'
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-deleted '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_deleted_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_deleted_message","src-delete-after":"queue-length"}'
```

For any other queue, use the same command with the queue's name from the table above in place of `<queue>`. Give each
shovel a name, such as `move-order-placed`:

```sh
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-order-placed '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"<queue>.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"<queue>","src-delete-after":"queue-length"}'
```

Under Aspire, RabbitMQ runs in a container that Aspire names. Find its name, then replace
`docker compose -f infrastructure-compose.yaml exec rabbitmq` with `docker exec <container>` in the commands above:

```sh
docker ps --filter name=rabbitmq
```

Each shovel counts the messages in the dead-letter queue when it starts, moves that many, and then deletes itself. So
you can run the same command again later. The moved messages keep their properties, `message_id` included.

### With the management UI

Once `rabbitmq_shovel_management` is enabled, each queue's page in the management UI has a **Move messages** section.
Open the dead-letter queue, type the main queue's name as the destination, and click **Move messages**. It does the same
as the commands above.

<div class="deeper">

**Go deeper:** [What happens when a part fails](/operations/failures) shows which outages fill which dead-letter queue.
[Parked events](/operations/parked-events) covers the other place NCafe puts things aside, on the sending side.
[Duplicates and idempotency](/concepts/idempotency) explains why moving a message back twice is harmless.

</div>

## Learn more

- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
- RabbitMQ, [Quorum queues: poison message handling](https://www.rabbitmq.com/docs/quorum-queues#poison-message-handling)
- RabbitMQ, [Dynamic shovels](https://www.rabbitmq.com/docs/shovel-dynamic)
- Enterprise Integration Patterns, [Dead Letter Channel](https://www.enterpriseintegrationpatterns.com/patterns/messaging/DeadLetterChannel.html)
