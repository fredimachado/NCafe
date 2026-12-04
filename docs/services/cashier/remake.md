# Remake

::: tip In short
When a drink comes out wrong, or the customer brings it back, the cashier asks for it to be made again at no charge.
Each new attempt gets a number, and every message about the drink carries that number. This page shows how the numbers
stop a late message about the first drink from finishing the new one, and why the customer is never charged twice.
:::

## Making it again

A customer takes one sip and says the latte is cold. Nobody cancels the order or charges again. The barista simply
makes another one. Gregor Hohpe's
[coffee shop article](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html) calls this a
**retry**. You do the work again until it succeeds.

NCafe calls it a **remake**. The cashier requests it from the order's row on the Cashier page. Barista then shows the
ticket again, and the order goes through Start and Complete once more.

![A remake reopens the ticket in Barista with remake 1, and Cashier ignores stale progress from the first drink](/images/ncafe-remake.svg)

## Requesting a remake

A remake is possible only for an order that is Completed or HandedOver. Completed means the drink came out wrong before
pickup. HandedOver means the customer brought it back.

1. The cashier clicks **Remake** on the order's row. A dialog asks `Remake {name}'s order?` and explains
   `Barista makes it again at no charge. It leaves the pickup board until it is ready again.`
2. The cashier clicks **Remake order**. The page sends `POST /orders/remake` with the order id and version.
3. Cashier stores `OrderRemakeRequested` with the next remake number and puts the order back to Placed.
4. Cashier answers `{ version, remake }`. The row shows Placed with a **Remake** badge, or **Remake 2** for a second
   remake, and keeps its payment badge.
5. `cashier-worker` publishes `OrderRemakeRequestedMessage` to Barista.

Any other status is refused with the [HTTP status code](/concepts/http-apis) `409 Conflict` and
`Cannot remake order '{id}' before it is prepared or after it is canceled.`
That covers a cart, an order that is Placed or Preparing, and a Canceled order.

In the order view, the remake clears the completion time. The order leaves the Pickup board, and comes back once the
new drink is completed.

## Remake numbers

Every preparation of an order has a number:

- 0 is the original preparation.
- 1 is the first remake, 2 the second, and so on.

Cashier assigns the number when it stores `OrderRemakeRequested`. Barista learns it only from
`OrderRemakeRequestedMessage`, and sends it back as `Remake` on every `OrderPreparationStartedMessage` and
`OrderPreparedMessage`. That lets Cashier tell which drink a message is about.

This matters because messages can arrive late. The barista might have completed the first drink just before the remake,
and that completion message could still be on its way:

```mermaid
sequenceDiagram
  participant C as Cashier
  participant B as Barista
  C->>B: OrderRemakeRequestedMessage, remake 1
  B-->>C: OrderPreparedMessage, remake 0, late
  Note over C: remake 0 is older than 1, nothing changes
  B-->>C: OrderPreparationStartedMessage, remake 1
  Note over C: Placed to Preparing
  B-->>C: OrderPreparedMessage, remake 1
  Note over C: Preparing to Completed
```

Without the number, the late message from the cold latte would mark the new latte as made before anyone made it.

## Old, current and impossible numbers

When a progress message arrives, Cashier compares its `Remake` with the order's current remake number. A message it
cannot use goes to the **dead-letter queue**, a side queue where RabbitMQ keeps messages that could not be handled.

| Message's `Remake` | Meaning | What Cashier does |
|---|---|---|
| Lower than the order's | An old preparation's late or repeated message. That drink was replaced. | Acknowledges it and changes nothing |
| Equal to the order's | About the drink being made now | Moves the order forward, if that step is not reached yet |
| Higher than the order's | Cashier never asked for that remake, so the message is broken | Refuses it. The consumer moves it to the dead-letter queue. |
| Missing | The message cannot be trusted | Fails when Cashier reads the JSON. The consumer moves it to the dead-letter queue. |

A missing `Remake` is refused on purpose. Read as 0, it would count as a message about the original drink and could
complete an order that a remake reopened.

::: details Deeper: where the check lives
`Order.IsCurrentRemake` runs before `StartPreparation` and `Complete`. A negative number throws `ArgumentException`. A
number above the order's throws `ArgumentOutOfRangeException`. The consumer treats both as permanent failures and
dead-letters the message at once. A lower number returns false, so the method returns without recording anything, and
the consumer acknowledges the message.

The message records in Cashier mark `Remake` with `[JsonRequired]`. A body without it fails deserialization, and the
consumer dead-letters it without calling the handler.

Source: [`Order.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Entities/Order.cs),
[`OrderPreparedMessage.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/OrderPreparedMessage.cs).
:::

<div class="deeper">

**Go deeper:** [Dead-lettered messages](/operations/dead-letters) shows what to do with a refused message.

</div>

## Payment does not change

A remake never touches the payment. Cashier stores no charge request for it, so the customer is never charged again.

- A Paid order stays Paid through any number of remakes.
- An order that was Completed but not yet paid can be remade. It still needs payment before the hand-over.

## Cancel after a remake

A remade order is Placed again, so the cashier can cancel it like any placed order. If it was paid, Cashier refunds the
amount paid, once, however many remakes came before.

This also covers a drink that went wrong twice. A handed-over order cannot be canceled. But if the customer brings it
back, a remake puts it back to Placed, and a cancel then gives the money back. That is the compensation after a failed
retry.

<div class="deeper">

**Go deeper:** [Cancel and refund](/services/cashier/cancel-and-refund) explains the refund.

</div>

## Barista's side, in brief

Barista records the request under the same event name, `OrderRemakeRequested`, and reopens the ticket. The ticket is
not started and not completed, and every open Barista screen shows it again with a **Remake** mark. When the barista
clicks **Start** and **Complete**, Barista sends the remake number back on each message.

Barista ignores a remake request if the ticket is already canceled, because the drink was written off and the cancel
stands. It also ignores a request whose number is not higher than the ticket's current one, which is what a
redelivered message looks like.

<div class="deeper">

**Go deeper:** [Barista](/services/barista/) explains how Barista reopens and announces a ticket.
[Follow one order](/guide/order-flow) tells the remake story from the café's side.

</div>

## Learn more

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
