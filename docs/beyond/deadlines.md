# Processes that never finish

::: tip In short
Nothing in NCafe expires. A cart nobody places, an order nobody pays, a drink nobody collects and a refund nobody
retries all wait forever. This page explains why every long-running process needs a time limit, and the usual tools for
one: deadlines stored with the process, scheduled messages, sweeper jobs and reconciliation. It ends with what NCafe
has today and what it would add first.
:::

## A ticket nobody closes

At closing time, a café manager walks the shop. A cup has stood on the pickup counter since nine in the morning. A
customer ordered, the barista made the drink, and nobody paid. A note by the till says "refund Sam, the card machine was
down". Each of these is a piece of work that started and never finished. The manager notices because they look at the
clock and at what is still open.

Software has no manager walking the shop unless you build one. NCafe's order is a [saga](/concepts/sagas), a business
process that moves forward only when a message arrives or a person clicks. If neither happens, it waits. From inside,
it cannot tell "slow" from "never".

## Why it matters

A process that never finishes costs more than a row in a database:

- **Promises go unkept.** Nobody returns the money owed to a customer. In a shop that reserves stock or holds a
  table, the reservation never ends.
- **Screens fill with old work.** Lists meant for today show yesterday's leftovers, and staff learn to ignore them.
- **Nobody notices.** A stuck process makes no error and writes no log. The first sign is often a customer who calls.

So each step that waits on something outside the service, a person, another service or a payment provider, needs a
**deadline** and a plan for when it passes. The plan is a business rule: try again, compensate, or ask a person.

## Deadlines stored with the process

A deadline belongs in the process's own stored state, written when the wait starts. "Pay by 10:30" would be stored with
the order, in the same event that placed it. A timer that lives only in memory, such as a `Task.Delay` in a request,
is lost when the program restarts. A stored deadline survives.

When the deadline passes, something must notice. The next two sections show how. Whatever notices it, the decision is
made by the process itself, against its current state. If the customer paid at 10:29 and the check runs at 10:30,
nothing happens. The process stores its decision as an event, so the history shows why an order ended.

## Scheduled messages

