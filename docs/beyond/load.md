# Load and backpressure

::: tip In short
A queue absorbs a burst of work, but it cannot fix a service that is slower than the one feeding it. Then the queue
grows until something gives. This page explains the arithmetic, what RabbitMQ does when a queue keeps growing, and the
usual ways to push back: queue length limits, rate limiting, load shedding, prefetch and scaling on queue depth. It
ends with where NCafe stands.
:::

## A queue of cups at the pass

The pass is the counter where finished drinks wait, and the rail above it holds the tickets still to make. Say the
cashier takes an order every minute, 60 an hour, and the barista makes 45 drinks an hour. Every hour the rail gains 15
tickets. After one hour, the newest customer waits for 15 drinks ahead of theirs, which takes the barista 20 minutes.
After two hours, 40 minutes. The line never settles. It grows for as long as orders come in faster than drinks go out.

[Little's law](https://en.wikipedia.org/wiki/Little%27s_law) puts this in one line. In a steady system, the average
number of items waiting equals the rate they arrive times the average time each one spends waiting. If 30 customers
an hour arrive and each waits 10 minutes, a sixth of an hour, about 5 people stand at the pass on average. Turn it
around and it tells you the wait: the backlog divided by how fast it is worked off.

The law holds only when work leaves as fast as it arrives, on average. A queue smooths a rush: ten orders in one
minute, then a quiet spell, and the barista catches up. This is
[queue-based load leveling](https://learn.microsoft.com/azure/architecture/patterns/queue-based-load-leveling). But
when arrivals beat the service rate for an hour, no queue is big enough. Something has to slow the arrivals, speed up
the service, or turn work away.

## Where the queue grows in NCafe

In NCafe, the slow part of making a drink is a person clicking **Start** and **Complete** on the Barista page. The
Barista API itself is fast. It takes an `OrderPlacedMessage` off its queue, stores a ticket in KurrentDB, the event
store, and acknowledges the message in milliseconds. So when baristas fall behind, the RabbitMQ queue stays almost
empty, and the backlog shows up as tickets piling up on the Barista page, just like the rail. Nothing limits how many
orders the cashier can place.

The RabbitMQ queue itself grows only when the Barista API handles messages more slowly than Cashier's
[outbox relay](/concepts/outbox) publishes them. That happens when both Barista copies are stopped, or when something
Barista depends on, such as KurrentDB, is slow.

## When Barista falls behind for an hour

Say both Barista copies stay stopped through a busy hour. Cashier keeps placing orders, and each `OrderPlacedMessage`
waits in the queue `barista-service.cashier.order_placed_message`. At a café's pace that is a few dozen messages,
which RabbitMQ barely notices. A busy online shop could pile up millions.

Every NCafe queue is a [quorum queue](/concepts/messaging#quorum-queues). A quorum queue writes every message to disk
and does not keep its backlog in memory, but it keeps an index in memory of at least 32 bytes per message. A long
queue therefore costs mostly disk, plus a little memory for each message. RabbitMQ's own advice is to keep queues
short and, for backlogs of millions of messages, to consider a stream instead.

If the backlog grows far enough, RabbitMQ protects itself with **resource alarms**:

| Alarm | Fires when, by default | What RabbitMQ does |
|---|---|---|
| [Memory alarm](https://www.rabbitmq.com/docs/memory) | The node uses 60% of the RAM it detects | Blocks every connection that publishes |
| [Disk alarm](https://www.rabbitmq.com/docs/disk-alarms) | Free disk space drops below 50 MB | Blocks every connection that publishes |

[Alarms](https://www.rabbitmq.com/docs/alarms) are cluster-wide, so one node over its limit blocks publishers on every
node. Connections that only consume are not blocked, so consumers can keep draining the queues. Apart from alarms,
RabbitMQ also has [flow control](https://www.rabbitmq.com/docs/flow-control): when a publisher sends faster than the
broker can accept, the broker slows down reading from that connection.

In NCafe only the outbox relays in the [workers](/services/workers) publish. A blocked relay gets no confirm within its
10-second limit, waits and tries again, as [When publishing fails](/concepts/outbox#when-publishing-fails) describes.
The events stay safe in KurrentDB. But an alarm stops every relay, not only Cashier's, so menu changes and drink
progress stop moving too. And if the alarm lasts longer than the relay's retry window, about 28 minutes, the relay
parks the events and someone has to [replay them](/operations/parked-events).

When a Barista copy comes back, it drains the queue quickly, and every waiting order lands on the Barista page at
once. The people at the espresso machine now face an hour of tickets, and the customers behind the oldest ones have
long since left.

## Backpressure: telling the producer to slow down

**Backpressure** is a signal that flows backwards, from a slow consumer to the producer feeding it, saying "slow
down". RabbitMQ's alarms and flow control do it for publishers. Inside one .NET program, a
[bounded channel](https://learn.microsoft.com/dotnet/core/extensions/channels) does it: a writer waits while the
channel is full.

For backpressure to help, it has to reach someone who can actually slow down. In a café, that is the barista telling
the cashier "stop taking drink orders for ten minutes". In NCafe, the outbox sits in the way. RabbitMQ can stop the
relay, but the Cashier API only stores events and never publishes, so the till keeps taking orders as if nothing were
wrong. That keeps Cashier available, which is the point of the outbox. It also means the backlog moves into KurrentDB,
and the cashier never hears that Barista is behind.

## The usual techniques

### Queue length limits

A queue can have a maximum length, in messages with `x-max-length` or in bytes with `x-max-length-bytes`. RabbitMQ
recommends setting it through a [policy](https://www.rabbitmq.com/docs/policies) instead, with the keys `max-length`
and `max-length-bytes`, so it can change without redeclaring the queue. The `x-overflow` setting decides what happens
when the queue is full:

| `x-overflow` | When the queue is full | Quorum queues |
|---|---|---|
| `drop-head`, the default | Drops the oldest message, or dead-letters it if the queue has a dead-letter exchange | Supported |
| `reject-publish` | Refuses the newest message. With publisher confirms, the publisher gets a negative confirm, a `basic.nack` | Supported, but the limit is not strict |
| `reject-publish-dlx` | Refuses the newest message and dead-letters it | Not supported |

`reject-publish` is backpressure, because the producer learns that the queue is full. `drop-head` keeps the newest
work and throws away the oldest, which suits data that goes stale, such as sensor readings. A café order is not that
kind of data.

### Rate limiting

**Rate limiting** caps how many requests a client may make in a period of time. ASP.NET Core has
[rate limiting middleware](https://learn.microsoft.com/aspnet/core/performance/rate-limit), turned on with
`AddRateLimiter` and `UseRateLimiter`, with fixed window, sliding window, token bucket and concurrency limiters. A
rejected request gets 503 by default, so most apps set `RejectionStatusCode` to
[429 Too Many Requests](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/429), the code that tells the
client to slow down. YARP, the library NCafe's gateway is built on, can apply a limiter per route with
[`RateLimiterPolicy`](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/rate-limiting), so the edge
turns away extra work before it reaches any service.

### Load shedding

**Load shedding** means refusing some work on purpose when the system is overloaded, so the rest still gets served.
Rate limiting is about one client using too much. Load shedding is about the whole system having too much. The
service answers at once with [503 Service Unavailable](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/503),
often with a `Retry-After` header. A fast "no" costs far less than a slow "yes" that times out. Good shedding drops the
least important work first.

### Prefetch, a throttle per consumer

The [prefetch](/concepts/messaging#prefetch) limits how many unacknowledged messages RabbitMQ hands one consumer at a
time. It is backpressure from the consumer to the broker. NCafe calls `BasicQosAsync` with a prefetch count of 1 on
each consumer's channel, so a Barista copy holds at most one message per queue, and the rest wait in the queue where
the other copy can take them. A higher prefetch gives more throughput when handlers are fast, at the cost of one busy
consumer hoarding messages.

### Scaling consumers on queue depth

When the rail fills up, add a barista. With [competing consumers](/concepts/messaging#competing-consumers), more copies
of a consumer drain a queue faster. An autoscaler can do this by itself, based on queue depth rather than CPU.
[KEDA](https://keda.sh/), an autoscaler for Kubernetes, has a
[RabbitMQ scaler](https://keda.sh/docs/latest/scalers/rabbitmq-queue/) that adds copies when a queue holds more than a
set number of messages and removes them when it drains.

Scaling helps only if the consumer is the bottleneck. If every copy writes to the same database, more copies just
queue at the database. In NCafe, more Barista API copies would not make drinks faster, because the bottleneck is the
person at the espresso machine.

## Where NCafe stands

| Technique | NCafe today |
|---|---|
| Queue length limit | None. The main queues declare `x-overflow: reject-publish`, needed for at-least-once dead-lettering, but no `x-max-length`, so no publish is ever refused. |
| RabbitMQ alarms | RabbitMQ's defaults. The repository sets no broker configuration of its own. |
| Prefetch | 1 per consumer, per queue. |
| Rate limiting | None in the gateway or the APIs. |
| Load shedding | None. |
| Scaling | A fixed two copies of the Barista API, as [Two Barista instances](/services/barista/replicas) explains. No autoscaling. |
| Backpressure to the till | None. The outbox relay retries and finally parks, and the cashier keeps placing orders. |

The queue arguments are in
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
NCafe is a demo, run by one person clicking through a few orders, so none of this has been needed.

::: details Deeper: what a length limit would do to NCafe today
The queues already use `reject-publish`, so a `max-length` policy on Barista's queues would make RabbitMQ nack the
relay's publish once a queue is full. The relay treats a nack like any failed publish: it waits, retries, and after 61
delivery attempts, about 28 minutes, parks the event. The order is stored, but it reaches Barista only after someone
replays it. A limit would need a longer retry window, or an alert so a person can act first.
:::

## What NCafe would add first

1. **Watch the backlog.** Queue depth, the age of the oldest message, and the number of open tickets on the Barista
   page. [What to watch in production](/beyond/monitoring) covers this.
2. **Show the backlog at the till.** The cheapest backpressure in a café is a cashier who can say "about 20 minutes
   for a latte right now". The customer then decides, and some choose not to order.
3. **A rate limit at the gateway**, answering 429, so one misbehaving client cannot flood Cashier with orders.
4. **A length limit by policy on Barista's queues**, sized with Little's law from the longest wait the café accepts,
   together with an alert before the relay starts parking.

<div class="deeper">

**Go deeper:** [Messaging with RabbitMQ](/concepts/messaging) explains the queues, prefetch and dead-lettering, and
[Calling another service directly](/beyond/calling-services) covers overload on the other path, a call that waits for
an answer.

</div>

## Learn more

- RabbitMQ, [Queue length limit](https://www.rabbitmq.com/docs/maxlength)
- RabbitMQ, [Memory and disk alarms](https://www.rabbitmq.com/docs/alarms)
- Microsoft, [Rate limiting middleware in ASP.NET Core](https://learn.microsoft.com/aspnet/core/performance/rate-limit)
- Google SRE book, [Handling Overload](https://sre.google/sre-book/handling-overload/)
- Microsoft, [Queue-Based Load Leveling pattern](https://learn.microsoft.com/azure/architecture/patterns/queue-based-load-leveling)
