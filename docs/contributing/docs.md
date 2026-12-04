# Edit this site

::: tip In short
This site is a folder of Markdown files in the repository's `docs/` folder. [VitePress](https://vitepress.dev/) turns
them into the website, and a GitHub Actions workflow publishes it to GitHub Pages when a change to the site reaches
`main`. This page shows how to preview your change, where each kind of page goes, and how pages on this site are
written.
:::

## Preview the site on your machine

You need [Node.js](https://nodejs.org/) 24, the same version the web UI uses. From the repository root:

```sh
cd docs
npm ci
npm run dev
```

Open the address it prints, `http://localhost:5173/NCafe/`. The page reloads by itself when you save a Markdown file.

Before you open a pull request, build the site once:

```sh
npm run build
```

The build fails if any page links to a page or a heading that does not exist, so a broken link never reaches the
published site. It also fails when a translation is missing a page or a section; see
[Translate this site](/contributing/translations). `npm run preview` serves the built site so you can check it.

## Where things live

| Path | What it holds |
|---|---|
| `docs/index.md` | The home page |
| `docs/guide/` | Start here: the overview pages |
| `docs/run/` | How to install and run NCafe |
| `docs/concepts/` | One idea per page, explained from zero |
| `docs/services/` | One page or folder per service, with the details of the code |
| `docs/operations/` | Failures, dead letters, parked events, resets and troubleshooting |
| `docs/reference/` | Endpoints, messages, settings, ports, the project map, the tech stack and the glossary |
| `docs/contributing/` | Pages for people changing NCafe, like this one |
| `docs/pt-BR/` | The Brazilian Portuguese copy of every page, at the same paths |
| `docs/.vitepress/config.mts` | Site settings |
| `docs/.vitepress/structure.ts` | The pages and groups of the sidebar and the top menu, in reading order |
| `docs/.vitepress/locales/` | One file per language, with its sidebar names and interface text |
| `docs/.vitepress/theme/` | The colors, a few styles on top of the default theme, and the language menus with flags |
| `images/` (repository root) | Diagrams, screenshots and the demo GIF, shared with the README |

To add a page, create the Markdown file, add its path to `docs/.vitepress/structure.ts` and give it a sidebar name in
every file in `docs/.vitepress/locales/`. Then add its translation at the same path in each language folder, such as
`docs/pt-BR/`. The order in `structure.ts` is the reading order, from the overview down to the reference.

## How a page is written

The site is for people who are new to these ideas, so every page follows the same shape.

1. **A short lead.** Open with a `::: tip In short` box of two or three sentences that says what the page covers.
2. **The simple version first.** Explain the idea in everyday words, with a café example where one fits.
3. **Then NCafe's version.** Show how the code does it, with a diagram if there is a flow or a set of states.
4. **Details last, folded away.** Put exact numbers, edge cases and races in a `::: details` block, so a beginner can
   skip them.
5. **A way down.** End a section with a "Go deeper" pointer to the next page down or to the source file:

   ```md
   <div class="deeper">

   **Go deeper:** [The outbox](/concepts/outbox) explains how a stored event becomes a message.

   </div>
   ```

Some rules keep the pages easy to read:

- Explain each technical term the first time a page uses it, and link it to a good source such as Wikipedia,
  Microsoft Learn, MDN or the tool's own documentation. Add new terms to the [glossary](/reference/glossary).
- Write short sentences in the active voice: "Cashier stores the event", not "the event is stored".
- Use the exact names from the code, in backticks: `OrderPlaced`, `POST /orders/pay`, `RabbitMq:QueuePrefix`.
- Check every fact against the code. The code is the source of truth, and a page that is wrong is worse than a page
  that is missing.
- Use sentence case for headings and plain words: "use", not "utilize".

## Diagrams and images

Draw flows and lifecycles with [Mermaid](https://mermaid.js.org/) in a fenced block. The site draws them in the
browser and matches light and dark mode:

````md
```mermaid
sequenceDiagram
  Cashier->>RabbitMQ: OrderPlacedMessage
  RabbitMQ->>Barista: deliver
```
````

Keep each diagram small, about ten boxes at most. Split a bigger story into two diagrams. The text column is about
700 pixels wide, and a wider diagram shrinks to fit. Readers can click a shrunk diagram or image to see it full size,
which `docs/.vitepress/theme/index.ts` handles, but a diagram that fits reads better. A long chain of boxes fits
better as `flowchart TB` than as `flowchart LR`.

Images live in the repository's `images/` folder, so the README and the site share them. Before every `npm run dev`
and `npm run build`, `docs/scripts/copy-images.mjs` copies that folder to `docs/public/images`, which git ignores.
Link an image from any page with a path that starts with `/images/`, for example
`![Remake](/images/ncafe-remake.svg)`. The animated SVGs are generated by scripts;
[Diagrams and the demo GIF](/contributing/diagrams) explains how to change them.

## How the site is published

The [Docs workflow](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) runs when a change
touches `docs/`, `images/` or the workflow itself.

- On a pull request it builds the site. A dead link or a Markdown error fails the check.
- On a push to `main` it builds the site and deploys it to GitHub Pages.

GitHub Pages must be set to deploy from GitHub Actions, once, in the repository's **Settings → Pages → Build and
deployment → Source**.

Every page has a **Suggest a change to this page** link at the bottom. It opens the page's Markdown file on GitHub,
ready to edit.
