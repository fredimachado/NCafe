# Queues and logs

::: tip In short
RabbitMQ's queues forget a message once a consumer has handled it. Log brokers such as Kafka keep every message for a
set time, and each reader keeps its own place, so a new reader can start from the beginning. This page compares the
two, shows what replay would change in NCafe and what it costs, and explains change data capture, another way to build
an outbox relay.
:::

## The ticket rail and the order book

A café has two ways to pass orders around. The first is the ticket rail. The cashier clips a ticket, a barista takes
it, makes the drink and throws the ticket away. Once it is in the bin, nobody can read it again.

The second is the order book. The cashier writes every order on the next line and never tears out a page. Each reader
keeps their own bookmark: the barista's is on line 41, the accountant's on line 12. A new employee can start from page
one. A [message queue](https://en.wikipedia.org/wiki/Message_queue) works like the rail, and a log like the book.

## Queues: gone once handled

NCafe uses RabbitMQ queues, which [Messaging with RabbitMQ](/concepts/messaging) explains. When a consumer
acknowledges a message, RabbitMQ deletes it, so a queue holds only the work still to do. That makes queues good at
handing out work:

- RabbitMQ gives each message to one of several consumers, which is how Barista's two copies share the orders.
- A failed message can be retried or moved to a [dead-letter queue](/operations/dead-letters) on its own, while the
  messages behind it keep flowing.
- Exchanges and bindings route each message to the queues that asked for it.

What a queue cannot do is remember. A service that starts consuming today sees only messages sent from today on.

## Logs: messages stay, readers keep a place

A log broker appends each message to the end of a log and leaves it there.
[Apache Kafka](https://kafka.apache.org/intro) is the best known. RabbitMQ has one too, called
[RabbitMQ Streams](https://www.rabbitmq.com/docs/streams).

Reading does not remove anything. Each reader keeps an **offset**, its position in the log, like a bookmark. In Kafka, a
named group of readers is a **consumer group**, and Kafka stores each group's offsets for it. A new group can choose to
start at the oldest message still kept, and read the whole history. Going back to an older offset to read messages
again is called **replay**.

| | Queue (RabbitMQ queues) | Log (Kafka, RabbitMQ Streams) |
|---|---|---|
| After a message is handled | Deleted | Kept until retention removes it |
| Where a reader is | The broker tracks each message's acknowledgement | The reader's offset |
| A new reader | Sees only new messages | Can start from the oldest kept message |
| A failed message | Retried or dead-lettered alone | Holds up the reader until it is skipped or handled |

### Partitions and ordering

A Kafka topic, its name for one log, is split into **partitions**, and Kafka keeps order only inside one partition.
The sender gives each message a **key**, and messages with the same key go to the same partition. Use the order id as
the key and every message about one order arrives in order, while two different orders can interleave.

Partitions are also how a log scales. Within one consumer group, each partition has one reader at a time, so the
number of partitions limits how many consumers share the work. RabbitMQ's version of this is the
[super stream](https://www.rabbitmq.com/docs/streams), one logical stream split into partitions.

## What replay would change in NCafe

NCafe already has one case where replay would help. Cashier keeps its own copy of the menu, built from Admin's product
messages. If that copy is lost, nothing sends the products again by itself, because the messages are gone from the
queues. [Recover Cashier's menu](/operations/reset#recover-cashier-s-menu) shows the fix: give Admin's relay a new
subscription group, so it reads `$ce-product` from the start and publishes every product event again.

With a log broker, Cashier would fix this itself. It would move its offset on the product topic back to the start and
read every message again. The same goes for a new service. A loyalty service added next year could build its state from
every order ever placed, instead of needing someone to send it a one-off copy of old data, a **backfill**.

Notice what that fix uses, though. KurrentDB's
[category streams](/concepts/event-sourcing#category-streams-every-order-in-one-list) are already a log. The relay reads
`$ce-order` through a persistent subscription, where the server keeps the group's position, like a Kafka consumer
group. The projection reads the same stream with its own checkpoint in Redis, like a reader that stores its own offset.

The difference is who may read that log. Category streams hold a service's private events, and the
[integration rule](/concepts/microservices#the-integration-rule) keeps other services out. A log broker would give
them a public log of integration messages to replay instead.

## Retention and compaction

**Retention** decides when old messages go. Kafka keeps messages for seven days by default, and a topic can keep them
by age, by size or forever. RabbitMQ Streams keep everything by default, and the log grows until the disk runs out, so
you set a maximum age or size.

**Compaction** is Kafka's other way to keep a log small. A compacted topic keeps at least the last message for each
key and drops older ones. With the product id as the key, a compacted topic holds the latest version of every
product. A message with a key and an empty value is a **tombstone**, which means "this key is deleted". Kafka removes
the key's older messages and, after a while, the tombstone itself.

Retention decides how far back a new reader can replay. Seven days of orders is not a history, but a compacted product
topic is a full menu.

::: details Deeper: the settings behind retention and replay
In Kafka, these are topic settings:

- `retention.ms` keeps messages for 604800000 ms, seven days, by default. `-1` keeps them forever.
- `cleanup.policy` is `delete` by default. `compact` turns on compaction, and `compact,delete` does both.
- `delete.retention.ms` keeps tombstones on a compacted topic for 24 hours by default, so a slow reader still sees the
  delete.

A RabbitMQ stream takes `x-max-age`, such as `7D`, and `x-max-length-bytes` as queue arguments or a policy. A reader
picks where to start with `x-stream-offset`: `first`, `last`, `next`, an offset number or a timestamp.
:::

## What a log costs

- **Running it.** Kafka is a cluster of brokers, and partitions must be planned, because adding partitions later sends
  some keys to other partitions, which can break their order. RabbitMQ Streams run inside a broker NCafe already
  has, which is a smaller step.
- **Managing offsets.** A reader must save its offset only after it has handled a message, or a crash loses work.
  Delivery is still at least once, so handlers must still be [idempotent](/concepts/idempotency).
- **No per-message routing.** A reader gets every message in its partitions and skips the ones it does not want.
- **No dead letters built in.** A message that always fails blocks its partition, because the offset cannot move past
  it. Teams add their own retry and dead-letter topics, or a framework does it for them. RabbitMQ Streams do not support
  dead-letter exchanges either.

Kafka 4.2 made **share groups** ready for production. They hand out single records with an acknowledgement each, more
like a queue, but give up ordering within a partition.

## Change data capture: another relay

[Change data capture](https://en.wikipedia.org/wiki/Change_data_capture) (CDC) reads every change a database makes and
turns it into a message. Most databases keep a [write-ahead log](https://en.wikipedia.org/wiki/Write-ahead_logging), a
record of each change written before the change itself, so they can recover after a crash.
[Debezium](https://debezium.io/documentation/reference/stable/architecture.html) is a CDC tool that reads that log,
such as MySQL's binlog or PostgreSQL's logical replication stream, and publishes each change, usually to Kafka.

That makes CDC a ready-made [outbox relay](/concepts/outbox). The service writes its change and an outbox row in one
transaction. Debezium sees the new row in the log and publishes it, and its
[outbox event router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html)
turns each row into a message on the right topic. The relay never misses a row, because it reads the same log the
database uses to recover.

NCafe does not need it. Its [event store is the outbox](/concepts/outbox#the-event-store-is-the-outbox): the relay
subscribes to the events themselves, and KurrentDB already pushes each new event to it. There is no table to watch and
no second log to read.

## Where NCafe stands

NCafe uses RabbitMQ quorum queues for every message, and KurrentDB as the log of each service's own events. It has no
log broker. Replay happens on the sending side, by reading the event store again with a new subscription group.

That fits a small system. If NCafe grew more services that needed history, the first step would be the product
messages. Publishing them to a RabbitMQ stream with no time limit would let Cashier, and any new service, rebuild the
menu by reading from the start. Orders would follow only when a service needs their whole history.

<div class="deeper">

**Go deeper:** [The outbox](/concepts/outbox) explains the relay that CDC would replace, and
[Projections and read models](/concepts/projections) shows a reader that keeps its own position in a log.

</div>

## Learn more

- Apache Kafka, [Introduction](https://kafka.apache.org/intro)
- RabbitMQ, [Streams and super streams](https://www.rabbitmq.com/docs/streams)
- Confluent, [Kafka design: log compaction](https://docs.confluent.io/kafka/design/log_compaction.html)
- Debezium, [Outbox event router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html)
- Confluent, [It's okay to store data in Apache Kafka](https://www.confluent.io/blog/okay-store-data-apache-kafka/)
