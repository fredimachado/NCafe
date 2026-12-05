import type { BookLocale } from './types.ts'

export default {
  site: 'root',
  file: 'en',
  lang: 'en',

  title: 'NCafe',
  subtitle: 'Learn microservices by following a coffee order',
  author: 'Fredi Machado',
  coverCredit: 'and Claude, who did most of the typing',
  description:
    'A small café built with .NET. Every order goes from the counter to the barista to the pickup shelf, and each step ' +
    'shows one idea that large systems use.',
  keywords: ['microservices', 'event sourcing', 'CQRS', '.NET', 'RabbitMQ', 'KurrentDB', 'outbox', 'idempotency'],
  thanks: `
<p>I want to thank my wife Mariana, the love of my life, for always being on my side in the best and worst times,
even when I prioritized my career and couldn't give her all the attention and support she needed.</p>
<p>Isabella (16) and Rafaella (11), I love you both so much. You are the reason your mom and I work so hard and try
our best to give you the best education and guide you to be the best versions of yourselves.</p>`,
  aboutAuthor: {
    title: 'About the author',
    html: `
<p>Fredi Machado is a software engineer in Queensland, Australia. Husband, father, electronics geek and guitarist,
Fredi is fascinated by technology and astronomy.</p>
<p>NCafe is where Fredi puts the ideas behind large systems into a project small enough to run on one computer, and
this book follows them through it.</p>
<p>Website: <a href="https://fredimachado.com">fredimachado.com</a><br>
GitHub: <a href="https://github.com/fredimachado">github.com/fredimachado</a></p>`,
  },
  backCover: {
    heading: 'Follow one coffee order through a real microservices system.',
    html: `
<p>NCafe is a small café built with .NET. A cashier takes the order, a barista makes it, and the customer picks it
up. Behind those three steps are the ideas that large systems depend on, and this book shows each one in code you can
run on your own computer.</p>
<ul>
<li>Services that own their data and talk through events</li>
<li>Event sourcing with KurrentDB, and read models built from the events</li>
<li>Messages with RabbitMQ, the outbox, and handlers that are safe to run twice</li>
<li>What happens when a part fails, and how to recover</li>
</ul>
<p>Every chapter starts with the idea in everyday words, then shows the code. Read as far as you need.</p>`,
  },

  words: {
    cover: 'Cover',
    contents: 'Contents',
    part: 'Part',
    chapter: 'Chapter',
    figure: 'Figure',
    version: 'Version',
    edition: (version, date) => `Version ${version}, published ${date}`,
    builtFrom: (commit, dirty) =>
      dirty ? `Built from commit ${commit}, with changes not yet committed.` : `Built from commit ${commit}.`,
    animated: 'This figure moves on the website. Watch it at',
  },

  colophon: [
    'This book is the NCafe documentation website in book form. Both are made from the same pages, so they say the same ' +
      'thing. The website is always the newest: {site}.',
    'The code it describes, and the source of this book, are on GitHub: {repo}. Found a mistake? Open an issue there.',
    'Some figures are animations on the website. The book shows one moment of each and links to the page that plays it.',
  ],

  preface: {
    title: 'About this book',
    html: `
<p>NCafe is a small café built with .NET. Every order goes from the counter to the barista to the pickup shelf, and
each step shows one idea that large systems use: microservices, event sourcing, CQRS, messaging, the outbox and
idempotency. This book follows those orders through the code.</p>

<h2>How this book is organized</h2>
<p>The book goes from simple to detailed. You can stop at any level.</p>
<ol>
<li><strong>Start here</strong> explains what NCafe does in everyday words. If you only read four chapters, read these.</li>
<li><strong>Run it</strong> gets the café running on your computer, so you can try each idea as you read about it, and
ends with exercises that break it on purpose.</li>
<li><strong>Concepts</strong> teaches one idea per chapter. Each chapter starts with the idea in general, then shows how
NCafe uses it.</li>
<li><strong>The services</strong> and <strong>Reference</strong> describe the real code: every endpoint, event, message
and setting.</li>
<li><strong>When things go wrong</strong> shows what NCafe does when a part fails and how you recover.</li>
<li><strong>Beyond NCafe</strong> covers what NCafe chose not to do and a real system needs: changing events safely,
deadlines, load, monitoring, backups, security and personal data. Each chapter says what NCafe would add first.</li>
<li><strong>Contributing</strong> shows how to run the checks and change NCafe.</li>
</ol>

<h2>Reading it</h2>
<p>Words you may not know are linked the first time a chapter uses them, and the glossary in the Reference part
collects all of them. Links to other chapters take you there, and the “Go deeper” notes at the end of a section give
the page they point to. Links to the source code open it on GitHub.</p>
<p>The book is the documentation website, {site}, laid out for reading from start to end. Where the website shows an
animation, the book shows one moment of it and gives the address of the page that plays it.</p>
`,
  },

  parts: {
    start: 'What NCafe is, the pieces it is made of, and one order followed from the counter to the customer. No code yet.',
    run: 'Install the tools, start everything with one command, then place an order and watch it move.',
    concepts:
      'Event sourcing, CQRS, message queues, the outbox and idempotency, each explained from zero and then shown in ' +
      'NCafe’s code.',
    services:
      'Admin, Cashier, Barista, the workers, the gateway and the web UI. Every endpoint, event and message, with links to ' +
      'the source.',
    operations:
      'What happens when RabbitMQ or Redis stops, how retries and dead-letter queues work, and how to reset the data.',
    beyond:
      'What a real system adds that NCafe leaves out: where to split services, changing events, calling services ' +
      'directly, deadlines, load, monitoring, backups, security and personal data.',
    reference: 'API endpoints, messages, settings, ports, the folder map and a glossary of every term in this book.',
    contributing: 'How to run the checks, how the pipelines work, and how to change a message contract.',
  },
} satisfies BookLocale
