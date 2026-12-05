# What happens when a part fails

::: tip In short
NCafe is made of several programs and three data stores, and any of them can stop. This page takes one failure at a
time. For each, it says what the people in the café see, what NCafe does about it, and what fixes itself versus what
needs you. A summary table closes the page.
:::

## Three ideas behind every answer

The same three rules decide what happens in each case below.

- **Store first, send later.** A service stores its events in KurrentDB, the event store, before anything else
  happens. Messages to other services go out afterwards, from the outbox relay in each service's
  [worker](/services/workers), a background program next to the API. A fact is never lost because
  a message could not be sent. [The outbox](/concepts/outbox) explains this.
- **Retry, then put it aside.** A program retries a failed step and waits longer each time. This is called
  [exponential backoff](https://en.wikipedia.org/wiki/Exponential_backoff). If the step keeps failing, NCafe puts the
  item where a person can find it. A message goes to a [dead-letter queue](/operations/dead-letters) in RabbitMQ. An
  event goes to a [parked stream](/operations/parked-events) in KurrentDB.
- **Doing it twice is harmless.** After a crash, a message or an event can be handled a second time. Every handler is
  [idempotent](/concepts/idempotency), which means a second copy changes nothing.

## RabbitMQ is down

RabbitMQ is the message broker. It holds the queues that carry messages between services.
[Messaging with RabbitMQ](/concepts/messaging) explains it.

![With RabbitMQ down the APIs still work, the outbox relay retries until the broker is back, and a redelivered message changes nothing](/images/ncafe-when-things-fail.svg)

**What people see.**

- The cashier can still build, place and charge orders. They appear on the Cashier page's Orders list as Placed.
- New orders, cancels and remakes do not reach the Barista page.
- Baristas can still start and complete the tickets already on screen. Cashier does not hear about it, so those orders
  do not move on the Cashier page and do not reach Pickup.
- A product created or changed in Admin shows in Admin but not on the Cashier menu.

**What NCafe does.**

- The APIs never send messages while they handle a click, so every click that only stores events still works.
- Each worker's outbox relay tries to publish, fails, logs a warning and waits. It tries again after 1, 2, 4, 8 and 16
  seconds, then every 30 seconds. It marks an event as sent only after RabbitMQ confirms the message.
- Messages already in a queue are safe. The queues are durable and the messages persistent, so RabbitMQ keeps them on
  disk.
- When RabbitMQ is back, the RabbitMQ client library in each program reconnects by itself and sets up its queues and
  consumers again. This is the library's
  [automatic recovery](https://www.rabbitmq.com/client-libraries/dotnet-api-guide#recovery), which is on by default.

**Fixes itself.** Everything, if RabbitMQ comes back within the relay's retry window. With the default settings an
event gets 61 delivery attempts and about 28 minutes of waiting in total.

**Needs you.** If RabbitMQ stays down longer than that, the relay parks the events that ran out of attempts. Replay them
once RabbitMQ is back, as [Parked events](/operations/parked-events) shows.

## KurrentDB is down

KurrentDB is the event store, the place where every service keeps its events. It is the source of truth. It used to be
called EventStoreDB, so the code says `EventStore`.

**What people see.**

- Every change fails with an error message. For example "Couldn't add Latte" on the Cashier page,
  "Couldn't place the order", "Couldn't take payment from Sam", "Could not start Sam's order" on the Barista page and
  "Could not hand over Sam's order" on Pickup.
- No card is charged. Cashier stores the charge request before it calls the payment gateway, and that store fails
  first.
- Lists still load, because they come from Redis. They stop changing.

**What NCafe does.**

- The APIs answer each change with an error, HTTP 500, and store nothing.
- Each worker's [projection](/concepts/projections), the code that copies events into the lists in Redis, logs an
  error and tries again after 1 second, doubling the wait up to 30 seconds. Each relay does the same with a warning.
  Both carry on from their stored positions once KurrentDB is back.
- The receiving API cannot store a message that arrives while KurrentDB is down. It tries the message four times,
  waiting 200, 400 and 800 milliseconds between tries, then moves it to the dead-letter queue. This hits order and
  progress messages that were already in a queue when KurrentDB stopped. Product messages are not affected, because Cashier
  keeps its menu in Redis.

**Fixes itself.** The projections and the relays.

**Needs you.** People repeat the clicks that failed. You move dead-lettered order and progress messages back to their
queues, as [Dead-lettered messages](/operations/dead-letters) shows.

## Redis is down

Redis is the fast store that holds the read models, the ready-made lists that screens show. It also passes live
updates between the two Barista copies. [Projections and read models](/concepts/projections) explains read models.

**What people see.**

- Lists stop loading. The Cashier Orders list and the Pickup board show "Not up to date, retrying" if they already had
  data, or "Couldn't load orders" and "Couldn't load ready orders" if not. The Barista page shows
  "Could not load orders".
- Adding an item to a cart fails with "Couldn't add {item}", because Cashier reads the price from its copy of the menu
  in Redis.
- Other changes still work, because they only need KurrentDB. That includes placing, paying, canceling, remaking and
  handing over an order, and Start and Complete on the Barista page.
- Barista screens stop getting live updates. Start and Complete are still saved. The Barista API logs "Could not
  broadcast the update for saved order {OrderId}. Screens catch up at their next GET."

**What NCafe does.**

- Each projection logs an error and tries again with the same backoff as above. It carries on from its checkpoint, the
  position of the last event it applied, once Redis is back.
- Cashier's menu consumer, the code in the Cashier API that takes product messages off their queues, cannot write a
  product message. It tries four times, then moves the message to the dead-letter queue.
- Barista's order consumer stores the order in KurrentDB, then fails to push it to screens. It tries again, which is
  safe because the order is stored only once, and finally moves the message to the dead-letter queue. The order is
  stored all the same.
- The Barista page reloads its list every 10 seconds while it is visible, so screens catch up once Redis is back.

::: details Deeper: what if Redis lost its last writes
Redis writes its changes to disk once a second, in its append-only file. A crash can lose about the last second. A
projection notices at its next event that its checkpoint went back, logs an error, and rebuilds what was lost.
Cashier's menu is different. Cashier waits until Redis has written each menu change to disk before it acknowledges
the message, so an acknowledged change survives a crash. [Projections and read models](/concepts/projections) has the
details.
:::

**Fixes itself.** The projections and the screens.

**Needs you.** Dead-lettered product messages leave Cashier's menu out of date. Move them back, as
[Dead-lettered messages](/operations/dead-letters) shows. Barista messages that failed only because of the live push
are already stored, and the boards show them at their next reload. Moving them back is harmless but not needed.

## A worker is stopped

Each service has a worker, a background program that fills its read models and sends its messages.
[Workers](/services/workers) explains them.

**What people see.**

| Stopped worker | What stops moving |
|---|---|
| `admin-worker` | Admin's menu list does not show new changes, and Cashier's menu does not get them. |
| `cashier-worker` | The Cashier Orders list and the Pickup board do not show new orders or changes. Barista does not receive new orders, cancels or remakes. |
| `barista-worker` | Cashier does not hear that a drink was started or completed, so the order never reaches Pickup. A Barista page reloaded in the browser does not show tickets that arrived after the worker stopped. |

**What NCafe does.** Nothing is lost. The events wait in KurrentDB. When the worker runs again, its projection carries on
after its checkpoint, and its relay carries on where its subscription group stopped. A stopped relay does not use up
the events' delivery attempts, so even a long stop parks nothing.

**Fixes itself.** Everything, once the worker runs again.

**Needs you.** Start the worker.

- Docker Compose restarts a worker that crashed, because each service has `restart: unless-stopped`. A worker you
  stopped yourself stays stopped. Start it with `docker start ncafe-cashier-worker`.
- Under Aspire, use **Start** on the worker's row in the dashboard, or run `aspire resource cashier-worker start`.

## Barista copies are stopped

Barista runs as two copies of the same API. Both take messages from the same queues, and RabbitMQ gives each message to
one of them. [Two Barista instances](/services/barista/replicas) explains the setup.

### One copy stops

- The other copy now takes every message. A message the stopped copy held without acknowledging goes back to the queue,
  and the running copy handles it. Handling it twice is safe.
- Screens connected to the running copy keep getting live updates.
- Screens whose live connection went through the stopped copy show **Reconnecting…** and keep trying. They also reload
  their list every 10 seconds.

### Both copies stop

- The Barista page cannot load its orders and shows "Could not load orders". The connection badge shows
  **Reconnecting…** or **Offline**.
- Under Aspire, a request such as `GET /barista/orders` waits about 100 seconds before the gateway gives up with
  504 Gateway Timeout. 100 seconds is the default
  [activity timeout](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/timeouts) of YARP, the library
  the gateway is built on.
- Cashier keeps working. New orders, cancels and remakes wait in Barista's queues.
- `barista-worker` keeps running and sends Cashier any progress that was already stored.

When a copy starts again, it takes the waiting messages and pushes the tickets to every open Barista page.

**Fixes itself.** Everything, once a copy runs again.

**Needs you.** Start a Barista copy. There is one exception. On a brand-new RabbitMQ, Barista's queues exist only after
a Barista copy has started once. Until then, Cashier's relay has nowhere to send orders, so it retries and finally
parks them. Replay them as [Parked events](/operations/parked-events) shows.

## The payment gateway cannot be reached

A payment gateway is the outside service that charges and refunds cards. NCafe's gateway is a fake that runs inside
the Cashier API. It always answers, except for one test card: the first charge with **Use unreachable test card** fails
as if the gateway could not be reached. [Break it yourself](/run/break-it) uses it, and
[Payment](/services/cashier/payment) explains the flow.

- **Take payment.** Cashier stores the charge request, `OrderChargeRequested`, before it calls the gateway. The call
  fails and the cashier sees "Couldn't take payment from {name}". The row keeps its old payment status. The next
  **Take payment** resends the stored request with the same token and the same
  [idempotency key](https://en.wikipedia.org/wiki/Idempotence), a label that tells the gateway "this is the charge you
  may have seen before", so a gateway that honours the
  key does not charge twice.
- **Cancel an order whose charge has no answer yet.** Cancel first asks the gateway again for that charge's answer. If
  the gateway cannot be reached, the cancel fails and nothing is saved. The cashier sees "Couldn't cancel {name}'s
  order" and tries again later.
- **The refund during a cancel.** Cashier saves the cancel first, then asks for the refund. If the refund call fails,
  the cashier still sees "Couldn't cancel {name}'s order", but the cancel is saved. The row shows Canceled, with
  **Refund due** and **Retry refund**.

**Fixes itself.** Nothing. NCafe never retries a payment or a refund in the background.
[Processes that never finish](/beyond/deadlines) shows what a real system adds.

**Needs you.** The cashier retries with **Take payment**, **Cancel** or **Retry refund**.
[Cancel and refund](/services/cashier/cancel-and-refund) covers the refund cases.

## A handler keeps failing

A handler is the code that reacts to one message or one event. When it fails every time, what happens depends on where
it runs.

### A message handler in an API

The consumer sorts failures into two kinds.

- **Permanent.** The message can never work, for example a product price of zero or an order Cashier has never heard
  of. The consumer moves it to the dead-letter queue at once.
- **Transient.** The failure might pass, for example a database that is briefly away. The consumer tries four times,
  waiting 200, 400 and 800 milliseconds between tries, then moves it to the dead-letter queue.

Either way the log says `Dead-lettering message {MessageId} after {Attempt} attempt(s).` Fix the cause, then move the
message back. [Dead-lettered messages](/operations/dead-letters) has the steps.

### A projection handler in a worker

A projection never skips an event. If the code that applies an event throws, the checkpoint stays where it was. The
projection logs an error, waits up to 30 seconds, and tries the same event again, forever. Every later event of that
service waits behind it, so that service's lists stop changing.

This is on purpose. A read model that quietly skipped an event would be wrong, and nobody would know. Fix the code or the
data, and the projection carries on from its checkpoint.

### An event the relay cannot translate

If the relay cannot read an event or turn it into a message, it parks the event at once and logs
`Parking {EventType} {EventId}: it cannot be mapped to an integration message.` It then carries on with the next event.
Fix the code, then replay the parked event, as [Parked events](/operations/parked-events) shows.

## A program crashes in the middle of a message

Programs can stop at the worst moment. Each step in NCafe is built so that doing it again is safe.

```mermaid
sequenceDiagram
  participant Q as Barista queue
  participant B1 as Barista copy 1
  participant B2 as Barista copy 2
  participant K as KurrentDB
  Q->>B1: OrderPlacedMessage
  B1->>K: store OrderPlaced
  Note over B1: crashes before it acknowledges
  Q->>B2: the same message again
  B2->>K: stream already exists, store nothing
  B2-->>Q: acknowledge
```

- **An API crashes while it handles a message.** It never acknowledged the message, so RabbitMQ gives it to the other
  copy, or to the same API after it restarts. The handler is idempotent, so the second run changes nothing that the
  first run already stored.
- **An API stops normally.** It stops starting new work, waits for the messages in hand to finish, and acknowledges them.
  If the stop takes too long, it logs `Stop deadline reached with {InFlight} message(s) in flight; the broker
  redelivers them.`
- **A relay crashes.** If RabbitMQ had not confirmed the message yet, KurrentDB delivers the event again. If RabbitMQ
  confirmed it but the relay died before telling KurrentDB, the message goes out twice with the same `MessageId`, and
  the second copy changes nothing at the receiver.
- **A projection crashes.** It writes the read model and its checkpoint in one Redis script, so both change or neither
  does. After a restart it carries on after the checkpoint. If the write landed but the reply was lost, it sees that the
  checkpoint already covers the event and skips it.
- **Cashier crashes after charging a card but before storing the answer.** The charge request was stored first. The next
  **Take payment** or **Cancel** resends it with the same idempotency key. A gateway that honours the key returns its
  first answer without charging again.

::: details Deeper: a message that crashes its consumer every time
RabbitMQ counts how often it delivers a message that was never acknowledged. NCafe's queues are
[quorum queues](https://www.rabbitmq.com/docs/quorum-queues), RabbitMQ's durable queue type, and in
RabbitMQ 4 a quorum queue allows 20 deliveries by default. After that, RabbitMQ moves the message to the dead-letter
queue by itself, so one bad message cannot crash a service forever.
[Dead-lettered messages](/operations/dead-letters) explains how to tell the two kinds of dead letter apart.
:::

## Summary

| Failure | What people see | Fixes itself | Needs you |
|---|---|---|---|
| RabbitMQ down | Orders do not reach Barista. Progress and menu changes do not reach Cashier. | Relays retry for about 28 minutes. Programs reconnect. | Replay parked events after a longer outage. |
| KurrentDB down | Every change fails. Lists stop changing. | Projections and relays carry on. | Repeat failed clicks. Move back dead-lettered order and progress messages. |
| Redis down | Lists do not load. Items cannot be added. No live Barista updates. | Projections carry on or rebuild. Boards reload. | Move back dead-lettered product messages. |
| A worker stopped | That service's lists and outgoing messages pause. | Everything catches up once it runs. | Start the worker. |
| One Barista copy stopped | Some Barista screens reconnect. | The other copy takes every message. | Start the copy again. |
| Both Barista copies stopped | The Barista page cannot load. | Messages wait in the queues. | Start a copy. |
| Payment gateway unreachable | Payment, cancel or refund shows an error. | Nothing. | Retry **Take payment**, **Cancel** or **Retry refund**. |
| A handler keeps failing | One message stops, or one service's lists freeze. | Nothing. | Fix the cause, then move back or replay. |
| A crash mid-message | Nothing, or a short delay. | Redelivery, and duplicates change nothing. | Only if a message keeps crashing its consumer. |

<div class="deeper">

**Go deeper:** [Dead-lettered messages](/operations/dead-letters), [Parked events](/operations/parked-events) and
[Reset and rebuild data](/operations/reset) cover the repairs. The retry code is in
[RabbitMqConsumerService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs)
and
[EventStoreOutboxRelay.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs).

</div>

## Learn more

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- RabbitMQ, [Reliability guide](https://www.rabbitmq.com/docs/reliability)
- Kurrent, [Persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
