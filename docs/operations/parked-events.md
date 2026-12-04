# Parked events

::: tip In short
Each worker's outbox relay turns stored events into messages on RabbitMQ. When it cannot send one, it parks it.
KurrentDB then moves the event aside so the relay can carry on with the rest. This page explains when that happens, where to
find parked events, how to replay them, and how to change the relay's settings without losing anything.
:::

## What a parked event is

Picture a runner who carries tickets from the counter to the bar. One day the bar is closed for an hour. The runner
tries each ticket again and again, and finally drops the undeliverable ones in a tray marked "not delivered" so the
next tickets can move. When the bar opens, someone hands the tray back to the runner.

In NCafe the runner is the **outbox relay**, a background job in each service's [worker](/services/workers). It reads
the service's events from KurrentDB, the event store, and publishes the ones other services need as messages on
[RabbitMQ](/concepts/messaging), the message broker.
[The outbox](/concepts/outbox) explains why it works this way. KurrentDB used to be called EventStoreDB, which is why
the code says `EventStore`.

The relay reads through a KurrentDB **persistent subscription group**. A group is a reader that KurrentDB keeps track
of. KurrentDB remembers how far the group got, hands it events one at a time, and waits for an answer to each. The
relay answers in one of three ways:

- **Acknowledge.** RabbitMQ confirmed the message, or the event is not meant for other services.
- **Retry.** Publishing failed. KurrentDB delivers the same event again.
- **Park.** The relay gives up on this event. KurrentDB moves it to the group's **parked stream** and goes on with the
  next one.

A parked event is not lost. It is still stored in its own stream, such as `order-...`. Parking only means that its
message was never sent.

```mermaid
stateDiagram-v2
  [*] --> Delivered
  Delivered --> Sent: RabbitMQ confirms
  Delivered --> Waiting: publish fails
  Waiting --> Delivered: KurrentDB delivers it again
  Delivered --> Parked: last attempt fails, or it cannot be mapped
  Parked --> Delivered: you replay it
  Sent --> [*]
```

## When the relay parks an event

There are three cases. Each one writes an error to the worker's log.

**The event cannot be turned into a message.** The relay cannot read the event's data, or the service's mapper, the
code that decides which message an event becomes, throws. Trying again would give the same result, so the relay parks
the event at once:

```text
Parking {EventType} {EventId}: it cannot be mapped to an integration message.
```

**Publishing kept failing.** After each failed publish, the relay logs a warning, waits, and asks KurrentDB to deliver
the event again. It waits 1, 2, 4, 8 and 16 seconds, then 30 seconds each time. The group allows 60 retries by
default, so an event gets 61 deliveries and about 28 minutes of waiting. If the last one fails too, the relay parks it:

```text
Parking {EventType} {EventId} for {CorrelationId} after {Attempts} failed publish attempts. Replay it as described at https://fredimachado.github.io/NCafe/operations/parked-events
```

A publish fails when RabbitMQ is down, when it refuses the message, when it does not confirm within 10 seconds, or when
no queue exists for the message yet. The last one happens on a fresh RabbitMQ before the receiving API has started once
and created its queues. `{CorrelationId}` is the id of the order or the product, which helps you see who is affected.

**The event's stream was deleted.** The relay reads a category stream, such as `$ce-order`, that KurrentDB builds by
linking every event of every order stream. That category stream still links to the event, but the event itself is
gone. Nothing can be published for it, so the relay parks the link:

```text
Parking link {LinkEventId} at {LinkStream}/{LinkNumber}: its target {Target} no longer exists.
```

NCafe never deletes a stream, so you only see this if someone deleted one by hand.

## What a parked event means for the café

The receiving service never heard the news. For example:

- A parked `OrderPlaced` from Cashier means the order never reaches the Barista page.
- A parked `ProductDeleted` from Admin means the product can still be ordered at the counter.
- A parked `OrderPrepared` from Barista means Cashier never marks the order Completed, so it never reaches Pickup.

[Dead-lettered messages](/operations/dead-letters) has the full list of what each missing message means. The effect is
the same whether the message was parked before sending or dead-lettered after.

## The three parked streams

Each relay group has its own parked stream, named `$persistentsubscription-{stream}::{group}-parked`.

| Worker | Stream and group | Parked stream |
|---|---|---|
| `admin-worker` | `$ce-product`, `admin-outbox-relay` | `$persistentsubscription-$ce-product::admin-outbox-relay-parked` |
| `cashier-worker` | `$ce-order`, `cashier-outbox-relay` | `$persistentsubscription-$ce-order::cashier-outbox-relay-parked` |
| `barista-worker` | `$ce-baristaOrder`, `barista-outbox-relay` | `$persistentsubscription-$ce-baristaOrder::barista-outbox-relay-parked` |

## Inspect parked events

Open the KurrentDB UI. With Docker Compose it is on http://localhost:2113. Under Aspire, open the `eventstore` endpoint
from the dashboard. KurrentDB 26 opens on its new status pages. Click **Legacy UI** in the left menu to reach the two
pages below.

