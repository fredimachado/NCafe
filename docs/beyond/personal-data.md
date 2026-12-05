# Personal data in an event log

::: tip In short
NCafe stores the customer's name in events that are never changed or deleted, and copies it into messages, read models
and logs. Privacy laws give people the right to have their data erased, which is hard when the main store is
append-only. This page explains the problem, the usual techniques, and exactly where NCafe keeps the name today. It is
not legal advice: a real business would ask its lawyers what applies to it.
:::

## A name on every page of the book

The cashier writes "Ana, one latte" in the order book. The barista copies the name onto a ticket, and the pickup
whiteboard shows it too. A month later Ana asks the café to forget her. Rubbing her name off the whiteboard is easy.
But the order book is written in pen, and the café promised itself never to tear out a page.

[Event sourcing](/concepts/event-sourcing) makes the same promise: it keeps every event for good and never edits one.
Privacy law can require you to remove data about a person on request.

## Why it matters

**Personal data** is any information about a person who can be identified, directly or together with other data. The
EU's [GDPR](https://gdpr-info.eu/art-4-gdpr/) defines it that way, and other laws use similar words. A first name, an
order time and a shop can be enough to point at one person.

[Article 17 of the GDPR](https://gdpr-info.eu/art-17-gdpr/), the right to erasure, lets a person ask a business to
erase their data without undue delay in several cases, for example when the data is no longer needed or they withdraw
their consent. There are exceptions, such as data the business must keep by law. Other countries have their own rules:

- Brazil's [LGPD](https://www.planalto.gov.br/ccivil_03/_ato2015-2018/2018/lei/l13709.htm) gives people the right to
  have unnecessary or excessive data anonymised, blocked or deleted, and to have data that was processed with their
  consent deleted (Article 18).
- Australia's Privacy Act 1988 has no general right to erasure today. Its
  [principle 11](https://www.oaic.gov.au/privacy/australian-privacy-principles/australian-privacy-principles-guidelines/chapter-11-app-11-security-of-personal-information)
  requires a business to destroy or de-identify personal information it no longer needs. Most small businesses, with an
  annual turnover of AUD 3 million or less, are outside the Act, and changes to it are under discussion.

Which law applies, and what counts as erased, are legal questions. The design question is whether the system can
delete a person's data everywhere, in a reasonable time, when the answer is "delete it".

## Why an append-only log makes it hard

In a table, erasure is one `UPDATE` or `DELETE`. In an event store, the name sits inside an event that later events
build on, that projections have already copied, and that the outbox relay has already published. Editing it would
break the promise that [events are never changed](/concepts/event-sourcing#why-events-are-never-changed).

The event store is also only the first copy. Messages in queues, read models, logs, traces and backups each hold
another one, and an erasure that misses one has not erased the data.

## The usual techniques

### Keep personal data out of events

The cleanest fix is to never put personal data in an event. The event holds a reference, such as a customer id, and
the personal details live in a separate store that allows a real delete. Erasing a person is then one delete in that
store. The events still say "customer 8f3c ordered a latte", but nothing links 8f3c to Ana any more.

The cost is a second store and a lookup each time a screen needs the name. Each other service that needs the name
must ask for it or keep its own deletable copy. Collecting less is better still: many cafés call out a number.

### Crypto-shredding

[Crypto-shredding](https://en.wikipedia.org/wiki/Crypto-shredding) encrypts each person's data with a key of their own,
kept in a separate key store. The events hold only the encrypted value. To erase a person, you delete their key. Every
copy of the encrypted value, in events, messages and backups, becomes unreadable at once, without touching the log.

Anything that stored the decrypted value, such as a read model or a log line, is still a plain copy. Lose the key
store and you lose every name. Back it up and the backup holds the keys. Whether encrypted data with a deleted key
counts as erased is, again, a question for lawyers.

### Delete or truncate the stream

KurrentDB can [delete a stream](https://docs.kurrent.io/server/v26.0/features/streams.html). A soft delete hides the
stream at once and lets it be written to again later. A hard delete writes a tombstone and the stream can never be used
again. The stream's metadata can also hide its older events with `$tb` (truncate before), or expire them with `$maxAge`
and `$maxCount`.

None of these removes the bytes from disk at once. Deleted and expired events stay in the database files, and readable
through the `$all` stream, until a [scavenge](https://docs.kurrent.io/server/v26.0/operations/scavenge.html) removes
them. You start a scavenge yourself, on each node of a cluster. The links in category streams such as `$ce-order` stay
behind and point at nothing, so every reader of a category stream must skip them.

KurrentDB's docs recommend copying the stream without the data to a new stream, deleting the old one and scavenging.
A licensed [redaction](https://docs.kurrent.io/server/v26.0/operations/redaction.html) tool can blank chosen events in
place, which the docs call a last resort.

### Find the other copies

Whatever you do in the event store, the same request must reach every copy:

- **Read models.** Rebuild them after the events change, or delete the person's rows directly.
- **Message queues.** A dead-lettered message can wait in its queue for weeks.
- **Logs and traces.** These are hard to edit, so keep personal data out of them and keep them only for a short time.
- **Backups.** Keep them for a fixed period, so erased data ages out, and re-apply recent erasures after a restore.

## Retention periods

Erasure on request is half the job. The other half is deciding how long you need each kind of data, and deleting it
when that time is up. A café needs the customer's name until the drink is handed over. Tax rules may require sales
records for years, but those rarely need a name. When the system enforces retention periods, most erasure requests
find nothing left to erase.

## Where NCafe stands

NCafe asks for one thing about the customer: a name. The place-order dialog labels the field "Customer name", with the
placeholder "e.g. Ana". Cashier only checks that it has at least two characters, so nothing stops someone typing a full
name. NCafe has no erasure, no retention period and no encryption of the name. It never deletes a stream, a read model
row or a message on its own.

Here is every place the name goes:

| Where | What holds it |
|---|---|
| KurrentDB, Cashier | `OrderPlaced` in each `order-…` stream, as `Customer.Name`. `$ce-order` links to it. |
| RabbitMQ | `OrderPlacedMessage.CustomerName`, in Barista's queue and, if it failed, its dead-letter queue. |
| KurrentDB, Barista | Barista's own `OrderPlaced` in each `baristaOrder-…` stream, as `Customer`. |
| Redis read models | `CustomerName` in `cashier:order` and `barista:baristaOrder`. Projections only add and update, so every order stays. |
| Barista live updates | The `Order` sent to Barista screens through SignalR has `Customer`. Between the two Barista copies it passes through Redis, which does not store it. |
| Logs | The Barista API logs "Received {MessageType} Message: {@Message}" at Information, with the whole message, name included. |
| Traces | The relay's publish span and the consumer's receive span carry a `message` tag with the whole message as text. |
| Screens | The Cashier Orders list, the Pickup board, the Barista page and their notices, such as "Couldn't cancel Ana's order". |

Under [Aspire](/run/aspire) and [Berthy](/run/berthy), the logs and traces go to the Aspire dashboard. Under Docker
Compose nothing is exported, and the logs stay in each container's console output. NCafe takes no backups.

`OrderChargeRequested` also stores the payment token the card terminal gave. It is not a card number, but a real
privacy review would cover it too.

::: details Deeper: deleting a stream would need a code change first
A link in `$ce-order` whose stream was deleted reaches its readers without an event. The outbox relay handles this: it
parks such a link and carries on
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs)).
The projection has no such case. It reads the linked event's type straight away, so a link to a deleted stream would
make it fail and retry, as [A projection handler in a worker](/operations/failures#a-projection-handler-in-a-worker)
describes
([source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreProjectionService.cs)).
NCafe never deletes a stream, so this never happens today.
:::

If NCafe were a real café, the first changes would be:

1. Stop logging whole messages, and drop the `message` span tag. Logs and traces should carry ids, not names.
2. Keep the name out of events. Store it in a deletable store keyed by order id, or call out a pickup number instead.
3. Delete names a set time after handover, in that store and in the read models, and keep logs and traces only for a
   short time.

<div class="deeper">

**Go deeper:** [Why events are never changed](/concepts/event-sourcing#why-events-are-never-changed) explains the
promise this page works around, and [Security in a real system](/beyond/security) covers who can read the data in the
first place.

</div>

## Learn more

- GDPR, [Article 17: Right to erasure](https://gdpr-info.eu/art-17-gdpr/)
- UK ICO, [Right to erasure](https://ico.org.uk/for-organisations/uk-gdpr-guidance-and-resources/individual-rights/individual-rights/right-to-erasure/)
- Kurrent, [Deleting streams and events](https://docs.kurrent.io/server/v26.0/features/streams.html)
- Wikipedia, [Crypto-shredding](https://en.wikipedia.org/wiki/Crypto-shredding)
