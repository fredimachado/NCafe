// The site's page structure, shared by every language. Each language gives its own text for the group keys and page
// paths below (see locales/), and keeps its pages in a folder with the same paths: /guide/key-ideas in English is
// /pt-BR/guide/key-ideas in Brazilian Portuguese.
//
// The order is the reading order for a newcomer. Each group goes one level deeper than the one before it.

export interface PageNode {
  path: string
  // Child pages, shown folded under this one in the sidebar.
  pages?: PageNode[]
  // false: the page is only on the website, and the PDF books leave it out (docs/book/build.ts). Their links to it go
  // to the website.
  book?: false
}

export interface GroupNode {
  key: string
  // Whether the group starts folded in the sidebar. Absent: the group cannot be folded.
  collapsed?: boolean
  // The group also appears in the top menu, linking to this page.
  nav?: { link: string; activeMatch: string }
  pages: PageNode[]
}

export const structure = [
  {
    key: 'start',
    nav: { link: '/guide/what-is-ncafe', activeMatch: '/guide/' },
    pages: [
      { path: '/guide/what-is-ncafe' },
      { path: '/guide/big-picture' },
      { path: '/guide/order-flow' },
      { path: '/guide/key-ideas' },
    ],
  },
  {
    key: 'run',
    nav: { link: '/run/prerequisites', activeMatch: '/run/' },
    pages: [
      { path: '/run/prerequisites' },
      { path: '/run/aspire' },
      { path: '/run/docker' },
      { path: '/run/standalone' },
      { path: '/run/berthy' },
      { path: '/run/try-it' },
      { path: '/run/look-inside' },
      { path: '/run/break-it' },
    ],
  },
  {
    key: 'concepts',
    collapsed: false,
    nav: { link: '/concepts/microservices', activeMatch: '/concepts/' },
    pages: [
      { path: '/concepts/microservices' },
      { path: '/concepts/clean-architecture' },
      { path: '/concepts/http-apis' },
      { path: '/concepts/event-sourcing' },
      { path: '/concepts/cqrs' },
      { path: '/concepts/projections' },
      { path: '/concepts/messaging' },
      { path: '/concepts/outbox' },
      { path: '/concepts/idempotency' },
      { path: '/concepts/concurrency' },
      { path: '/concepts/consistency' },
      { path: '/concepts/sagas' },
      { path: '/concepts/real-time' },
      { path: '/concepts/observability' },
      { path: '/concepts/contract-testing' },
    ],
  },
  {
    key: 'services',
    collapsed: false,
    nav: { link: '/services/admin', activeMatch: '/services/' },
    pages: [
      { path: '/services/admin' },
      {
        path: '/services/cashier/',
        pages: [
          { path: '/services/cashier/catalog' },
          { path: '/services/cashier/payment' },
          { path: '/services/cashier/cancel-and-refund' },
          { path: '/services/cashier/remake' },
          { path: '/services/cashier/pickup' },
        ],
      },
      {
        path: '/services/barista/',
        pages: [{ path: '/services/barista/replicas' }],
      },
      { path: '/services/workers' },
      { path: '/services/gateway' },
      {
        path: '/services/web-ui/',
        pages: [{ path: '/services/web-ui/barista-board' }],
      },
    ],
  },
  {
    key: 'operations',
    collapsed: true,
    pages: [
      { path: '/operations/failures' },
      { path: '/operations/dead-letters' },
      { path: '/operations/parked-events' },
      { path: '/operations/reset' },
      { path: '/operations/troubleshooting' },
    ],
  },
  {
    key: 'beyond',
    collapsed: true,
    pages: [
      { path: '/beyond/boundaries' },
      { path: '/beyond/changing-events' },
      { path: '/beyond/deploying' },
      { path: '/beyond/calling-services' },
      { path: '/beyond/deadlines' },
      { path: '/beyond/load' },
      { path: '/beyond/log-brokers' },
      { path: '/beyond/monitoring' },
      { path: '/beyond/backup' },
      { path: '/beyond/security' },
      { path: '/beyond/personal-data' },
    ],
  },
  {
    key: 'reference',
    collapsed: true,
    nav: { link: '/reference/glossary', activeMatch: '/reference/' },
    pages: [
      { path: '/reference/admin' },
      { path: '/reference/cashier' },
      { path: '/reference/barista' },
      { path: '/reference/messages' },
      { path: '/reference/configuration' },
      { path: '/reference/ports' },
      { path: '/reference/project-map' },
      { path: '/reference/tech-stack' },
      { path: '/reference/glossary' },
    ],
  },
  {
    key: 'contributing',
    collapsed: true,
    pages: [
      { path: '/contributing/checks' },
      { path: '/contributing/ci' },
      { path: '/contributing/contracts' },
      { path: '/contributing/diagrams', book: false },
      { path: '/contributing/docs', book: false },
      { path: '/contributing/translations', book: false },
    ],
  },
] satisfies GroupNode[]
