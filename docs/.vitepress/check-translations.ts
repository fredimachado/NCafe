import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import type { SiteConfig } from 'vitepress'
import { prefix } from './locales'

// Runs after every build and fails it when the languages have drifted apart or a link points to a heading that does
// not exist. VitePress checks that linked pages exist, but not the #anchor after them.
//
// - Every language has the same pages as English, at the same paths.
// - Every translated page has the same heading anchors as its English page. Translations keep the English anchor
//   with {#anchor} after the heading, so a link like /reference/glossary#outbox works in every language, and a
//   section added in English shows up here until it is translated.
// - Every link with an #anchor, in every language, points to an id that exists on the target page.
export function checkTranslations(site: SiteConfig, localeKeys: string[]) {
  const problems: string[] = []
  const translated = localeKeys.filter((key) => key !== 'root').map((key) => prefix(key).slice(1) + '/')
  const english = site.pages.filter((page) => !translated.some((folder) => page.startsWith(folder)))

  const html = new Map(site.pages.map((page) => [page, readFileSync(join(site.outDir, htmlPath(page)), 'utf8')]))
  const ids = new Map([...html].map(([page, content]) => [page, matches(content, /\sid="([^"]+)"/g)]))
  const headings = (page: string) => new Set(matches(html.get(page)!, /<h[2-6][^>]*\sid="([^"]+)"/g))

  for (const folder of translated) {
    const pages = new Set(site.pages.filter((page) => page.startsWith(folder)))
    for (const page of english) {
      const copy = folder + page
      if (!pages.has(copy)) {
        problems.push(`${copy} is missing: every page needs a translation.`)
        continue
      }
      pages.delete(copy)
      const expected = headings(page)
      const actual = headings(copy)
      const missing = [...expected].filter((id) => !actual.has(id))
      const extra = [...actual].filter((id) => !expected.has(id))
      if (missing.length) problems.push(`${copy} has no heading with the anchor of ${list(missing)} from ${page}.`)
      if (extra.length) problems.push(`${copy} has heading anchors that ${page} does not have: ${list(extra)}.`)
    }
    for (const page of pages) problems.push(`${page} has no English page at ${page.slice(folder.length)}.`)
  }

  const base = site.site.base
  for (const [page, content] of html) {
    for (const href of matches(content, /\shref="([^"]+)"/g)) {
      const hash = href.indexOf('#')
      if (hash < 0) continue
      const path = href.slice(0, hash)
      const anchor = decodeURIComponent(href.slice(hash + 1))
      if (!anchor || (path && !path.startsWith(base))) continue
      const target = path ? markdownPath(path.slice(base.length)) : page
      const targetIds = ids.get(target)
      if (targetIds && !targetIds.includes(anchor)) problems.push(`${page} links to ${href}, which has no such anchor.`)
    }
  }

  if (problems.length) {
    throw new Error(`The site's languages or anchors do not match:\n- ${problems.join('\n- ')}`)
  }
}

// guide/key-ideas.md → guide/key-ideas.html (the build uses clean URLs).
function htmlPath(page: string) {
  return page.replace(/\.md$/, '.html')
}

// guide/key-ideas → guide/key-ideas.md, services/cashier/ → services/cashier/index.md
function markdownPath(path: string) {
  const clean = path.replace(/\.html$/, '')
  return (clean === '' || clean.endsWith('/') ? clean + 'index' : clean) + '.md'
}

function matches(text: string, pattern: RegExp) {
  return [...text.matchAll(pattern)].map((match) => match[1])
}

function list(items: string[]) {
  return items.map((item) => `#${item}`).join(', ')
}
