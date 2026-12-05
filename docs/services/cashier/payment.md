# Payment

::: tip In short
Cashier charges a card through a payment gateway, and it is built so a customer is never charged twice, even if the
answer from the gateway gets lost. The trick is to write down every charge before asking for it, and to give each
charge a key the gateway recognizes. This page shows one payment call, then what happens when it goes wrong.
:::

## Taking money, the simple version

At a real till, the card reader turns the customer's card into a **payment token**, an opaque code that stands for this
one payment. The till sends the token and the amount to a payment company, and the company answers yes or no.

The hard part is the network. Suppose the payment company takes the money, but the till crashes before it hears the
answer. Did the customer pay? If the till simply tries again, it might charge twice. If it gives up, the café might lose
the money.

NCafe solves this with two habits:

1. **Write it down first.** Before Cashier asks for a charge, it stores what it is about to ask for. After a crash, it
   can see that a charge was in flight.
2. **Use the same key when asking again.** Each charge has an **idempotency key**. A gateway that honours keys answers
   a repeated request with its first answer and collects nothing more.

## The gateway port

Cashier talks to "whatever collects the money" through one interface,
[`IPaymentGateway`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Payments/IPaymentGateway.cs).
It has two methods:

- `Charge(PaymentRequest)` sends an idempotency key, an amount and the payment token, and returns `Approved` with a
  reference or `Declined` with a reason.
- `Refund(RefundRequest)` sends a key, the attempt number, the charge's reference and the amount, and returns
  `Refunded` with a reference or `Failed` with a reason.

The interface promises three things. The same key with the same token gives the first answer again and collects
nothing more. The answer is final. A gateway that cannot be reached throws an exception, and Cashier records nothing.

