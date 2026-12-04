import { inBrowser } from 'vitepress'
import DefaultTheme from 'vitepress/theme'
import { locales } from '../locales'
import './custom.css'

// The theme's own text in the page's language, falling back to English.
function strings() {
  const lang = document.documentElement.lang
  const locale = Object.values(locales).find((candidate) => candidate.lang === lang) ?? locales.root
  return locale.diagrams
}

// Wide diagrams shrink to fit the text column, which can make their labels too small to read.
// Clicking one opens it at full size in a dialog; a click anywhere or Escape closes it.
function enlarge(event: MouseEvent) {
  const target = event.target as Element | null
  const diagram = target?.closest('.vp-doc .mermaid')?.querySelector('svg')
  const image = target?.closest('.vp-doc img') as HTMLImageElement | null
  const shown = diagram ?? image
  if (!shown || !isShrunk(shown)) return

  const dialog = document.createElement('dialog')
  dialog.className = 'enlarged'
  dialog.setAttribute('aria-label', strings().dialogLabel)

  if (diagram) {
    // The copy keeps the diagram's own styles, which Mermaid scopes to the svg's id.
    const copy = diagram.cloneNode(true) as SVGSVGElement
    const { width, height } = diagram.viewBox.baseVal
    copy.removeAttribute('style')
    copy.setAttribute('width', String(width))
    copy.setAttribute('height', String(height))
    dialog.append(copy)
  } else if (image) {
    const copy = document.createElement('img')
    copy.src = image.currentSrc || image.src
    copy.alt = image.alt
    dialog.append(copy)
  }

  dialog.addEventListener('click', () => dialog.close())
  dialog.addEventListener('close', () => dialog.remove())
  document.body.append(dialog)
  dialog.showModal()
}

function naturalWidth(element: Element) {
  return element instanceof SVGSVGElement ? element.viewBox.baseVal.width : (element as HTMLImageElement).naturalWidth
}

function isShrunk(element: Element) {
  return naturalWidth(element) > element.getBoundingClientRect().width + 1
}

// Marks shrunk diagrams and images as clickable when the pointer reaches them, since Mermaid draws after page load.
// An svg shows no tooltip for a title attribute, so a diagram's container carries the mark.
function markIfShrunk(event: MouseEvent) {
  const target = event.target as Element | null
  const container = target?.closest('.vp-doc .mermaid')
  const image = target?.closest('.vp-doc img')
  const shown = container?.querySelector('svg') ?? image
  const marked = container ?? image
  if (!shown || !marked) return
  const shrunk = isShrunk(shown)
  marked.classList.toggle('can-enlarge', shrunk)
  if (shrunk) marked.setAttribute('title', strings().enlargeHint)
  else marked.removeAttribute('title')
}

if (inBrowser) {
  document.addEventListener('click', enlarge)
  document.addEventListener('mouseover', markIfShrunk)
}

export default DefaultTheme
