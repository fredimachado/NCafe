---
layout: home

hero:
  name: NCafe
  text: Learn microservices by following a coffee order
  tagline: A small café built with .NET. Every order goes from the counter to the barista to the pickup shelf, and each step shows one idea that large systems use.
  image:
    src: /logo.svg
    alt: NCafe logo, a coffee cup
  actions:
    - theme: brand
      text: Start here
      link: /guide/what-is-ncafe
    - theme: alt
      text: Run it on your machine
      link: /run/prerequisites
    - theme: alt
      text: View on GitHub
      link: https://github.com/fredimachado/NCafe

features:
  - title: 1. Start here
    details: What NCafe is, the pieces it is made of, and one order followed from the counter to the customer. No code yet.
    link: /guide/what-is-ncafe
    linkText: Read the overview
  - title: 2. Run it
    details: Install the tools, start everything with one command, then place an order and watch it move.
    link: /run/prerequisites
    linkText: Get it running
  - title: 3. Learn the ideas
    details: Event sourcing, CQRS, message queues, the outbox and idempotency, each explained from zero and then shown in NCafe's code.
    link: /concepts/microservices
    linkText: Read the concepts
  - title: 4. Go deep into each service
    details: Admin, Cashier, Barista, the workers, the gateway and the web UI. Every endpoint, event and message, with links to the source.
    link: /services/admin
    linkText: Explore the services
  - title: When things go wrong
    details: What happens when RabbitMQ or Redis stops, how retries and dead-letter queues work, and how to reset the data.
    link: /operations/failures
    linkText: Read about failures
  - title: Reference
    details: API endpoints, messages, settings, ports, the folder map and a glossary of every term on this site.
    link: /reference/glossary
    linkText: Open the reference
---

## How this site is organized

The site goes from simple to detailed. You can stop at any level.

1. **Start here** explains what NCafe does in everyday words. If you only read four pages, read these.
2. **Run it** gets the café running on your computer, so you can try each idea as you read about it.
3. **Concepts** teaches one idea per page. Each page starts with the idea in general, then shows how NCafe uses it.
4. **The services** and **Reference** describe the real code: every endpoint, event, message and setting.
5. **When things go wrong** shows what NCafe does when a part fails and how you recover.
6. **Beyond NCafe** covers what NCafe chose not to do and a real system needs, from changing events safely to backups
   and personal data. **Contributing** shows how to run the checks and change NCafe or this site.

Words you may not know are linked the first time a page uses them. The [glossary](/reference/glossary) collects all of
them in one place.

Some diagrams are wider than the page and shrink to fit. Click one to see it full size, and click again or press
Escape to close it.

## Read it as a book

Every page of this site is also in a PDF book, laid out for reading from start to end, with a contents list, page
numbers and links between chapters. Download the latest version:

- [NCafe, in English (PDF)](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-en.pdf)
- [NCafe, in Brazilian Portuguese (PDF)](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-pt-BR.pdf)

The site is always the newest. The book is published from it now and then, and its copyright page says which version
you have.

## One order, from counter to pickup

![An order goes from the Cashier page through Cashier API, KurrentDB, the outbox relay and RabbitMQ to Barista, then back to Cashier and the Pickup page](/images/ncafe-order-to-pickup.svg)

The animation plays on its own. [Follow one order](/guide/order-flow) walks through it step by step.
