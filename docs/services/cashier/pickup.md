# Pickup

::: tip In short
An order is ready for pickup when the drink is made and the customer has paid. The Pickup board lists every ready
order by the customer's name, oldest first, and the cashier hands each one over with one click. This page explains what
"ready" means, how the list is ordered, and the rules that stop a drink from being handed over when it should not be.
:::

## Ready means made and paid

At a café counter, a cup waits on the pickup shelf until two things are true. The barista has finished it, and the
customer has paid. Then someone calls the name and hands it over.

In NCafe those two facts are two separate statuses on Cashier's order:

- The order status is **Completed**. Barista reported the drink as prepared.
- The payment status is **Paid**. The gateway approved a charge.

They can happen in either order. A customer can pay at placement and wait for the drink, or the drink can be finished
before the customer pays. The order becomes ready at whichever moment comes second.

## The ready list

`GET /orders/ready` on the Cashier API returns every order that is Completed and Paid. It reads them from the **order
view**, a ready-to-read copy of each placed order that `cashier-worker` keeps in Redis. Through the
[gateway](/services/gateway), the path is `/cashier/orders/ready`.

The list is sorted oldest ready first. An order's ready time is the later of its completion time and its payment time.
When two orders became ready at the same moment, the one placed first comes first.

| Customer | Completed | Paid | Ready at | Position |
|---|---|---|---|---|
| Ana | 10:02 | 10:00 | 10:02 | 1st |
| Ben | 10:01 | 10:04 | 10:04 | 2nd |
| Cy | 10:05 | 10:03 | 10:05 | 3rd |

Ben's drink was made before Ana's, but Ben paid later, so Ana's order has waited on the shelf longer.

An order leaves the list in three ways:

- It is handed over.
- It is canceled. The view changes once `cashier-worker` applies `OrderCanceled`.
- It is remade. The remake puts the order back to Placed and clears its completion time, so it comes back only when the
  new drink is completed.

::: details Deeper: the query and the projection
`GetReadyOrdersHandler` reads every order in `cashier:order`, keeps those with status `Completed` and payment `Paid`,
and sorts them by the later of `paidAt` and `completedAt`, then by `placedAt`. The projection sets `completedAt` on
`OrderCompleted` and `paidAt` on `OrderPaid`. On `OrderRemakeRequested` it sets the status to Placed and clears
`completedAt`, so the remake's own `OrderCompleted` sets a new one.

Source: [`GetReadyOrders.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Queries/GetReadyOrders.cs),
[`OrderProjection.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Projections/OrderProjection.cs).
:::

## Handing an order over

The Pickup board sends `POST /orders/hand-over` with the order id and the version it got from the ready list. Cashier
loads the order at that version and applies the rules below. The numbers are
[HTTP status codes](/concepts/http-apis). 202 means the request was handled, and 409 means it was refused.

| Order | Result |
|---|---|
| Completed and Paid | Stores `OrderHandedOver`. The status becomes HandedOver. Answers 202 with an empty body. |
| Completed but not Paid | 409, `Cannot hand over order '{id}' before it is paid.` |
| Already HandedOver | 202. Nothing new is stored. |
| Any other status | 409, `Cannot hand over order '{id}' before it is ready.` |

A version that is no longer current is a 409 with the problem type `/problems/version-conflict`, as for every Cashier
write. The problem type is a short label in the error body that names the kind of error. The hand-over answer carries no new version, because no further step needs one.

Cashier sends no message to Barista for a hand-over. Barista finished with the drink when it reported it prepared.

<div class="deeper">

**Go deeper:** [Versions and conflicts](/concepts/concurrency) explains the version check.
Source: [`HandOverOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/HandOverOrder.cs).

</div>

## Hand-over and cancel refuse each other

A drink cannot be both given to the customer and written off. So:

- An order is never canceled while it is handed over. A cancel answers 409 with
  `Cannot cancel order '{id}' after it was handed over.`
- An order is never handed over once it is canceled. Canceled is not Completed, so the hand-over answers 409.

There is one way back from a hand-over. If the customer returns the drink, the cashier can request a
[remake](/services/cashier/remake). The order goes back to Placed, and from there it can be made again and handed over
again, or canceled with a refund.

## The Pickup board

The Pickup board is the `/pickup` page of the web UI, titled **Pickup** with the line
`Call out ready orders by name and hand them over.` It reads `GET /orders/ready` every 3 seconds and shows:

- A badge with how many orders are ready, such as **2 ready**.
- A card for each ready order with the customer's name in large type and the items, such as `2 × Latte`.
- A **Hand over** button on each card.

After a hand-over, the page shows `Handed over to {name}`. If someone else changed the order first, it shows
`{name}'s order was changed elsewhere` and reloads the board. With nothing ready, it shows **No orders ready**.

The order view lags a moment behind the events, so a reload can still list an order that was just handed over. The
board remembers what it handed over so the name does not come back.

<div class="deeper">

**Go deeper:** [Web UI](/services/web-ui/) explains how the board handles stale reads.
[Follow one order](/guide/order-flow) shows the hand-over at the end of Sam's order.

</div>

## Learn more

- Wikipedia, [Eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency)
- Microsoft, [CQRS pattern](https://learn.microsoft.com/azure/architecture/patterns/cqrs)
