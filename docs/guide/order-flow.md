# Follow one order

::: tip In short
Sam orders a latte. This page follows that order through every part of NCafe, from the cashier's click to the moment
Sam picks up the cup. Then it shows three other stories: a cancel with a refund, a remake, and what happens when part of
the system breaks.
:::

## The happy path

The animation below plays the whole journey. The numbered steps under it say what happens at each stage.

![An order goes from the Cashier page through Cashier API, KurrentDB, the outbox relay and RabbitMQ to Barista, then back to Cashier and the Pickup page](/images/ncafe-order-to-pickup.svg)

### At the counter

1. **Place the order.** The cashier adds a latte to Sam's cart and clicks **Place order**. The Cashier API stores an
   `OrderPlaced` **event**, a record of something that happened. It stores it in KurrentDB, the database that keeps
   every event, in a list of events that belongs to this one order. Software calls that list a **stream**.
2. **Take payment.** A dialog opens for payment. The fake payment gateway approves the card, and Cashier stores two
   more events: `OrderChargeRequested` (Cashier is about to charge) and `OrderPaid` (the charge worked).
3. **Cashier's list updates.** A background program, `cashier-worker`, reads the new events and updates Sam's row in
   Redis, a fast database that holds data ready for the screens. The Orders list on the Cashier page reads from there. This prepared copy of the data is called a
   **read model**.

### Getting the order to the barista

4. **The outbox relay publishes.** The same worker has a second job. It sees the stored `OrderPlaced` and sends a
   message, `OrderPlacedMessage`, to RabbitMQ, the message broker that carries messages between services. RabbitMQ
   puts it in a queue for Barista, where it waits until Barista takes it.
5. **Barista takes the order.** One of the two Barista copies picks the message off the queue and stores its own
   `OrderPlaced` event in Barista's own stream. If RabbitMQ delivered the same message twice, the second copy would
   change nothing.
6. **Every Barista screen shows it.** That Barista copy pushes the new ticket to every open Barista page, through Redis,
   so screens connected to either copy show Sam's latte straight away.
7. **Barista's list updates.** `barista-worker` writes the ticket into Barista's read model in Redis, so a page that
   reloads still sees it.

### Making the drink

8. **Start.** A barista clicks **Start** on Sam's ticket. Barista stores `OrderPreparationStarted`, and every Barista
   screen shows the ticket as being prepared.
9. **Cashier hears about it.** `barista-worker` sends a message back to Cashier. Cashier records it on Sam's order, and
   Sam's row on the Cashier page moves to **Preparing**.
10. **Complete.** The barista clicks **Complete**. Barista stores `OrderPrepared`, and the ticket leaves every Barista
    screen.
11. **Ready for pickup.** Barista's worker sends `OrderPreparedMessage`. Cashier records `OrderCompleted`, and Sam's
    order is now Completed and Paid, which means ready.

### Handing it over

12. **Hand it over.** The Pickup page lists ready orders by customer name. The cashier clicks **Hand over** next to
    Sam's name. Cashier stores `OrderHandedOver`, and Sam leaves with the latte.

### The same story as a sequence

The diagram below shows who talks to whom. Solid arrows are requests that wait for an answer. Dashed arrows are messages
that nobody waits for.

```mermaid
sequenceDiagram
  actor Cashier as Cashier page
  participant CA as Cashier API
  participant CW as cashier-worker
  participant MQ as RabbitMQ
  participant BA as Barista API
  participant BW as barista-worker
  actor Barista as Barista page

  Cashier->>CA: Place order,<br/>then pay
  CA->>CA: store OrderPlaced,<br/>OrderPaid
  CW-->>MQ: OrderPlacedMessage
  MQ-->>BA: deliver to one<br/>Barista copy
  BA-->>Barista: push the<br/>new ticket
  Barista->>BA: Start, then<br/>Complete
  BW-->>MQ: OrderPreparationStartedMessage,<br/>OrderPreparedMessage
  MQ-->>CA: deliver
  CA->>CA: store OrderPreparationStarted,<br/>OrderCompleted
  Cashier->>CA: Hand over<br/>on the Pickup page
```

