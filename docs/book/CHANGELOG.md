# Changelog of the NCafe book

Every version of the PDF books, newest first. The Book workflow uses the section of a version as the notes of its
GitHub release, so each section starts with `## ` and the version, exactly as in `edition.json`.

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