This style is called [ports and adapters](https://en.wikipedia.org/wiki/Hexagonal_architecture_(software)). The domain
defines the port, the interface. The API project picks the adapter, the class that does the work. A real card provider
would be one more adapter, with no change to the rules.

## The fake gateway and its test cards

NCafe moves no real money. The API registers
[`FakePaymentGateway`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Payments/FakePaymentGateway.cs),
and its answer depends only on the token you send:

| Token | Button in the **Take payment** dialog | Charge answer | Refund answer |
|---|---|---|---|
| `tok_approve`, or any other token | **Charge**, which shows the total | Approved | Refunded |
| `tok_decline` | **Use declining test card** | Declined, `Card declined (test card).` | Not reached, nothing was paid |
| `tok_refund_fail` | **Use refund-failing test card** | Approved | The first refund fails with `Refund failed (test card).`, later ones work |
| `tok_unreachable` | **Use unreachable test card** | The first call fails as if the gateway could not be reached. Sent again, Approved | Refunded |

The fake keeps no memory, with one exception. Sent twice, the same request gets the same answer, on any copy of the API
and after a restart. That makes it behave like a gateway that honours idempotency keys. The unreachable card is the
exception: the fake remembers, until it stops, each charge key it has already failed once, so the next call with that
key gets through. That lets you watch an [unresolved charge](#unresolved-charges) being resolved. **Pay later** closes the dialog, and
**Take payment** on the order's row opens it again.

## One pay call

The cashier clicks **Charge**. The Cashier page sends `POST /orders/pay` with the order id, the token and the version
the screen last saw. Each answer carries an [HTTP status code](/concepts/http-apis), such as `202 Accepted` when the
request was handled or `409 Conflict` when it was refused.

```mermaid
sequenceDiagram
  actor Screen as Cashier page
  participant API as Cashier API
  participant K as KurrentDB
  participant G as Payment gateway
  Screen->>API: POST /orders/pay, token, version 2
  API->>K: load the order at version 2
  API->>K: append OrderChargeRequested, attempt 1
  API->>G: Charge with key ...-1, amount, token
  G-->>API: Approved, reference
  API->>K: append OrderPaid
  API-->>Screen: 202, version 4, payment Paid
```

Step by step:

1. Cashier checks the token. It must not be blank and must be at most 100 characters, or the answer is 400.
2. Cashier loads the order at the screen's version. A different version is a 409 conflict.
3. `Order.RequestCharge` decides. For a new attempt it records `OrderChargeRequested` with the attempt number, the
   order's total and the token.
4. Cashier saves that event **before** calling the gateway.
5. Cashier calls `Charge` with the key `{orderId}-{attempt}`.
6. Cashier records the answer, `OrderPaid` with the gateway's reference or `OrderPaymentDeclined` with its reason, and
   saves it.
7. The answer to the screen is `{ version, payment, declineReason }`.

A placed order can be paid while it is Placed, Preparing or Completed. Payment and preparation are independent, so the
barista can start before the customer pays. The order is handed over only once it is Paid.

<div class="deeper">

**Go deeper:** [Versions and conflicts](/concepts/concurrency) explains the version check in step 2.
Source: [`PayForOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PayForOrder.cs).

</div>

## Idempotency keys

Every request to the gateway carries a key built from the order id, without dashes, and an attempt number:

| Request | Key |
|---|---|
| Charge, attempt 1 | `{orderId}-1` |
| Charge, attempt 2 | `{orderId}-2` |
| Refund, attempt 1 | `{orderId}-refund-1` |

The attempt number moves on only when Cashier stores an answer. If Cashier loses an answer, the next try still has the
same attempt number, so it sends the same key, and a gateway that honours keys does not collect again.

<div class="deeper">

**Go deeper:** [Duplicates and idempotency](/concepts/idempotency) explains idempotency keys from scratch.

</div>

## A decline

With `tok_decline`, the fake gateway answers Declined. Cashier stores `OrderPaymentDeclined` with the reason, and the
order's payment status becomes Declined. The row shows **Payment declined**, and the dialog shows
`Declined: Card declined (test card).`

A declined order can be paid again. The next pay is attempt 2, with the key `{orderId}-2` and a new token. If it is
approved, the payment status becomes Paid and the decline reason disappears from the view.

## Unresolved charges

A charge whose request is stored but whose answer is not is called **unresolved**. The gateway may or may not have
taken the money. Cashier does not guess. The next **Take payment** or **Cancel** on that order sends the stored request
again, with its stored key and its stored token, and stores the answer it gets.

While a charge is unresolved, a new token sent with **Take payment** is ignored. Cashier replays the request exactly as
stored, because the gateway only promises the first answer for the same key and the same token.

You can make one with **Use unreachable test card**. The cashier sees "Couldn't take payment from {name}", the dialog
closes and the row stays **Unpaid**. Click **Take payment** again and press any button: Cashier resends the stored
request, with the unreachable card's token, and this time the fake approves it.

::: details Deeper: the lost-answer story, step by step
1. The cashier clicks **Charge** for Sam's latte. Cashier stores `OrderChargeRequested`, attempt 1, with Sam's token.
2. Cashier calls the gateway with the key `{orderId}-1`. The gateway takes the money and sends Approved.
3. The Cashier API crashes before it stores the answer. The screen shows an error. Sam's row still says **Unpaid**,
   because the view only changes when an answer is stored.
4. The cashier clicks **Take payment** on Sam's row and charges again. Cashier loads the order and finds attempt 1
   unresolved.
5. Cashier sends the stored request again, with the key `{orderId}-1` and the stored token. The token from this click is
   not used.
6. The gateway recognizes the key and answers Approved again, without collecting a second time.
7. Cashier stores `OrderPaid` for attempt 1. Sam paid once.

There is a second case. If the first call never reached the gateway, because the process stopped right after saving the
request, the replay in step 5 is the first charge the gateway ever sees. Either way, Sam pays once.

A cancel follows the same path. [Cancel and refund](/services/cashier/cancel-and-refund) explains why it resolves the
charge before it cancels.
:::

## When Barista's progress lands at the same time

Between step 2 and step 6 of a pay call, Barista's start or completion message may add an event to the same order. Then
saving the answer fails with a conflict, even though the gateway has already answered.

Cashier does not throw that answer away. It reloads the order at its latest revision. If the order is still waiting for
this attempt's answer, Cashier records the answer on the latest revision and saves again. It tries up to 3 saves in
total. If another request or a cancel already recorded this attempt, or all 3 saves conflict, the screen gets a 409.

::: details Deeper: why reloading is safe here
Normally Cashier never reloads behind the screen's back, because the screen's version is what proves the cashier saw the
current order. Here the decision was already made at the screen's version, because the charge request was saved at
that version. The gateway's answer is a fact about that request, not a new decision. `Order.AwaitsPayment` checks that the
reloaded order still waits for exactly this attempt before Cashier records the answer. The limit is the constant
`MaxSaves = 3` in `PayForOrderHandler`, the same bound Barista's progress uses.
:::

## When the gateway throws

If the gateway cannot be reached, `Charge` throws an exception. The request ends with HTTP 500, and the only new event
is the stored `OrderChargeRequested`. The row keeps its old payment status. The next **Take payment** or **Cancel**
replays the stored request, as described above.

## Rules at a glance

| Situation | Result |
|---|---|
| Token blank or longer than 100 characters | 400, before the order is loaded |
| Order still a cart, or Canceled, or Abandoned | 409, `Cannot take payment for order '{id}' when it is not placed.` |
| Order already Paid | 202 with `Paid` at the same version. Nothing is charged. |
| Charge approved or declined | 202 with the new version, `Paid` or `Declined`, and the decline reason |
| Gateway cannot be reached | 500. The charge request stays stored and unresolved. |
| Remake | Never charges again. [Remake](/services/cashier/remake) explains why. |

<div class="deeper">

**Go deeper:** [Cancel and refund](/services/cashier/cancel-and-refund) shows how a paid order gets its money back.
[Cashier API and events](/reference/cashier) has request and response examples.

</div>

## Learn more

- Stripe, [Idempotent requests](https://docs.stripe.com/api/idempotent_requests)
- Wikipedia, [Tokenization (data security)](https://en.wikipedia.org/wiki/Tokenization_(data_security))
- Wikipedia, [Hexagonal architecture](https://en.wikipedia.org/wiki/Hexagonal_architecture_(software))
- Wikipedia, [Idempotence](https://en.wikipedia.org/wiki/Idempotence)
