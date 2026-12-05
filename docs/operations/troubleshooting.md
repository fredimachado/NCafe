# Troubleshooting

::: tip In short
This page lists the problems people meet most often when they run NCafe or its tests. Each one has the symptom you
see, the cause, and the fix. The longer explanations live on other pages, and each entry links to them.
:::

## First, see what is running

Most problems come down to one part that is not running. A café with no barista on shift still takes orders, but no
drinks come out. So check first which parts are up:

- Under [Aspire](/run/aspire), open the dashboard's **Resources** page, or run `aspire describe`. Each resource shows
  its state, and the dashboard shows each resource's log.
- Under [Docker Compose](/run/docker), list the containers and read one's log:

  ```sh
  docker compose -f infrastructure-compose.yaml -f services-compose.yaml ps
  docker logs ncafe-cashier-worker
  ```

- When you [run the pieces yourself](/run/standalone), each program logs to its own terminal.
- Under [Berthy](/run/berthy), list the apps and read one's log, or search every service's logs in the
  [Aspire dashboard](/run/berthy#the-aspire-dashboard):

  ```sh
  berthy ps -e dev
  berthy logs cashier-worker -e dev --since 10m
  ```

[What happens when a part fails](/operations/failures) explains what each stopped part does to the café.

## Starting NCafe

### A port is already in use

- **Symptom.** A .NET program stops at startup with an error that it could not bind to its address because the address
  is already in use. Or `docker compose up` fails because a port is already allocated. Or Vite starts the web UI on
  `http://localhost:5174` instead of `http://localhost:5173`.
- **Cause.** A [port](https://en.wikipedia.org/wiki/Port_(computer_networking)) is the number that picks one program on
  a machine, and only one program can listen on each. Something else already holds the port. Often it is a second copy
  of NCafe, such as Compose still running while you start Aspire, or a Redis or RabbitMQ installed on your machine.
  [Ports and URLs](/reference/ports) lists every port NCafe uses.
- **Fix.** Find the program that holds the port and stop it, then start NCafe again. To stop a Compose run, use
  `docker compose -f services-compose.yaml -f infrastructure-compose.yaml down`, which keeps the data.

To see which program holds a port, here `5050`:

::: code-group
```sh [Bash]
# macOS and Linux
lsof -i :5050
# Windows, in Git Bash: the last column is the process id
netstat -ano | grep :5050
tasklist | grep <process id>
```
```powershell [PowerShell]
Get-NetTCPConnection -LocalPort 5050 -State Listen | Select-Object OwningProcess
Get-Process -Id <OwningProcess>
```
:::

Vite moves to the next free port when `5173` is taken and nobody set `PORT`. The page then loads, but the gateway
refuses its requests, because the new address is not one of the origins it allows. Free port `5173` and start
`npm run dev` again. See [Requests fail with a CORS error](#requests-fail-with-a-cors-error).

::: details Deeper: why the gateway uses 5050 and not 5040
The gateway once listened on port 5040 on your machine. On Windows, the Connected Devices Platform service already
listens on 5040, so the gateway could clash with it. The gateway moved to 5050 in its launch profiles, in the Compose
port mapping and in the web UI's `config.json`. Inside its container it still listens on 8080.
:::

### Docker is not running

- **Symptom.** Under Aspire, `eventstore`, `rabbitmq` and `redis` do not start, and the APIs and workers keep waiting
  for them. Under Compose, every `docker compose` command fails because it cannot reach Docker. In the tests, the
  tests in `NCafe.Infrastructure.Tests` that need a container fail, and Testcontainers reports that Docker is not
  running or not configured.
- **Cause.** In every way of running NCafe, KurrentDB, RabbitMQ and Redis run in
  [Docker](https://docs.docker.com/desktop/) containers. They are NCafe's event store, message broker and read-model
  store. The Aspire AppHost, the project that tells Aspire what to start, makes each API and worker wait for the
  stores it uses. `NCafe.Infrastructure.Tests` starts its own containers with
  [Testcontainers](https://dotnet.testcontainers.org/). KurrentDB used to be called EventStoreDB, which is why its
  Aspire resource is named `eventstore`.
- **Fix.** Start Docker Desktop, or the Docker engine on Linux, and wait until `docker info` answers without an error.
  Then start NCafe or the tests again. Every other test project runs without Docker. See
  [Run only part of the tests](/contributing/checks#run-only-part-of-the-tests).

### The page says "NCafe could not start"

- **Symptom.** The web UI shows a card titled **NCafe could not start** with one line under it, such as:
  - `config.json: request failed (404)`, or another status code
  - `config.json: missing or invalid "adminBaseAddress"`, or `cashierBaseAddress` or `baristaBaseAddress`
  - an error from the browser saying the text is not valid [JSON](https://www.json.org/)
- **Cause.** Before it shows any page, the web UI loads `/config.json` from its own address. The file must hold the
  gateway addresses for Admin, Cashier and Barista, each a non-empty string. Who writes the file depends on how you run
  it:

  | How the web UI runs | Where `/config.json` comes from |
  |---|---|
  | `npm run dev` on its own, or `npm run preview` | [`public/config.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json), which points at `http://localhost:5050` |
  | Under Aspire | The Vite plugin `ncafe-dev-config` builds it from the gateway address Aspire passes in |
  | In Docker | `40-write-config.sh` writes it when the container starts, from `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` and `BARISTA_BASE_ADDRESS` |

- **Fix.** Open `/config.json` on the web UI's address, for example `http://localhost:5173/config.json`, and compare
  it with the expected shape below. Fix the source for your setup, then reload. The web UI fetches the file with
  `cache: 'no-store'`, so a reload always gets the new one.

```json
{
  "adminBaseAddress": "http://localhost:5050/admin",
  "cashierBaseAddress": "http://localhost:5050/cashier",
  "baristaBaseAddress": "http://localhost:5050/barista"
}
```

In Docker, a missing variable stops the container at start instead. Its log says, for example,
`Set ADMIN_BASE_ADDRESS to the Admin API base address`. The card only covers `config.json`. If the file loads but the
gateway is down, each screen shows its own loading error instead.
[Where config.json comes from](/services/web-ui/#where-config-json-comes-from) has the details.

## In the browser

### Requests fail with a CORS error

- **Symptom.** The screens cannot load their data. The browser's developer console shows requests to the gateway
  "blocked by CORS policy".
- **Cause.** [CORS](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS) is a browser rule. A page from one
  **origin**, the scheme, host and port such as `http://localhost:5173`, may read answers from another origin only if
  that server says so. The web UI and the gateway have different origins. The gateway allows only the origins in its
  `Cors:AllowedOrigins` setting:

  | Setup | Allowed origins |
  |---|---|
  | Standalone | `http://localhost:5173` |
  | Docker Compose | `http://localhost:5000` and `http://localhost:5173` |
  | Aspire | The `web-ui` endpoint, set by the AppHost |
  | Berthy | The web UI's public address, set by the environment's overlay |

  Common ways to end up outside the list:
  - You opened the web UI as `http://127.0.0.1:5173`. To the browser, that is a different origin from
    `http://localhost:5173`.
  - Vite started on another port because `5173` was taken. See [A port is already in use](#a-port-is-already-in-use).
  - `config.json` points straight at an API, such as `http://localhost:5010`. The APIs send no CORS headers at all.
    Only the gateway does.
- **Fix.** Open the web UI at an allowed address, and point `config.json` at the gateway. Under Aspire, open the web UI
  from the dashboard's link. To allow another origin, add it to the list. For a standalone gateway, set an extra
  environment variable such as `Cors__AllowedOrigins__1=http://localhost:5174` before `dotnet run`. In Compose, add it
  to the gateway's `environment` in `services-compose.yaml`.

If the setting itself is malformed, the gateway does not start at all. It stops with:

```text
Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with no path or trailing slash, for example http://localhost:5173.
```

A value such as `http://localhost:5173/`, with a trailing slash, is enough to cause this.
The [gateway page](/services/gateway#cors-which-pages-may-call-the-gateway) explains the check.

### Barista requests wait 100 seconds, then fail with 504

- **Symptom.** Under Aspire, the Barista page spins for a long time, then shows "Could not load orders". A request
  such as `GET /barista/orders` ends with
  [504 Gateway Timeout](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/504) after about 100 seconds.
- **Cause.** Every Barista copy is stopped. Aspire puts a proxy in front of the Barista API, and that proxy holds the
  gateway's connection open instead of refusing it. The gateway waits for 100 seconds, the default activity timeout of
  YARP, the library the gateway is built on, and then answers 504.
- **Fix.** Start a `barista-api` copy from the dashboard, then retry. New orders waited in Barista's queues, so the
  copy picks them up when it starts.
- **Why 100 seconds.** Nothing in NCafe sets a shorter limit.
  [Calling another service directly](/beyond/calling-services) explains why every layer of a real system needs a timeout.

[When no Barista copy is running](/services/gateway#when-no-barista-copy-is-running) and
[Both copies stop](/operations/failures#both-copies-stop) have more.

### Cashier shows no products

- **Symptom.** The Cashier page shows **No products yet** and "Add products to the menu in Admin, then come back to
  take orders.", with a **Go to Admin** button, while Admin lists products. Or a product you just created or changed
  in Admin does not appear on Cashier.
- **Cause.** Cashier keeps its own copy of the menu, the Redis key `cashier:product`. Only Admin's product messages
  fill it. `admin-worker`'s [outbox relay](/concepts/outbox) publishes them to RabbitMQ, and the Cashier API receives
  them. If any link in that chain is stopped or failed, Cashier's copy falls behind:
  - `admin-worker` is not running.
  - The Cashier API is not running. The messages wait in queues such as
    `cashier-service.admin.product_created_message`.
  - RabbitMQ was down, or Cashier's queues did not exist yet, for longer than the relay retries. The relay then
    [parks](/operations/parked-events) the events, which means it sets them aside until someone replays them.
  - The Cashier API could not save a product, for example because Redis was down, and moved the message to a
    [dead-letter queue](/operations/dead-letters), a side queue for messages that could not be handled.
  - Redis was emptied, or `cashier:product` was deleted. Nothing rebuilds it by itself.
- **Fix.** Work down this list:
  1. Reload the Cashier page. It loads the menu when you open the page and when you come back to its tab. It does not
     poll.
  2. Check that `admin-worker`, the Cashier API and RabbitMQ are running.
  3. Look in `cashier-service.admin.product_created_message.dead-letter` and the `changed` and `deleted` ones. Move
     any messages back, as [Dead-lettered messages](/operations/dead-letters#move-messages-back) shows.
  4. Check `$ce-product` and `admin-outbox-relay` for parked events, and replay them, as
     [Parked events](/operations/parked-events#replay-parked-events) shows.
  5. If Redis was emptied, follow [Recover Cashier's menu](/operations/reset#recover-cashier-s-menu).

[Product catalog](/services/cashier/catalog) explains why Cashier keeps a copy.

### An order stays Placed

- **Symptom.** The Cashier page's Orders list shows an order as **Placed** long after the barista should have started
  it. The list reloads every 3 seconds, so a short delay is normal.
- **Cause.** Cashier's order status changes only when Barista's progress comes back.
  `OrderPreparationStartedMessage` moves the order to Preparing, and `OrderPreparedMessage` moves it to Completed.
  That is a round trip through two workers, RabbitMQ twice, and both APIs, and any stopped part halts it.
- **Fix.** Open the Barista page and find the order's ticket. What you see there tells you where the trip stopped.

```mermaid
flowchart TB
  subgraph there ["The order goes to Barista"]
    direction LR
    CA["Cashier API"] --> CW["cashier-worker<br/>relay"]
    CW --> Q1[("order_placed<br/>queue")]
    Q1 --> BA["Barista API"]
  end
  subgraph back ["The progress comes back"]
    direction LR
    BW["barista-worker<br/>relay"] --> Q2[("progress<br/>queues")]
    Q2 --> CA2["Cashier API"]
    CA2 --> P["cashier-worker<br/>projection"]
    P --> R[("cashier:order<br/>in Redis")]
  end
  there --> back
```

| On the Barista page | Where it stopped | What to check |
|---|---|---|
| No ticket for the order | Before Barista | `cashier-worker` and at least one Barista copy are running, and RabbitMQ is up. Messages waiting in `barista-service.cashier.order_placed_message` mean no Barista copy reads them. Check its dead-letter queue, and parked events in `$ce-order` and `cashier-outbox-relay`. |
| A new ticket | Nowhere | Nobody started it yet. Click **Start**, then **Complete**. |
| Started, or already gone because it was completed | On the way back | `barista-worker`, the Cashier API and `cashier-worker` are running. Check the dead-letter queues of `cashier-service.barista.order_preparation_started_message` and `cashier-service.barista.order_prepared_message`. |

On a brand-new RabbitMQ under Aspire, `cashier-worker` can start before any Barista copy has created its queues. Its
relay retries until one has, so early orders reach Barista a little late.

A progress message queued before Barista's messages gained their `Remake` field is dead-lettered at once. That means
old data, and the fix is a [full reset](/operations/reset). The same checks apply to an order that stays
**Preparing**.

### A screen says "changed elsewhere"

- **Symptom.** A message pops up on one of the screens:

  | Screen | Message |
  |---|---|
  | Admin | "{product} was changed elsewhere", "Reloading the menu." |
  | Cashier, the cart | "This order was changed elsewhere", "Start the order again." |
  | Cashier, the Orders list and Take payment | "{customer}'s order was changed elsewhere", "Reloading the orders." |
  | Pickup | "{customer}'s order was changed elsewhere", "Reloading the board." |
  | Barista | "{customer}'s order was changed elsewhere", "Reloading the orders." |

- **Cause.** Each change a screen sends carries the version of the item it last saw. If the stored item has a newer
  version, the API refuses the change with [409 Conflict](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/409),
  problem type `/problems/version-conflict`, and a detail such as "Order '...' was changed by someone else." This is
  [optimistic concurrency](https://en.wikipedia.org/wiki/Optimistic_concurrency_control). Either another screen
  changed the item first, or this screen's list is behind the stored events.
- **Fix.** Once in a while is normal. The screen reloads, and you try again with the fresh data. The screens never
  resend a refused change by themselves. If it happens every time for the same item, the list is behind. Check that
  the worker that fills it runs and logs no [projection](/concepts/projections) errors. Admin's list comes from `admin-worker`, Cashier's and
  Pickup's from `cashier-worker`, and Barista's from `barista-worker`. If one list stays wrong,
  [rebuild that read model](/operations/reset#rebuild-one-read-model).

If the Barista page cannot reload after a conflict, it shows **Orders may be out of date** and "An order was changed
elsewhere.", with a **Retry** button. [Versions and conflicts](/concepts/concurrency) explains versions and the two
kinds of 409.

## Data

### Redis runs without its append-only file

- **Symptom.** Product messages land in Cashier's dead-letter queues, such as
  `cashier-service.admin.product_created_message.dead-letter`, and the Cashier API logs errors that mention
  `WAITAOF`. The Cashier menu may still look right.
- **Cause.** Before it acknowledges a product message, Cashier waits until Redis has written the change to disk. It
  asks with the Redis command [`WAITAOF`](https://redis.io/docs/latest/commands/waitaof/), which needs Redis's
  append-only file, the log Redis writes every change to. A Redis started without `--appendonly yes`, such as a plain
  `docker run redis` or a Redis installed on your machine, refuses the command. The write itself is already applied,
  so the menu can show the product, but Cashier treats the message as failed. It tries four times, then dead-letters it.
- **Fix.** Run Redis with `--appendonly yes --appendfsync everysec`, as
  [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) and the
  AppHost do. Check with `redis-cli CONFIG GET appendonly`, which should answer `yes`. Then move the dead-lettered
  messages back, as [Dead-lettered messages](/operations/dead-letters#move-messages-back) shows.

[Redis persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) explains the
append-only file.

### Old or missing data after a partial reset

- **Symptom.** After you deleted one store's data, the lists show old orders, skip new ones, or stay empty. Barista
  shows tickets for orders Cashier does not have. Cashier's menu is empty.
- **Cause.** KurrentDB, RabbitMQ and Redis refer to each other. Redis keeps each projection's position in KurrentDB,
  and RabbitMQ holds messages about orders and products in KurrentDB. Wipe one and keep the others, and they point at
  things that no longer exist:

  | You wiped | What goes wrong |
  |---|---|
  | KurrentDB only | The projections skip new events until they pass their old positions. |
  | RabbitMQ only | Orders already sent but not yet received are lost. |
  | KurrentDB and Redis | Barista still gets queued messages for orders Cashier no longer has. |
  | Redis only | The projected lists rebuild themselves, but Cashier's menu stays empty. |

- **Fix.** Reset all three stores together. With Docker Compose, from the repository root:

  ```sh
  docker compose -f infrastructure-compose.yaml down -v
  docker compose -f infrastructure-compose.yaml up -d
  ```

  Under Aspire, stop the AppHost and remove the three volumes `ncafe.apphost-<hash>-eventstore-data`,
  `-rabbitmq-data` and `-redis-data` together. If you only emptied Redis on purpose, follow
  [Recover Cashier's menu](/operations/reset#recover-cashier-s-menu) instead.

[Reset and rebuild data](/operations/reset) explains why the three stores go together, with every command.

## Tests

### Pact tests fight over a port

- **Symptom.** A provider contract test fails. That is a [Pact](/concepts/contract-testing) test that checks the
  messages a service sends, and its name starts with `PublishedMessages_Satisfy`. The error says "Unable to start the
  internal messaging server", and on Windows the exception inside it reads "Access is denied". Or it fails with:

  ```text
  Timed out after 00:02:00 waiting for the Pact message verifier mutex.
  ```

- **Cause.** During a provider test, PactNet 5.1.0 starts a small HTTP server. It picks a free port by scanning up from
  49152 and moves on when that port is taken. On Windows, a start that races another process can still fail with
  "Access is denied", which PactNet does not retry. The Admin, Barista and Cashier test projects can run at the same
  time. NCafe prevents this with a named
  [mutex](https://learn.microsoft.com/dotnet/standard/threading/mutexes), `Global\NCafe.PactMessageVerifier`, a lock
  that one process holds at a time. `PactFiles.VerifyExclusively` takes it around every provider verification, so the
  three take turns. It waits up to two minutes for it.
- **Fix.**
  - For the port error, make sure every provider test verifies inside `PactFiles.VerifyExclusively`. A new test that calls
    PactNet's verifier directly skips the lock.
  - For the timeout, another test process held the lock for more than two minutes, for example a test paused in a debugger or
    a test host that hung. Stop it and run the tests again. If a process died while it held the lock, the next one
    takes the lock over by itself.

[Change a message contract](/contributing/contracts#the-verifier-mutex) explains the mutex, and
[contract testing](/concepts/contract-testing) explains the tests.

<div class="deeper">

**Go deeper:** [What happens when a part fails](/operations/failures) walks through each failure and what fixes itself.
[Dead-lettered messages](/operations/dead-letters) and [Parked events](/operations/parked-events) show how to look
inside the queues and the relays.

</div>

## Learn more

- MDN, [Cross-Origin Resource Sharing (CORS)](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS)
- Aspire, [Dashboard overview](https://aspire.dev/dashboard/overview/)
- RabbitMQ, [Management plugin](https://www.rabbitmq.com/docs/management)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
