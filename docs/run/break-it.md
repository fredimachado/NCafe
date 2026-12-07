# Break it yourself

::: tip In short
Reading about failures is one thing. Causing them is how they stick. This page has five exercises: stop RabbitMQ, stop
a worker, stop a Barista copy, make the payment gateway unreachable, and crash a program in the middle of a message.
Each one says what to do, what to watch in the Aspire dashboard, and how NCafe heals when you put things back.
:::

## Before you start

The exercises use [Aspire](/run/aspire), because its dashboard can stop and start each piece and shows what happens
inside. Start NCafe with `aspire run`, make a menu item and place one order, as [Try it out](/run/try-it) shows. Then
open three windows side by side: the web UI's Cashier page, its Barista page and the dashboard.

To stop a resource, use the stop button on its row in the dashboard's resource list, or the CLI from the repository
root:

```sh
aspire resource rabbitmq stop
aspire resource rabbitmq start
```

The two Barista copies have generated names such as `barista-api-dqhqcfjn`. Copy one from the resource list. Stopping a
container keeps its data, because the AppHost gives KurrentDB, RabbitMQ and Redis data volumes.

Every exercise follows the rule from [What happens when a part fails](/operations/failures): NCafe stores first and
sends later, retries before it gives up, and treats a second copy of anything as harmless. Watch for those three ideas.

## 1. Stop RabbitMQ and place an order

**Do.** Stop `rabbitmq`. In Cashier, place an order for `Ola`.

**Watch.**

- The order appears on Cashier's Orders list as Placed. Cashier stored `OrderPlaced` in KurrentDB, and its read model
  does not need RabbitMQ.
- The Barista page does not show it.
- In **Structured logs**, pick `cashier-worker`. The outbox relay writes a warning for each try, and each wait is twice
  the one before:

  ```
  Publishing OrderPlaced c396a393-… failed on delivery 0; retrying in 00:00:01.
  Publishing OrderPlaced c396a393-… failed on delivery 1; retrying in 00:00:02.
  Publishing OrderPlaced c396a393-… failed on delivery 2; retrying in 00:00:04.
  ```

**Heal.** Start `rabbitmq`. The RabbitMQ client in each program reconnects by itself, the relay's next try goes
through, and Ola's ticket appears on the Barista page. When we tried it, that took about 20 seconds.

