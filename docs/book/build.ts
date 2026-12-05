// Builds the documentation site as PDF books, one per language: `npm run book` from docs/.
//
// Each book is made from the same Markdown pages as the website, in the order of the sidebar (.vitepress/structure.ts):
// every sidebar group becomes a part and every page a chapter. VitePress's own Markdown renderer turns the pages into
// HTML, so code is highlighted and containers look the way the site has them. Chromium then lays the book out with
// Paged.js (client.js and book.css), prints it to PDF, and pdf-lib adds the metadata and the page labels.
//
// Options:
//   --lang en,pt-BR  only build these books (the `file` names in locales/)
//   --sample         only the first two chapters of each part: a quick book for working on the layout
//   --print          the edition for a print shop instead of the one released as a download, and its cover; see
//                    print.css, cover.css and `shops` below
//   --shop mixam     with --print: which shop's size and rules, lulu (the default) or mixam
//   --spine 28.4mm   with --print and one --lang: the spine's width, as the shop gives it, in mm or inches (1.119in).
//                    Without it Lulu's is worked out from the number of pages; Mixam's has to be given.
//
// The version printed in the book comes from edition.json. The "Edit this site" page (contributing/docs.md) says how
// to release a new one.
import { execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { extname, join, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'
import { parseArgs } from 'node:util'
import { chromium, type BrowserContext, type Route } from 'playwright'
import { PDFArray, PDFDocument, PDFHexString, PDFName, PDFNumber } from 'pdf-lib'
import { createMarkdownRenderer, type MarkdownRenderer } from 'vitepress'
import { structure, type PageNode } from '../.vitepress/structure.ts'
import { books } from './locales/index.ts'
import type { BookLocale } from './locales/types.ts'
import en from '../.vitepress/locales/en.ts'
import ptBR from '../.vitepress/locales/pt-BR.ts'
import type { Locale } from '../.vitepress/locales/types.ts'

const siteLocales: Record<string, Locale> = { root: en, 'pt-BR': ptBR }

const bookDir = fileURLToPath(new URL('.', import.meta.url))
const docsDir = resolve(bookDir, '..')
const outDir = join(bookDir, 'dist')
const siteUrl = 'https://fredimachado.github.io/NCafe'
const repoUrl = 'https://github.com/fredimachado/NCafe'

// The book is served to Chromium from this made-up origin; route() answers every request from disk.
const origin = 'https://ncafe.book'

const contentTypes: Record<string, string> = {
  '.css': 'text/css',
  '.js': 'text/javascript',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.gif': 'image/gif',
  '.woff2': 'font/woff2',
}

interface Edition {
  version: string
  date: string
}

interface Chapter {
  id: string
  path: string
  number: number
  depth: number
  title: string
  html: string
}

// What client.js reports once Paged.js is done: page counts are 0-based indexes into the PDF's pages.
interface Layout {
  pages: number
  frontStart: number
  bodyStart: number
  warnings: string[]
}

interface Part {
  key: string
  id: string
  number: number
  title: string
  chapters: Chapter[]
}

const { values: args } = parseArgs({
  options: {
    lang: { type: 'string' },
    sample: { type: 'boolean', default: false },
    print: { type: 'boolean', default: false },
    shop: { type: 'string' },
    spine: { type: 'string' },
  },
})

const edition: Edition = JSON.parse(readFileSync(join(bookDir, 'edition.json'), 'utf8'))
if (!/^\d+\.\d+\.\d+$/.test(edition.version)) throw new Error(`edition.json: "${edition.version}" is not a version like 1.2.0.`)
if (!/^\d{4}-\d{2}-\d{2}$/.test(edition.date)) throw new Error(`edition.json: "${edition.date}" is not a date like 2026-12-04.`)

const commit = git('rev-parse', '--short', 'HEAD')
const dirty = git('status', '--porcelain', '--', docsDir).length > 0

const wanted = args.lang?.split(',').map((name) => name.trim())
const selected = wanted ? books.filter((book) => wanted.includes(book.file)) : books
if (wanted && selected.length !== wanted.length) {
  throw new Error(`Unknown language in --lang ${args.lang}. Known: ${books.map((book) => book.file).join(', ')}.`)
}
// The print shops the print edition is made for. Sizes are in inches, measured where the paper is trimmed: the PDF's
// pages are larger by the bleed on every side. The margins keep text away from the trim and out of the binding.
interface Shop {
  width: number
  height: number
  bleed: number
  margin: { top: number; bottom: number; inner: number; outer: number }
  // The spine's width for a number of pages, when the shop says how to work it out.
  spine?: (pages: number) => number
}

const mm = (value: number) => value / 25.4

const shops: Record<string, Shop> = {
  // Lulu's Executive size, 7 × 10 inches. Bleed 0.125 inch, nothing closer than 0.5 inch to the trim, and an inner
  // margin of 1.125 inches for a book of 400 to 600 pages. On its standard paper the spine is pages / 444 + 0.06 inches:
  // 1.119 inches for 470 pages, as Lulu gives it.
  lulu: {
    width: 7,
    height: 10,
    bleed: 0.125,
    margin: { top: 0.85, bottom: 0.8, inner: 1.125, outer: 0.625 },
    spine: (pages) => pages / 444 + 0.06,
  },
  // Mixam's Royal size, 156 × 234 mm. Bleed 3 mm, and a quiet area of 12 mm at the binding and 5 mm at the other
  // edges. Mixam shows the spine's width in the shopping cart.
  mixam: {
    width: mm(156),
    height: mm(234),
    bleed: mm(3),
    margin: { top: 0.75, bottom: 0.7, inner: 0.875, outer: 0.55 },
  },
}

const shopName = args.shop ?? 'lulu'
const shop = shops[shopName]
if (!shop) throw new Error(`Unknown shop in --shop ${args.shop}. Known: ${Object.keys(shops).join(', ')}.`)
if (args.shop && !args.print) throw new Error('--shop is for the print edition: add --print.')
// The text area of a page of the print edition.
const textWidth = shop.width - shop.margin.inner - shop.margin.outer
const textHeight = shop.height - shop.margin.top - shop.margin.bottom

const spine = args.spine === undefined ? undefined : inches(args.spine)
if (spine !== undefined && !(args.print && selected.length === 1)) {
  throw new Error('--spine is for the print edition, with one language in --lang: each book has its own.')
}

// A length such as 28.4mm, 1.119in or 1.119 (inches), in inches.
function inches(text: string) {
  const match = /^(\d+(?:\.\d+)?)(mm|in)?$/.exec(text.trim())
  if (!match) throw new Error(`"${text}" is not a length like 28.4mm or 1.119in.`)
  return match[2] === 'mm' ? mm(Number(match[1])) : Number(match[1])
}

// Rounds a length in inches for CSS and messages.
function round(value: number) {
  return Math.round(value * 1000) / 1000
}

if (!existsSync(join(docsDir, 'public', 'images'))) {
  throw new Error('docs/public/images is missing. Run `npm run book`, which copies the images first.')
}

mkdirSync(outDir, { recursive: true })
const fontsCss = fonts()
const md = await createMarkdownRenderer(docsDir, {}, '/')
addMermaidFence(md)

const browser = await chromium.launch()
try {
  for (const book of selected) {
    const started = Date.now()
    const name = `NCafe-v${edition.version}-${book.file}${args.print ? `-${shopName}` : ''}${args.sample ? '-sample' : ''}`
    const html = bookHtml(book, parts(book, md))

    const pdf = await print(html)
    const file = join(outDir, `${name}.pdf`)
    try {
      writeFileSync(file, await finish(pdf.bytes, pdf.layout, book))
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== 'EBUSY') throw error
      throw new Error(`${file} is open in another program, probably a PDF viewer. Close it and build again.`)
    }
    for (const warning of pdf.layout.warnings) console.warn(`  warning: ${warning}`)
    console.log(`${file}: ${pdf.layout.pages} pages in ${Math.round((Date.now() - started) / 1000)} s`)
    // A sample book is too thin for a spine with text on it.
    if (args.print && !args.sample) await printCover(book, name, pdf.layout.pages)
  }
} finally {
  await browser.close()
}

// The book's typefaces, from the @fontsource-variable packages: Source Serif 4 for the text, Source Sans 3 for
// headings and Source Code Pro for code. Only the Latin subsets, which cover English and Portuguese.
function fonts() {
  const sheets = [
    '@fontsource-variable/source-serif-4/opsz.css',
    '@fontsource-variable/source-serif-4/opsz-italic.css',
    '@fontsource-variable/source-sans-3/wght.css',
    '@fontsource-variable/source-sans-3/wght-italic.css',
    '@fontsource-variable/source-code-pro/wght.css',
  ]
  return sheets
    .map((sheet) => {
      const folder = sheet.slice(0, sheet.lastIndexOf('/'))
      const css = readFileSync(join(docsDir, 'node_modules', sheet), 'utf8')
      return css
        .split(/(?=\/\* )/)
        .filter((face) => /-latin(-ext)?-/.test(face.slice(0, face.indexOf('*/'))))
        .join('')
        .replaceAll('url(./files/', `url(/_modules/${folder}/files/`)
    })
    .join('\n')
}

function git(...gitArgs: string[]) {
  return execFileSync('git', gitArgs, { cwd: docsDir, encoding: 'utf8' }).trim()
}

// Mermaid diagrams stay as their source, for client.js to draw in the browser, instead of being highlighted as code.
function addMermaidFence(renderer: MarkdownRenderer) {
  const fence = renderer.renderer.rules.fence!
  renderer.renderer.rules.fence = (tokens, index, options, env, self) => {
    const token = tokens[index]
    if (token.info.trim() !== 'mermaid') return fence(tokens, index, options, env, self)
    return `<pre class="mermaid-source">${renderer.utils.escapeHtml(token.content)}</pre>\n`
  }
}

// The site key's URL prefix and Markdown folder: '' for English, '/pt-BR' for Brazilian Portuguese.
function prefix(book: BookLocale) {
  return book.site === 'root' ? '' : `/${book.site}`
}

function chapterId(path: string) {
  return 'ch' + path.replace(/\/$/, '').replaceAll('/', '-')
}

function parts(book: BookLocale, renderer: MarkdownRenderer): Part[] {
  const site = siteLocales[book.site]
  let number = 0

  const chapters = (nodes: PageNode[], depth: number): Chapter[] =>
    inBook(nodes).flatMap((node) => [chapter(node.path, depth), ...chapters(node.pages ?? [], depth + 1)])

  const chapter = (path: string, depth: number): Chapter => {
    const relativePath = join(prefix(book).slice(1), path.endsWith('/') ? `${path}index.md` : `${path}.md`)
    const file = join(docsDir, relativePath)
    const env: Record<string, unknown> = { path: file, relativePath: relativePath.split(sep).join('/'), cleanUrls: true }
    let html = renderer.render(readFileSync(file, 'utf8'), env)

    // The page's own title becomes the chapter's title.
    const h1 = /<h1[^>]*>([\s\S]*?)<\/h1>\n?/.exec(html)
    if (!h1) throw new Error(`${relativePath} has no title (# heading).`)
    html = html.replace(h1[0], '')
    const title = h1[1].replace(/<a class="header-anchor"[\s\S]*?<\/a>/, '').trim()

    // Parts are level 1 and chapters level 2 in the PDF's outline, so the page's sections move one level down.
    html = html
      .replace(/<a class="header-anchor"[\s\S]*?<\/a>/g, '')
      .replace(/<(\/?)h([2-5])\b/g, (_, slash: string, level: string) => `<${slash}h${Number(level) + 1}`)

    number += 1
    return { id: chapterId(path), path, number, depth, title, html }
  }

  return structure.map((group, index) => {
    const title = site.groups[group.key]
    if (!title) throw new Error(`${site.label} has no name for the group "${group.key}".`)
    if (!book.parts[group.key]) throw new Error(`The ${book.file} book has no part text for "${group.key}".`)
    const pages = args.sample ? inBook(group.pages).slice(0, 2) : group.pages
    return { key: group.key, id: `part-${group.key}`, number: index + 1, title, chapters: chapters(pages, 0) }
  })
}

// The pages the books have: all but those marked `book: false` in structure.ts, which are only on the website.
function inBook(nodes: PageNode[]) {
  return nodes.filter((node) => node.book !== false)
}

// The paths of the pages only the website has, and of the pages under them.
function siteOnly(nodes: PageNode[]): string[] {
  return nodes.flatMap((node) =>
    node.book === false ? [node.path, ...allPaths(node.pages ?? [])] : siteOnly(node.pages ?? []),
  )
}

function allPaths(nodes: PageNode[]): string[] {
  return nodes.flatMap((node) => [node.path, ...allPaths(node.pages ?? [])])
}

function roman(value: number) {
  const numerals: [number, string][] = [
    [10, 'X'],
    [9, 'IX'],
    [5, 'V'],
    [4, 'IV'],
    [1, 'I'],
  ]
  let result = ''
  for (const [amount, numeral] of numerals) {
    while (value >= amount) {
      result += numeral
      value -= amount
    }
  }
  return result
}

function escapeHtml(text: string) {
  return text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;')
}

function link(url: string) {
  return `<a href="${url}">${url.replace(/^https:\/\//, '')}</a>`
}

function bookHtml(book: BookLocale, bookParts: Part[]) {
  const { words } = book
  const date = new Intl.DateTimeFormat(book.lang, { dateStyle: 'long', timeZone: 'UTC' }).format(new Date(edition.date))
  const bookSite = siteUrl + prefix(book) + '/'
  const fill = (text: string) => text.replaceAll('{site}', link(bookSite)).replaceAll('{repo}', link(repoUrl))

  const toc = bookParts
    .map(
      (part) => `
<li class="toc-part"><a href="#${part.id}"><span class="toc-number">${words.part} ${roman(part.number)}</span><span class="toc-title">${part.title}</span><span class="toc-leader"></span></a></li>
${part.chapters
  .map(
    (chapter) =>
      `<li class="toc-chapter${chapter.depth ? ' toc-child' : ''}"><a href="#${chapter.id}"><span class="toc-number">${chapter.number}</span><span class="toc-title">${chapter.title}</span><span class="toc-leader"></span></a></li>`,
  )
  .join('\n')}`,
    )
    .join('\n')

  const body = bookParts
    .map(
      (part) => `
<section class="part${part.number === 1 ? ' first-part' : ''}" id="${part.id}">
  <h1 class="part-heading"><span class="part-label">${words.part} ${roman(part.number)}</span>${args.print ? '' : '<span class="part-separator">:&#160;</span>'}<span class="part-title">${part.title}</span></h1>
  <p class="part-intro">${book.parts[part.key]}</p>
</section>
${part.chapters
  .map(
    (chapter) => `
<section class="chapter" id="${chapter.id}" data-number="${chapter.number}" data-path="${chapter.path}" data-url="${siteUrl}${prefix(book)}${chapter.path}">
  <header class="chapter-head">
    <p class="chapter-label">${words.chapter} ${chapter.number}</p>
    <h2 class="chapter-title">${chapter.title}</h2>
  </header>
  ${chapter.html}
</section>`,
  )
  .join('\n')}`,
    )
    .join('\n')

  const settings = {
    lang: book.lang,
    // The print edition's text area in inches, which sizes its figures; null for the downloaded book.
    print: args.print ? { column: round(textWidth), textHeight: round(textHeight) } : null,
    sitePrefix: prefix(book),
    figure: words.figure,
    animated: words.animated,
    // A sample book leaves most pages out, so links to them are expected to go to the website.
    sample: args.sample,
    // Links to these pages go to the website, as expected: the books leave them out.
    siteOnly: siteOnly(structure.flatMap((group) => group.pages)),
  }

  return `<!doctype html>
<html lang="${book.lang}">
<head>
<meta charset="utf-8">
<title>${escapeHtml(`${book.title}: ${book.subtitle}`)}</title>
<link rel="stylesheet" href="/_book/fonts.css">
<link rel="stylesheet" href="/_book/book.css">${args.print ? `\n<link rel="stylesheet" href="/_book/print.css">\n<style>${printPage()}</style>` : ''}
<script>window.bookSettings = ${JSON.stringify(settings)}</script>
</head>
<body>

${args.print ? '' : `<section class="cover">${frontCover(book)}</section>`}

<section class="half-title">
  <p class="half-title-text">${book.title}</p>
  <p class="half-title-description">${book.description}</p>
</section>

<section class="title-page">
  <p class="title-page-title">${book.title}</p>
  <p class="title-page-subtitle">${book.subtitle}</p>
  <p class="title-page-author">${book.author}</p>
  <img class="title-page-logo" src="/logo.svg" alt="">
  <p class="title-page-version">${words.version} ${edition.version}</p>
</section>

<section class="copyright">
  <p class="copyright-title">${book.title}: ${book.subtitle}</p>
  <p class="copyright-author">© ${edition.date.slice(0, 4)} ${book.author}</p>
  ${book.colophon.map((paragraph) => `<p>${fill(paragraph)}</p>`).join('\n  ')}
  <p class="copyright-edition"><strong>${words.edition(edition.version, date)}</strong><br>${words.builtFrom(commit, dirty)}</p>
</section>

<section class="thanks">
  ${book.thanks}
</section>

<nav class="toc" id="contents">
  <h1 class="front-heading">${words.contents}</h1>
  <ol>
    <li class="toc-front"><a href="#preface"><span class="toc-title">${book.preface.title}</span><span class="toc-leader"></span></a></li>
    ${toc}
    <li class="toc-front toc-back"><a href="#about-author"><span class="toc-title">${book.aboutAuthor.title}</span><span class="toc-leader"></span></a></li>
  </ol>
</nav>

<section class="preface" id="preface">
  <h1 class="front-heading">${book.preface.title}</h1>
  ${fill(book.preface.html)}
</section>

${body}

<section class="about-author" id="about-author">
  <h1 class="front-heading">${book.aboutAuthor.title}</h1>
  <img class="about-author-photo" src="/_book/author.jpg" alt="${escapeHtml(book.author)}">
  ${book.aboutAuthor.html}
</section>

<script src="/_modules/mermaid/dist/mermaid.min.js"></script>
<script src="/_book/client.js"></script>
<script src="/_modules/pagedjs/dist/paged.polyfill.js"></script>
</body>
</html>`
}

// The print edition's page, from the shop's size (print.css has the rest): the trim size and bleed, and the margins,
// the wider one at the binding. --text-height is the height of the text area.
function printPage() {
  const { top, bottom, inner, outer } = shop.margin
  return `
@page { size: ${round(shop.width)}in ${round(shop.height)}in; bleed: ${round(shop.bleed)}in; marks: none; margin: ${top}in ${outer}in ${bottom}in ${inner}in; }
@page :right { margin-left: ${inner}in; margin-right: ${outer}in; }
@page :left { margin-left: ${outer}in; margin-right: ${inner}in; }
:root { --text-height: ${round(textHeight)}in; }
`
}

// The front cover: the first page of the downloaded book, and the right-hand side of the print edition's cover.
function frontCover(book: BookLocale) {
  return `
  <div class="cover-band">
    <img class="cover-logo" src="/logo.svg" alt="">
  </div>
  <div class="cover-text">
    <p class="cover-title">${book.title}</p>
    <p class="cover-subtitle">${book.subtitle}</p>
    <p class="cover-author">${book.author}</p>
    <p class="cover-credit">${book.coverCredit}</p>
  </div>
  <p class="cover-description">${book.description}</p>
  <p class="cover-version">${book.words.version} ${edition.version}</p>
`
}

// The print edition's cover (cover.css): the back, the spine and the front on one page, with bleed round them.
function coverHtml(book: BookLocale, width: number, spineWidth: number) {
  const site = (siteUrl + prefix(book) + '/').replace(/^https:\/\//, '')
  return `<!doctype html>
<html lang="${book.lang}">
<head>
<meta charset="utf-8">
<title>${escapeHtml(`${book.title}: ${book.subtitle}`)}</title>
<link rel="stylesheet" href="/_book/fonts.css">
<link rel="stylesheet" href="/_book/book.css">
<link rel="stylesheet" href="/_book/cover.css">
<style>
@page { size: ${width}in ${round(shop.height + 2 * shop.bleed)}in; }
:root {
  --trim-width: ${round(shop.width)}in;
  --trim-height: ${round(shop.height)}in;
  --bleed: ${round(shop.bleed)}in;
  --spine: ${spineWidth}in;
}
</style>
</head>
<body>
<div class="wrap">
<section class="back">
  <p class="back-heading">${book.backCover.heading}</p>
  <div class="back-text">${book.backCover.html}</div>
  <p class="back-site">${site}</p>
</section>
<section class="spine">
  <p class="spine-text"><span class="spine-title">${book.title}</span><span class="spine-author">${book.author}</span></p>
  <img class="spine-logo" src="/logo.svg" alt="">
</section>
<section class="front cover">${frontCover(book)}</section>
</div>
</body>
</html>`
}

// Prints the cover for the book just built, which has `pages` pages. The spine's width depends on them and on the
// paper: --spine gives the width the shop shows, or the shop's own rule works it out (`shops`).
async function printCover(book: BookLocale, name: string, pages: number) {
  const width = spine ?? shop.spine?.(pages)
  if (width === undefined) {
    console.log(`No cover yet: ${shopName} gives the spine's width for ${pages} pages. Build again with it:`)
    console.log(`  npm run book -- --print --shop ${shopName} --lang ${book.file} --spine <width, such as 28.4mm>`)
    return
  }
  const spineWidth = round(width)
  const coverWidth = round(2 * (shop.width + shop.bleed) + spineWidth)
  const context = await browser.newContext()
  try {
    const { page, problems } = await open(context, coverHtml(book, coverWidth, spineWidth))
    await page.evaluate(() => document.fonts.ready)
    if (problems.length) throw new Error(`The cover did not lay out cleanly:\n${problems.join('\n')}`)
    const pdf = await PDFDocument.load(await page.pdf({ preferCSSPageSize: true, printBackground: true, tagged: true }))
    pdf.setTitle(`${book.title}: ${book.subtitle}`, { showInWindowTitleBar: true })
    pdf.setAuthor(book.author)
    pdf.setLanguage(book.lang)
    pdf.setCreator(`NCafe book ${edition.version} (${commit}${dirty ? ', with local changes' : ''})`)
    setTrimBoxes(pdf)
    const file = join(outDir, `${name}-cover.pdf`)
    writeFileSync(file, await pdf.save())
    const size = `${coverWidth} × ${round(shop.height + 2 * shop.bleed)} inches`
    console.log(`${file}: ${size} (${Math.round(coverWidth * 25.4)} mm wide), spine ${spineWidth} inches (${Math.round(spineWidth * 254) / 10} mm)`)
  } finally {
    await context.close()
  }
}

// Opens html in a new page of context, served by serve(), and collects what goes wrong: errors in its scripts and
// files that fail to load.
async function open(context: BrowserContext, html: string) {
  const page = await context.newPage()
  const problems: string[] = []
  page.on('pageerror', (error) => problems.push(error.stack || error.message || String(error)))
  page.on('console', (message) => {
    if (message.type() === 'error') problems.push(`${message.text()} (${message.location().url}:${message.location().lineNumber})`)
    if (process.env.BOOK_DEBUG) console.log(message.type(), message.text())
  })
  page.on('requestfailed', (request) => problems.push(`${request.url()}: ${request.failure()?.errorText}`))
  page.on('response', (response) => {
    if (response.status() >= 400) problems.push(`${response.url()}: HTTP ${response.status()}`)
  })
  await context.route(`${origin}/**`, (route) => serve(route, html))
  await page.goto(`${origin}/`)
  return { page, problems }
}

// Serves the book's HTML, book/ and node_modules/ under /_book/ and /_modules/, and everything else from docs/public,
// the way the website serves it.
async function serve(route: Route, html: string) {
  const { pathname } = new URL(route.request().url())
  if (pathname === '/') return route.fulfill({ body: html, contentType: 'text/html' })
  if (pathname === '/_book/fonts.css') return route.fulfill({ body: fontsCss, contentType: 'text/css' })

  const roots: [string, string][] = [
    ['/_book/', bookDir],
    ['/_modules/', join(docsDir, 'node_modules')],
    ['/', join(docsDir, 'public')],
  ]
  const [mount, root] = roots.find(([start]) => pathname.startsWith(start))!
  const file = resolve(root, decodeURIComponent(pathname.slice(mount.length)))
  if (!file.startsWith(root) || !existsSync(file)) return route.fulfill({ status: 404, body: `Not found: ${pathname}` })
  return route.fulfill({ path: file, contentType: contentTypes[extname(file)] ?? 'application/octet-stream' })
}

async function print(html: string) {
  const context = await browser.newContext()
  try {
    const { page, problems } = await open(context, html)
    await page.waitForFunction(() => (window as any).bookResult, undefined, { timeout: 15 * 60_000, polling: 1000 })
    const result: Layout & { error?: string } = await page.evaluate(() => (window as any).bookResult)
    if (result.error) problems.push(result.error)
    if (problems.length) throw new Error(`The book did not lay out cleanly:\n${problems.join('\n')}`)

    const bytes = await page.pdf({ preferCSSPageSize: true, printBackground: true, outline: true, tagged: true })
    return { bytes, layout: result }
  } finally {
    await context.close()
  }
}

// Chromium writes the pages and the outline. This adds what it can't: the document's metadata, page labels that match
// the printed page numbers (Cover, i, ii… then 1, 2…), and a viewer that opens with the outline showing.
async function finish(bytes: Buffer, layout: Layout, book: BookLocale) {
  const pdf = await PDFDocument.load(bytes, { updateMetadata: false })
  pdf.setTitle(`${book.title}: ${book.subtitle}`, { showInWindowTitleBar: true })
  pdf.setAuthor(book.author)
  pdf.setSubject(book.description)
  pdf.setKeywords(book.keywords)
  pdf.setLanguage(book.lang)
  pdf.setCreator(`NCafe book ${edition.version} (${commit}${dirty ? ', with local changes' : ''})`)
  pdf.setProducer('VitePress, Paged.js, Chromium and pdf-lib')
  pdf.setCreationDate(new Date())
  pdf.setModificationDate(new Date())

  const { context, catalog } = pdf
  const label = (start: number, style?: string, text?: string) => {
    const entries: Record<string, unknown> = { St: PDFNumber.of(1) }
    if (style) entries.S = PDFName.of(style)
    if (text) entries.P = PDFHexString.fromText(text)
    return [PDFNumber.of(start), context.obj(entries as never)]
  }
  const nums = PDFArray.withContext(context)
  const ranges = [label(layout.frontStart, 'r'), label(layout.bodyStart, 'D')]
  if (layout.frontStart > 0) ranges.unshift(label(0, undefined, book.words.cover))
  for (const item of ranges.flat()) nums.push(item as never)
  catalog.set(PDFName.of('PageLabels'), context.obj({ Nums: nums }))
  if (catalog.get(PDFName.of('Outlines'))) catalog.set(PDFName.of('PageMode'), PDFName.of('UseOutlines'))

  if (args.print) setTrimBoxes(pdf)
  return pdf.save()
}

// A print shop trims each page to the book's size and needs to know where: the trim box is the page less the bleed on
// every side (`shops`). Chromium writes only the media box.
function setTrimBoxes(pdf: PDFDocument) {
  const bleed = shop.bleed * 72
  for (const page of pdf.getPages()) {
    const { width, height } = page.getSize()
    page.setBleedBox(0, 0, width, height)
    page.setTrimBox(bleed, bleed, width - 2 * bleed, height - 2 * bleed)
  }
}
