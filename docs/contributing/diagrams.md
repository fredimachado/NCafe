# Diagrams and the demo GIF

::: tip In short
The animated flow diagrams, the CQRS diagram, the GIF of the app in use and the screenshots of Berthy's terminal UI
all live in `images/`, and scripts make all of them. To change one, change its script and run it again. Never edit
those files by hand.
:::

## Made by scripts, not by hand

Think of a printed menu board. To change a price, you change the template and print the board again. You do not paint
over the old one, because the next print would bring the old price back.

NCafe's pictures work the same way. Each one comes from a script in
[`tools/`](https://github.com/fredimachado/NCafe/tree/main/tools), and the script rewrites the file in
[`images/`](https://github.com/fredimachado/NCafe/tree/main/images) every time it runs:

| File in `images/` | What it shows | Made by |
|---|---|---|
| `ncafe-order-to-pickup.svg` | From order to pickup | `tools/diagrams/animations.mjs` |
| `ncafe-cancel-and-refund.svg` | Cancel and refund | `tools/diagrams/animations.mjs` |
| `ncafe-remake.svg` | Remake at no charge | `tools/diagrams/animations.mjs` |
| `ncafe-when-things-fail.svg` | When RabbitMQ or a replica fails | `tools/diagrams/animations.mjs` |
| `ncafe-cqrs-event-sourcing.svg` | CQRS and event sourcing, as a still picture | `tools/diagrams/cqrs.mjs` |
| `ncafe-in-action.gif` | Admin, Cashier, Barista and Pickup in use | `tools/demo-gif/record.mjs` |
| `berthy-ui-apps.png`, `berthy-ui-logs.png`, `berthy-ui-server.png` | Berthy's terminal UI on three of its tabs | `tools/berthy-ui/screenshots.mjs` |

This site copies `images/` into its build, so a page links an image as `/images/ncafe-remake.svg`. See [Edit this site](/contributing/docs#diagrams-and-images).

The diagrams are [SVG](https://en.wikipedia.org/wiki/Scalable_Vector_Graphics) files. SVG is an image format written
as text, so it stays sharp at any size. The four flow diagrams move with
[SMIL](https://developer.mozilla.org/docs/Web/SVG/Guides/SVG_animation_with_SMIL), animation tags inside the SVG
itself. They need no JavaScript, so they play in places that block scripts, such as a README on GitHub.

## Change a flow diagram

Edit [`tools/diagrams/animations.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/diagrams/animations.mjs),
then run it with [Node.js](https://nodejs.org/) from the repository root. The command is the same in Bash and
PowerShell:

```sh
node tools/diagrams/animations.mjs
```

It rewrites all four flow SVGs and prints one line per file, with its number of steps, how long one loop lasts and
its size. The script uses only Node's built-in modules, so there is nothing to install first.

Each diagram is a **scenario**, a plain object near the end of the file. Its `file` names the SVG, `title` is the
heading drawn on it, and `steps` is the story, one step at a time. Each step has a `title`, a `text` and a `code`
line shown under the picture, and a list of `flows`, the moving tokens.

::: details Deeper: how a scenario is written
- `N` gives each box its position and size as `[x, y, width, height]`. `R` gives each route between two boxes, named
  `'from>to'`, such as `'pCashier>capi'`, as a list of points.
- A flow names its route in `r`, its kind in `k` and its label in `l`. The kind picks the color: `http`, `event`,
  `msg`, `hub`, `rm` (read model) or `err`. A route that is not in `R` stops the script with `no route ...`.
- `then` changes what a box shows when the token arrives, such as adding an event to a stream. `set` changes a box at
  the start of a step.
- `par: true` starts a flow at the same time as the one before it. `rev: true` runs the route backwards.
  `fail: true` stops the token part of the way and draws a cross.
- A token's trip takes the route's length at 430 pixels a second, kept between 0.55 and 1.5 seconds. A step lasts
  5.5 seconds unless it sets its own `min`, and longer if its flows need more time.
- The loop at the end of the file, `for (const sc of [happy, cancel, remake, resilience])`, lists the scenarios
  to write. Add a new scenario object to that list.
:::

## Change the CQRS diagram

Edit [`tools/diagrams/cqrs.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/diagrams/cqrs.mjs), then run it
from the repository root:

```sh
node tools/diagrams/cqrs.mjs
```

It rewrites `images/ncafe-cqrs-event-sourcing.svg` and prints `ncafe-cqrs-event-sourcing.svg written`. This one does
not move. It is drawn in the same style as the flow diagrams.

## Check and commit a diagram

1. Open the new SVG in a browser and watch one full loop.
2. To see it on this site, run `npm run dev` in `docs/`. That copies `images/` again before the site starts.
3. Commit the script and the SVG together, so the next person who runs the script gets the same picture.

A pull request that changes `images/` runs the [Docs workflow](/contributing/ci#the-docs-workflow), which rebuilds
the site with the new picture.

## Record the demo GIF

[`tools/demo-gif/record.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/demo-gif/record.mjs) records
`images/ncafe-in-action.gif`. It uses [Playwright](https://playwright.dev/), a library that drives a real browser from
code, to click through the running app as a person would. Then [ffmpeg](https://ffmpeg.org/), a command-line tool for
video, turns the recording into a GIF.

```mermaid
flowchart LR
  S["record.mjs"] -- "check and add products" --> G["Gateway"]
  S -- "drives" --> B["Chromium"]
  B -- "clicks through" --> UI["Web UI"]
  B -- "video" --> F["ffmpeg"]
  F -- "writes" --> GIF[("images/<br/>ncafe-in-action.gif")]
```

### What you need

- Node.js, to run the script.
- ffmpeg on your [PATH](https://en.wikipedia.org/wiki/PATH_(variable)), the list of folders your shell searches for
  commands. Check with `ffmpeg -version`.
- Playwright's [Chromium](https://playwright.dev/docs/browsers), the open-source browser behind Chrome. The steps below
  install it.
- NCafe running, with the gateway and the web UI reachable from your machine. [Run it](/run/prerequisites) shows the
  three ways.
- Empty data. The walkthrough creates a product named "Flat white" and an order for Sam, so neither may exist yet.
  Reset KurrentDB, RabbitMQ and Redis together, as [Reset and rebuild data](/operations/reset) shows.

### Run it

From `tools/demo-gif`, install the script's packages and the browser once, then record. The commands are the same in
Bash and PowerShell:

```sh
npm ci
npx playwright install chromium
npm run record -- <web UI URL> <gateway URL>
```

The `--` tells npm to pass the two addresses on to the script. The web UI's address comes first, the gateway's second:

| How NCafe runs | Web UI URL | Gateway URL |
|---|---|---|
| [Docker Compose](/run/docker) | `http://localhost:5000` | `http://localhost:5050` |
| [Standalone](/run/standalone), web UI with Vite | `http://localhost:5173` | `http://localhost:5050` |
| [Aspire](/run/aspire) | The `web-ui` resource | The `gateway` resource |

Under Aspire, read both addresses on the dashboard's **Resources** page, or run `aspire describe`. For Docker
Compose, the full command is:

```sh
npm run record -- http://localhost:5000 http://localhost:5050
```

The script ends by printing `Wrote ` and the path of the GIF. Each run leaves "Flat white" and Sam's order
behind, so reset the data again before the next recording.

### What the script does

1. It reads `/admin/products` and `/cashier/orders` through the gateway. If "Flat white" or any order exists, it
   stops.
2. It creates Latte, Cappuccino and Long black with `POST /admin/products`, skipping any that exist. Then it waits up
   to about 30 seconds for Cashier's menu, `/cashier/products`, to list at least three products.
3. It opens Chromium at 1280 by 720 pixels in light mode and records a video. The video does not show the real mouse
   pointer, so the script draws its own, with a ring on each click.
4. It walks through the app:
   - In **Admin**, it creates Flat white at 4.50, then edits Long black to 4.20.
   - In **Cashier**, it adds Flat white, Latte and Long black, places the order for Sam, clicks the button that
     starts with **Charge** in the payment dialog, and scrolls to the Orders list.
   - In **Barista**, it waits for Sam's ticket, clicks **Start**, then **Complete**.
   - In **Pickup**, it clicks **Hand over to Sam**.
   - Back in **Cashier**, it shows the Orders list.
5. ffmpeg turns the video into a GIF at 8 frames a second, 960 pixels wide, with a palette of 32 colors. The script
   deletes the video and writes `images/ncafe-in-action.gif`.

The script finds buttons by their labels, such as **New product**, **Place order** and **Hand over to Sam**, and
form fields by their `id`, such as `#product-name` and `#customer-name`. If you rename one of them in the web UI,
change the script too.

::: details Deeper: when the recorder stops
| Message | What it means |
|---|---|
| `Usage: npm run record -- <web UI URL> <gateway URL>` | One or both addresses are missing. Check the `--`. |
| `Start from empty data: reset KurrentDB, RabbitMQ and Redis together (see https://fredimachado.github.io/NCafe/operations/reset), then run again.` | "Flat white" or an order already exists. Reset all three stores. |
| `GET /admin/products failed: ...` | The gateway answered with an error. Check the gateway URL and that Admin is running. |
| `Timed out waiting for the Cashier menu to list the seeded products` | Cashier's copy of the menu did not fill. See [Cashier shows no products](/operations/troubleshooting#cashier-shows-no-products). |
| An error that mentions `ffmpeg` and `ENOENT` | ffmpeg is not on your PATH. |

If Playwright says the browser executable does not exist, run `npx playwright install chromium` again.
:::

## Take the Berthy screenshots

[`tools/berthy-ui/screenshots.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/berthy-ui/screenshots.mjs)
takes the three pictures of Berthy's terminal UI on [Deploy with Berthy](/run/berthy#the-terminal-ui): its Apps, Logs
and Server tabs. It writes a tape for [VHS](https://github.com/charmbracelet/vhs), a list of keys that VHS types into a
real terminal, with a screenshot after each tab opens. Then ffmpeg saves each screenshot with a palette of 256 colors,
which keeps every pixel of a terminal and makes the file about half as big.

It needs VHS and the two programs VHS runs, ttyd and ffmpeg, on your PATH. It also needs the `berthy` CLI with a
context for the environment, and every app of that environment running: the pictures show the environment as it is
at that moment. From the repository root, for `dev`:

```sh
node tools/berthy-ui/screenshots.mjs
```

To take them in another environment, put its name after the script. The script ends by printing `Wrote ` and the path
of each picture. The Logs picture follows Barista, the fourth app in the list. Never point it at `aspire-dashboard`:
the dashboard's log holds its login link, token included.

## Redraw the web UI's icons

[`tools/icons/render.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/icons/render.mjs) draws the browser
tab icon and the two icons the [web app manifest](https://developer.mozilla.org/docs/Web/Progressive_web_apps/Manifest)
names, from the coffee mark at the top of the sidebar and the theme's colours. It writes `favicon.ico`, `icon-192.png`
and `icon-512.png` into `src/UI/NCafe.Web/public`. Like the GIF recorder, it uses Playwright's Chromium. From
`tools/icons`:

```sh
npm ci
npx playwright install chromium
npm run render
```

<div class="deeper">

**Go deeper:** [Edit this site](/contributing/docs) explains how pages use these images. The scripts are in
[`tools/diagrams`](https://github.com/fredimachado/NCafe/tree/main/tools/diagrams),
[`tools/demo-gif`](https://github.com/fredimachado/NCafe/tree/main/tools/demo-gif),
[`tools/berthy-ui`](https://github.com/fredimachado/NCafe/tree/main/tools/berthy-ui) and
[`tools/icons`](https://github.com/fredimachado/NCafe/tree/main/tools/icons).

</div>

## Learn more

- MDN, [SVG animation with SMIL](https://developer.mozilla.org/docs/Web/SVG/Guides/SVG_animation_with_SMIL)
- Playwright, [Getting started](https://playwright.dev/docs/intro)
- Playwright, [Browsers](https://playwright.dev/docs/browsers)
- [ffmpeg documentation](https://ffmpeg.org/documentation.html)
- Charm, [VHS](https://github.com/charmbracelet/vhs)