**What it shows.** The click never depended on the broker. The fact was stored first, and the message went out when it
could. [The outbox](/concepts/outbox) explains the relay, and
[RabbitMQ is down](/operations/failures#rabbitmq-is-down) gives the retry schedule and what happens after half an hour.

## 2. Stop a worker

**Do.** Stop `cashier-worker`. Place an order for `Pia`, then reload the Cashier page.

**Watch.** Pia's order is missing from Cashier's Orders list, and the Barista page does not show it either. One program
fills Cashier's read model and sends its messages, and that program is stopped. The Cashier API still answered the
click, because it only stores the event.

**Heal.** Start `cashier-worker`. Within seconds Pia's order is on both pages. The worker's projection carried on after
its checkpoint in Redis, and its relay carried on where its subscription group in KurrentDB had stopped. Nothing was
lost, and nothing was sent twice.

**What it shows.** Workers can stop for as long as they like. The events wait in KurrentDB.
[Workers](/services/workers) explains the two jobs each worker does.

## 3. Stop a Barista copy, then both

**Do.** Stop one of the two `barista-api` rows. Place an order for `Quin`.

**Watch.** Quin's ticket appears on the Barista page. RabbitMQ gave the message to the copy that is still running. Open
the order's trace, as [Look inside](/run/look-inside#follow-one-order-in-a-trace) shows: the `barista-api` spans name the
running copy. A Barista page whose live connection went through the stopped copy shows **Reconnecting…** for a moment.

**Then.** Stop the second copy too and place one more order. Cashier keeps working, but the Barista page cannot load its
orders. Open the RabbitMQ management page from the `rabbitmq` row: the queue
`barista-service.cashier.order_placed_message` has one message ready and no consumers.

**Heal.** Start either copy. It takes the waiting message, and the ticket appears on every open Barista page.

**What it shows.** Copies of a service share one queue, so one can stop without anyone noticing, and a queue holds the
work while none is running. [Two Barista instances](/services/barista/replicas) explains the setup.

## 4. Make the payment gateway unreachable

The fake payment gateway has a test card for this: the first charge with it fails as if the gateway could not be
reached. [Payment](/services/cashier/payment#the-fake-gateway-and-its-test-cards) lists the test cards.

**Do.** Place an order, open **Take payment** and click **Use unreachable test card**.

**Watch.**

- Cashier shows "Couldn't take payment from {name}", closes the dialog and reloads the orders. The row still says
  **Unpaid**.
- In **Traces**, the newest trace is marked as an error. NCafe's own gateway, the program in front of the APIs,
  answered 500 because the Cashier API failed, and the red circle on `POST /orders/pay` is the exception, which you
  can select to read.
- The append to KurrentDB inside that request did not fail. Cashier stored `OrderChargeRequested` before it called the
  payment gateway, so it knows a charge was attempted and has no answer for it.

![A failed payment in the Aspire dashboard: the gateway's span, its forwarded call and the Cashier API's POST /orders/pay request are marked as errors, and the append to KurrentDB inside the request succeeded](/images/aspire-trace-error.png)

**Heal.** Open **Take payment** again and click any button. Cashier ignores the new card and resends the stored request,
with the same idempotency key and the unreachable card's token. This time the fake answers, and the order is Paid.

**What it shows.** When a call fails, you cannot know whether the other side did the work. Cashier records the attempt
first and repeats it with the same key, so the customer is charged once.
[Unresolved charges](/services/cashier/payment#unresolved-charges) tells the story step by step, and
[Calling another service directly](/beyond/calling-services) shows what a real system adds around such calls.

## 5. Crash a program in the middle of a message

A program that dies while it handles a message is the case people worry about most. It is also the hardest to cause by
hand, because Barista handles a message in a few milliseconds. A debugger gives you the time you need.

**Do.**

1. Start NCafe from your IDE instead of `aspire run`: set `NCafe.AppHost` as the startup project and debug it.
2. Put a breakpoint on the line `if (result is PlaceOrderResult.Placed placed)` in
   [`CashierMessagesSubscriber.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Messaging/CashierMessagesSubscriber.cs).
   By then Barista has stored the new ticket in KurrentDB, but has not acknowledged the message to RabbitMQ.
3. Place an order. One Barista copy stops at the breakpoint.
4. In the dashboard, open that copy's details and note its process id, shown as `executable.pid` among its properties. End that process from your operating system,
   for example in Task Manager or with `kill`. Most IDEs pause every process they debug when one hits a breakpoint, so
   a stop button in the dashboard may not respond until you continue.
5. Continue the debugger if it paused the other processes.

**Watch.** RabbitMQ sees the connection close with the message unacknowledged, and delivers it to the other copy. That
copy tries to store the ticket, finds the stream already exists, and logs:

```
Order {OrderId} was already stored before this delivery; announcing it again if still open.
```

The ticket is on the Barista page once, not twice.

**What it shows.** A message is acknowledged only after its work is done, so a crash means "do it again", and every
handler is written so that doing it again is safe. [Duplicates and idempotency](/concepts/idempotency) explains why
NCafe must expect the same message twice, and
[A program crashes in the middle of a message](/operations/failures#a-program-crashes-in-the-middle-of-a-message)
covers the other places a crash can land.

<div class="deeper">

**Go deeper:** [What happens when a part fails](/operations/failures) covers KurrentDB and Redis outages too, which
this page leaves out because they stop most screens. [Dead-lettered messages](/operations/dead-letters) and
[Parked events](/operations/parked-events) show the repairs for failures that do not heal by themselves.

</div>

## Learn more

- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- Principles of Chaos Engineering, [Principles of chaos engineering](https://principlesofchaos.org/)
