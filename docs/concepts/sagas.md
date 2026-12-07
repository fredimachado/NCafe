# Sagas

::: tip In short
An order in NCafe touches two services, Cashier and Barista, and each keeps its own data. No single transaction can
cover both. This page explains two-phase commit, the classic way to make several databases commit together, and why
services avoid it. Then it shows the alternative NCafe uses without naming it: a saga, a chain of local steps with
compensating actions when something goes wrong.
:::

## One order, two services

Sam orders a latte. The cashier takes the order and the money, writes "Sam" on a cup and moves on to the next customer.
The barista makes the drink when it is Sam's turn. Nobody locks the till until the latte is ready, and the cashier does
not stand still waiting for the barista to say "done".

NCafe works the same way. Cashier stores the order in its own stream in KurrentDB. Barista stores its ticket in a
different stream. Each store is a **local transaction**: one append to one stream, which KurrentDB keeps all together
or not at all. Nothing joins Cashier's append and Barista's append into one. That is on purpose, because a service
never touches another service's data. [Microservices](/concepts/microservices#the-integration-rule) explains that rule.

So the whole story of an order, from the first item to the hand-over, is a business process that runs across services
with no shared transaction. This page is about how such a process stays correct.

## Two-phase commit

The classic answer to "make several databases agree" is
[two-phase commit](https://en.wikipedia.org/wiki/Two-phase_commit_protocol), often shortened to 2PC. One program, the
**coordinator**, runs the change in two rounds:

1. **Prepare.** The coordinator asks every database taking part, each a **participant**, whether it can commit. Each
   one does the work, writes it to disk, locks the rows it touched and answers yes or no.
2. **Commit.** If every participant said yes, the coordinator tells them all to commit. If any said no, it tells them
   all to roll back.

In café terms, the cashier would take Sam's money but keep it in a locked drawer, and Sam would wait at the till. Only
when the barista confirmed "I can make it" would the cashier say "commit", and both would finish together.

Gregor Hohpe's article
[Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html),
which inspired NCafe, points out that no busy coffee shop works like that. The queue would stop moving. Software has the
same problems:

- **Everyone waits.** Between the two rounds, each participant holds its locks. Other work that needs those rows
  waits too.
- **One failure blocks the rest.** If the coordinator crashes after the prepare round, the participants cannot tell
  whether to commit or roll back. They keep their locks until it comes back. Wikipedia calls 2PC a blocking protocol
  for this reason.
- **Every part must be up.** A 2PC change needs every participant to answer. In NCafe, Cashier keeps taking orders
  while Barista is stopped. With 2PC, a stopped Barista would stop the till.
- **Many systems cannot take part.** A payment gateway, a web service run by another company, or a message broker
  usually offers no way to join a two-phase commit. And some steps cannot be held back at all: once a drink is made,
  no rollback unmakes it.

For these reasons, services that own their data almost never use 2PC between them. They use sagas.

## How a saga works

A **saga** is a business process made of local transactions. Each step commits in one service on its own, then
triggers the next step, usually with a message. The name comes from a 1987 paper by Hector Garcia-Molina and Kenneth
Salem about long-running database transactions. [microservices.io](https://microservices.io/patterns/data/saga.html)
describes it for services.

A saga gives up one thing a transaction promises: the steps do not all happen at once. Other readers can see the
process halfway, for example an order that is placed but not paid yet. In exchange, no step waits for another service,
and each service can be stopped without stopping the others.

When a later step fails or the customer changes their mind, a saga cannot roll back the earlier steps, because they
are already committed. It runs a **compensating action** instead: a new step that makes up for an earlier one. A refund
does not erase the charge. Both stay on record, and together they leave the customer with their money.
[Microsoft's Compensating Transaction pattern](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction)
describes this.

Microsoft's [Saga pattern](https://learn.microsoft.com/azure/architecture/patterns/saga) sorts the steps of a saga into
three kinds. NCafe's order has the first kind, and its hand-over comes close to the second:

| Kind | Meaning | In NCafe |
|---|---|---|
| Compensable | Can be made up for later | Placing and paying. A cancel and a refund make up for them. |
| Pivot | The point of no return: after it, the saga only goes forward | The hand-over comes closest. Cashier refuses to cancel a handed-over order with `409 Conflict`. |
| Retryable | Comes after the pivot and is safe to repeat until it works | None. Nothing in NCafe has to happen after the hand-over. |

The hand-over is not a strict pivot. If the customer brings the drink back, a [remake](/services/cashier/remake) puts
the order back to Placed, and a cancel then gives the money back.
[Cancel after a remake](/services/cashier/remake#cancel-after-a-remake) shows that path.

Hohpe's article uses café words for the same ideas: a **write-off** throws the drink away, a **retry** makes it again
and a **compensation** gives the money back.
[Cancel and refund](/services/cashier/cancel-and-refund#undoing-what-already-happened) shows how NCafe uses all three.

## NCafe's order saga

Here is the order's journey as a saga. Each box is one local transaction in one service, with the event it stores.
Solid arrows are the normal path. Dotted arrows are the compensation path when the cashier cancels.

```mermaid
flowchart TB
  subgraph Cashier
    P["Place<br/>OrderPlaced"]
    Pay["Take payment<br/>OrderPaid"]
    C["Ready<br/>OrderCompleted"]
    H["Hand over<br/>OrderHandedOver"]
    X["Cancel<br/>OrderCanceled"]
    R["Refund, if paid<br/>OrderRefunded"]
  end
  subgraph Barista
    T["Ticket<br/>OrderPlaced"]
    M["Start, Complete<br/>OrderPrepared"]
    D["Drop the ticket<br/>OrderCanceled"]
  end
  P --> Pay
  P -- "OrderPlacedMessage" --> T
  T --> M
  M -- "OrderPreparedMessage" --> C
  Pay --> H
  C --> H
  P -. "cashier cancels" .-> X
  X -.-> R
  X -. "OrderCanceledMessage" .-> D
```

The steps in words:

1. Cashier stores `OrderPlaced`. The outbox relay in `cashier-worker` publishes `OrderPlacedMessage`.
2. Barista stores its own `OrderPlaced` and shows the ticket. A barista starts and completes it, and Barista stores
   `OrderPreparationStarted` and `OrderPrepared`. `barista-worker` sends both back as messages.
3. Cashier stores `OrderPreparationStarted` and `OrderCompleted`.
4. Payment can happen at any time before the hand-over. Cashier stores `OrderChargeRequested`, then `OrderPaid` or
   `OrderPaymentDeclined`.
5. When the order is Completed and Paid, the cashier hands it over, and Cashier stores `OrderHandedOver`.

The compensation path can start any time before the hand-over. Cashier stores `OrderCanceled` and, if the order was
paid, refunds the card in the same request and stores `OrderRefunded` or `OrderRefundFailed`. The relay publishes
`OrderCanceledMessage`, and Barista stores its own `OrderCanceled` and drops the ticket. If the barista already made the
drink, the café writes it off.

No step in this saga waits for another service. Every message comes from an event that was stored first, through
[the outbox](/concepts/outbox), and every receiver is [idempotent](/concepts/idempotency), so a repeated message changes
nothing.

<div class="deeper">

**Go deeper:** [Follow one order](/guide/order-flow) tells the same story from the café's side, and
[Cancel and refund](/services/cashier/cancel-and-refund) covers the compensation in detail.

</div>

## Choreography and orchestration

There are two ways to decide who moves a saga to its next step.

**Choreography.** Each service listens for messages and knows its own part, like dancers who each know the routine.
No one is in charge. When a service finishes a step, it announces what happened, and whoever cares reacts.

**Orchestration.** One component, the **orchestrator**, knows the whole flow. It sends each service a command, "make
this drink", waits for the answer, and decides what comes next. In café terms, a floor manager tells the cashier and
the barista what to do and in which order.

NCafe uses choreography. Cashier publishes `OrderPlacedMessage` and does not know who reads it. Barista reacts by
opening a ticket, and later announces `OrderPreparedMessage`. Cashier reacts by marking the order Completed. There is no
"order coordinator" service anywhere in the code.

An orchestrator is usually built as a **process manager**, a pattern from the book
[Enterprise Integration Patterns](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html).
A process manager keeps the state of each running process, receives every message about it, and decides the next step
from that state. Some frameworks call such a class a saga. In NServiceBus, for example, a saga is a stateful class that
handles the messages of one process.

Each style has costs:

| | Choreography | Orchestration |
|---|---|---|
| Who knows the whole flow | Nobody. It is spread across the services' handlers. | The orchestrator. The flow is in one place. |
| Coupling | Each service knows only the messages it reads and sends. | Every service is coupled to the orchestrator's commands. |
| Seeing where a process is | Harder. You piece it together from each service's data or from traces. | Easier. The orchestrator stores each process's state. |
| Adding a step | Add a listener. Easy at first, but the flow gets harder to follow as it grows. | Change the orchestrator. One place to change, and one place that must be right. |
| What can fail | No single part holds the flow. | The orchestrator is one more service to run and keep up. |

Choreography suits a short flow with few services, which is NCafe's case. Orchestration pays off when the flow has many
steps, branches or deadlines, because the alternative is a flow nobody can read in one place.

## Where the saga's state lives

A saga needs to remember where each process is, so it can decide what a late or repeated message means. NCafe has no
separate saga object. The state lives in Cashier's `Order` aggregate, in the `order-{id}` stream in KurrentDB:

- `Status` says where the drink is: New, Placed, Preparing, Completed, HandedOver, Canceled or Abandoned.
- `Payment` says where the money is: Unpaid, Declined, Paid, RefundFailed or Refunded.
- `Remake` says which preparation of the drink is current.

Cashier started the process and owns the customer's money, so it is the natural owner of the order's story. Barista
keeps only what it needs to make drinks: whether a ticket is open, completed or canceled, and its remake number.

The aggregate's rules are what make the choreography safe when messages arrive late or out of order:

- A Start or Complete message for a canceled order changes nothing. The order stays Canceled and the refund stands.
- A progress message with an old remake number is ignored. [Remake numbers](/services/cashier/remake#remake-numbers)
  shows why.
- Barista records a cancel that arrives before the order, so the late order is ignored.
  [When the cancel overtakes the order](/services/cashier/cancel-and-refund#when-the-cancel-overtakes-the-order)
  explains it.

To see where every saga stands, you read Cashier's order view in Redis. The Orders list on the Cashier page is that
view on screen.

::: details Deeper: what this saga does not have
A complete saga needs a few things that NCafe has only in part:

- **Compensations that can fail.** A refund can fail too. NCafe records `OrderRefundFailed` and keeps a
  **Retry refund** button on the order's row, so the compensation can be repeated until it works.
- **A way to stop waiting.** Nothing in the order saga has a time limit. An unpaid order or an uncollected drink stays
  open forever. [Processes that never finish](/beyond/deadlines) covers deadlines and timeouts.
- **Isolation.** Other readers see the saga halfway through. NCafe copes by showing only what is safe: the Pickup board
  lists an order only when it is Completed and Paid.
:::

<div class="deeper">

**Go deeper:** [Processes that never finish](/beyond/deadlines) covers what a real system adds when a step never
happens, and [Eventual consistency](/concepts/consistency) explains why the services see each other's changes a moment
late.

</div>

## Learn more

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- Microsoft, [Saga design pattern](https://learn.microsoft.com/azure/architecture/patterns/saga)
- microservices.io, [Pattern: Saga](https://microservices.io/patterns/data/saga.html)
- Enterprise Integration Patterns, [Process Manager](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html)
