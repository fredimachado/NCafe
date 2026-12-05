// Runs in Chromium before and after Paged.js lays the book out (build.ts loads it). It turns the website's HTML into
// book HTML: links between pages become links inside the PDF, images become numbered figures, animations become one
// still moment with the address of the page that plays them, and Mermaid draws the diagrams.
// When it is done it sets window.bookResult, which build.ts waits for.
;(() => {
  const settings = window.bookSettings
  // The text column and the most a diagram may take of a page's height, in CSS pixels (96 an inch). The print
  // edition's text area depends on the shop (build.ts); a diagram that lies across a page is as long as that area is
  // high (print.css).
  const inch = 96
  const column = (settings.print?.column ?? 5.4) * inch
  const diagramHeight = settings.print ? (settings.print.textHeight - 0.75) * inch : 6.9 * inch
  const turnedLength = settings.print ? (settings.print.textHeight - 0.05) * inch : 0
  // Mermaid would draw on its own as the page loads, before the fonts are ready. drawDiagrams() does it instead.
  mermaid.initialize({ startOnLoad: false })
  const warnings = []

  // Mermaid and the browser's own APIs don't always throw Error objects.
  function describe(error) {
    return error?.stack || error?.message || JSON.stringify(error, Object.getOwnPropertyNames(error ?? {}))
  }

  // ---------- before Paged.js ----------

  const chapters = [...document.querySelectorAll('section.chapter')]
  const chapterByPath = new Map(chapters.map((chapter) => [chapter.dataset.path, chapter]))

  function chapterFor(path) {
    const clean = path.replace(/\.(md|html)$/, '').replace(/\/index$/, '/')
    return chapterByPath.get(clean) ?? chapterByPath.get(clean + '/') ?? chapterByPath.get(clean.replace(/\/$/, ''))
  }

  // Every page used its own ids. In one book they could clash, so each id gets its chapter's id in front.
  function prefixIds(chapter) {
    for (const element of chapter.querySelectorAll('[id]')) element.id = `${chapter.id}--${element.id}`
  }

  function rewriteLinks(chapter) {
    const base = new URL(`https://site${settings.sitePrefix}${chapter.dataset.path}`)
    for (const anchor of chapter.querySelectorAll('a[href]')) {
      const href = anchor.getAttribute('href')
      anchor.removeAttribute('target')
      anchor.removeAttribute('rel')

      if (/^[a-z]+:/i.test(href)) {
        anchor.classList.add('external')
        continue
      }

      const url = new URL(href, base)
      if (url.host !== 'site') continue
      let path = url.pathname
      if (settings.sitePrefix && path.startsWith(settings.sitePrefix + '/')) path = path.slice(settings.sitePrefix.length)
      const target = chapterFor(path)
      const hash = decodeURIComponent(url.hash.slice(1))

      if (!target) {
        // A page that is not in the book: send the reader to the website.
        anchor.href = `${chapter.dataset.url.slice(0, -chapter.dataset.path.length)}${path}${url.hash}`
        anchor.classList.add('external')
        const expected = settings.sample || settings.siteOnly.includes(path.replace(/\.(md|html)$/, ''))
        if (!expected) warnings.push(`${chapter.dataset.path}: "${href}" is not a page of the book, so it links to the website.`)
        continue
      }

      const id = hash ? `${target.id}--${hash}` : target.id
      anchor.setAttribute('href', `#${id}`)
      anchor.classList.add('xref')
      if (!document.getElementById(id)) warnings.push(`${chapter.dataset.path}: "${href}" points at a heading that does not exist.`)
    }
  }

  // Code blocks lose the site's copy button and language label. Short ones stay on one page.
  function tidyCode(chapter) {
    chapter.querySelectorAll('div[class*="language-"] > button.copy, div[class*="language-"] > span.lang').forEach((e) => e.remove())
    for (const block of chapter.querySelectorAll('div[class*="language-"]')) {
      const lines = block.querySelectorAll('.line').length
      if (lines <= 20) block.classList.add('keep-together')
    }

    // A group of tabs shows every block, each under its tab's name.
    for (const group of chapter.querySelectorAll('.vp-code-group')) {
      const labels = [...group.querySelectorAll('.tabs label')].map((label) => label.textContent.trim())
      const blocks = [...group.querySelectorAll('.blocks > div')]
      const list = document.createElement('div')
      list.className = 'code-group'
      blocks.forEach((block, index) => {
        const title = document.createElement('p')
        title.className = 'code-title'
        title.textContent = labels[index] ?? ''
        const item = document.createElement('div')
        item.className = 'code-group-item'
        item.append(title, block)
        list.append(item)
      })
      group.replaceWith(list)
    }
  }

  // A long line in a code block wraps between words only, never after a hyphen, so an option such as --dry-run never
  // ends a line as "--" and leaves "dry-run" on the next one. A word too long for a line can still break anywhere.
  function wrapCodeBetweenWords(chapter) {
    for (const line of chapter.querySelectorAll('pre code .line')) {
      const pieces = []
      for (const token of [...line.childNodes]) {
        for (const text of token.textContent.split(/(\s+)/)) {
          if (!text) continue
          const piece = token.nodeType === Node.ELEMENT_NODE ? token.cloneNode(false) : document.createTextNode('')
          piece.textContent = text
          pieces.push(piece)
        }
      }
      const nodes = []
      const words = []
      let word = null
      for (const piece of pieces) {
        if (/^\s+$/.test(piece.textContent)) {
          word = null
          nodes.push(piece)
          continue
        }
        if (!word) {
          word = document.createElement('span')
          words.push(word)
          nodes.push(word)
        }
        word.append(piece)
      }
      for (const whole of words) {
        if (whole.textContent.length <= 40) whole.className = 'nowrap'
      }
      line.replaceChildren(...nodes)
    }
  }

  // Long names in inline code may break across lines, but only where a reader expects it: after a dot, slash,
  // underscore or hyphen, or before a capital letter in the middle of a name, as in OrderPreparation|Started.
  // An option such as --volumes keeps its dashes with the word after them, so it never reads as -volumes.
  function addBreakPoints(chapter) {
    for (const code of chapter.querySelectorAll('code')) {
      if (code.closest('pre') || code.children.length) continue
      const text = code.textContent
      if (text.length < 16 && !text.startsWith('-')) continue
      const parts = text.length < 16 ? [text] : text.split(/(?<=[./_\-:])|(?<=[a-z0-9])(?=[A-Z])/)
      while (parts.length > 1 && /^-+$/.test(parts[0])) parts.splice(0, 2, parts[0] + parts[1])
      const nodes = parts.map((part, index) => {
        if (index > 0 || !part.startsWith('-')) return part
        const option = document.createElement('span')
        option.className = 'nowrap'
        option.textContent = part
        return option
      })
      code.replaceChildren(...nodes.flatMap((node, index) => (index ? [document.createElement('wbr'), node] : [node])))
    }
    // A long name in a table, such as CommunityToolkit.Aspire.Hosting.KurrentDB, may break after its dots too, or its
    // column takes the width of the whole name and squeezes the others into tall, narrow rows.
    for (const cell of chapter.querySelectorAll('td, th')) {
      const walker = document.createTreeWalker(cell, NodeFilter.SHOW_TEXT)
      const texts = []
      while (walker.nextNode()) if (!walker.currentNode.parentElement.closest('code')) texts.push(walker.currentNode)
      for (const node of texts) {
        if (!/\S{16,}/.test(node.textContent)) continue
        const parts = node.textContent.split(/(?<=\S[./_](?=\S))/)
        node.replaceWith(...parts.flatMap((part, index) => (index ? [document.createElement('wbr'), part] : [part])))
      }
    }
  }

  // A "details" block that the reader opens on the website is always open in print.
  function openDetails(chapter) {
    for (const details of chapter.querySelectorAll('details')) {
      const block = document.createElement('div')
      block.className = details.className || 'details custom-block'
      const summary = details.querySelector(':scope > summary')
      if (summary) {
        const title = document.createElement('p')
        title.className = 'custom-block-title'
        title.innerHTML = summary.innerHTML
        summary.remove()
        block.append(title)
      }
      block.append(...details.childNodes)
      details.replaceWith(block)
    }
  }

  // Paged.js may leave a heading or a block's title alone at the foot of a page. Each one goes together with what
  // follows it, so no page break comes between them, as long as that is short enough to move to the next page whole
  // (measured here at the width of the text column).
  function keepBlocksTogether() {
    const width = document.createElement('style')
    width.textContent = `section.chapter { width: ${column}px; }`
    document.head.append(width)
    const maxHeight = 1.2 * 96
    const pairs = []
    for (const heading of document.querySelectorAll('section.chapter :is(h3, h4, h5, .custom-block-title, .code-title)')) {
      const next = heading.nextElementSibling
      if (next && next.getBoundingClientRect().height <= maxHeight) pairs.push([heading, next])
    }
    // A table short enough to fit stays on one page, since Paged.js does not repeat a table's header row.
    const short = [...document.querySelectorAll('section.chapter table')].filter(
      (table) => table.getBoundingClientRect().height <= 3 * 96,
    )
    // Two lines must stay on each side of a break inside a paragraph (orphans and widows in book.css). A paragraph or
    // list item of three lines can't do that, and Chromium then leaves its last line alone at the top of the next
    // page. So one that short goes to the next page whole.
    const paragraphs = [...document.querySelectorAll('section.chapter :is(p, li)')].filter(
      (element) => !element.querySelector('p, ul, ol, div, pre, table') && lineCount(element) <= 3,
    )
    width.remove()
    for (const element of [...short, ...paragraphs]) element.classList.add('keep-together')
    for (const [heading, next] of pairs) {
      const pair = document.createElement('div')
      pair.className = 'keep-together'
      heading.before(pair)
      pair.append(heading, next)
    }
  }

  // The lines an element's text takes up: its text's boxes, counted once per line.
  function lineCount(element) {
    const range = document.createRange()
    range.selectNodeContents(element)
    const bottoms = [...range.getClientRects()]
      .filter((rect) => rect.height > 0)
      .map((rect) => rect.bottom)
      .sort((a, b) => a - b)
    return bottoms.filter((bottom, index) => index === 0 || bottom - bottoms[index - 1] > 6).length
  }

  async function fetchText(src) {
    const response = await fetch(src)
    if (!response.ok) throw new Error(`${src}: HTTP ${response.status}`)
    return response.text()
  }

  // An animated SVG goes inline, so that after layout it can be stopped at one moment (freezeAnimations).
  function inlineSvg(image, svgText, animated) {
    const holder = document.createElement('div')
    holder.innerHTML = svgText.replace(/<\?xml[^>]*\?>/, '')
    const svg = holder.querySelector('svg')
    svg.querySelectorAll(':scope > title, :scope > desc').forEach((e) => e.remove())
    svg.removeAttribute('aria-labelledby')
    svg.removeAttribute('width')
    svg.removeAttribute('height')
    svg.setAttribute('aria-label', image.alt)
    if (animated) svg.classList.add('animation')
    return svg
  }

  // A GIF prints as one frame. ImageDecoder picks the same frame every time, the one at this share of the recording.
  async function stillFromGif(image, share) {
    const response = await fetch(image.src)
    const decoder = new ImageDecoder({ data: response.body, type: 'image/gif' })
    await decoder.tracks.ready
    const count = decoder.tracks.selectedTrack.frameCount
    const { image: frame } = await decoder.decode({ frameIndex: Math.min(count - 1, Math.floor(count * share)) })
    const canvas = document.createElement('canvas')
    canvas.width = frame.displayWidth
    canvas.height = frame.displayHeight
    canvas.getContext('2d').drawImage(frame, 0, 0)
    frame.close()
    decoder.close()
    const still = document.createElement('img')
    still.src = canvas.toDataURL('image/png')
    still.alt = image.alt
    await still.decode()
    return still
  }

  // An image alone in its paragraph becomes a numbered figure with its alt text as the caption.
  async function makeFigures(chapter) {
    let count = 0
    for (const image of chapter.querySelectorAll('img')) {
      const paragraph = image.parentElement
      const alone = paragraph.tagName === 'P' && paragraph.childNodes.length === 1
      if (!alone) continue

      count += 1
      const figure = document.createElement('figure')
      let shown = image
      let animated = false

      if (image.src.endsWith('.gif')) {
        // The site has one GIF, the app in use. At this point the cashier has three drinks in the cart.
        shown = await stillFromGif(image, 0.43)
        animated = true
      } else if (image.src.endsWith('.svg')) {
        const text = await fetchText(image.src)
        animated = /<animate/.test(text)
        // In print every diagram goes inline, so that it can be turned light and laid across a page (print.css).
        if (animated || settings.print) shown = inlineSvg(image, text, animated)
        if (settings.print) shown.classList.add('diagram')
      }
      if (!animated && /\.(png|jpe?g)$/.test(image.src)) shown.classList.add('screenshot')
      if (settings.print && shown.tagName === 'IMG') await preparePicture(shown)

      const caption = document.createElement('figcaption')
      const number = document.createElement('span')
      number.className = 'figure-number'
      number.textContent = `${settings.figure} ${chapter.dataset.number}.${count}`
      caption.append(number, ' ', image.alt)
      if (animated) {
        const note = document.createElement('span')
        note.className = 'figure-note'
        const link = document.createElement('a')
        link.href = chapter.dataset.url
        link.className = 'external'
        link.textContent = chapter.dataset.url.replace(/^https:\/\//, '')
        note.append(settings.animated, ' ', link, '.')
        caption.append(note)
      }
      if (shown.classList.contains('diagram')) {
        const turn = document.createElement('div')
        turn.className = 'landscape-turn'
        turn.append(shown)
        figure.classList.add('landscape')
        figure.append(turn, caption)
      } else {
        figure.append(shown, caption)
      }
      paragraph.replaceWith(figure)
    }
  }

  // What a print shop needs from a picture:
  // - At least 200 pixels to the inch, or it looks blurred. A picture that has fewer at the width of the column prints
  //   smaller, but not smaller than 3 inches wide. One that is still short of 200 there is enlarged smoothly: that adds
  //   no detail, but the printer would enlarge it anyway, less smoothly.
  // - Nothing see-through: a PNG's transparent parts are painted white.
  // - Little ink: a dark screenshot, such as a terminal's, is turned light the way the dark diagrams are.
  async function preparePicture(image) {
    await image.decode()
    const width = Math.min(column, Math.max(3 * inch, (image.naturalWidth / 200) * inch))
    image.style.maxWidth = `${width}px`
    const enlarge = Math.max(1, Math.ceil((200 * width) / inch / image.naturalWidth))
    const canvas = document.createElement('canvas')
    canvas.width = image.naturalWidth * enlarge
    canvas.height = image.naturalHeight * enlarge
    const context = canvas.getContext('2d')
    context.fillStyle = 'white'
    context.fillRect(0, 0, canvas.width, canvas.height)
    context.imageSmoothingQuality = 'high'
    context.drawImage(image, 0, 0, canvas.width, canvas.height)
    const pixels = context.getImageData(0, 0, canvas.width, canvas.height)
    const data = pixels.data
    let lightness = 0
    for (let index = 0; index < data.length; index += 4) {
      lightness += (Math.max(data[index], data[index + 1], data[index + 2]) + Math.min(data[index], data[index + 1], data[index + 2])) / 510
    }
    if (lightness / (data.length / 4) < 0.35) {
      for (let index = 0; index < data.length; index += 4) {
        const [r, g, b] = relight([data[index], data[index + 1], data[index + 2]])
        ;[data[index], data[index + 1], data[index + 2]] = [r, g, b]
      }
      context.putImageData(pixels, 0, 0)
    }
    image.src = canvas.toDataURL('image/png')
    await image.decode()
  }

  // In print a diagram from images/, or a Mermaid diagram whose labels would print smaller than 5 pt, lies across a
  // page of its own, its top to the left (print.css). It is as long as the page's height less its caption, and no wider
  // than the text column. A heading just before it would be left alone at the foot of the page before, so the diagram
  // moves down past the paragraph that follows the heading.
  function turnDiagrams() {
    const width = document.createElement('style')
    width.textContent = `section.chapter { width: ${column}px; }`
    document.head.append(width)
    for (const holder of document.querySelectorAll('.landscape')) {
      const previous = holder.previousElementSibling
      const next = holder.nextElementSibling
      if (previous?.matches('h3, h4, h5, h6') && next && !next.matches('h3, h4, h5, h6, .landscape')) next.after(holder)

      const svg = holder.querySelector('svg')
      const { width: naturalWidth, height: naturalHeight } = svg.viewBox.baseVal
      const caption = holder.querySelector('figcaption')?.getBoundingClientRect().height ?? 0
      const largest = holder.classList.contains('mermaid') ? mermaidScale * naturalWidth : Infinity
      const length = Math.min(turnedLength - caption - 0.2 * inch, (column * naturalWidth) / naturalHeight, largest)
      const thickness = (length * naturalHeight) / naturalWidth
      const turn = holder.querySelector('.landscape-turn')
      turn.style.width = `${column}px`
      turn.style.height = `${length}px`
      svg.style.width = `${length}px`
      svg.style.height = `${thickness}px`
      svg.style.left = `${(column - thickness) / 2}px`
      svg.style.transform = `translateY(${length}px) rotate(-90deg)`
    }
    width.remove()
  }

  async function drawDiagrams() {
    await Promise.all(
      ['Source Sans 3 Variable', 'Source Code Pro Variable'].map((family) => document.fonts.load(`12px "${family}"`)),
    )
    for (const pre of document.querySelectorAll('pre.mermaid-source')) {
      const diagram = document.createElement('div')
      diagram.className = 'mermaid'
      diagram.textContent = pre.textContent
      pre.replaceWith(diagram)
    }
    mermaid.initialize({
      startOnLoad: false,
      securityLevel: 'strict',
      theme: 'base',
      fontFamily: '"Source Sans 3 Variable", sans-serif',
      themeVariables: {
        fontFamily: '"Source Sans 3 Variable", sans-serif',
        fontSize: '15px',
        primaryColor: '#f7efe5',
        primaryBorderColor: '#a9764b',
        primaryTextColor: '#2b1a10',
        secondaryColor: '#eef2f6',
        tertiaryColor: '#fbf8f4',
        lineColor: '#6b5442',
        noteBkgColor: '#fff6d8',
        noteBorderColor: '#c8a64b',
        actorBkg: '#f7efe5',
        actorBorder: '#a9764b',
        signalColor: '#4a3626',
        signalTextColor: '#2b1a10',
        labelBoxBkgColor: '#f7efe5',
        clusterBkg: '#fbf8f4',
        clusterBorder: '#cdb9a5',
        edgeLabelBackground: '#ffffff',
      },
    })
    await mermaid.run({ querySelector: 'div.mermaid' })
    for (const svg of document.querySelectorAll('div.mermaid > svg')) fitDiagram(svg)
  }

  // Mermaid draws its labels at 15 px. In the book they print at 80% of that, 9 pt, smaller than the text around them.
  const mermaidScale = 0.8

  // A diagram too wide or too tall for the page shrinks until it fits, keeping its shape. In print one that would
  // shrink so far that its labels print smaller than 5 pt lies across a page instead (turnDiagrams), if that makes it
  // larger.
  function fitDiagram(svg) {
    const { width: naturalWidth, height: naturalHeight } = svg.viewBox.baseVal
    const scale = Math.min(mermaidScale, column / naturalWidth, diagramHeight / naturalHeight)
    const smallest = 5.1 / 0.75 / 15
    if (settings.print && scale < smallest) {
      const turned = Math.min(mermaidScale, (turnedLength - 0.2 * inch) / naturalWidth, column / naturalHeight)
      if (turned > scale) {
        const turn = document.createElement('div')
        turn.className = 'landscape-turn'
        svg.removeAttribute('style')
        svg.replaceWith(turn)
        turn.append(svg)
        turn.parentElement.classList.add('landscape')
        return
      }
    }
    svg.removeAttribute('style')
    svg.setAttribute('width', String(naturalWidth * scale))
    svg.setAttribute('height', String(naturalHeight * scale))
  }

  // ---------- while Paged.js lays the pages out ----------

  // When a word is hyphenated across the foot of the page, Paged.js breaks the page inside it and adds its own hyphen,
  // which can be wider than the one Chromium drew. The last line then no longer fits, Chromium moves it (and, for
  // widows, the line before it) past the foot, and those lines are lost. Starting the next page at the word's first
  // letter instead keeps the word whole, as typesetters do anyway, and only makes the last line shorter.
  function keepWordsWhole() {
    const letter = /[\p{L}\p{M}\u00ad]/u
    class WholeWords extends Paged.Handler {
      onOverflow(overflow) {
        const node = overflow?.startContainer
        if (node?.nodeType !== Node.TEXT_NODE || node.parentElement.closest('pre')) return overflow
        const text = node.textContent
        let start = overflow.startOffset
        if (!letter.test(text[start] ?? '')) return overflow
        while (start > 0 && letter.test(text[start - 1])) start -= 1
        // A word at the very start of its text node stays as it is: Paged.js doesn't break a text node before its
        // first character.
        if (start > 0) overflow.setStart(node, start)
        return overflow
      }
    }
    Paged.registerHandlers(WholeWords)
  }

  // After Paged.js removes what doesn't fit on a page, Chromium lays out what is left again, and it can take more room
  // than before: a box that now ends on this page gets back its bottom border, padding and margins. Lines pushed past
  // the foot would be lost, so Paged.js breaks the page again, earlier, until nothing is past the foot. Paged.js
  // doesn't export its Layout class, so this reaches it through the layout the first page's hook receives.
  function breakUntilItFits() {
    let patched = false
    class BreakUntilItFits extends Paged.Handler {
      onPageLayout(wrapper, breakToken, layout) {
        if (patched) return
        patched = true
        const prototype = Object.getPrototypeOf(layout)
        const findBreakToken = prototype.findBreakToken
        prototype.findBreakToken = function (rendered, source, bounds, previous, extract = true) {
          let token = findBreakToken.call(this, rendered, source, bounds, previous, extract)
          while (token && extract) {
            const earlier = findBreakToken.call(this, rendered, source, bounds, previous, extract)
            if (!earlier || earlier.equals(token) || earlier.equals(previous)) break
            token = earlier
          }
          return token
        }
      }
    }
    Paged.registerHandlers(BreakUntilItFits)
  }

  async function prepare() {
    try {
      await document.fonts.ready
      keepWordsWhole()
      breakUntilItFits()
      for (const chapter of chapters) {
        prefixIds(chapter)
      }
      for (const chapter of chapters) {
        rewriteLinks(chapter)
        tidyCode(chapter)
        wrapCodeBetweenWords(chapter)
        addBreakPoints(chapter)
        openDetails(chapter)
        await makeFigures(chapter)
      }
      await drawDiagrams()
      if (settings.print) turnDiagrams()
      keepBlocksTogether()
    } catch (error) {
      window.bookResult = { error: describe(error) }
      throw error
    }
  }

  // ---------- after Paged.js ----------

  // Every animation loops back to its start a moment before its end. Stopping just before that shows the story's last
  // step with everything it has done.
  function freezeAnimations() {
    for (const svg of document.querySelectorAll('svg.animation')) {
      const durations = [...svg.querySelectorAll('animate, animateMotion')].map((e) => parseFloat(e.getAttribute('dur')))
      const loop = Math.max(...durations.filter((value) => value > 0))
      svg.pauseAnimations()
      svg.setCurrentTime(loop - 1)
    }
  }

  // ---------- print only: what a print shop needs from every drawing ----------

  // [red, green, blue, alpha] from a computed colour such as rgb(1, 2, 3) or rgba(1, 2, 3, 0.5); null for none, a
  // gradient or anything else that is not one colour.
  function parseColor(value) {
    const match = /^rgba?\(([\d.]+),\s*([\d.]+),\s*([\d.]+)(?:,\s*([\d.]+))?\)$/.exec(value)
    return match ? [+match[1], +match[2], +match[3], match[4] === undefined ? 1 : +match[4]] : null
  }

  const rgb = ([r, g, b]) => `rgb(${Math.round(r)}, ${Math.round(g)}, ${Math.round(b)})`
  const over = (color, alpha, under) => color.slice(0, 3).map((value, index) => under[index] + alpha * (value - under[index]))

  // A dark diagram turns light: every colour keeps its hue and saturation and takes the opposite lightness, so light
  // text on a dark box becomes dark text on a light box. The darkest backgrounds become white, the other dark
  // boxes pale tints, so that a page of diagram needs little ink, and the bright colours of labels dark enough to read
  // on paper.
  function relight([r, g, b]) {
    ;[r, g, b] = [r / 255, g / 255, b / 255]
    const max = Math.max(r, g, b)
    const min = Math.min(r, g, b)
    const lightness = (max + min) / 2
    if (lightness < 0.12) return [255, 255, 255]
    const delta = max - min
    const saturation = delta === 0 ? 0 : delta / (1 - Math.abs(2 * lightness - 1))
    let hue = 0
    if (delta) {
      if (max === r) hue = ((g - b) / delta) % 6
      else if (max === g) hue = (b - r) / delta + 2
      else hue = (r - g) / delta + 4
    }
    const light = lightness < 0.4 ? 1 - 0.55 * lightness : Math.min(1 - lightness, 0.38)
    const chroma = (1 - Math.abs(2 * light - 1)) * saturation
    const x = chroma * (1 - Math.abs((hue % 2) - 1))
    const m = light - chroma / 2
    const [r1, g1, b1] = [[chroma, x, 0], [x, chroma, 0], [0, chroma, x], [0, x, chroma], [x, 0, chroma], [chroma, 0, x]][
      Math.floor((hue + 6) % 6)
    ]
    return [(r1 + m) * 255, (g1 + m) * 255, (b1 + m) * 255]
  }

  // A print shop flattens anything see-through, and the result may not look like the screen. So every shape's colour
  // is worked out here instead: what it looks like over the background, fully opaque. A dark diagram is worked out
  // over its own dark background, then turned light. Shapes that can't be seen at this moment are left out. Lines
  // thinner than 0.5 pt can print faintly, so they get thicker, and the labels of a diagram from images/ grow to 5 pt
  // where the page is too small for them.
  function prepareForPrint(svg) {
    const dark = svg.classList.contains('diagram')
    const background = dark ? parseColor(getComputedStyle(svg.querySelector('rect')).fill) : [255, 255, 255]
    const paint = (color, alpha) => {
      const flat = over(color, alpha, background)
      return rgb(dark ? relight(flat) : flat)
    }
    const changes = []
    for (const element of svg.querySelectorAll('rect, circle, ellipse, path, line, polyline, polygon, text, tspan')) {
      let alpha = 1
      for (let node = element; node !== svg; node = node.parentElement) alpha *= parseFloat(getComputedStyle(node).opacity)
      const style = getComputedStyle(element)
      const change = { element, properties: {} }
      for (const property of ['fill', 'stroke']) {
        const color = parseColor(style.getPropertyValue(property))
        if (!color) continue
        const opacity = alpha * color[3] * parseFloat(style.getPropertyValue(`${property}-opacity`))
        change.properties[property] = opacity < 0.02 ? 'none' : paint(color, opacity)
        change.properties[`${property}-opacity`] = '1'
      }
      const width = parseFloat(style.strokeWidth)
      const matrix = element.getScreenCTM()
      if (change.properties.stroke && change.properties.stroke !== 'none' && width && matrix) {
        const points = Math.hypot(matrix.a, matrix.b) * width * 0.75
        if (points < 0.55) change.properties['stroke-width'] = `${(width * 0.55) / points}px`
      }
      if (dark && element.tagName === 'text' && matrix) {
        const size = parseFloat(style.fontSize)
        const points = Math.hypot(matrix.a, matrix.b) * size * 0.75
        if (points < 5.1) change.properties['font-size'] = `${(size * 5.1) / points}px`
      }
      // Mermaid leaves specks, such as the box of a label with no text. A print shop reads one as a line too thin to
      // print.
      const box = element.getBoundingClientRect()
      const stroked = change.properties.stroke && change.properties.stroke !== 'none'
      if (element.tagName !== 'text' && element.tagName !== 'tspan' && !stroked && Math.min(box.width, box.height) * 0.75 < 0.2) {
        change.properties.display = 'none'
      }
      changes.push(change)
    }
    // Mermaid writes its labels as HTML.
    for (const element of svg.querySelectorAll('foreignObject *')) {
      const style = getComputedStyle(element)
      const change = { element, properties: {} }
      for (const property of ['color', 'background-color']) {
        const color = parseColor(style.getPropertyValue(property))
        if (color && color[3] < 1) change.properties[property] = color[3] < 0.02 ? 'transparent' : paint(color, color[3])
      }
      changes.push(change)
    }
    for (const { element, properties } of changes) {
      for (const [property, value] of Object.entries(properties)) element.style.setProperty(property, value, 'important')
    }
    svg.querySelectorAll('animate[attributeName="opacity"]').forEach((animation) => animation.remove())
    for (const element of [svg, ...svg.querySelectorAll('*')]) element.style.setProperty('opacity', '1', 'important')
  }

  // Paged.js 0.4.3 writes each running head's text as a CSS string without its closing quote, which swallows
  // whatever the margin box shows after it. This closes them.
  function closeRunningHeads(pages) {
    for (const page of pages) {
      for (const property of [...page.style]) {
        if (!property.startsWith('--pagedjs-string-')) continue
        const value = page.style.getPropertyValue(property)
        const closed = value.length > 1 && value.endsWith('"') && !value.endsWith('\\"')
        if (!closed) page.style.setProperty(property, value + '"')
      }
    }
  }

  // The number printed on each page. Chromium does not apply the page-counter resets Paged.js sets for book.css, so
  // the pages are numbered here instead: none on the cover, roman from the half-title, arabic from the first part.
  // Paged.js's own counting, which places the numbers in the contents, does follow the resets and gives the same numbers.
  function numberPages(pages) {
    let style = 'none'
    let number = 0
    for (const page of pages) {
      if (page.querySelector('.half-title:not([data-split-from])')) [style, number] = ['roman', 0]
      if (page.querySelector('.first-part:not([data-split-from])')) [style, number] = ['arabic', 0]
      number += 1
      const folio = style === 'roman' ? toRoman(number) : style === 'arabic' ? String(number) : ''
      page.style.setProperty('--folio', `"${folio}"`)
    }
  }

  function toRoman(value) {
    const numerals = [[10, 'x'], [9, 'ix'], [5, 'v'], [4, 'iv'], [1, 'i']]
    let result = ''
    for (const [amount, numeral] of numerals) {
      while (value >= amount) {
        result += numeral
        value -= amount
      }
    }
    return result
  }

  // Layout problems worth a look in the PDF: something wider than the text column, text missing past the foot of a
  // page, one line of a paragraph alone on a page, and a heading or block title left as the last thing on a page, away
  // from the text it introduces.
  function checkLayout(pages, source) {
    const snippet = (element) => element.textContent.trim().replace(/\s+/g, ' ').slice(0, 60)
    pages.forEach((page, index) => {
      const area = page.querySelector('.pagedjs_page_content')
      for (const element of area.querySelectorAll('pre, table, figure, .mermaid, p, li')) {
        if (element.scrollWidth > element.clientWidth + 3) {
          warnings.push(`PDF page ${index + 1}: wider than the text column: "${snippet(element)}"`)
        }
      }
      const walker = document.createTreeWalker(area, NodeFilter.SHOW_TEXT, (node) =>
        node.textContent.trim() ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_SKIP,
      )
      let last = null
      // Paged.js lays each page out as columns and shows only the first. Text that Chromium moves past the foot of the
      // page lands in a hidden column, and the PDF leaves it out.
      const box = area.getBoundingClientRect()
      while (walker.nextNode()) {
        last = walker.currentNode
        const range = document.createRange()
        range.selectNodeContents(last)
        if ([...range.getClientRects()].some((rect) => rect.left > box.right || rect.bottom > box.bottom + 1)) {
          warnings.push(`PDF page ${index + 1}: text missing, past the foot of the page: "${snippet(last.parentElement)}"`)
        }
      }
      // A paragraph split across two pages keeps at least two lines on each (orphans and widows, keepBlocksTogether).
      // A list item that only breaks between its text and a list inside it is not split in its text.
      for (const element of area.querySelectorAll(':is(p, li):is([data-split-from], [data-split-to])')) {
        const whole = source.querySelector(`[data-ref="${element.dataset.ref}"]`)
        if (whole.querySelector('p, ul, ol, div, pre, table') || lineCount(element) > 1) continue
        warnings.push(`PDF page ${index + 1}: one line of a paragraph alone on the page: "${snippet(element)}"`)
      }
      const stranded = last?.parentElement.closest('h3, h4, h5, .custom-block-title, .code-title')
      if (stranded && index + 1 < pages.length) {
        warnings.push(`PDF page ${index + 1}: ends with the heading "${snippet(stranded)}"`)
      }
    })
  }

  // flow is Paged.js's Chunker; its source holds the book's content as it was before Paged.js split it into pages.
  function finish(flow) {
    try {
      freezeAnimations()
      if (settings.print) document.querySelectorAll('.pagedjs_page svg').forEach(prepareForPrint)
      const pages = [...document.querySelectorAll('.pagedjs_page')]
      const indexOf = (selector) => pages.findIndex((page) => page.querySelector(selector))
      closeRunningHeads(pages)
      numberPages(pages)
      checkLayout(pages, flow.source)
      window.bookResult = {
        pages: pages.length,
        frontStart: indexOf('.half-title'),
        bodyStart: indexOf('.part'),
        warnings: [...new Set(warnings)],
      }
    } catch (error) {
      window.bookResult = { error: describe(error) }
    }
  }

  window.PagedConfig = { auto: true, before: prepare, after: finish }
})()
