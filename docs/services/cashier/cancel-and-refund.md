# Cancel and refund

::: tip In short
A cart that is canceled simply disappears. A placed order that is canceled stays on record, Barista is told to drop it,
and if the customer paid, Cashier gives the money back in the same request. This page covers both kinds of cancel,
refunds that fail, and the promises NCafe keeps whatever order things happen in.
:::

## Two kinds of cancel

Cashier treats a cart and a placed order differently, because only a placed order has reached anyone else.

| | Abandon | Cancel |
|---|---|---|
| Applies to | A cart, status New | A placed order, status Placed, Preparing or Completed |
| Event Cashier stores | `OrderAbandoned` | `OrderCanceled` |
| New status | Abandoned | Canceled |
| Barista hears about it | No. Barista never knew the cart. | Yes, through `OrderCanceledMessage` |
| Shows in the Orders list | Never | Yes, as **Canceled** |
| Button on the Cashier page | **Cancel order** on the **Current order** card | **Cancel** on the order's row in **Orders** |

Both use the same request, `POST /orders/cancel` with the order id and version. Only the cashier cancels. Barista never
does.

A handed-over order cannot be canceled. The customer has already walked away with it, so Cashier answers with the
[HTTP status code](/concepts/http-apis) `409 Conflict` and `Cannot cancel order '{id}' after it was handed over.`
Canceling an order that is already canceled or abandoned changes nothing.

Before a placed order is canceled, the dialog says what will happen. It reads `Barista will drop it.` for a Placed order,
`Barista will stop preparing it.` for a Preparing one and `The drink is ready and will be discarded.` for a Completed
one. If the order is Paid, it adds that the total is refunded to the card.

## Undoing what already happened

Some things cannot be undone. The barista may already have made the drink, and the card has already been charged. So
NCafe does not try to erase them. It records new events that make up for them. This is called a
[compensating action](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction).

Gregor Hohpe's [coffee shop article](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html) names
the café's options when something goes wrong. A **write-off** throws the drink away. A **retry** makes it again. A
**compensation** gives the money back. NCafe uses all three. A cancel is the write-off, and its refund is the
compensation. [Remake](/services/cashier/remake) is the retry.

![Canceling a paid order stores OrderCanceled and OrderRefunded, and every Barista tab drops the ticket](/images/ncafe-cancel-and-refund.svg)

Together, these steps across Cashier and Barista make a [saga](/concepts/sagas), and the refund is its compensating
action.

## A refund in the same request

When the cashier cancels a paid order, Cashier stores the cancel first and then refunds, all in one request:

```mermaid
sequenceDiagram
  actor Screen as Cashier page
  participant API as Cashier API
  participant K as KurrentDB
  participant G as Payment gateway
  Screen->>API: POST /orders/cancel, version 5
  API->>K: load the order at version 5
  API->>K: append OrderCanceled
  API->>G: Refund the amount paid, key ...-refund-1
  G-->>API: Refunded, reference
  API->>K: append OrderRefunded
  API-->>Screen: 202, version 7, payment Refunded
```

The refund returns exactly the amount the customer paid, against the reference of the approved charge. Its
**idempotency key**, a label that lets the gateway spot a repeated request, is `{orderId}-refund-{attempt}`, so a lost
answer never refunds twice. The answer to the screen is
`{ version, payment, refundFailureReason }`.

An order that was never paid, or whose payment was declined, needs no refund. Its payment status stays Unpaid or
Declined.

After the request, `cashier-worker` publishes `OrderCanceledMessage` to Barista. The refund stays inside Cashier.
Barista only makes drinks and does not need to know about money.

<div class="deeper">

**Go deeper:** [Payment](/services/cashier/payment) explains idempotency keys and the fake gateway.
Source: [`CancelOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/CancelOrder.cs)
and [`RefundOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RefundOrder.cs).

</div>

## When the refund fails

The gateway can refuse a refund. Cashier then stores `OrderRefundFailed` with the reason, and the payment status becomes
RefundFailed. The order stays canceled.

On the Cashier page, the row shows **Refund failed** with the reason, and a **Retry refund** button. **Retry refund**
sends `POST /orders/refund` with the order id and version. That is the next attempt, so it uses the next key,
`{orderId}-refund-2`. The answer has the same shape as the cancel's.

You can try this with the fake gateway. Pay with **Use refund-failing test card**, then cancel. The first refund fails
with `Refund failed (test card).` and **Retry refund** succeeds.

