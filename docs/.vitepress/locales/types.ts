import type { DefaultTheme } from 'vitepress'

// Everything one language needs besides its pages. Each language has one file in this folder; index.ts lists them.
export interface Locale {
  // The name in the language menu, written in the language itself.
  label: string
  // The flag shown next to the name in the language menu and in the README, a file in docs/public/flags/.
  flag: string
  // The BCP 47 language tag, set as <html lang> and used to format dates.
  lang: string
  // The site description for search engines and link previews.
  description: string
  // Sidebar and top menu names, by the group keys in ../structure.ts.
  groups: Record<string, string>
  // Sidebar names, by the page paths in ../structure.ts. Every page needs one.
  pages: Record<string, string>
  // VitePress's own interface text: the outline title, previous and next links, the footer and so on.
  theme: DefaultTheme.Config
  // The link at the bottom of every page that opens its Markdown file on GitHub.
  editLinkText: string
  // The search box and its dialog. Leave it out to keep VitePress's English text.
  search?: DefaultTheme.LocalSearchOptions['translations']
  // Text the site's own theme code shows (theme/index.ts).
  diagrams: {
    // Read by screen readers for the dialog that shows a diagram at full size.
    dialogLabel: string
    // Tooltip on a diagram or image that shrank to fit the page.
    enlargeHint: string
  }
}
