# How the Barista board stays right

::: tip In short
The Barista page learns about tickets from two places. One is a list it reads with `GET /orders`. The other is live
messages the server pushes to it. Either one can be late, and they can arrive in any order. This page explains the few
rules the board uses to combine them, one small step at a time.
:::

## The problem in plain words

Picture the barista's station. A printer in the office prints the list of open orders every few seconds, but the
printer runs a little behind. At the same time, a runner shouts each new order the moment it comes in. Sometimes the
shout comes before the printout, sometimes after.

A barista who trusted only the printout would ignore a shouted order until the next print. A barista who trusted only
the shouts would never notice one they missed. So a good barista keeps a notepad. They write down what they heard and
what they did, and check each new printout against it.

The Barista page does exactly that. The notepad is called the **ledger**.

### Why the list and the messages disagree

Three things in NCafe make this necessary.

1. **The list lags.** `GET /orders` reads Barista's [read model](/concepts/projections), a copy of the open tickets in
   [Redis](https://redis.io/), a fast in-memory database, under the key `barista:baristaOrder`. A background program, `barista-worker`, updates it after each event is
   stored. For a moment after any change, the list is behind.
2. **Messages and GETs race.** The server pushes a message the moment it stores a change. A GET may be on its way at
   the same time. Either can reach the page first.
3. **Two copies, many tabs.** The Barista API runs as [two copies](/services/barista/replicas). Each GET can reach
   either copy. Both read the same Redis, but two GETs a moment apart can read before and after the same update. Several
   Barista tabs can also click Start and Complete on the same ticket.

If the page showed only the newest list, a ticket that just arrived would vanish for a few seconds, and a ticket you
just completed would pop back. If it showed only messages, one missed message would leave the board wrong for good.

## A list plus a notepad

```mermaid
flowchart LR
  G["GET /orders"] --> L["Fetched list"]
  H["Live messages"] --> N["Ledger"]
  W["Your Start and Complete"] --> N
  L --> O["openOrders"]
  N --> O
  O --> T["Tickets on screen"]
```

The page keeps everything in one entry of its [TanStack Query](https://tanstack.com/query/latest/docs/framework/react/overview)
cache, the browser-side store for server data. The entry has four parts:

| Part | What it holds |
|---|---|
| `fetched` | The list from the newest-sent GET that came back |
| `listed` | The newest copy of each ticket that any GET has shown |
| `ledger` | What this page learned on its own, from messages and its own clicks |
| `gets` | The GET log: which GETs the page sent, and the newest one that failed |

A function called `openOrders` combines them into the tickets you see. All of this lives in
[`orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/orders.ts).

## Versions, briefly

Barista stores each ticket as a **stream**, a list of events in KurrentDB, the event store. Each ticket has a
`version`, the position of the last event in its stream. A higher version means a newer copy of the same ticket.

- **Start** stores one event and answers with the new version.
- **Complete** stores one event, `OrderPrepared`, so the completion sits at the version sent plus one.
- A **remake** reopens the ticket at a higher version and raises its `remake` number.

The page compares versions all the time. [Versions and conflicts](/concepts/concurrency) explains them in general.

## The ledger

The ledger has a counter called `clock`. Every change to the ledger adds one to it. It is not a time of day. It only
says which change came first.

| Ledger part | What it remembers | Who fills it |
|---|---|---|
| `announced` | The newest copy of each ticket the server pushed, and the clock when it arrived | `ReceiveOrder` and `OrderStarted` messages |
| `started` | Starts this page saw confirmed | Your **Start** |
| `completed` | For each ticket, the highest version a completion wrote | Your **Complete**, and `OrderCompleted` messages |
| `canceled` | Tickets the server said were canceled. This is final | `OrderCanceled` messages |
| `conflicted` | Tickets whose write got a version conflict, with the clock and the version sent | Your **Start** or **Complete** |

A message the page already knows changes nothing. It does not touch the cache and does not show a toast, the small
notice that pops up in a corner of the page. So a message delivered twice is harmless.

## The GET log

Each GET gets a send number, `sent`, and remembers the ledger clock at the moment it was sent, `since`. The log keeps the
highest of each, and the newest GET that failed.

The send number fixes one problem. TanStack Query can store an older GET's answer after a newer one. The page always
keeps the list that was **sent** last, not the one that **arrived** last.

The `since` number fixes another. It tells the page which ledger changes the list could already know about. A message
that arrived after a GET was sent is newer than that GET's list.

::: details Deeper: the first GET's number
The very first GET, sent while the cache is empty, gets number 1 and is not written to the log. Writing it would end the
query's loading state too early. Every later GET is written to the log before it is sent and gets number 2 or more. A
second "first" GET can only be sent after the first one was canceled, so two GETs with number 1 can never both be
stored. The log stays with the cache entry, so a reopened page or a hot reload sees every GET sent before it. A hot
reload is the dev server swapping in changed code without reloading the whole page.
:::

## How the board is drawn

`openOrders` builds the board in small steps.

1. Start with the newest-sent list. For each ticket in it, use the newest copy any GET has shown.
2. Add a ticket the server pushed that this list lacks, but only if the push came after the list was sent, and no GET
   has shown that version or a newer one.
3. If a pushed copy or a confirmed start is newer than a ticket on the board, show the newer copy. A start never adds a
   ticket by itself.
4. Remove every ticket whose version is at or below its completion.
5. Remove every canceled ticket.
6. Remove a ticket hidden by a version conflict, until a list sent after the conflict arrives.
7. Sort the rest by when the order was placed, oldest first.

The board also hides a ticket while your own **Complete** for it is in flight.

## Race 1: a new order arrives during a slow GET

Ben's order arrives by message while a GET is out. The GET read the read model before it had Ben.

```mermaid
sequenceDiagram
  participant P as Barista page
  participant A as Barista API
  participant H as Hub
  P->>A: GET /orders, sent at clock 0
  H-->>P: ReceiveOrder Ben, ledger clock 1
  A-->>P: list without Ben
  Note over P: Ben came after this GET was sent, so Ben stays
  P->>A: next GET, sent at clock 1
  A-->>P: list with Ben
  Note over P: the list now shows Ben itself
```

The rule in step 2 keeps Ben on the board. Ben's push has clock 1, which is later than the list's `since` of 0, so the
list could not have known about him.

::: details Deeper: when a newer GET still lacks the ticket
Suppose the next GET is sent after the push, and the read model is still behind, so it also lacks Ben. Now the push is
not newer than the list, and step 2 leaves Ben off. The page believes the newer list. Ben comes back with the first GET
sent after the read model caught up. That GET goes out within one 10 second interval, plus the time of any GET already
in flight at that tick.
:::

## Race 2: you complete a ticket, then an older list arrives

Ana's ticket is at version 4. You click **Complete** while the connection is coming back, and the reload after the
reconnect reads the read model before it saw your completion.

```mermaid
sequenceDiagram
  participant P as Barista page
  participant A as Barista API
  P->>A: POST /orders/prepared, Ana at version 4
  Note over P: Ana hidden while the Complete is in flight
  P->>A: GET /orders after the reconnect
  A-->>P: 201 Created
  Note over P: ledger completed Ana through 5
  A-->>P: list still has Ana at version 4
  Note over P: 4 is at or below 5, Ana stays hidden
```

The toast says "Ana's order is ready". The old list cannot bring Ana back, because step 4 removes every copy at or
below the completion. If Ana is remade later, the remake has a higher version and shows again.

## Race 3: two tabs and one stale click

Two Barista tabs show Ana at version 4. Tab B starts her, which moves her to version 5. Tab A should hear about it
through an `OrderStarted` message, but that message never arrived. This can happen. If the server fails to send it, the
server logs the failure and still answers Tab B.

```mermaid
sequenceDiagram
  participant TA as Tab A
  participant TB as Tab B
  participant A as Barista API
  TB->>A: POST /orders/started, Ana at version 4
  A-->>TB: 202, version 5
  TA->>A: POST /orders/prepared, Ana at version 4
  A-->>TA: 409 version conflict
  Note over TA: hide Ana at version 4 or lower
  TA->>A: one reload, GET /orders
  A-->>TA: Ana at version 5, started
  Note over TA: Ana is back, marked Preparing
```

Tab A never sends the Complete again by itself. The barista sees Ana as **Preparing** and can click **Complete** again,
this time with version 5.

## When a write is refused

The steps behind Race 3, one at a time:

1. A **Start** or **Complete** gets HTTP 409 with the problem type `/problems/version-conflict`.
2. The ledger records the conflict, with the current clock and the version the page sent.
3. The page hides that ticket's copies at or below that version. A newer copy it already holds stays, for example a
   remake, or a start another tab announced.
4. A toast says "Ana's order was changed elsewhere" with "Reloading the orders.".
5. As soon as no GET is running, the page sends one reload. A GET already in flight is not canceled. It finishes, and
   the reload follows it.
6. When a list sent after the conflict arrives, the hiding ends and that list decides.

The page sends one automatic reload per conflict. If it fails, the next 10 second tick or the **Retry** button takes
over. While the reload cannot run, for example while the network is down, an alert says **Orders may be out of date**
with "An order was changed elsewhere.".

::: details Deeper: why the reload is tied to a clock
The effect that sends the reload watches the clock of the newest conflict still waiting, not a yes or no flag. A reload's
answer and a new conflict can land in the same screen update. A flag would stay "yes" through both and miss the second
reload. The clock changes, so the second conflict gets its own reload.

The GET log also records the clock each GET covers. A reload that was sent, even one that failed, counts as that
conflict's reload. So reopening the page does not send a second one.
:::

## When your own Complete fails for another reason

If **Complete** fails without a conflict, the ticket comes back and a toast says "Could not complete Ana's order" with
the server's reason. If the page holds a pushed copy of that ticket, it also gives that copy a new clock. A list sent
before the failure therefore cannot hide the ticket. This only applies to a pushed copy of the same preparation. A
newer pushed copy, such as a remake, keeps the clock it arrived with.

## Live messages

The server sends four kinds of message to every open Barista tab. They go through Redis between the two Barista copies,
so a tab connected to either copy gets all of them.

| Message | Carries | What the page does | Toast |
|---|---|---|---|
| `ReceiveOrder` | The whole ticket | Records it in `announced`, unless the ticket is canceled, already completed at that version, or the page holds that version or newer | "New order · Ana" or "Remake · Ana", only if the page had no copy at that remake or a later one |
| `OrderStarted` | The whole ticket, at the start's version | Records it in `announced` | None. The **Preparing** badge is the news |
| `OrderCompleted` | `{id, version}` | Records the completion | None. The ticket leaving is the news |
| `OrderCanceled` | `{id}` | Records the cancel | "Ana's order was canceled" with "Stop preparing it.", if the ticket was on screen |

`ReceiveOrder` covers a new order, a reopened ticket after a remake, and a repeat of either. The message names the
customer `customer` and the items `orderItems`. The page renames them to match the list.

The page checks each message with [Zod](https://zod.dev/) and ignores one with the wrong shape.

## Reconcile ticks

Messages can be lost, for example while the connection is down. So the page also reloads the list on a timer. This is
called the **reconcile**.

- Every 10 seconds, while the tab is visible, the page asks for the list again.
- If a GET is already running at a tick, the tick joins it. It neither cancels it nor sends a second one.
- A hidden tab skips ticks. When you show it again, it sends one GET.
- After a reconnect, or a restart after the connection closed, the page sends a fresh GET, even in a hidden tab.
- A failed GET is not retried right away. The next tick is the retry.

While GETs fail, an alert says **Could not load orders** with the error and a **Retry** button. Tickets already on
screen stay. Live messages do not clear the alert. The next successful GET does.

::: details Deeper: why the page runs its own timer
TanStack Query has a built-in `refetchInterval`, but it restarts its timer every time the cache changes. On this page,
every live message and every click writes to the cache. A busy board would keep pushing the reload back and might
never reload at all. So the page runs a plain `setInterval` of 10 seconds and calls `refetch` with
`cancelRefetch: false`, which joins a GET in flight. It checks TanStack's `focusManager` to skip ticks while the tab is
hidden.

On a reconnect, the page first cancels any GET in flight, because that GET was sent before the connection came back
and may miss what happened in between. Then it marks the list out of date, which sends a new GET.
:::

## The live connection

The page connects with the [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) JavaScript client,
Microsoft's library for server-to-browser messages. The connection uses a
[WebSocket](https://developer.mozilla.org/en-US/docs/Web/API/WebSockets_API), a connection that stays open so the server
can send at any time. The code is in
[`use-order-hub.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/use-order-hub.ts).

| Setting | Value | Why |
|---|---|---|
| Address | `{baristaBaseAddress}/orderHub`, so `/barista/orderHub` on the gateway | The gateway forwards it to a Barista copy |
| `skipNegotiation` | `true` | Normally SignalR first sends a "negotiate" request, then opens the connection. With two copies, those two requests could reach different copies. Skipping it makes one request |
| `transport` | WebSockets only | Skipping negotiate requires it |
| `withCredentials` | `false` | NCafe has no sign-in, so the connection needs no cookies |
| Automatic reconnect | SignalR's default | Tries again after 0, 2, 10 and 30 seconds, then gives up |
| Restart after close | Every 5 seconds | Keeps trying after automatic reconnect gives up, until you leave the page |

The pill in the page header follows the connection:

```mermaid
stateDiagram-v2
  [*] --> Connecting
  Connecting --> Live: start works
  Connecting --> Offline: start fails
  Live --> Reconnecting: connection drops
  Reconnecting --> Live: reconnected, reload
  Reconnecting --> Offline: 4 tries failed
  Offline --> Live: start works after 5 s
  Offline --> Offline: start fails, wait 5 s
```

The first successful connect does not reload the list, because the page's first GET covers it. Every later reconnect
or restart does, because messages may have been missed while the connection was down.

::: details Deeper: small details in the connection code
- React's [StrictMode](https://react.dev/reference/react/StrictMode) runs effects twice in development. The page queues
  the first start for a moment later, so the first run is cleaned up before it connects.
- A failed start and a close can both ask for a restart. The page keeps only one restart waiting.
- Leaving the page stops the connection and cancels any waiting restart.
:::

## How long the page remembers

The ledger, the GET log and the lists live in one cache entry. TanStack Query drops an entry 5 minutes after no page
uses it, and a browser reload clears everything. So if you leave Barista and come back within 5 minutes, the page still
knows what you completed, still shows a load alert that was showing, and does not resend a conflict's reload.

## Tests

The board has the most tests in the web UI.
[`barista-page.test.tsx`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/barista-page.test.tsx)
drives the real page with a fake server and a fake hub, including every race on this page.
[`orders.test.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/orders.test.ts)
tests the ledger functions directly. Several of its tests replay a set of events, such as a push, a start, a completion
and two GETs, in every possible order and check the board each time.

<div class="deeper">

**Go deeper:** [The web UI](/services/web-ui/) covers the other pages. [Barista](/services/barista/) and
[Two Barista instances](/services/barista/replicas) explain the server side of these messages.
[Live updates](/concepts/real-time) explains SignalR from the start.

</div>

## Learn more

- Microsoft, [ASP.NET Core SignalR JavaScript client](https://learn.microsoft.com/aspnet/core/signalr/javascript-client)
- TanStack Query, [Important defaults](https://tanstack.com/query/latest/docs/framework/react/guides/important-defaults)
- Wikipedia, [Eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency)
- MDN, [The WebSocket API](https://developer.mozilla.org/en-US/docs/Web/API/WebSockets_API)
