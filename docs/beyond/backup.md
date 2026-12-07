# Backups and high availability

::: tip In short
NCafe runs each data store as a single server, and nothing backs any of them up. This page says which store a real
NCafe must back up, which ones it can rebuild, and what goes wrong when a store comes back from an older backup. It ends
with high availability: running each store on several servers so that losing one stops nothing.
:::

## The order book and the whiteboard

A café keeps an order book where every sale is written down, and a whiteboard copied from it. If the whiteboard is
wiped, someone copies it again from the book. If the book burns, the whiteboard cannot bring it back, and nobody knows
what was sold or who paid.

So the café keeps a photocopy of the book somewhere else. That is a **backup**. If the café cannot close even for an
hour, it keeps two books in step all day, so either can carry on alone. That is **high availability**.

## What each store holds

NCafe has three stores, and they are not equally precious. [Reset and rebuild data](/operations/reset#why-the-three-stores-go-together)
explains how they point at each other.

| Store | What it holds | If it is lost |
|---|---|---|
| KurrentDB | Every event of every service, and each outbox relay's position | Everything is gone. This is the order book. |
| Redis, projected read models | The lists that screens show, with their checkpoints | The workers rebuild them from KurrentDB. |
| Redis, `cashier:product` | Cashier's copy of the menu, built from Admin's messages | It cannot rebuild itself. Someone has to make Admin's relay send every product again. |
| RabbitMQ | Messages that were sent and not yet handled | Those messages are gone. They can be sent again from the events. |

So KurrentDB is the one store that must be backed up. The events can make the others again.

## Backing up KurrentDB

KurrentDB stores its data as files on disk: **chunk files** that hold the events, index files, and small **checkpoint
files** that say how far each part has got. The [KurrentDB backup guide](https://docs.kurrent.io/server/v26.0/operations/backup.html)
describes two ways to copy them.

- **A disk snapshot.** On a cloud server or a virtual machine, the platform copies the whole disk at one moment. This
  is the simplest option.
- **A file copy.** Copy the files in a fixed order: the index checkpoints, the other index files, the database
  checkpoints, then the chunk files. The order matters because KurrentDB keeps writing during the copy.

To restore, stop KurrentDB, copy the files back, and copy `chaser.chk` over `truncate.chk`, so that KurrentDB cuts off
any half-copied data at the end of the log when it starts. Never restore into a running server.

## Redis can be rebuilt

The projected read models need no backup, because a worker can always copy the events again. NCafe already handles a
Redis that comes back older, from a crash, a deleted key or an old backup. At the next event the worker sees that the
checkpoint is not the one it expected and applies the missing events again.
[Projections and read models](/concepts/projections#when-redis-goes-back-in-time) explains it.

Cashier's menu is the exception. `cashier:product` has no checkpoint, so an old Redis backup brings back an old menu,
and nothing notices. The repair is to give Admin's relay a new subscription group, so it sends every product event
again. [Reset and rebuild data](/operations/reset#recover-cashier-s-menu) shows how.

## RabbitMQ holds messages in flight

NCafe's queues are [quorum queues](https://www.rabbitmq.com/docs/quorum-queues), which are durable, and its messages are
persistent, so they survive a restart. A backup of queued messages is rarely useful, though. Restored later, they
would describe moments that have passed.

Because KurrentDB is NCafe's outbox, a lost queue can be refilled from the events. A new relay group sends every event
again, and each consumer is [idempotent](/concepts/idempotency), so copies it already handled change nothing. Each API
declares its own queues when it starts, so they need no backup either.

## What a restore to an older point breaks

Restore KurrentDB from last night's backup, and every event since then is gone. The rest of the world did not go back
with it.

- **Redis is ahead.** The checkpoints in Redis point past the restored end of the category streams. New events get
  positions the checkpoints already cover, so the projections skip them, and the lists stay wrong without an error.
  After restoring KurrentDB, empty Redis, let the projections rebuild, and recover Cashier's menu.
- **Messages already arrived.** A message about a lost event may still sit in a queue. Barista then makes a ticket for
  an order that Cashier no longer has, and Cashier dead-letters Barista's progress for it as an order it never heard of.
- **Versions repeat.** Cashier keeps the highest version it has seen of each product. If Admin lost its last two edits
  to the latte, its next edit gets a version Cashier already has, and Cashier ignores it.
- **The money moved.** The payment provider charged and refunded cards for orders that no longer exist in NCafe. Nothing
  inside NCafe can find these.

A few NCafe habits soften this. Every handler decides from the state it has stored, so a second copy of a
message changes nothing. If
`OrderChargeRequested` survived but its answer was lost, the next **Take payment** sends the same
[idempotency key](/services/cashier/payment#idempotency-keys), and a provider that honours it returns its first answer
instead of charging again. The rest needs **reconciliation**: comparing NCafe's records with the provider's list of
charges, one by one, and fixing each difference by hand or with a script.

In a real system each service often has its own database. Restoring one of them to an older point makes it disagree
with every other service, so teams try hard never to restore one service alone.

## RPO and RTO

Two numbers say how good a backup plan must be.

- The **recovery point objective**, or RPO, is how much recent data you can afford to lose, measured in time. A nightly
  backup means an RPO of up to a day of orders.
- The **recovery time objective**, or RTO, is how long you can afford to be down while you restore.

Those two answers decide how often to back up, and whether a backup alone is enough.

## High availability

High availability keeps the system running while one server fails, with no restore at all.

| Store | How it is made highly available |
|---|---|
| KurrentDB | A [cluster](https://docs.kurrent.io/server/v26.0/configuration/cluster.html) of three or five nodes. A write counts only when a majority has it, so three nodes survive the loss of one. |
| RabbitMQ | A cluster of three nodes. Quorum queues copy every message to several nodes and keep working while a majority is up. |
| Redis | [Sentinel](https://redis.io/docs/latest/operate/oss_and_stack/management/sentinel/), which watches a primary and its replicas and promotes a replica if the primary fails, or Redis Cluster, which also splits the data across servers. |

Three is the usual minimum: each system accepts a write only when a **majority** of its nodes has it, and one node
out of two is not a majority. High availability is not a backup, though. A bug that deletes data deletes it on every
copy at once.

::: details Deeper: why Cashier's menu would need care on a replicated Redis
Cashier's menu writer asks Redis to confirm that each write is on disk before it acknowledges the message, with
`WAITAOF`. That proof covers one server only, and NCafe refuses to start with a Redis connection string that names more
than one endpoint. Redis copies writes to replicas a moment later, so a failover can lose a write the primary already
confirmed. On a replicated Redis, the writer would also have to wait for a replica, which `WAITAOF`'s second argument
does. [Projections and read models](/concepts/projections#cashier-s-catalog-a-read-model-with-no-checkpoint) explains
the writer.
:::

## Test your restores

An untested backup may not restore. Restore it on another server on a schedule, start NCafe on it, and check that the
orders are there. Time it, too: that time is your real RTO.

## Where NCafe stands today

- Every store is a single server. The [Kedgr](/run/kedgr) manifest runs KurrentDB with `KURRENTDB_CLUSTER_SIZE: "1"`,
  one RabbitMQ node and one Redis server.
- Each store keeps its data in a Docker volume. Kedgr marks the three stores `stateful` and keeps their volumes unless
  you pass `--volumes`.
- Nothing takes a backup. Losing the KurrentDB volume loses every event.

This is fine for a demo, whose data [can be thrown away](/guide/what-is-ncafe#what-ncafe-is-not).

## What NCafe would add first

1. A scheduled backup of KurrentDB's volume, copied to another machine, and a restore that someone tests.
2. A written restore procedure: restore KurrentDB, empty Redis, recover Cashier's menu, check the dead-letter queues.
3. A three-node KurrentDB cluster, then a three-node RabbitMQ cluster, before Redis, which can be rebuilt.

<div class="deeper">

**Go deeper:** [Reset and rebuild data](/operations/reset) covers each repair step, and
[When things go wrong](/operations/failures) shows what happens while a store is down.

</div>

## Learn more

- Kurrent, [Backup and restore](https://docs.kurrent.io/server/v26.0/operations/backup.html)
- Kurrent, [Clustering](https://docs.kurrent.io/server/v26.0/configuration/cluster.html)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
- Redis, [High availability with Redis Sentinel](https://redis.io/docs/latest/operate/oss_and_stack/management/sentinel/)
- Wikipedia, [Disaster recovery](https://en.wikipedia.org/wiki/Disaster_recovery)