- **Persistent Subscriptions** lists each group with its statistics, including how many events are parked. Click
  **+** next to a stream to show its group, then **View Parked Messages** to list that group's parked events.
- **Stream Browser** shows the events themselves. Type the parked stream's name from the table above.

For each parked event, note its type and the order or product id inside it. Then find the matching error in the
worker's log to learn why it was parked. [Workers](/services/workers) shows how to read the logs.

## Replay parked events

First fix the cause. Make sure RabbitMQ is up and the receiving API has started, so its queues exist. If the event could
not be mapped, fix the code and run the new version of the worker. The worker must be running to receive the replay.

### In the KurrentDB UI

In the **Legacy UI**, open **Persistent Subscriptions** and click **+** next to the stream, for example `$ce-order`.
Under its group, here `cashier-outbox-relay`, click **Replay Parked Messages**.

### With curl

Send an empty `POST` to the group's `replayParked` address. `%24` is the `$` sign, written so that it can go in a URL.
These addresses use Compose's port 2113. Under Aspire, use the `eventstore` endpoint from the dashboard in place of
`http://localhost:2113`.

```sh
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-order/cashier-outbox-relay/replayParked
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-product/admin-outbox-relay/replayParked
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-baristaOrder/barista-outbox-relay/replayParked
```

KurrentDB delivers the replayed events to the group again. The relay handles each one as if it were new. It publishes
the message, waits for RabbitMQ to confirm, and acknowledges the event. If the cause is still there, the relay retries
and can park the event again. To replay only some of the parked events, add `?stopAt={count}` to the
address, as the [KurrentDB docs](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html#parked-messages)
describe.

## Why a replay is safe

A replay can send a message the receiver already has, and it can send an old message after newer ones. Both are fine.

- Every message carries the stored event's id as its `MessageId`, so a replayed message is the same message, not a new
  one.
- Barista ignores an order, cancel or remake request it has already recorded.
- Cashier's menu keeps the highest revision of each product. An old or repeated product message leaves it unchanged.
- Cashier ignores progress that an order has already reached, and progress that belongs to an earlier preparation.
- Barista records a cancel that arrives before its order, and then ignores the late order.

[Duplicates and idempotency](/concepts/idempotency) explains how each handler does this.

## Change the relay's group settings

The relay creates its group the first time it runs, if the group does not exist yet. It stores these settings with the
group in KurrentDB:

| Group setting | Value when the relay creates it | Why |
|---|---|---|
| Start position | The start of the stream | A new group sends every event that was ever stored. |
| `maxRetryCount` | `EventStore:OutboxRelay:MaxRetryCount`, 60 by default | How many retries the relay allows before it parks an event. |
| Message timeout | 60 seconds | How long KurrentDB waits for an answer before it delivers the event again. |
| `resolveLinkTos` | On | The category stream holds links. This setting makes KurrentDB send the real event behind each link. |
| Consumer strategy | `DispatchToSingle` | KurrentDB sends events to one relay until its buffer is full. |

After that, the relay never changes the group. Instead, each time it subscribes, it reads the stored settings and checks
them:

- If the stored `maxRetryCount` differs from the configured one, it logs a warning and follows the stored value.
- If `resolveLinkTos` is off, it logs an error and does not read from the group, because links would arrive as raw
  system events and be dropped.
- If the message timeout is shorter than 10 seconds plus `EventStore:OutboxRelay:MaxRetryDelay` plus 20 seconds, which
  is 60 seconds with the defaults, it logs an error and does not read from the group. A shorter timeout would make
  KurrentDB hand out an event the relay still holds.
- If it cannot read the settings at all, it does not read from the group either.

In each refusing case the relay tries again with backoff until someone fixes the group.

### Update the group in place

Change the existing group rather than deleting it.

- **In the KurrentDB UI**, click **Legacy UI**, open **Persistent Subscriptions** and click **+** next to the stream,
  for example `$ce-order`. Click **Edit** under the group, here `cashier-outbox-relay`. Set the message timeout or the
  max retry count you want.
- **In code**, call `KurrentDBPersistentSubscriptionsClient.UpdateToStreamAsync` with the new settings.

The relay picks up the new values the next time it subscribes. Restart the worker to make that happen at once.

::: warning Do not delete the group
If you delete a relay group, the relay creates a new one from the start of the stream. It then republishes every order
or product event ever stored, and the old group's parked events are lost. The duplicates would change nothing at the
receivers, but it is a flood of work, and you lose your record of what was parked. Changing `EventStore:OutboxRelay:GroupName`
has the same effect as a new group. [Reset and rebuild data](/operations/reset) uses that on purpose, to rebuild
Cashier's menu.
:::

<div class="deeper">

**Go deeper:** the relay is
[EventStoreOutboxRelay.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs),
and its timing budget is in
[OutboxRelaySettings.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/OutboxRelaySettings.cs).
[Configuration](/reference/configuration) lists the relay's settings and their allowed ranges.

</div>

## Learn more

- Kurrent, [Persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html)
- Kurrent, [System projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html), which build
  the `$ce-` category streams
- Chris Richardson, [Pattern: Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html)
