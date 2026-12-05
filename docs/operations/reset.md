# Reset and rebuild data

::: tip In short
NCafe keeps its data in three stores that refer to each other: KurrentDB, RabbitMQ and Redis. To start over, you
reset all three together. This page explains why, shows the full reset for Docker Compose and for Aspire, and covers
three smaller repairs. These are emptying Redis, rebuilding one list, and refilling Cashier's menu.
:::

::: warning NCafe has no data upgrades
NCafe is a demo, so it never converts old data to a new format. When a change alters the shape of an event, a message
or a read model, data stored before the change may not fit. For example, Barista's progress messages gained a `Remake`
field, and Cashier dead-letters a queued progress message without it. When the data format changes, do a
[full reset](#full-reset-with-docker-compose).
:::

## Which repair do you need?

```mermaid
flowchart LR
  Q{What do you want?} -- "start over, or the data format changed" --> F[Full reset of all three stores]
  Q -- "one list is wrong or empty" --> R[Rebuild that read model]
  Q -- "the Cashier menu is missing products" --> M[Recover Cashier's menu]
  Q -- "every list is wrong" --> E[Empty Redis, then recover the menu]
```

## Why the three stores go together

Think of the café's paperwork. There is the order book, where every order is written down for good. There is a
whiteboard copied from the book, with a note in the corner that says "copied up to line 41". There is a runner with a bookmark
that says "delivered up to line 41", and a few tickets still on their way to the bar.

NCafe has the same four things:

- **KurrentDB holds the events**, the order book. It is the source of truth. It used to be called EventStoreDB, so the
  code and settings say `EventStore`.
- **Redis holds the read models**, the whiteboard. These are the ready-made lists that screens show. Next to each read
  model, the **projection**, the code in a worker that copies events into it, writes a **checkpoint**. That is the
  position in KurrentDB of the last event it copied. [Projections and read models](/concepts/projections) explains this.
- **KurrentDB also holds each relay's position**, the bookmark. Each outbox relay's subscription group remembers which
  events it has already sent to RabbitMQ. [The outbox](/concepts/outbox) explains this.
- **RabbitMQ holds messages in transit**, the tickets on their way. Each one is about an order or a product that lives in
  KurrentDB.

One more piece is special. Cashier's copy of the menu, `cashier:product` in Redis, is built from Admin's messages, not
from events. It has no checkpoint, so nothing can rebuild it by itself.

These positions only make sense together. Reset one store and keep the others, and they point at things that no
longer exist:

| You wipe | What goes wrong |
|---|---|
| KurrentDB only | The checkpoints in Redis still say "up to position 41". The projections skip the new events until they pass that position, and the lists show old data. |
| RabbitMQ only | Messages the relays had sent but nobody had handled are gone. The relays will not send them again, because their positions are already past them. Barista never sees those orders. |
| KurrentDB and Redis, not RabbitMQ | Barista still receives the queued messages and creates tickets for orders that Cashier no longer has. |
| Redis only | The projected lists rebuild themselves. Cashier's menu stays empty, because the Admin relay has already sent every product and will not send them again. See [Empty Redis alone](#empty-redis-alone). |

## Full reset with Docker Compose

Compose keeps each store's data in a named [volume](https://docs.docker.com/engine/storage/volumes/), a folder that
Docker manages and that outlives the container. `down -v` removes the containers together with this project's volumes.
These commands run from the repository's root folder and are the same in Bash and PowerShell:

```sh
docker compose -f infrastructure-compose.yaml down -v
docker compose -f infrastructure-compose.yaml up -d
```

If the APIs, workers and web UI also run in Compose, name both files so that everything stops and starts together:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml down -v
docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build
```

If you run the APIs and workers yourself with `dotnet run`, stop them before the reset and start them again after it,
so that they start from the empty stores.

If you started Compose with `-p` to choose a project name, pass the same option to every command here. Compose finds
the project's own volumes by that name.

## Full reset with Aspire

[Aspire](/run/aspire) also keeps each store's data in a volume. The AppHost, the project that tells Aspire what to
start, asks for one per store, so there are three. Their names look like `ncafe.apphost-<hash>-eventstore-data`,
`ncafe.apphost-<hash>-rabbitmq-data` and
`ncafe.apphost-<hash>-redis-data`, where `<hash>` is a short code Aspire adds.

1. Stop the AppHost. If you started it with `aspire run`, press Ctrl+C in its terminal. If you started it with
   `aspire start`, run `aspire stop`. In an IDE, stop the run.
2. List the volumes to get their exact names:

   ```sh
   docker volume ls --filter name=ncafe.apphost
   ```

   If the list shows more than one `<hash>`, each set comes from a different folder you ran NCafe from, such as a
   second clone. To see which set this folder uses, run `aspire describe eventstore --format Json` before step 1,
   while NCafe is still running, and look under `volumes`.
3. Remove all three in one command, with the names from the list:

   ```sh
   docker volume rm ncafe.apphost-<hash>-eventstore-data ncafe.apphost-<hash>-rabbitmq-data ncafe.apphost-<hash>-redis-data
   ```
4. Start the AppHost again. Aspire creates new, empty volumes.

[Persist data with volumes](https://aspire.dev/fundamentals/persist-data-volumes/) explains how Aspire uses volumes.

## Empty Redis alone

Redis holds only copies, so you can empty it without losing a single order. The command is `FLUSHALL`, which deletes
every key. With Docker Compose:

```sh
docker compose -f infrastructure-compose.yaml exec redis redis-cli FLUSHALL
```

Under Aspire, find the Redis container with `docker ps --filter name=redis` and run
`docker exec <container> redis-cli FLUSHALL`. If Redis answers `NOAUTH Authentication required.`, add `-a <password>`
after `redis-cli`. The password is part of `ConnectionStrings__redis`, which the dashboard lists with the environment
variables of any API.

Then restart the three workers. Each projection finds no checkpoint, reads its stream from the first event, and fills
its read model again. A projection you do not restart also notices, but only at the next event of its service.

Cashier's menu stays empty. Follow [Recover Cashier's menu](#recover-cashier-s-menu) next.

## Rebuild one read model

Sometimes one list is wrong and you want to build it again from the events. Each projected read model is one Redis
key, and one worker fills it:

| Redis key | Shown on | Filled by |
|---|---|---|
| `admin:product` | The Admin page | `admin-worker` |
| `cashier:order` | The Cashier Orders list and the Pickup board | `cashier-worker` |
| `barista:baristaOrder` | The Barista page | `barista-worker` |

Delete the key, then restart its worker. For `cashier:order`:

::: code-group
```sh [Docker Compose]
docker compose -f infrastructure-compose.yaml exec redis redis-cli DEL cashier:order
docker restart ncafe-cashier-worker
```
```sh [Aspire]
docker exec <redis container> redis-cli DEL cashier:order
aspire resource cashier-worker restart
```
:::

If the worker runs in your own terminal, stop it and run it again. Instead of a restart you can also cause one new
event, such as placing an order. The projection then sees that its checkpoint is gone, logs an error saying the read
side changed, and starts again from the first event.

The list is empty or partial for a moment while the projection catches up. This works because a projection only ever
copies from KurrentDB, and the events are all still there.

`cashier:product` is not in the table. Deleting it empties Cashier's menu, and only the recovery below fills it again.

## Recover Cashier's menu

Cashier's menu is built from Admin's product messages. Admin's relay sends each product event once and then moves its
position past it. So if the menu is lost, nothing sends the products again by itself.

The menu is hard to lose by accident. Cashier waits until Redis has written each menu change to disk before it
acknowledges the message, so a Redis crash keeps every acknowledged change. You lose it when you empty Redis, delete the
key, remove Redis's volume without the others, or restore Redis from an old backup.

To get it back, make Admin's relay send every product event again under a new subscription group:

1. Check that Admin's events still exist, that is, KurrentDB was not reset. If it was, there is nothing to resend, and
   you need a [full reset](#full-reset-with-docker-compose) instead.
2. Make sure the Cashier API is running, so its product queues exist. Under Aspire, `admin-worker` already waits for it.
3. Give `admin-worker` a group name it has never used, such as `admin-outbox-relay-2`. Set
   `EventStore:OutboxRelay:GroupName` in
   [src/Admin/NCafe.Admin.Worker/appsettings.json](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/appsettings.json),
   or set the environment variable `EventStore__OutboxRelay__GroupName`. The Compose images copy the published files,
   so after editing `appsettings.json` there, run the build script again and start with `--build`, as
   [Run with Docker Compose](/run/docker) shows.
4. Restart `admin-worker`. The relay creates the new group from the first event of `$ce-product` and sends every create,
   edit and delete again.

Cashier keeps the highest revision of each product, deletes included, so the menu ends up exactly as Admin has it.
Repeated messages change nothing.

Do not delete the old group. Its parked events stay where you can read them, as [Parked events](/operations/parked-events)
explains. You can keep the new group name from now on. If you switch back later, the old group resends the events it
has not acknowledged, which is harmless.

<div class="deeper">

**Go deeper:** [Projections and read models](/concepts/projections) explains checkpoints and why a projection can
always rebuild. [Product catalog](/services/cashier/catalog) explains why Cashier's menu has no checkpoint. The
projection code is
[EventStoreProjectionService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreProjectionService.cs).

</div>

A broker that keeps messages after they are read would let Cashier replay the menu instead.
[Queues and logs](/beyond/log-brokers) compares the two kinds of broker.

## Learn more

- Docker, [docker compose down](https://docs.docker.com/reference/cli/docker/compose/down/)
- Docker, [Volumes](https://docs.docker.com/engine/storage/volumes/)
- Redis, [FLUSHALL](https://redis.io/docs/latest/commands/flushall/) and [DEL](https://redis.io/docs/latest/commands/del/)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