## Refund due

Sometimes a canceled order is still Paid, with no refund answer stored at all. That happens in two cases:

- The process stopped after it saved the cancel and before it stored the refund's answer.
- The gateway could not be reached for the refund. The cancel is already saved, but the request ends with HTTP 500.

The row then shows **Refund due** and **Retry refund**. Nothing retries by itself. The cashier clicks **Retry refund**
when the gateway is back. Because no answer was stored, the attempt number has not moved, so the retry uses the same
key. A gateway that already refunded answers with its first result and pays nothing more.

A second `POST /orders/cancel` on a canceled order also settles a refund that is owed, because every cancel finishes by
checking for one. The Cashier page does not offer **Cancel** on a canceled order. While a refund is owed, it shows
**Retry refund** instead.

The Orders list always includes an order that still owes a refund, however old it is, so its **Retry refund** stays on
screen.

::: details Deeper: the refund rules in the code
`Order.OwesRefund` is true when the order is Canceled and its payment is Paid or RefundFailed. `Order.RefundFor()`
refuses an order that is not Canceled with `CannotRefundOrderException`, which is a 409 with
`Cannot refund order '{id}' unless it is canceled.` For a canceled order that owes nothing it returns nothing, and the
endpoint answers at the same version without calling the gateway.

The refund attempt is `RefundAttempts + 1`. The amount is the amount of the stored `OrderPaid`, and the charge
reference is its reference. When the save of the answer conflicts, Cashier does not reload. After a cancel, only another
refund can add an event, so a conflict means some other request is refunding. The answer stays unrecorded, and the
next try sends the same key and gets the same answer.

The Cashier page uses the same rule as `OwesRefund`, in a function called `refundDue`, to decide when to show
**Retry refund**.
:::

## A cancel that finds an unresolved charge

A charge can be **unresolved**. Cashier stored the request but never stored the gateway's answer, so it does not know
yet whether money moved. [Payment](/services/cashier/payment) explains how that happens.

A cancel never guesses. Before it cancels, Cashier sends the stored charge request to the gateway again, with its stored
key and token, and gets the real answer. It then stores that answer and the cancel together, in one append. If the
answer was Approved, the refund follows as usual. If it was Declined, there is nothing to refund.

That replay may even be the first time the gateway sees the charge, if the first call never reached it. The refund that
follows gives the money straight back.

If the gateway cannot be reached during that replay, the cancel fails with HTTP 500 and Cashier saves nothing. Whether
money moved is still unknown, so the cashier tries again later.

## When Barista finishes after a cancel

A barista can start or finish a drink before Barista hears about the cancel. Cashier ignores that progress. A Start or
Complete message for a canceled order changes nothing, so the order stays Canceled and the refund stands. The drink is
written off.

On Barista's side, the ticket leaves every screen when the cancel arrives, and Barista refuses Start and Complete on it
from then on.

## When the cancel overtakes the order

`OrderPlacedMessage` and `OrderCanceledMessage` travel on two different queues, so Barista can receive the cancel
first. Barista then has no ticket to cancel. It records the cancel anyway, as its first event for that order,
`OrderCanceledBeforePlaced`, and shows nothing on any screen.

When the late `OrderPlacedMessage` arrives, Barista finds the order already canceled and ignores it. No barista ever
sees the ticket, and nothing is made.

<div class="deeper">

**Go deeper:** [Barista](/services/barista/) explains how Barista records cancels and announces tickets.

</div>

## What always holds

Whatever order the cancel, the payment, Barista's Start and Complete and their messages happen in, and however often
each message is delivered, NCafe ends in the same place:

- Cashier's order is Canceled, or Abandoned for a cart.
- Barista has recorded the cancel, and the ticket is not open.
- At most one refund is recorded, for the amount paid.
- An order is never canceled while it is handed over, and never handed over once it is canceled.
- A canceled order never holds an unresolved charge.
- An abandoned cart, a charge request and a refund never leave Cashier.

The domain tests in
[`OrderTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain.Tests/Entities/OrderTests.cs)
check these by replaying the events in many orders.

<div class="deeper">

**Go deeper:** [Follow one order](/guide/order-flow) tells the cancel story from the café's side.
[Cashier API and events](/reference/cashier) lists the exact requests and answers.

</div>

## Learn more

- Microsoft, [Compensating Transaction pattern](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction)
- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- Stripe, [Idempotent requests](https://docs.stripe.com/api/idempotent_requests)
