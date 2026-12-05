# Eventual consistency

::: tip In short
Some things in NCafe are always up to date, and some catch up a moment later. This page explains where that line runs.
One order or one product is the unit that is always right, and every copy of it elsewhere is eventually right. It shows
how each screen still shows you your own changes at once, and why NCafe cannot stop two products from both being
called "Latte".
:::

## The order slip and the board

At a café counter, each order has one slip. When the cashier writes "paid" on Sam's slip, anyone who picks up that slip
sees "paid". There is one slip and one pen, so there is no moment when the slip says two things.

The pickup board on the wall is different. Someone copies from the slips to the board when they get a moment. For a few
seconds after Sam pays, the board can still show Sam's order as unpaid. It will say "paid" soon, as long as nobody
stops copying.

These are the two kinds of "up to date":

- **Strong consistency.** Every read after a write sees that write. The slip works like this.
  [Wikipedia](https://en.wikipedia.org/wiki/Strong_consistency) has the formal version.
- **Eventual consistency.** A read may return older data for a while, but if writes stop, every copy reaches the same
  latest state. The board works like this. [Projections and read models](/concepts/projections#what-lag-means-for-screens)
  explains the lag itself and how long it lasts.

Strong consistency everywhere would mean every copy must be updated before any write finishes. Then one slow or broken
copy would stop every write. Eventual consistency lets each part keep working on its own, and in exchange every reader
has to cope with data that is a moment old.

## The aggregate is the consistency boundary

In NCafe, one order or one product is one [stream](/concepts/event-sourcing) of events, guarded by one
**aggregate**, the object that checks its rules. Inside that boundary, everything is strongly consistent:

- A command loads the aggregate straight from KurrentDB, the event store, by reading its whole stream. It never reads a
  copy, so it always decides on the latest state.
- It appends new events only if the stream has not moved since it loaded.
  [Versions and conflicts](/concepts/concurrency) shows this **optimistic concurrency** check. Two writes to one order can
  never both win.

So any rule that needs only one order's events always holds. For example, `Order.HandOver` refuses to hand over an
unpaid order, and the payment and the hand-over live in the same stream. No timing can slip an unpaid drink past it.

Across two aggregates there is no such guarantee. Two products are two streams, and nothing writes to both in one step.
A rule that spans many aggregates can only be checked against a copy, and copies lag. This is why
[domain-driven design](https://martinfowler.com/bliki/DDD_Aggregate.html) asks you to draw aggregates around the rules
that must always hold. Whatever must be true at once belongs inside one boundary.

## What NCafe keeps consistent only eventually

Everything outside one stream is a copy, and every copy catches up later:

```mermaid
flowchart LR
  C["Command"] -- "append" --> S[("Stream in KurrentDB<br/>always current")]
  S -- "projection" --> R[("Read model in Redis")]
  S -- "outbox relay" --> MQ{{"RabbitMQ"}}
  MQ --> O["Other service's copy"]
```

| Copy | Of what | Caught up by | What you can see meanwhile |
|---|---|---|---|
| `admin:product`, `cashier:order`, `barista:baristaOrder` | The service's own streams | The [projection](/concepts/projections) in its worker | A list that does not show a write yet |
| `cashier:product`, Cashier's menu | Admin's products | The outbox relay, RabbitMQ and Cashier's consumer | A new product missing from the Cashier menu. A product Admin just deleted can still be added to a cart |
| Barista's tickets | Cashier's placed, canceled and remade orders | Cashier's relay and RabbitMQ | A placed order not yet on the Barista page. A canceled order a barista can still start |
| Cashier's order status | Barista's progress | Barista's relay, RabbitMQ and Cashier's projection | An order shown as Placed while the drink is being made |

Each of these is handled. Cashier's [catalog](/services/cashier/catalog) keeps the highest product version, and a line
already in a cart keeps its price. Barista and Cashier ignore late or repeated messages, as
[Duplicates and idempotency](/concepts/idempotency) shows. Progress on a canceled order
changes nothing, because that drink is written off.

## Read your own writes

Lag matters most to the person who just made the change. If the cashier takes Sam's payment and the list still says
"Unpaid", they will try again. The guarantee that fixes this is called
[read-your-writes](https://jepsen.io/consistency/models/read-your-writes): after you write, your own reads never show
the state before your write. It says nothing about other people's screens.

NCafe's read models do not give that guarantee, so each screen gives it to its own user. The key is that most commands
answer with the new version, the position of the last event in the stream. The screen holds on to what it just did
until the read model reaches that version:

- **Cart.** The cart never reads a read model. Each answer gives the next version, and placing the order answers with
  the version and the total, which open the payment dialog at once.
- **Cashier orders.** After a pay, cancel, refund or remake, the page stores the answer with `recordAnswer` in
  [`orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/orders.ts). It
  shows the fields that write changed, such as the payment status, over the older row until a fetched row reaches the
  answer's version.
- **Admin.** An edit waits until the product's version reaches the answer's. A create answers with no body, so the
  page waits until a product with that name and an id it did not know appears. A delete hides the product until the
  list stops showing it.
- **Pickup.** A handed-over order stays hidden while the read model still lists it at the old version.
- **Barista.** The page keeps a ledger of its own clicks and of the updates the server pushes.
  [How the Barista board stays right](/services/web-ui/barista-board) explains it step by step.

This holds only in the browser tab that made the change. Another tab, or another person's screen, sees the change when
the read model catches up. The Barista page is the exception, because the API pushes every change to every open board.
A newly placed order also waits for the read model. It appears on the Orders list at the first reload after the
projection has stored it.

::: details Deeper: other ways to read your own writes
NCafe keeps the answer in the browser. Other systems use one of these:

- **Read from the write side.** After a write, load the aggregate from its stream instead of the read model. This is
  always current, but it costs a full stream read, and it only works for one item, not a list.
- **Wait for the position.** The command returns the position of its event, and the query waits until the projection's
  checkpoint has passed it. NCafe stores such a checkpoint, but its queries do not wait on it.
- **Session tokens.** Some databases hand the client a token after each write and make later reads with that token
  wait for the replica to catch up. Azure Cosmos DB's
  [session consistency](https://learn.microsoft.com/azure/cosmos-db/consistency-levels#session-consistency) works this
  way.
:::

## Uniqueness across aggregates

A café menu with two drinks called "Latte" confuses everybody. It feels like a simple rule: no two products may share a
name. In NCafe nothing enforces it.

Admin's `CreateProduct` handler makes a new id with `Guid.NewGuid()`, builds a `Product`, and saves it. `Product`
checks that the name is not empty and at most 100 characters, and nothing else. An edit can also rename a product to a
name another product already has. The web UI even has a test for it, "waits for the newly created product even when
the name already exists".
([source](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Commands/CreateProduct.cs))

The rule is hard because it spans every product. Each product is its own aggregate, and an aggregate only sees its own
stream. Checking the `admin:product` read model first does not help either. Two people can both create "Latte" at the
same moment, both see no Latte in the list, and both succeed. A create can also land a moment after another one, before
the projection has stored the first.

Here are the usual answers:

- **Reserve the name first.** Write the claim to one place that can refuse a second claim, then create the product. In
  KurrentDB that can be a stream per name, such as `productName-latte`, appended with the expectation that it does not
  exist yet. Barista already uses this `NoStream` check to place each order only once. The append is atomic, so only
  one claim wins. The catch is that the claim and the product are two writes. If the product is never created, the name
  stays taken until something releases it, and a rename must claim the new name and release the old one.
- **A unique index in a separate store.** A database table with a unique constraint on the name does the same job. It
  has the same two-write problem, and it adds a store that must be backed up and kept in step with the events.
- **Accept, then detect.** Let duplicates happen, and have a projection notice them and flag them for a person: "two
  products are called Latte". This costs little and suits rules where a duplicate does little harm and is rare.
- **Ask whether the rule matters.** Cashier and Barista use product ids, never names, so two Lattes break nothing in
  the code. Maybe the café wants a small Latte and a large Latte. Udi Dahan argues, in
  [Race Conditions Don't Exist](https://udidahan.com/2010/08/31/race-conditions-dont-exist/), that a rule like this
  often hides a business question worth asking first.

::: details Deeper: a retried create makes a duplicate too
The Admin API makes the product's id, and the create answers with no id. If the answer is lost, for example because
the network drops after the event is stored, the person sees an error and clicks Create product again. Now there are
two products with the same name and different ids. If the browser made the id and sent it, a repeat could append with
`NoStream` and fail, the way Barista handles a repeated `OrderPlacedMessage`.
:::

NCafe is a demo, and a duplicate product name costs a confused cashier at worst, so it accepts duplicates. A real
system that needed the rule would most likely reserve the name in its own stream first, because NCafe already uses
that check elsewhere and it needs no new store. It would also trim the name and ignore case, so "Latte" and "latte "
count as the same name.

<div class="deeper">

**Go deeper:** [Versions and conflicts](/concepts/concurrency) shows the check that guards each aggregate, and
[Sagas](/concepts/sagas) shows how to coordinate work that spans several aggregates or services.

</div>

## Learn more

- Werner Vogels, [Eventually Consistent - Revisited](https://www.allthingsdistributed.com/2008/12/eventually_consistent.html)
- Jepsen, [Consistency models](https://jepsen.io/consistency)
- Vaughn Vernon, [Effective Aggregate Design](https://www.dddcommunity.org/library/vernon_2011/)
- Udi Dahan, [Race Conditions Don't Exist](https://udidahan.com/2010/08/31/race-conditions-dont-exist/)
