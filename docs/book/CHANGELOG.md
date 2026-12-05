# Changelog of the NCafe book

Every version of the PDF books, newest first. The Book workflow uses the section of a version as the notes of its
GitHub release, so each section starts with `## ` and the version, exactly as in `edition.json`.

## 2.0.0

Published 6 December 2026.

The book's structure changed: a new part, new chapters, and three chapters that moved to the website only.

- A new part, "Beyond NCafe", covers what NCafe chose not to do and a real system needs. Its eleven chapters: where to
  split services, changing events and messages, deploying without downtime, calling another service directly,
  processes that never finish, load and backpressure, queues and logs, what to watch in production, backups and high
  availability, security, and personal data in an event log. Each says what NCafe would add first.
- Two new chapters in "Concepts": "Sagas", on two-phase commit, choreography, orchestration and compensation, and
  "Eventual consistency", on the aggregate as the consistency boundary, reading your own writes and uniqueness across
  aggregates.
- A new chapter in "Run it", "Break it yourself", has five exercises that stop parts of NCafe and watch each recovery
  in the Aspire dashboard. The fake payment gateway has a new test card for it, whose first charge fails as if the
  gateway could not be reached.
- "Look inside" walks through the Aspire dashboard's trace view, with pictures of one order's trace and a failed
  payment. "Run with Aspire" says why Aspire is worth it, and "Observability" follows OpenTelemetry beyond the
  dashboard.
- New sections on what a message carries, messages that arrive out of order, why exactly-once delivery does not exist,
  and long streams and snapshots. The glossary has 49 new terms.
- A page of thanks follows the copyright page, and the book ends with a page about the author.
- "Edit this site", "Translate this site" and "Diagrams and the demo GIF" are about making the website, so they are on
  the website only.
- The lines of text sit a little closer together, which saves pages. A long dotted name in a table can break after its
  dots.

## 1.3.0

Published 5 December 2026.

The books of 1.2.3, under the version their new sections call for:

- "Deploy with Berthy" says that you need a domain of your own on Cloudflare, and "Make the manifests yours" shows
  what to change. "What Berthy is" explains what the Cloudflare Tunnel gives you.
- "Deploy without a domain" runs NCafe in a `private` environment, reached through an SSH tunnel.
- "Look inside" covers `berthy logs` and Berthy's terminal UI, and "Stop and start again" stops every app and keeps
  the data.

## 1.2.3

Published 5 December 2026.

- "Deploy with Berthy" says that you need a domain of your own on Cloudflare. A new section, "Make the manifests
  yours", shows what to change in the manifests, which name the author's domain, Cloudflare account and server. "What
  Berthy is" explains what the Cloudflare Tunnel gives you: an HTTPS address on your own subdomain, with no port open
  on the server.
- A new section, "Deploy without a domain", runs NCafe in a `private` environment with no domain and no Cloudflare
  account. A small proxy puts the web UI, the gateway and the Aspire dashboard on the server's loopback, and an SSH
  tunnel brings them to your machine.
- "Look inside" has new parts on reading the apps' logs with `berthy logs`, and on Berthy's terminal UI, with pictures
  of its tabs.
- A new section, "Stop and start again", stops every app and keeps the data, and says how to bring them back.

## 1.2.2

Published 5 December 2026.

- The cover credits Claude, under the author's name, for doing most of the typing.

## 1.2.1

Published 5 December 2026.

- "Deploy with Berthy" has a new section, "Remove the environment", that takes an environment off the server and off
  Cloudflare. It warns that this deletes the data, and says how Berthy can back the data up first.
- A long command in a code block now wraps between words, so an option such as `--build` no longer ends a line as `--`.

## 1.2.0

Published 5 December 2026.

- In "Deploy with Berthy", the KurrentDB and RabbitMQ web pages can listen on the server's address on your home network,
  as they do in the `dev` environment. The chapter says how to keep them on the server's loopback and reach them
  through an SSH tunnel instead, and how to read RabbitMQ's password, which Berthy hides.
- The tech stack page now lists MediatR 12.5.0, the last version under the Apache 2.0 license, and says not to
  upgrade it.

## 1.1.0

Published 5 December 2026.

- A new chapter, "Deploy with Berthy", shows how to run NCafe on your own Linux server with Berthy, published on the
  internet through a Cloudflare Tunnel.
- On that server, the Aspire dashboard shows the services' logs, traces and metrics, and Berthy's own. The Observability
  and Look inside chapters and the reference pages say how.
- No more lines missing at page breaks. Version 1.0.0 lost a sentence on English page 240 and lines on Portuguese pages
  102, 127, 246 and 344.
- A paragraph of three lines or fewer stays on one page, and a word that would be hyphenated across a page turn moves
  whole to the next page.

## 1.0.0

Published 4 December 2026.

- The first edition, in English and Brazilian Portuguese, made from every page of the documentation website.
