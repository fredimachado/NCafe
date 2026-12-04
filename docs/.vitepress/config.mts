import { fileURLToPath } from 'node:url'
import { defineConfig, type DefaultTheme, type LocaleConfig } from 'vitepress'
import { withMermaid } from 'vitepress-plugin-mermaid'
import { checkTranslations } from './check-translations'
import { locales, prefix } from './locales'
import type { Locale } from './locales/types'
import { structure, type PageNode } from './structure'

const repo = 'https://github.com/fredimachado/NCafe'

// A language's text for a key, or a build error naming what is missing, so a new page or group can't go untranslated.
function text(labels: Record<string, string>, key: string, language: string) {
  const label = labels[key]
  if (!label) throw new Error(`The ${language} language file has no text for "${key}".`)
  return label
}

function sidebar(key: string, locale: Locale): DefaultTheme.SidebarItem[] {
  const page = (node: PageNode): DefaultTheme.SidebarItem => ({
    text: text(locale.pages, node.path, locale.label),
    link: prefix(key) + node.path,
    ...(node.pages && { collapsed: true, items: node.pages.map(page) }),
  })

  return structure.map((group) => ({
    text: text(locale.groups, group.key, locale.label),
    ...('collapsed' in group && { collapsed: group.collapsed }),
    items: group.pages.map(page),
  }))
}

function nav(key: string, locale: Locale): DefaultTheme.NavItem[] {
  return structure.flatMap((group) =>
    'nav' in group
      ? [
          {
            text: text(locale.groups, group.key, locale.label),
            link: prefix(key) + group.nav.link,
            activeMatch: prefix(key) + group.nav.activeMatch,
          },
        ]
      : [],
  )
}

function themeFile(name: string) {
  return fileURLToPath(new URL(`./theme/${name}`, import.meta.url))
}

const siteLocales: LocaleConfig<DefaultTheme.Config> = Object.fromEntries(
  Object.entries(locales).map(([key, locale]) => [
    key,
    {
      label: locale.label,
      lang: locale.lang,
      description: locale.description,
      themeConfig: {
        ...locale.theme,
        nav: nav(key, locale),
        sidebar: sidebar(key, locale),
        editLink: { pattern: `${repo}/edit/main/docs/:path`, text: locale.editLinkText },
      },
    },
  ]),
)

const searchLocales = Object.fromEntries(
  Object.entries(locales)
    .filter(([, locale]) => locale.search)
    .map(([key, locale]) => [key, { translations: locale.search }]),
)

export default withMermaid(
  defineConfig({
    title: 'NCafe',
    base: '/NCafe/',
    cleanUrls: true,
    // docs/book/ holds the PDF book's build, not pages of the site.
    srcExclude: ['book/**'],
    lastUpdated: true,
    // Pages link to the running app on localhost (dashboards, Swagger). Every other dead link fails the build.
    ignoreDeadLinks: 'localhostLinks',
    head: [['link', { rel: 'icon', type: 'image/svg+xml', href: '/NCafe/logo.svg' }]],

    locales: siteLocales,

    themeConfig: {
      logo: '/logo.svg',
      search: { provider: 'local', options: { locales: searchLocales } },
      externalLinkIcon: true,
      socialLinks: [{ icon: 'github', link: repo }],
    },

    vite: {
      resolve: {
        // VitePress's language menus show only the language's name. These show its flag next to it.
        alias: [
          { find: /^.*\/VPNavBarTranslations\.vue$/, replacement: themeFile('LanguageMenu.vue') },
          { find: /^.*\/VPNavScreenTranslations\.vue$/, replacement: themeFile('LanguageMenuScreen.vue') },
        ],
      },
      // Mermaid 11 pulls in CommonJS packages (fastdom among them) that the dev server must pre-bundle.
      optimizeDeps: { include: ['mermaid'] },
    },

    buildEnd: (site) => checkTranslations(site, Object.keys(locales)),

    mermaid: {
      securityLevel: 'strict',
    },
  }),
)
