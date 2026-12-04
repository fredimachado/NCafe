# The web UI

::: tip In short
All of NCafe's screens live in one React app in `src/UI/NCafe.Web`. Its four stations are Admin, Cashier, Barista and
Pickup. The app talks to the services only through the gateway. Much of its code keeps the screen right while the data
behind it is still a moment out of date.
:::

## What a single-page app is

A classic website sends a new HTML page from the server for every click. A
[single-page application](https://developer.mozilla.org/en-US/docs/Glossary/SPA), or SPA, works differently. The
browser loads one HTML page and one bundle of JavaScript once. From then on, that JavaScript draws each screen itself
and asks the server only for data, as [JSON](https://developer.mozilla.org/en-US/docs/Learn_web_development/Core/Scripting/JSON).

In NCafe, going from Cashier to Barista does not load a new page. The app swaps the screen in the browser and asks the
Barista API for its open orders.

## The tools it is built with

| Tool | What it is | What NCafe uses it for |
|---|---|---|
| [React](https://react.dev/learn) | A library for building screens from **components**, functions that return what part of the screen should look like | Every page, dialog and button |
| [TypeScript](https://www.typescriptlang.org/docs/) | JavaScript with types, checked before the app runs | All the code. `npm run build` fails on a type error |
| [Vite](https://vite.dev/guide/) | A dev server and build tool | Serves the app while you work and reloads it when you save. Bundles it into `dist` for production |
| [Tailwind CSS](https://tailwindcss.com/docs) and [shadcn/ui](https://ui.shadcn.com/docs) | Styling classes, and ready-made components built on [Radix](https://www.radix-ui.com/primitives/docs/overview/introduction) | Layout, colors, dialogs, tables, the sidebar |
| [React Router](https://reactrouter.com/) | Maps the address in the browser to a page | `/admin`, `/cashier`, `/barista`, `/pickup` |
| [TanStack Query](https://tanstack.com/query/latest/docs/framework/react/overview) | A cache for server data in the browser | Every GET, polling, and the writes outside the cart |
| [Zod](https://zod.dev/) | Checks that data has the expected shape | Every API answer, every hub message and `config.json` |
| [React Hook Form](https://react-hook-form.com/get-started) | Form state and validation | The product form and the customer name |
| [Sonner](https://ui.shadcn.com/docs/components/sonner) | Toasts, small notices that pop up in a corner and fade | Every success and error message |
| [SignalR client](https://learn.microsoft.com/aspnet/core/signalr/javascript-client) | Microsoft's library for live messages from a .NET server | Live tickets on the Barista page |

React components keep data with **hooks**, functions such as `useState` that let a component remember a value between
draws. NCafe also writes its own hooks, for example `useCart` for the cart and `useOrderHub` for the live connection.
See [react.dev](https://react.dev/reference/react/hooks) for the built-in ones.

## How the app starts

Before the app draws anything, it needs to know where the three APIs are. It reads that from a small file,
`/config.json`, next to the app itself.

```mermaid
flowchart LR
  B["Browser opens the app"] --> C["GET /config.json"]
  C --> V{"Three addresses<br/>present?"}
  V -- yes --> R["Draw the app"]
  V -- no --> E["Show 'NCafe could not start'"]
```

The file holds three addresses, one per service:

```json
{
  "adminBaseAddress": "http://localhost:5050/admin",
  "cashierBaseAddress": "http://localhost:5050/cashier",
  "baristaBaseAddress": "http://localhost:5050/barista"
}
```

`main.tsx` calls `loadConfig` in
[`config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/config.ts), which fetches the
file with the browser cache turned off, checks it with Zod and strips trailing slashes. If the request fails or a key
is missing, the page shows a card titled **NCafe could not start** with the reason, for example
`config.json: missing or invalid "cashierBaseAddress"`.

All three addresses point at the [gateway](/services/gateway), on its `/admin`, `/cashier` and `/barista` routes.

### Where config.json comes from

The same app runs in four setups, and each one produces `config.json` in its own way.

| How you run it | Who writes `config.json` | Gateway address |
|---|---|---|
| `npm run dev` on its own | Vite serves the file in `public/config.json` as it is | `http://localhost:5050` |
| [Aspire](/run/aspire) | A small plugin in `vite.config.ts` builds the file on each request | The gateway address that Aspire passes in |
| [Docker Compose](/run/docker) | A script in the container writes it at startup from environment variables | `http://localhost:5050`, from `.env-local` |
| `npm run preview` | Vite serves the file in `public/config.json` as it is | `http://localhost:5050` |

::: details Deeper: the Aspire and Docker versions
**Aspire.** The AppHost starts the app with `AddViteApp("web-ui", ...)` and `.WithReference(gateway)`
([source](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs)). That reference hands the
Vite process the gateway's address in environment variables named `services__gateway__http__0` and, if the gateway has
one, `services__gateway__https__0`. The `ncafe-dev-config` plugin in
[`vite.config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts) answers
`/config.json` with that address plus `/admin`, `/cashier` and `/barista`. It prefers the https address. If neither
variable is set, it steps aside and Vite serves the static file. The same file reads `PORT`. When it is set, Vite uses
that port and refuses to pick another one. Without it, Vite uses 5173.

**Docker.** The image runs nginx. Before nginx starts, the script
[`40-write-config.sh`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/docker-entrypoint.d/40-write-config.sh)
writes `config.json` from `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` and `BARISTA_BASE_ADDRESS` and prints it to the
log. If any of the three is missing, the script stops and the container does not start. Compose takes the values from
`.env-local`.

**Preview.** The plugin only hooks the dev server, so `npm run preview` always serves the static file.
:::

The browser calls the gateway on a different port from the page, so the gateway must allow it. That browser rule is
called [CORS](https://developer.mozilla.org/en-US/docs/Web/HTTP/CORS). The gateway's `Cors:AllowedOrigins` setting lists
the addresses that serve the app. [Gateway](/services/gateway) has the list for each setup.

## Pages and routes

React Router maps each address to a page
([source](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/router.tsx)).

| Address | Page |
|---|---|
| `/` | Home: a banner and one card per station |
| `/admin` | Admin: the menu |
| `/admin/create-product` | Admin with the **Create product** dialog open, so you can link to it |
| `/cashier` | Cashier: take orders and payment |
| `/barista` | Barista: the queue of tickets |
| `/pickup` | Pickup: ready orders by name |
| anything else | **Page not found**, with **Back to Home** |

Every page shares one layout. A sidebar on the left lists Home and the four stations. It collapses to icons, and
Ctrl+B (Cmd+B on a Mac) toggles it. The header shows where you are, for example "NCafe › Cashier", and the browser tab
title follows it, for example "Cashier · NCafe". A **Choose theme** button in the header offers **Light**, **Dark** and
**System**. The app saves your choice in the browser's
[localStorage](https://developer.mozilla.org/en-US/docs/Web/API/Window/localStorage) under `ncafe-theme`.

## How the app talks to the services

All HTTP calls go through one small function, `apiFetch`
([source](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/api.ts)). It joins a base address
from `config.json` with a path and sends JSON. Unless the caller names a method, it sends a POST when there is a body
and a GET when there is not.

```mermaid
sequenceDiagram
  participant UI as Web UI
  participant GW as Gateway
  participant API as Cashier API
  UI->>GW: POST /cashier/orders/place
  GW->>API: POST /orders/place
  API-->>GW: 202 {version, total}
  GW-->>UI: 202 {version, total}
```

When a request fails, the API answers with a [problem details](https://www.rfc-editor.org/rfc/rfc9457) body, a small
JSON error with a `type`, a `title` and a `detail`. `apiFetch` turns it into an error whose message is the `detail`,
or the `title` if there is no detail. The pages show that message in a toast, so you see the server's own reason.

The Barista page also keeps a live connection open to `{baristaBaseAddress}/orderHub`, using
[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) over
[WebSockets](https://developer.mozilla.org/en-US/docs/Web/API/WebSockets_API). That lets the server push new tickets to
the page. [Live updates](/concepts/real-time) explains the idea.

### Two kinds of 409

Every write to an existing product or order sends back the `version` the screen showed. If someone else changed it in
the meantime, the API refuses with [HTTP 409](https://developer.mozilla.org/en-US/docs/Web/HTTP/Status/409)
and the problem type `/problems/version-conflict`. The app calls this a **version conflict**.

A 409 can also mean a business rule said no, such as placing an empty order. Those have a different problem type. The
app treats them as ordinary errors and shows the reason.

After a version conflict, a page never sends the write again by itself. It reloads, or it drops what you were doing,
and it tells you "... was changed elsewhere". [Versions and conflicts](/concepts/concurrency) explains why.

### Why the screens lag, and what they do about it

Writes and reads take different paths in NCafe. A write stores an event in KurrentDB, the event store. A
[worker](/services/workers), a background program, then updates a [read model](/concepts/projections) in Redis, the
copy of the data that the GET endpoints read. That update takes a
moment. A GET sent right after a write can still return the old data.

If a page simply showed every GET as it came back, things you just did would flicker back. A product you deleted would
reappear, or a name you handed over would return to the Pickup board. Each page has a small rule against that, described
in its section below.

## The query cache

TanStack Query keeps every GET result in a cache in the browser. Each entry has a **query key**, a short list that names
it, such as `['cashier','orders']`. A page asks for a key, and TanStack Query returns the cached data and refreshes it
in the background. A write is a **mutation**.

The app creates the cache with TanStack's defaults
([source](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/main.tsx)). That means data counts as
out of date at once, a page refetches when it opens and when the browser window gets focus again, and an entry you no
longer use is dropped after 5 minutes.

The Cashier Orders list and the Pickup board ask again every 3 seconds. Asking again on a timer is called
[polling](https://en.wikipedia.org/wiki/Polling_(computer_science)). Cashier and Pickup poll because nothing pushes
Barista's progress to them. TanStack Query pauses that polling while the tab is in the background. The Barista page
reloads its list every 10 seconds as a backstop for its live messages.

::: details Deeper: every query key and when it refreshes
| Query key | Request | When it refreshes | Kept after you leave the page |
|---|---|---|---|
| `['admin','products']` | `GET {admin}/products` | On open and focus, and up to 5 times after a write | 5 minutes |
| `['cashier','products']` | `GET {cashier}/products` | On open and focus | 5 minutes |
| `['cashier','orders']` | `GET {cashier}/orders` | Every 3 seconds | Until the tab reloads |
| `['cashier','ready-orders']` | `GET {cashier}/orders/ready` | Every 3 seconds | Until the tab reloads |
| `['barista','orders']` | `GET {barista}/orders` | Every 10 seconds while visible, on show, on reconnect | 5 minutes |
:::

::: details Deeper: retries and merge rules
Only the Cashier menu uses TanStack's default of 3 retries. Every other query sets `retry: false`. On Cashier, Pickup
and Barista the next poll is the retry, so a failing server gets one request per interval and no burst.

Cashier's orders, Pickup and Barista set a `structuralSharing` function. TanStack Query calls it on every write to the
cache, both fetched results and the app's own `setQueryData` calls. The function merges the new data with what the page
already knows, instead of replacing it. Those merges are the lag rules in the sections below.

The two Cashier order queries keep their entries forever (`gcTime: Infinity`), so the lag rules survive a trip to
another page.
:::

## Admin

**What it shows.** A table called **Menu items** with each product's name, description and price. **Name** and
**Price** sort the table; a second click reverses the order. Each row has an edit (pencil) and a delete (bin) button.
With no products, the page shows **No products yet** and **Create your first product**.

| You click | Request | Answer |
|---|---|---|
| **New product**, fill the form, **Create product** | `POST {admin}/products` with `{name, description, price}` | `201`, no body |
| Pencil, change a field, **Save changes** | `PUT {admin}/products/{id}` with `{name, description, price, version}` | `{version}` |
| Bin, then **Delete** | `DELETE {admin}/products/{id}?version=N` | `204` |

The form checks its fields before it sends anything. The name is required and at most 100 characters. The description
is optional and at most 200 characters. The price must be above zero with at most two decimals. **Save changes** stays
disabled until you change a field.

**On a 409.** The toast says "Latte was changed elsewhere" with "Reloading the menu.". The page reloads the products
and closes the edit dialog.

**Against lag.** After a create or an edit, the page reloads the menu until the change shows. After a delete, it hides
the row at once and keeps it hidden.

::: details Deeper: post-write polling and delete hiding
`waitForProducts` in [`products.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/admin/products.ts)
refetches the menu up to 5 times, 600 ms apart, and stops early once the change appears.

- After a create, it waits for a product with that name and an id the page did not know before. Two products can share a
  name, so the name alone is not enough.
- After an edit, it waits for the product's listed `version` to reach the one the `PUT` returned.
- If the projection is slower than that, the next window focus reloads the menu again.

A delete removes the row from the cache before the request goes out, and records the id under the key
`['admin','deleted-product-ids']`. Every later GET filters those ids out. Once a GET no longer lists the product, the
page forgets the id. If the delete fails, the row comes back and a toast shows the reason.
:::

<div class="deeper">

**Go deeper:** [Admin](/services/admin) explains the service behind this page.

</div>

## Cashier

**What it shows.** Three areas:

- The menu, a grid of product buttons. Each shows the product's first letter, name, description and price, and a
  count when it is in the cart.
- **Current order**, the cart, on the right. On a small screen a floating **View order** button opens it from the
  bottom.
- **Orders**, the list of placed orders, under the menu. Each row shows the customer, the items, the total, a payment
  badge, a status badge and the buttons that apply.

The menu comes from `GET {cashier}/products`, Cashier's own copy of Admin's menu. With an empty menu, the page offers
**Go to Admin**.

The buttons on this page send their requests to the Cashier API. Most answers carry the order's new `version`, which
the page sends with its next write.

::: details Deeper: every request the Cashier page sends
All paths go to the Cashier base address.

| You click | Request | Body | Answer |
|---|---|---|---|
| The first product of a new cart | `POST /orders` | `{createdBy: "cashier-1"}` | `{id, version}` |
| A product, or the plus button on a line | `POST /orders/add-item` | `{orderId, version, productId, quantity: 1}` | `{version, name, unitPrice}` |
| The minus button on a line, or the bin and **Remove** | `POST /orders/remove-item` | `{orderId, version, productId, quantity}` | `{version}` |
| **Cancel order** under the cart | `POST /orders/cancel` | `{orderId, version}` | not read |
| **Place order**, a name, **Place order** | `POST /orders/place` | `{orderId, customer: {name}, version}` | `{version, total}` |
| **Charge**, or a test card button | `POST /orders/pay` | `{orderId, version, paymentToken}` | `{version, payment, declineReason}` |
| **Cancel** on a row, then **Cancel order** | `POST /orders/cancel` | `{orderId, version}` | `{version, payment, refundFailureReason}` |
| **Retry refund** on a row | `POST /orders/refund` | `{orderId, version}` | `{version, payment, refundFailureReason}` |
| **Remake** on a row, then **Remake order** | `POST /orders/remake` | `{orderId, version}` | `{version, remake}` |
:::

The **Take payment** dialog has four buttons. **Charge** shows the total, for example **Charge $4.50**, and sends the
token `tok_approve`. **Use declining test card** sends `tok_decline`.
**Use refund-failing test card** sends `tok_refund_fail`. **Pay later** closes the dialog. No real money moves.
[Payment](/services/cashier/payment) explains the fake card gateway.

The Orders list shows buttons by state. **Take payment** appears for an Unpaid or Declined order that is not canceled.
**Remake** appears for a Completed or Handed over order. **Cancel** appears for a Placed, Preparing or Completed order.
**Retry refund** appears for a Canceled order whose money was not returned yet.

### The cart

The cart writes to the server as you click. Your first product creates the order on the server. Each later click adds
or removes items on that order. When you place it, the order already holds its lines.

Every cart write goes through one queue, in click order. Each write waits for the one before it and sends the newest
`version`. The screen changes first, so the cart feels instant. If a write fails, the page undoes only that write's
change and shows a toast such as "Couldn't add Latte" with the server's reason.

**On a 409.** The page empties the cart and shows "This order was changed elsewhere" with "Start the order again.".
Your next product click starts a fresh order.

::: details Deeper: generations, pending adds and stale prices
The code lives in [`use-cart.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/use-cart.ts)
and [`serial-queue.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/serial-queue.ts).

- **One create.** Two fast clicks on an empty cart both go through the queue, so only the first creates the order. The
  second adds to it.
- **Generations.** A generation is the life of one server order in the cart. It ends when you place or cancel the
  order, when a version conflict drops it, or when creating it fails. A write still waiting in the queue from an ended
  generation is never sent. Dialogs opened in that generation close.
- **Stale prices.** The add-item answer carries the name and unit price the order stored. The page writes those over the
  line, so the cart shows what the server will charge even if the menu on screen was old.
- **Pending adds.** While an add on a line is in flight, that line's minus button and **Remove** are disabled, because
  they send the quantity shown. **Place order** in the dialog is disabled too, with "Confirming prices with the order…",
  because the total may still change.
- **A refused place.** If Cashier refuses to place the order for another reason, for example a customer name shorter
  than two characters, the dialog stays open and the cart keeps its lines.
:::

### The Orders list and the answers overlay

The Orders list polls `GET {cashier}/orders` every 3 seconds. That is how a row moves to Preparing and Completed after
a barista clicks Start and Complete. If a poll fails while rows are shown, the list keeps them and says **Not up to date,
retrying**.

Pay, cancel, refund and remake answer with the order's new state. The page shows that answer on the row at once, even
before the read model catches up. Think of it as a sticky note on the row that the page throws away once the list
itself shows the change.

**On a 409** from any of these, the open dialog closes, the list reloads, and the toast says "Sam's order was changed
elsewhere" with "Reloading the orders.". A declined payment is not an error. The dialog stays open with
"Declined: Card declined (test card)." so you can try another card.

::: details Deeper: how the overlay works
[`orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/orders.ts) stores
`{orders, answers}` in the cache.

1. A write answer is saved per field, with the version it produced. The fields are `status`, `payment`,
   `paymentDeclineReason`, `refundFailureReason` and `remake`.
2. `shownOrders` draws a row with a saved field only while the field's version is higher than the row's `version`.
3. `mergeOrders` runs on every poll. Once a row reaches a field's version, it drops that field. Answers for orders the
   list does not show yet stay.
4. If two answers for one field meet, the higher version wins.
5. The page writes answers without changing the cache's "last fetched" time. **Not up to date** therefore still depends
   only on real polls.
:::

<div class="deeper">

**Go deeper:** [Cashier](/services/cashier/) covers the service, and [Cancel and refund](/services/cashier/cancel-and-refund)
and [Remake](/services/cashier/remake) cover those flows.

</div>

## Barista

**What it shows.** One card per open ticket, oldest first. Each card shows the customer, how long ago the order came
in, the items, and **Start** and **Complete** buttons. The age turns amber after 5 minutes and red after 10, and
refreshes every 30 seconds. A started ticket shows a **Preparing** badge and loses its **Start** button. A remade one
shows **Remake**, or **Remake 2** and so on.

A pill in the header shows the state of the live connection, which is **Connecting…**, **Live**, **Reconnecting…** or
**Offline**. A badge next to it counts the open tickets.

| You click | Request | Answer |
|---|---|---|
| (page opens) | `GET {barista}/orders`, and a SignalR connection to `{barista}/orderHub` | the open tickets |
| **Start** | `POST {barista}/orders/started` with `{orderId, version}` | `{version}`, the version to send with Complete |
| **Complete** | `POST {barista}/orders/prepared` with `{orderId, version}` | `201`, no body |

Toasts tell the barista what changed, for example "New order · Sam", "Remake · Sam", "Sam's order was canceled" with
"Stop preparing it.", and "Sam's order is ready" after your own Complete.

**On a 409.** The page hides the ticket, says "Sam's order was changed elsewhere" with "Reloading the orders.", and
reloads once. If that reload cannot run, for example while the network is down, an alert says **Orders may be out of
date** and offers **Retry**.

**Against lag.** This is the hardest page. Tickets arrive from two sources, the GET list and live messages, and either
can be late. The page keeps a ledger of what it learned itself and combines it with each list.

<div class="deeper">

**Go deeper:** [How the Barista board stays right](/services/web-ui/barista-board) walks through the ledger, the
connection and the races it handles.

</div>

## Pickup

**What it shows.** One card per ready order, Completed and Paid, with the customer's name in large type and the
items. A badge in the header counts them. With none, the page shows **No orders ready**.

| You click | Request | Answer |
|---|---|---|
| (every 3 seconds) | `GET {cashier}/orders/ready` | the ready orders, oldest ready first |
| **Hand over** | `POST {cashier}/orders/hand-over` with `{orderId, version}` | `202`, no body |

Pickup is a page of the web UI. Its data comes from the Cashier API, not from a service of its own. A successful hand-over
shows "Handed over to Sam" and takes the card away.

**On a 409.** The card goes away, the board reloads, and the toast says "Sam's order was changed elsewhere" with
"Reloading the board.".

**Against lag.** A poll can still list an order you just handed over. The page remembers the version it handed over and
keeps the card hidden until the list moves past it.

::: details Deeper: stale hiding on the Pickup board
[`ready-orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/pickup/ready-orders.ts)
stores `{orders, movedPast}`. `movedPast` maps an order id to a version.

1. After a hand-over succeeds, or fails with a version conflict, the page records the order's version in `movedPast`.
2. `awaitingPickup` hides every listed order whose version is at or below its `movedPast` entry.
3. `mergePickup` runs on every poll. It drops an entry when the order leaves the list, or when the list shows it at a
   higher version, for example after a remake made it ready again.
4. The cache keeps this forever, so leaving Pickup and coming back does not bring a name back.
5. The reload after a 409 joins a poll already in flight instead of canceling it.
:::

<div class="deeper">

**Go deeper:** [Pickup](/services/cashier/pickup) explains the ready list and the hand-over on the Cashier side.

</div>

## Running in Docker

The [`Dockerfile`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/Dockerfile) builds in two
[stages](https://docs.docker.com/build/building/multi-stage/). The first stage uses Node 24 to run `npm ci` and
`npm run build`. The second copies only the built files into an [nginx](https://nginx.org/en/docs/) image, a small web
server. Compose publishes it on port 5000.

[`nginx.conf`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/nginx.conf) sets a few rules. The
one that matters most sends `index.html` for any address that is not a file, so reloading `/barista` still opens the
app.

::: details Deeper: every nginx rule
| Path | What nginx does |
|---|---|
| `/config.json` | Sends it with `Cache-Control: no-store`, so a browser never keeps an old copy |
| `/assets/` | Lets browsers cache the bundled files for a year. Their names change with each build |
| `/healthz` | Answers `200 Ok`, for a health check |
| any other path | Sends `index.html` if no file matches, so `/barista` works when you reload it |

nginx also compresses JavaScript, CSS and JSON with gzip.
:::

::: details Deeper: the service worker that removes itself
The old Blazor UI installed a [service worker](https://developer.mozilla.org/en-US/docs/Web/API/Service_Worker_API) at
`/service-worker.js`, a script the browser keeps to cache the app for offline use. The React app never registers one.
It ships `public/service-worker.js` only to retire the old worker. A browser that still has the old worker fetches
this file when it checks for an update. On activation, the new file
deletes every cache, unregisters itself and reloads open tabs. nginx sends it with `no-cache` so browsers always fetch
the newest copy. The commit that replaced the Blazor UI describes it as "a worker that retires the cached Blazor app".
:::

## Tests and lint

Run these from `src/UI/NCafe.Web`:

```sh
npm ci
npm run lint
npm test
npm run build
```

| Script | Runs |
|---|---|
| `npm run dev` | The Vite dev server |
| `npm run lint` | [ESLint](https://eslint.org/docs/latest/), a tool that flags risky code patterns |
| `npm test` | [Vitest](https://vitest.dev/guide/) once, all tests |
| `npm run build` | `tsc -b` to type-check, then `vite build` |
| `npm run preview` | Serves the built app from `dist` |

The tests run in [jsdom](https://github.com/jsdom/jsdom), a browser imitation that runs inside Node. They use
[React Testing Library](https://testing-library.com/docs/react-testing-library/intro/) to click buttons and read the
screen the way a user would. The page tests replace the browser's `fetch` with a fake that returns prepared answers.
The Barista page tests also replace the SignalR library with a fake hub. Tests that need the 10 second Barista timer use fake timers.

There are more than 200 tests. The largest groups cover the Barista board, with every order in which messages and GETs
can arrive, and the Cashier cart, payment, cancel, refund and remake flows. One test starts a real Vite server to check that
`/config.json` uses the gateway address Aspire passes in.

ESLint uses the recommended rules for JavaScript, TypeScript and React hooks
([config](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/eslint.config.js)). The
[pull request workflow](/contributing/ci) runs all four commands on every pull request to `main`.

<div class="deeper">

**Go deeper:** The [source folder](https://github.com/fredimachado/NCafe/tree/main/src/UI/NCafe.Web) has the code.
[Try it out](/run/try-it) walks through every page.

</div>

## Learn more

- React, [Quick start](https://react.dev/learn)
- TanStack Query, [Overview](https://tanstack.com/query/latest/docs/framework/react/overview) and
  [Caching](https://tanstack.com/query/latest/docs/framework/react/guides/caching)
- Vite, [Getting started](https://vite.dev/guide/)
- MDN, [Single-page application](https://developer.mozilla.org/en-US/docs/Glossary/SPA)
