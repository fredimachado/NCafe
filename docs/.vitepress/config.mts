import { defineConfig } from 'vitepress'
import { withMermaid } from 'vitepress-plugin-mermaid'

const repo = 'https://github.com/fredimachado/NCafe'

// One sidebar for the whole site, in the order a newcomer should read it.
// Each group goes one level deeper than the one before it.
const sidebar = [
  {
    text: 'Start here',
    items: [
      { text: 'What is NCafe?', link: '/guide/what-is-ncafe' },
      { text: 'The big picture', link: '/guide/big-picture' },
      { text: 'Follow one order', link: '/guide/order-flow' },
      { text: 'The ideas in plain words', link: '/guide/key-ideas' },
    ],
  },
  {
    text: 'Run it',
    items: [
      { text: 'What to install', link: '/run/prerequisites' },
      { text: 'Run with Aspire', link: '/run/aspire' },
      { text: 'Run with Docker Compose', link: '/run/docker' },
      { text: 'Run the pieces yourself', link: '/run/standalone' },
      { text: 'Try it out', link: '/run/try-it' },
      { text: 'Look inside', link: '/run/look-inside' },
    ],
  },
  {
    text: 'Concepts',
    collapsed: false,
    items: [
      { text: 'Microservices', link: '/concepts/microservices' },
      { text: 'Clean Architecture', link: '/concepts/clean-architecture' },
      { text: 'HTTP APIs', link: '/concepts/http-apis' },
      { text: 'Event sourcing', link: '/concepts/event-sourcing' },
      { text: 'CQRS', link: '/concepts/cqrs' },
      { text: 'Projections and read models', link: '/concepts/projections' },
      { text: 'Messaging with RabbitMQ', link: '/concepts/messaging' },
      { text: 'The outbox', link: '/concepts/outbox' },
      { text: 'Duplicates and idempotency', link: '/concepts/idempotency' },
      { text: 'Versions and conflicts', link: '/concepts/concurrency' },
      { text: 'Live updates', link: '/concepts/real-time' },
      { text: 'Observability', link: '/concepts/observability' },
      { text: 'Contract testing', link: '/concepts/contract-testing' },
    ],
  },
  {
    text: 'The services',
    collapsed: false,
    items: [
      { text: 'Admin', link: '/services/admin' },
      {
        text: 'Cashier',
        link: '/services/cashier/',
        collapsed: true,
        items: [
          { text: 'Product catalog', link: '/services/cashier/catalog' },
          { text: 'Payment', link: '/services/cashier/payment' },
          { text: 'Cancel and refund', link: '/services/cashier/cancel-and-refund' },
          { text: 'Remake', link: '/services/cashier/remake' },
          { text: 'Pickup', link: '/services/cashier/pickup' },
        ],
      },
      {
        text: 'Barista',
        link: '/services/barista/',
        collapsed: true,
        items: [
          { text: 'Two Barista instances', link: '/services/barista/replicas' },
        ],
      },
      { text: 'Workers', link: '/services/workers' },
      { text: 'Gateway', link: '/services/gateway' },
      {
        text: 'Web UI',
        link: '/services/web-ui/',
        collapsed: true,
        items: [
          { text: 'How the Barista board stays right', link: '/services/web-ui/barista-board' },
        ],
      },
    ],
  },
  {
    text: 'When things go wrong',
    collapsed: true,
    items: [
      { text: 'What happens when a part fails', link: '/operations/failures' },
      { text: 'Dead-lettered messages', link: '/operations/dead-letters' },
      { text: 'Parked events', link: '/operations/parked-events' },
      { text: 'Reset and rebuild data', link: '/operations/reset' },
      { text: 'Troubleshooting', link: '/operations/troubleshooting' },
    ],
  },
  {
    text: 'Reference',
    collapsed: true,
    items: [
      { text: 'Admin API and events', link: '/reference/admin' },
      { text: 'Cashier API and events', link: '/reference/cashier' },
      { text: 'Barista API and events', link: '/reference/barista' },
      { text: 'Messages between services', link: '/reference/messages' },
      { text: 'Configuration', link: '/reference/configuration' },
      { text: 'Ports and URLs', link: '/reference/ports' },
      { text: 'Project map', link: '/reference/project-map' },
      { text: 'Tech stack', link: '/reference/tech-stack' },
      { text: 'Glossary', link: '/reference/glossary' },
    ],
  },
  {
    text: 'Contributing',
    collapsed: true,
    items: [
      { text: 'Run the checks', link: '/contributing/checks' },
      { text: 'Continuous integration', link: '/contributing/ci' },
      { text: 'Change a message contract', link: '/contributing/contracts' },
      { text: 'Diagrams and the demo GIF', link: '/contributing/diagrams' },
      { text: 'Edit this site', link: '/contributing/docs' },
    ],
  },
]

export default withMermaid(
  defineConfig({
    title: 'NCafe',
    description:
      'Learn microservices, CQRS and event sourcing in .NET by following orders through a small café.',
    lang: 'en',
    base: '/NCafe/',
    cleanUrls: true,
    lastUpdated: true,
    // Pages link to the running app on localhost (dashboards, Swagger). Every other dead link fails the build.
    ignoreDeadLinks: 'localhostLinks',
    head: [['link', { rel: 'icon', type: 'image/svg+xml', href: '/NCafe/logo.svg' }]],

    themeConfig: {
      logo: '/logo.svg',
      nav: [
        { text: 'Start here', link: '/guide/what-is-ncafe', activeMatch: '/guide/' },
        { text: 'Run it', link: '/run/prerequisites', activeMatch: '/run/' },
        { text: 'Concepts', link: '/concepts/microservices', activeMatch: '/concepts/' },
        { text: 'Services', link: '/services/admin', activeMatch: '/services/' },
        { text: 'Reference', link: '/reference/glossary', activeMatch: '/reference/' },
      ],
      sidebar,
      outline: { level: [2, 3], label: 'On this page' },
      search: { provider: 'local' },
      externalLinkIcon: true,
      socialLinks: [{ icon: 'github', link: repo }],
      editLink: {
        pattern: `${repo}/edit/main/docs/:path`,
        text: 'Suggest a change to this page',
      },
      footer: {
        message: 'NCafe is sample code for learning. It is not meant for production.',
      },
    },

    vite: {
      // Mermaid 11 pulls in CommonJS packages (fastdom among them) that the dev server must pre-bundle.
      optimizeDeps: { include: ['mermaid'] },
    },

    mermaid: {
      securityLevel: 'strict',
    },
  }),
)
