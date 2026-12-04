import type { Locale } from './types'

export default {
  label: 'English',
  flag: '/flags/us.svg',
  lang: 'en',
  description: 'Learn microservices, CQRS and event sourcing in .NET by following orders through a small café.',

  groups: {
    start: 'Start here',
    run: 'Run it',
    concepts: 'Concepts',
    services: 'The services',
    operations: 'When things go wrong',
    reference: 'Reference',
    contributing: 'Contributing',
  },

  pages: {
    '/guide/what-is-ncafe': 'What is NCafe?',
    '/guide/big-picture': 'The big picture',
    '/guide/order-flow': 'Follow one order',
    '/guide/key-ideas': 'The ideas in plain words',

    '/run/prerequisites': 'What to install',
    '/run/aspire': 'Run with Aspire',
    '/run/docker': 'Run with Docker Compose',
    '/run/standalone': 'Run the pieces yourself',
    '/run/berthy': 'Deploy with Berthy',
    '/run/try-it': 'Try it out',
    '/run/look-inside': 'Look inside',

    '/concepts/microservices': 'Microservices',
    '/concepts/clean-architecture': 'Clean Architecture',
    '/concepts/http-apis': 'HTTP APIs',
    '/concepts/event-sourcing': 'Event sourcing',
    '/concepts/cqrs': 'CQRS',
    '/concepts/projections': 'Projections and read models',
    '/concepts/messaging': 'Messaging with RabbitMQ',
    '/concepts/outbox': 'The outbox',
    '/concepts/idempotency': 'Duplicates and idempotency',
    '/concepts/concurrency': 'Versions and conflicts',
    '/concepts/real-time': 'Live updates',
    '/concepts/observability': 'Observability',
    '/concepts/contract-testing': 'Contract testing',

    '/services/admin': 'Admin',
    '/services/cashier/': 'Cashier',
    '/services/cashier/catalog': 'Product catalog',
    '/services/cashier/payment': 'Payment',
    '/services/cashier/cancel-and-refund': 'Cancel and refund',
    '/services/cashier/remake': 'Remake',
    '/services/cashier/pickup': 'Pickup',
    '/services/barista/': 'Barista',
    '/services/barista/replicas': 'Two Barista instances',
    '/services/workers': 'Workers',
    '/services/gateway': 'Gateway',
    '/services/web-ui/': 'Web UI',
    '/services/web-ui/barista-board': 'How the Barista board stays right',

    '/operations/failures': 'What happens when a part fails',
    '/operations/dead-letters': 'Dead-lettered messages',
    '/operations/parked-events': 'Parked events',
    '/operations/reset': 'Reset and rebuild data',
    '/operations/troubleshooting': 'Troubleshooting',

    '/reference/admin': 'Admin API and events',
    '/reference/cashier': 'Cashier API and events',
    '/reference/barista': 'Barista API and events',
    '/reference/messages': 'Messages between services',
    '/reference/configuration': 'Configuration',
    '/reference/ports': 'Ports and URLs',
    '/reference/project-map': 'Project map',
    '/reference/tech-stack': 'Tech stack',
    '/reference/glossary': 'Glossary',

    '/contributing/checks': 'Run the checks',
    '/contributing/ci': 'Continuous integration',
    '/contributing/contracts': 'Change a message contract',
    '/contributing/diagrams': 'Diagrams and the demo GIF',
    '/contributing/docs': 'Edit this site',
    '/contributing/translations': 'Translate this site',
  },

  // VitePress's defaults are already in English; only the text NCafe changes is here.
  theme: {
    outline: { level: [2, 3], label: 'On this page' },
    footer: { message: 'NCafe is sample code for learning. It is not meant for production.' },
  },

  editLinkText: 'Suggest a change to this page',

  diagrams: {
    dialogLabel: 'Enlarged diagram',
    enlargeHint: 'Click to see it full size',
  },
} satisfies Locale