A **scheduled message**, or delayed message, is one the broker holds back and delivers at a set time: "at 10:30, check
order 42". The handler loads the order and acts only if it is still waiting. A scheduled message usually cannot be taken
back, so it must do no harm when the process has already moved on. NServiceBus, a .NET messaging framework, builds its
[saga timeouts](https://docs.particular.net/nservicebus/sagas/timeouts) this way.

RabbitMQ had no built-in delay for most of its life, so people used one of two workarounds:

- **The delayed message exchange plugin.** It adds an exchange type, `x-delayed-message`, that holds each message for
  the milliseconds in its `x-delay` header. It stores waiting messages on one node only, without copies, and its
  [repository](https://github.com/rabbitmq/rabbitmq-delayed-message-exchange) now says it is no longer maintained.
- **TTL and dead-lettering.** A message waits in a queue that has no consumers, with a
  [time to live](https://www.rabbitmq.com/docs/ttl) (TTL). When it expires, RabbitMQ dead-letters it to the real queue,
  where a consumer picks it up. The catch is that RabbitMQ removes an expired message only when it reaches the head of the
  queue, so a message with a long TTL holds up shorter ones behind it. Teams usually make one waiting queue per delay.

RabbitMQ 4.4 added [delayed messages to quorum queues](https://www.rabbitmq.com/docs/quorum-queues). The publisher sets
the `x-opt-delivery-time` header to a Unix time in milliseconds, and the queue holds the message until then. NCafe runs
RabbitMQ 4.4 with quorum queues, so it could use this. It does not.

In NCafe a scheduled message would still have to come from a stored event, published by the
[outbox relay](/concepts/outbox), or it would bring back the dual-write problem.

## Sweeper jobs

A **sweeper** is a background job that wakes up on a timer, asks "what is overdue?", and sends a command for each
answer. For example: every minute, find orders that are Placed, Unpaid and older than 30 minutes. Microsoft's
[Scheduler Agent Supervisor pattern](https://learn.microsoft.com/azure/architecture/patterns/scheduler-agent-supervisor)
calls this part the supervisor: it scans stored state for steps whose "complete by" time has passed.

A sweeper is often the best first step:

- It needs no broker feature.
- It also finds work that started before the rule existed. A scheduled message only exists for processes that
  scheduled one.
- You can see what it will do by running its query.

It has costs too. It acts up to one interval late. Its query gets slower as data grows. Two copies may run at once, so
each command must be [idempotent](/concepts/idempotency) and carry the version it expects, as
[Versions and conflicts](/concepts/concurrency) explains. And a sweeper usually reads a
[read model](/concepts/projections), which lags a moment behind. It may see an order as unpaid just after it was paid,
so the command must check the aggregate, not trust the list.

## Reconciliation

Some problems only show when you compare your records with someone else's. A **reconciliation job** regularly fetches
an outside system's report, such as a payment provider's list of the day's charges and refunds, and compares it line
by line with your own records. Stripe's
[payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation) is one such report.

Each difference is either fixed automatically or put on a list for a person:

- The provider charged a card, but your record has no answer, because the request timed out. Record the answer.
- Your record says a refund is owed, but the provider already refunded. Record the refund.
- The amounts differ. A person looks, because something is wrong in the code or at the provider.

Timeouts catch processes that stopped. Reconciliation catches records that are wrong, which no timeout can see.

## Where NCafe stands today

Nothing in NCafe's business logic has a time limit. There is no deadline, no scheduled message, no sweeper and no
reconciliation. The timers NCafe does have belong to the infrastructure: the outbox relay's
[retry backoff](/concepts/outbox#when-publishing-fails), the 10-second wait for RabbitMQ to confirm a publish, and the
consumers' retries. They keep messages moving. None of them ends an order.

| Waiting for | What happens today |
|---|---|
| A cart to be placed | The cart is an order in status New, in its own `order-{id}` stream. It never reaches Redis, and the Cashier page keeps it only in the browser's memory. Reload the page and the screen forgets it, but the stream stays a cart forever. Only **Cancel order** abandons it. |
| Payment | Barista never hears about money, so it makes the drink anyway. The Pickup board lists only Completed and Paid orders, and the API refuses to hand over an unpaid one. The Orders list shows the 20 newest orders, so an old unpaid order drops off the screen. Nothing cancels it. |
| Pickup | A Completed and Paid order stays on the Pickup board until someone clicks **Hand over**, however old it is. |
| A refund | **Refund due** and **Refund failed** stay on the Orders list whatever their age, with **Retry refund**. Nothing retries in the background, as [What happens when a part fails](/operations/failures#the-payment-gateway-cannot-be-reached) says. |
| A charge's answer | An [unresolved charge](/services/cashier/payment#unresolved-charges) stays unresolved until the next **Take payment** or **Cancel** on that order. |

For a demo this is a fair choice. The person at the counter sees most of these cases on screen, and NCafe's data can be
wiped at any time. [What is NCafe](/guide/what-is-ncafe) explains its scope.

## What NCafe would add first

::: warning Not built
Nothing in this section exists in NCafe. It sketches what a real café would add, in order.
:::

1. **Retry refunds that are due.** A background job in Cashier would run every minute or so and read the order view in
   Redis for orders that are Canceled and still Paid, the [Refund due](/services/cashier/cancel-and-refund#refund-due)
   case. For each, it would run the same code as `POST /orders/refund`, at the order's current version. No answer was
   stored, so the attempt number has not moved and the job sends the same idempotency key. A gateway that already
   refunded answers with its first result and pays nothing more. After a few failed tries, the job would raise an alert
   for a person. **Refund failed** would stay with a person, because the gateway refused that refund and a new try is a
   new request with the next key. Today the fake gateway lives inside the Cashier API, so the job would run there.
2. **Expire unpaid orders.** A deadline, such as 30 minutes after placement, would be stored with the order or worked
   out from `PlacedAt`, which the order view already holds. A sweeper would send the existing cancel for each overdue
   order that is still Unpaid. That command already does the hard part. It settles an unresolved charge first, refunds
   if the answer was Approved, and tells Barista to drop the ticket. The café still has to decide what to do with a
   drink that is already made.
3. **Abandon old carts.** Carts are not in Redis, so this needs a small view of open carts first, filled from the
   `$ce-order` stream. Then a sweeper sends the same cancel, which stores `OrderAbandoned`.
4. **Reconcile with the gateway.** With a real payment provider, a daily job would compare its report with Cashier's
   `OrderPaid`, `OrderRefunded` and `OrderRefundFailed` events. The fake gateway keeps no report, so there is nothing
   to compare with today.

Uncollected drinks need a business rule more than code. A café might list them at closing time so staff can decide.

::: details Deeper: making a timeout safe
A timeout arrives at a time of its own choosing, so it races with everything else:

- **Check the state, not the timer.** The handler loads the aggregate and does nothing if the process has moved on.
- **Expect a version.** The command carries the version it read. If a payment lands at the same moment, one of the two
  writes gets a conflict and tries again against the new state.
- **Make it repeatable.** A sweeper can run twice and a scheduled message can arrive twice. The second run must change
  nothing.
- **Control the clock in tests.** Cashier's command handlers already take a
  [`TimeProvider`](https://learn.microsoft.com/dotnet/standard/datetime/timeprovider-overview), and their tests use
  `FakeTimeProvider`. A deadline rule written the same way can be tested by moving the clock forward instead
  of waiting.
:::

<div class="deeper">

**Go deeper:** [Sagas](/concepts/sagas) explains the process these deadlines would close, and
[Cancel and refund](/services/cashier/cancel-and-refund) shows the code a refund job would reuse.

</div>

## Learn more

- Microsoft, [Scheduler Agent Supervisor pattern](https://learn.microsoft.com/azure/architecture/patterns/scheduler-agent-supervisor)
- Particular Software, [Saga timeouts](https://docs.particular.net/nservicebus/sagas/timeouts)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues), the delayed messages section
- Stripe, [Payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation)
