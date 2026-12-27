# Changelog of the NCafe book

Every version of the PDF books, newest first. The Book workflow uses the section of a version as the notes of its
GitHub release, so each section starts with `## ` and the version, exactly as in `edition.json`.

## 2.2.2

Published 28 December 2026.

A correction and an addition, in both languages.

- "Run with Aspire" and "Security in a real system" say where Aspire 17 keeps the RabbitMQ and Redis passwords it
  creates: in its own secret store, a file in your user folder. They used to say the .NET user secrets.
- "Tech stack" lists YamlDotNet 18.1.2. The AppHost names it to replace the version Aspire brings, which has a known
  vulnerability.

## 2.2.1

Published 21 December 2026.

Both languages have a new cover. Three coloured lines rise from a cup of coffee like steam. On the printed book,
they continue across the spine and curve under the text on the back.

The front cover no longer carries the description or version number. The description is on the half-title page,
and the version is on the title and copyright pages.

## 2.2.0

Published 21 December 2026.

"Deploy with Kedgr" follows Kedgr 3.3.0, "Security in a real system" explains why the running images need a scan
every day, and the book says which architecture I recommend starting with.

- The book asks for Kedgr 3.3.0 or later, from [kedgr.com](https://kedgr.com/).
- "Deploy with Kedgr" signs in to Cloudflare with `kedgr cloudflare login` and `connect`, so Kedgr makes its own
  token. Making the token by hand moves to a "Deeper" note.
- Cloudflare Access puts a login in front of the Aspire dashboard and the KurrentDB and RabbitMQ pages, which the
  tunnel now publishes. The home network and an SSH tunnel stay as private ways in. A table lists each app's
  addresses and the login it asks for.
- The deploy chapter covers why a deploy failed (`kedgr history` and `kedgr diagnostics`), an update that stops at
  the first copy that fails, the terminal UI's environment picker, health counts and new Server columns, and the new
  steps to remove an environment. The terminal UI pictures are new.
- A new section, "See what the scan found", reads the results of Kedgr's nightly Trivy scan.
- "Security in a real system" has a new section, "Scan the running images every day": why an image that was clean
  when it was built can be vulnerable today, how fast holes are exploited now, what AI agents change, how NCafe does
  it under Kedgr, and what a real system adds. Alerts for the scan come first in "What NCafe would add first".
- "Microservices" has a new section, "Which to start with". It compares a modular monolith with microservices point
  by point, recommends starting with a modular monolith, and says why NCafe is split from the start anyway. "What is
  NCafe?" and "Where to split services" link to it.
- Step 3 of the deploy uses image versions that answer the workers' health check. The versions it named before
  stopped the deploy at `admin-worker`.
- The glossary has new entries for Cloudflare Access, CVE and Vulnerability scan, and the tech stack lists Cloudflare
  Access and Trivy.
- The pages speak in the first person where they used to say "the author".

## 2.1.0

Published 8 December 2026.

The tool that deploys NCafe to a server has a new name, Kedgr, and its chapter has a new section.

- The deploy tool is now called Kedgr. The chapter is "Deploy with Kedgr", the manifests are in `.kedgr/`, the command
  is `kedgr`, and the book asks for Kedgr 2.0.0 or later.
- A new section in "Deploy with Kedgr", "Generate the manifest from the AppHost", shows `Kedgr.Aspire.Hosting`, a
  package that writes the manifest from the Aspire AppHost. It covers what the package adds, how to use it, how it
  compares with a manifest written by hand, and what would change in NCafe.
- "Deploy with Kedgr" follows Kedgr 2.1.0: a deploy before `ingress apply` no longer fails, `kedgr logs` reads a data
  store's log by the app's name, the Server tab shows the CPU's temperature, cores and uptime, and `kedgr doctor`
  warns when a Raspberry Pi cannot enforce memory limits. It also links to the user guide for SSH key login and for
  copying the encryption key to a Bitwarden vault.
- "Sagas" no longer calls the hand-over a point of no return: a remake reopens a handed-over order, and a cancel then
  refunds it.
- "What to watch in production" and the glossary ask the liveness question the right way round, and name the one
  RabbitMQ endpoint that serves the per-queue metrics.
- "Gateway" says which setups run it in `Development`, and no longer says that Kedgr cannot set a variable whose name
  has a hyphen.
- Smaller corrections in "Break it yourself", "Backups and high availability" and "Observability".
- The Brazilian Portuguese book uses the same words as its older chapters for the order book, the boards, the
  dead-letter queues and reconciliation, and the UI message with `{name}` is quoted as the screen shows it.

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

- "Deploy with Kedgr" says that you need a domain of your own on Cloudflare, and "Make the manifests yours" shows
  what to change. "What Kedgr is" explains what the Cloudflare Tunnel gives you.
- "Deploy without a domain" runs NCafe in a `private` environment, reached through an SSH tunnel.
- "Look inside" covers `kedgr logs` and Kedgr's terminal UI, and "Stop and start again" stops every app and keeps
  the data.

## 1.2.3

Published 5 December 2026.

- "Deploy with Kedgr" says that you need a domain of your own on Cloudflare. A new section, "Make the manifests
  yours", shows what to change in the manifests, which name the author's domain, Cloudflare account and server. "What
  Kedgr is" explains what the Cloudflare Tunnel gives you: an HTTPS address on your own subdomain, with no port open
  on the server.
- A new section, "Deploy without a domain", runs NCafe in a `private` environment with no domain and no Cloudflare
  account. A small proxy puts the web UI, the gateway and the Aspire dashboard on the server's loopback, and an SSH
  tunnel brings them to your machine.
- "Look inside" has new parts on reading the apps' logs with `kedgr logs`, and on Kedgr's terminal UI, with pictures
  of its tabs.
- A new section, "Stop and start again", stops every app and keeps the data, and says how to bring them back.

## 1.2.2

Published 5 December 2026.

- The cover credits Claude, under the author's name, for doing most of the typing.

## 1.2.1

Published 5 December 2026.

- "Deploy with Kedgr" has a new section, "Remove the environment", that takes an environment off the server and off
  Cloudflare. It warns that this deletes the data, and says how Kedgr can back the data up first.
- A long command in a code block now wraps between words, so an option such as `--build` no longer ends a line as `--`.

## 1.2.0

Published 5 December 2026.

- In "Deploy with Kedgr", the KurrentDB and RabbitMQ web pages can listen on the server's address on your home network,
  as they do in the `dev` environment. The chapter says how to keep them on the server's loopback and reach them
  through an SSH tunnel instead, and how to read RabbitMQ's password, which Kedgr hides.
- The tech stack page now lists MediatR 12.5.0, the last version under the Apache 2.0 license, and says not to
  upgrade it.

## 1.1.0

Published 5 December 2026.

- A new chapter, "Deploy with Kedgr", shows how to run NCafe on your own Linux server with Kedgr, published on the
  internet through a Cloudflare Tunnel.
- On that server, the Aspire dashboard shows the services' logs, traces and metrics, and Kedgr's own. The Observability
  and Look inside chapters and the reference pages say how.
- No more lines missing at page breaks. Version 1.0.0 lost a sentence on English page 240 and lines on Portuguese pages
  102, 127, 246 and 344.
- A paragraph of three lines or fewer stays on one page, and a word that would be hyphenated across a page turn moves
  whole to the next page.

## 1.0.0

Published 4 December 2026.

- The first edition, in English and Brazilian Portuguese, made from every page of the documentation website.
