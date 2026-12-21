# What is NCafe?

::: tip In short
NCafe is a pretend café written in .NET. It takes orders, collects payment, makes drinks and hands them over, and it
does each of those jobs in a separate program. It exists so you can learn how such programs work together by reading
and running a small, complete example.
:::

## A café as a software system

Think about what happens when you buy a coffee.

1. Someone has set up the menu: which drinks exist and what they cost.
2. At the counter, the **cashier** writes down your order and your name, and takes your payment.
3. The **barista** reads the order, makes the drink, and puts it on the counter.
4. Someone calls your name and **hands you the drink**.

The cashier does not stand still until your drink is ready. They take the next customer's order while the barista
works. The barista does not ask the cashier for permission at every step either. Each person does their own job, and
they pass small notes to each other: "one latte for Sam", "Sam's latte is ready".

NCafe copies that. It has one program per job:

| Program | Job in the café | What you do on its page |
|---|---|---|
| **Admin** | Sets up the menu | Create, edit and delete products |
| **Cashier** | Runs the counter | Build an order, take payment, cancel, refund, ask for a remake |
| **Barista** | Makes the drinks | See open orders, start them, complete them |
| **Pickup** (part of Cashier) | Hands drinks over | See ready orders by name, hand each one over |

These programs run separately and pass messages to each other, just like the cashier and the barista pass notes.
That style of building software is called [microservices](https://en.wikipedia.org/wiki/Microservices). Each program
is a **service**.

![The NCafe web app in use: create and edit a product, place and pay for Sam's order, start and complete it in Barista, hand it over at Pickup](/images/ncafe-in-action.gif)

## Why a café?

In 2004 Gregor Hohpe wrote a short article,
[Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html).
He noticed that a busy coffee shop already solves problems that software systems struggle with:

- The cashier and the barista work at their own pace. The cashier never waits for a drink to be finished. In
  software this is called [asynchronous messaging](https://en.wikipedia.org/wiki/Asynchronous_communication).
- Your name on the cup links your order to your drink. Software calls this a
  [correlation identifier](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CorrelationIdentifier.html).
- When something goes wrong, the shop picks a sensible fix. It throws a bad drink away (a write-off), makes it again
  (a retry), or gives your money back (compensation).

NCafe builds every one of those situations. It is heavily inspired by Richard Banks'
[microcafe](https://github.com/rbanks54/microcafe) project and his talk
[Architecting Microservices in .NET](https://www.slideshare.net/rbanks54/architecting-microservices-in-net).

## What you can learn from it

Each idea below has its own page under **Concepts**. You do not need to know any of them yet.

- [Microservices](/concepts/microservices): splitting one system into small services that each own their data.
- [Event sourcing](/concepts/event-sourcing): storing everything that happened instead of only the latest state.
- [CQRS](/concepts/cqrs): using one model to change data and a different one to read it.
- [Messaging with RabbitMQ](/concepts/messaging): services talking through a message broker instead of calling each
  other directly.
- [The outbox](/concepts/outbox): never losing a message, even when the broker is down.
- [Duplicates and idempotency](/concepts/idempotency): handling the same message twice without doing the work twice.
- [Versions and conflicts](/concepts/concurrency): stopping two screens from overwriting each other.
- [Live updates](/concepts/real-time): pushing new orders to the barista's screen the moment they arrive.
- [Observability](/concepts/observability): following one order through every service with traces and logs.

## What NCafe is not

NCafe is sample code. Its author built it as a sandbox to practice these ideas, and it is written to be read.

- **There is no login.** Anyone who can open the pages can use every screen. Authentication is left out on purpose,
  because it would add a lot of code without teaching anything about the ideas above.
  [Security in a real system](/beyond/security) says what a real system would add.
- **Payment is fake.** A payment gateway is the outside service that charges a card. Cashier uses a built-in fake one
  instead. It approves every card except one test card that it declines on purpose. A second test card is approved,
  but its first refund fails. With a third, the first charge fails as if the gateway could not be reached. No real
  money moves.
- **It is not a model for a new system.** NCafe is split into services from the start because practicing
  microservices, and the problems they bring, is the point. For a real system, its author recommends starting with a
  modular monolith and splitting later, only where it pays.
  [Which to start with](/concepts/microservices#which-to-start-with) weighs the two.
- **Data can be thrown away.** NCafe does not upgrade old data. When the data format changes, you delete everything
  and start again. [Reset and rebuild data](/operations/reset) shows how.

## Where to go next

- [The big picture](/guide/big-picture) shows the programs NCafe is made of and how they connect.
- [Follow one order](/guide/order-flow) walks one coffee through the whole system.
- If you would rather try it first, go to [What to install](/run/prerequisites).