Notice what does **not** happen. The Cashier API never calls the Barista API, and the Barista API never calls the Cashier
API. They only exchange messages, and the messages always come from events that were stored first.

<div class="deeper">

**Go deeper:** [Cashier](/services/cashier/) and [Barista](/services/barista/) describe each step in the code.
[The outbox](/concepts/outbox) explains steps 4 and 9.

</div>

## Cancel and refund

Sam has paid, and the barista has already started the drink, when Sam changes their mind.

![Canceling a paid order stores OrderCanceled and OrderRefunded, and every Barista tab drops the ticket](/images/ncafe-cancel-and-refund.svg)

1. The cashier clicks **Cancel** on Sam's row. Only the cashier can cancel. Barista never does.
2. Cashier stores `OrderCanceled`. Because Sam had paid, the same request refunds the card through the fake gateway and
   stores `OrderRefunded`.
3. The worker marks Sam as Canceled and Refunded on the Cashier page, and sends `OrderCanceledMessage` to Barista. The
   refund stays inside Cashier, because Barista does not need to know about money.
4. Barista records the cancel, and every Barista screen drops the ticket and tells the barista to stop preparing it.
5. A Barista screen that missed the update and still clicks **Complete** gets an error back (HTTP 409, "conflict"), so
   the drink is not recorded as made.

<div class="deeper">

**Go deeper:** [Cancel and refund](/services/cashier/cancel-and-refund) covers refunds that fail, and a cancel that
reaches Barista before the order itself.

</div>

## Remake at no charge

Sam's drink came out wrong. Instead of canceling, the cashier asks for it to be made again.

![A remake reopens the ticket in Barista with remake 1, and Cashier ignores stale progress from the first drink](/images/ncafe-remake.svg)

1. The cashier clicks **Remake** on Sam's row. Cashier stores `OrderRemakeRequested` with **remake 1** and puts the
   order back to Placed. The payment stays Paid, so Sam is not charged twice.
2. Barista receives `OrderRemakeRequestedMessage`, reopens the ticket and shows it on every screen with a **Remake**
   badge.
3. The barista starts and completes it again. Every message back to Cashier carries the remake number, 1.
4. If a late message about the first drink (remake 0) arrives now, Cashier sees that it is about an old attempt and
   ignores it.
5. The order is Completed again, and the cashier hands it over once more.

<div class="deeper">

**Go deeper:** [Remake](/services/cashier/remake) explains remake numbers and how they stop old messages from
finishing a new drink.

</div>

## When something breaks

Two failures, and why neither loses Sam's order.

![With RabbitMQ down the APIs still work, the outbox relay retries until the broker is back, and a redelivered message changes nothing](/images/ncafe-when-things-fail.svg)

**RabbitMQ stops.** The cashier can still place and charge Sam's order, because placing and paying only store events in
KurrentDB. No request waits for RabbitMQ. The worker tries to publish `OrderPlacedMessage`, fails, and tries again
after 1, 2, 4, 8 and 16 seconds, then every 30 seconds. When RabbitMQ comes back, the next try works, and only then does
the worker mark the event as sent. If RabbitMQ stays down for about half an hour, the worker runs out of tries and
parks the event, which means it sets the event aside until you replay it.

**A Barista copy crashes halfway.** Copy 1 stores Sam's ticket, then crashes before it tells RabbitMQ it has finished
with the message. RabbitMQ gives the message to copy 2. Copy 2 sees the ticket already exists, stores nothing new,
announces the ticket to every screen and tells RabbitMQ it is done.

<div class="deeper">

**Go deeper:** [What happens when a part fails](/operations/failures) covers Redis, KurrentDB and the workers too.
[Parked events](/operations/parked-events) shows how to replay an event the worker set aside.
[Duplicates and idempotency](/concepts/idempotency) explains why copy 2 can safely see the message again.

</div>
