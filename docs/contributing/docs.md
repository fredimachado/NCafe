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
| `docs/book/` | The PDF books made from these pages: the build script, the print layout, the book's own text and its version |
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

## Make the PDF books

The same pages also make two PDF books, one in English and one in Brazilian Portuguese. Each sidebar group becomes a
part of the book and each page a chapter, in the sidebar's order. The book adds what a printed book has: a cover, a
title page, a page of thanks, a contents list with page numbers, running heads at the top of each page, numbered
figures, and a last page about the author.

A page marked `book: false` in `structure.ts` stays on the site but not in the books, as this page and
[Translate this site](/contributing/translations) do: they are about the website. A link to it from a chapter goes to
the website.

The build drives a real browser, [Chromium](https://www.chromium.org/), through
[Playwright](https://playwright.dev/). Install it once, then build:

```sh
cd docs
npm ci
npx playwright install chromium
npm run book
```

The books land in `docs/book/dist/`, which git ignores, with the version in their names: `NCafe-v1.0.0-en.pdf` and
`NCafe-v1.0.0-pt-BR.pdf`. Each takes a minute or two. Two options help while you work on the layout:

- `npm run book -- --lang pt-BR` builds one language.
- `npm run book -- --sample` builds a short book with the first two chapters of each part, in a few seconds.
- `npm run book -- --print` builds the edition for printing on paper, and `--shop mixam` makes it for Mixam instead of
  Lulu. Both are described [below](#print-the-book).

### How the book is made

`docs/book/build.ts` reads `docs/.vitepress/structure.ts` for the order and turns each page into HTML with VitePress's
own Markdown renderer, so code is highlighted the same way as on the site. Chromium then lays the pages out with
[Paged.js](https://pagedjs.org/), a library that splits a web page into book pages, and prints them to PDF.
[pdf-lib](https://pdf-lib.js.org/) adds the title, the author and page labels that match the printed numbers.

| File | What it does |
|---|---|
| `docs/book/build.ts` | Collects the pages, builds the book's HTML, prints the PDF and adds its metadata |
| `docs/book/client.js` | Runs in the browser: rewrites links, makes figures, draws the Mermaid diagrams |
| `docs/book/book.css` | The print layout: page size, margins, running heads and the look of every block |
| `docs/book/print.css` | The edition for printing on paper, on top of `book.css`. `build.ts` lists each shop's page size, bleed and margins |
| `docs/book/cover.css` | The printed book's cover: back, spine and front on one page |
| `docs/book/locales/` | The text only the book has, per language: title, thanks, preface, part introductions, about the author |
| `docs/book/author.jpg` | The author's photo, on the last page |
| `docs/book/edition.json` | The book's version and publication date |
| `docs/book/CHANGELOG.md` | What changed in each version of the book |

A few things look different in print:

- A link to another page jumps to that chapter in the PDF, and a "Go deeper" note adds the page number.
- `::: details` blocks are printed open, and a group of code tabs shows every tab.
- An animated SVG shows its last step, frozen, with the address of the page where it plays. The demo GIF shows one
  frame.
- A Mermaid diagram shrinks until it fits on one page.
- A word never breaks across two pages, and a paragraph split across two pages keeps at least two lines on each.

The build warns when a link leaves the book for the website, when something is wider than the text column, when text
falls past the foot of a page (the PDF would leave it out), when a paragraph leaves one line alone on a page, and when a
heading ends a page. Read the warnings, then open the PDF and look at the pages you changed.

### Print the book on paper {#print-the-book}

The books in a release are made for reading on a screen. To order printed copies from a print-on-demand shop, build the
print edition instead. It is made for one of two shops, [Lulu](https://www.lulu.com/) (the default) or
[Mixam](https://mixam.com.au/):

```sh
npm run book -- --print
npm run book -- --print --shop mixam
```

Each writes a book per language next to the other books, named after the shop, such as `NCafe-v1.0.0-en-lulu.pdf`, and
a cover for it, such as `NCafe-v1.0.0-en-lulu-cover.pdf`. A release and the Book workflow never build them, so they
change nothing in the books people download. The print edition has the same text, with these differences:

- The page has a size the shop offers, with bleed on every side: paper that the printer trims off. Choose that size
  when you order.

  | Shop | Size | Bleed | Margin at the binding |
  |---|---|---|---|
  | Lulu | Executive, 7 × 10 inches | 0.125 inch | 1.125 inches |
  | Mixam | Royal, 156 × 234 mm | 3 mm | 22 mm |

  The margins keep text out of each shop's quiet areas: 0.5 inch from the trim at Lulu, and at Mixam 12 mm from the
  binding and 5 mm from the other edges. Mixam's smaller page makes a book of more pages.
- There is no cover page. The shop prints the cover from its own file, described below.
- Nothing is see-through and no page is filled with colour. The animated diagrams turn light, and they and the widest
  Mermaid diagrams lie across a page of their own, so that no label is smaller than 5 pt. No line is thinner than
  0.5 pt.
- A screenshot with fewer than 200 pixels to the inch prints smaller, but not smaller than 3 inches wide. A picture
  still short of 200 there, such as `architecture.png` in [Clean Architecture](/concepts/clean-architecture), is
  enlarged smoothly, which adds no detail. A dark screenshot, such as Berthy's terminal, turns light, and a picture's
  transparent parts turn white.

The colours stay. Choose a colour interior at the shop, or black and white, which costs less and prints them as greys.
The PDF's colours are RGB, as Chromium writes them, and the shop converts them for its press. Mixam prefers CMYK files
but takes RGB.

The cover file is one page: the back cover, the spine and the front cover side by side, with the bleed round them. The
front is the downloaded book's first page. The back has a few paragraphs about the book, written in `backCover` in
`docs/book/locales/`, and leaves its bottom right corner empty for the shop's ISBN barcode. The spine has the title and
the author, read from top to bottom.

The spine's width depends on the number of pages and on the paper:

- For Lulu the build works it out for its standard paper, which is 1.119 inches for 470 pages.
- Mixam shows it in the shopping cart once you choose the paper and the number of pages, so the first build has no
  cover and says so.

When the shop shows a width the build doesn't know, build that language's cover again with it, in millimetres or
inches:

```sh
npm run book -- --print --shop mixam --lang en --spine 28.4mm
```

When you upload the cover, check that its size matches the size the shop asks for.

### Release a new version {#release-a-new-book-version}

The version printed on the cover and the copyright page comes from `docs/book/edition.json`. Raise the last number for
corrections, the middle one when pages are added or rewritten, and the first one when the structure of the book
changes.

1. Change `version` and `date` in `docs/book/edition.json`.
2. Add a section for the version at the top of `docs/book/CHANGELOG.md`.
3. Merge the change to `main`.
4. Tag that commit `book-v` plus the version, such as `book-v1.1.0`, and push the tag.

The [Book workflow](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/book.yml) then builds both
books, checks that the tag matches `edition.json`, and publishes them as a GitHub release with the changelog section as
its notes. The release also carries each book under a name without the version, such as `NCafe-en.pdf`, and is marked
as the repository's latest release. The links on the home page and in the README point to
`releases/latest/download/NCafe-en.pdf`, so they always give the newest book. Another release marked as latest would
break those links, so any other release in this repository must not be marked as latest. A pull request that changes `docs/book/` builds the books too, and attaches them to the workflow run so you
can download and check them.

## How the site is published

The [Docs workflow](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) runs when a change
touches `docs/`, `images/` or the workflow itself.

- On a pull request it builds the site. A dead link or a Markdown error fails the check.
- On a push to `main` it builds the site and deploys it to GitHub Pages.

GitHub Pages must be set to deploy from GitHub Actions, once, in the repository's **Settings → Pages → Build and
deployment → Source**.

Every page has a **Suggest a change to this page** link at the bottom. It opens the page's Markdown file on GitHub,
ready to edit.
