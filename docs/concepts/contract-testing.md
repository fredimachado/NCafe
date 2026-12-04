# Contract testing

::: tip In short
When one NCafe service sends a message to another, each service declares its own copy of the message type, and the
compiler never compares the two. A contract test writes down what the receiver needs and proves that the sender
provides it. NCafe does this with Pact, in ordinary unit tests, with no RabbitMQ running.
:::

## Two copies of one message

Picture the counter in a café. The cashier writes each order on a paper ticket, and the barista reads the ticket to
make the drink. They agreed long ago that the customer's name goes at the top. If a new cashier starts writing the
name at the bottom, nobody notices at the counter. The barista finds out later, when a drink goes to the wrong person.

NCafe's services pass tickets too. When Admin creates a product, it publishes a `ProductCreatedMessage` on
[RabbitMQ](/concepts/messaging), and Cashier reads it to update its own copy of the menu. Each service declares the
message type in its own `Messages` folder:

```csharp
// Admin's copy: src/Admin/NCafe.Admin.Domain/Messages/ProductCreatedMessage.cs
public sealed record ProductCreatedMessage(Guid Id, string Name, string Description, decimal Price, long Version) : IBusMessage;

// Cashier's copy: src/Cashier/NCafe.Cashier.Domain/Messages/ProductCreatedMessage.cs
[Message("admin")]
public sealed record ProductCreatedMessage(
    Guid Id, string Name, string Description, decimal Price, [property: JsonRequired] long Version) : IBusMessage;
```

No shared library links the two. That is on purpose. Each [microservice](/concepts/microservices) owns its types and
can change them alone. The cost is that nothing checks that the copies still match.

Suppose someone renames `Price` to `UnitPrice` in Admin's record. Admin builds and its tests pass. Cashier builds and
its tests pass. At run time Cashier reads a message with no `Price`, gets 0, and rejects the product as invalid. Every
new product then goes to a [dead-letter queue](/operations/dead-letters) instead of the menu. You find out from a
customer, not from a test.

## Consumer-driven contracts

A **contract** is a written agreement about what a message looks like. Two roles take part:

- The **provider** sends the message. Admin is the provider of product messages.
- The **consumer** receives it. Cashier is the consumer of product messages.

In a [consumer-driven contract](https://martinfowler.com/articles/consumerDrivenContracts.html), the consumer writes
the contract from its own code. It lists only the fields it reads. The provider then runs a test that proves its real
code sends messages that satisfy the contract. The provider can change anything the contract does not mention, and a
change that breaks a consumer fails the provider's tests.

## Pact and message pacts

[Pact](https://docs.pact.io/) is an open-source tool for consumer-driven contracts. A Pact contract is a JSON file
called a **pact**. Each entry in it is an **interaction**, one thing the consumer expects, with a description, an
example, and matching rules that say how strictly to compare.

Pact started with HTTP calls. A [message pact](https://docs.pact.io/getting_started/how_pact_works#non-http-testing-message-pact)
does the same for messages that travel through a broker, where nobody waits for an answer. NCafe uses
[PactNet](https://github.com/pact-foundation/pact-net) 5.0.1, the .NET version, and writes pacts in the Pact V4
format. Here is one interaction from `Cashier-Admin.json`, cut down to its parts:

```json
{
  "description": "a product deleted message",
  "contents": {
    "content": { "Id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Version": 2 }
  },
  "matchingRules": {
    "body": {
      "$": { "matchers": [{ "match": "type" }] },
      "$.Id": { "matchers": [{ "match": "regex", "regex": "^[0-9a-fA-F]{8}-...$" }] }
    }
  },
  "metadata": { "exchange": "admin", "routingKey": "product_deleted_message" }
}
```

`"match": "type"` means "same property names and same JSON types, any values". The `regex` rule, a
[regular expression](https://en.wikipedia.org/wiki/Regular_expression), says `Id` must look like a
[GUID](https://en.wikipedia.org/wiki/Universally_unique_identifier), the ID format NCafe uses for orders and products.

The `metadata` names the RabbitMQ [exchange](https://www.rabbitmq.com/tutorials/amqp-concepts) and routing key the
message must travel on. An exchange is where a service publishes its messages. The routing key is the label RabbitMQ
reads to decide which queues get a copy.

## NCafe's three pacts

The files live in [`contracts/pacts`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts) and are named
`{Consumer}-{Provider}.json`.

| Pact file | Consumer | Provider | Messages |
|---|---|---|---|
| `Barista-Cashier.json` | Barista | Cashier | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` |
| `Cashier-Admin.json` | Cashier | Admin | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` |
| `Cashier-Barista.json` | Cashier | Barista | `OrderPreparationStartedMessage`, `OrderPreparedMessage` |

Cashier and Barista talk in both directions, so each is the consumer of one pact and the provider of the other. The
tests sit in the `Contracts` folder of each API's test project:

| Pact file | Consumer test | Provider test |
|---|---|---|
| `Barista-Cashier.json` | [`Barista.Api.Tests/Contracts/CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api.Tests/Contracts/CashierContractTests.cs) | [`Cashier.Api.Tests/Contracts/BaristaContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/BaristaContractTests.cs) |
| `Cashier-Admin.json` | [`Cashier.Api.Tests/Contracts/AdminContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/AdminContractTests.cs) | [`Admin.Api.Tests/Contracts/CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api.Tests/Contracts/CashierContractTests.cs) |
| `Cashier-Barista.json` | [`Cashier.Api.Tests/Contracts/BaristaContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/BaristaContractTests.cs) | [`Barista.Api.Tests/Contracts/CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api.Tests/Contracts/CashierContractTests.cs) |

In each class, the consumer test is named `ExpectedMessages_AreHandled_AndMatchTheCommittedContract` and the provider
test starts with `PublishedMessages_Satisfy`.

## How one pact is checked

Here is the Cashier and Admin pair. The other two work the same way.

```mermaid
flowchart LR
  CT["Consumer test<br/>in Cashier.Api.Tests"] -- "generates" --> G["New pact"]
  G -- "must equal" --> P[("contracts/pacts/<br/>Cashier-Admin.json")]
  PT["Provider test<br/>in Admin.Api.Tests"] -- "captures a real publish" --> V["Pact verifier"]
  P -- "read by" --> V
```

### The consumer test

1. It builds an example from Cashier's own record, such as a `ProductCreatedMessage` for a Latte at 3.5.
2. It turns the example into expectations. Each property keeps its name and JSON type, each GUID must be in its
   hyphenated form, and each array needs at least one element. It adds the exchange and routing key that Cashier
   subscribes to.
3. PactNet hands back a message body built from those expectations. The test reads it with the same code the
   RabbitMQ consumer uses, then calls the real `ProductMessagesSubscriber`, with a fake [MediatR](https://github.com/LuckyPennySoftware/MediatR).
4. It checks that the subscriber sent the right command, for example `RecordProductInCatalog`.
5. It compares the new pact with the committed file. Any difference fails the test, with a message that says how to
   update the file.

### The provider test

1. It creates a real `Product` aggregate, changes it and deletes it, and takes the events the aggregate raised.
2. It turns each event into a message with the real `AdminOutboxMapper`, the same mapper the
   [outbox relay](/concepts/outbox) uses.
3. It publishes each message with the real `RabbitMqPublisher` on a fake RabbitMQ connection, and records the
   exchange, routing key, message properties and body that the publisher sent. The exchange name comes from the Admin
   worker's `appsettings.json`, as it does in production.
4. It checks the `MessageId` and `CorrelationId` the publisher set.
5. It gives the recorded messages to PactNet's verifier, which checks each one against the interaction with the same
   description in the committed pact.

So the provider side runs the domain code, the mapper, the JSON serializer and the publisher that run in production.
Only the network connection is fake.

<div class="deeper">

**Go deeper:** [`contracts/PactFiles.cs`](https://github.com/fredimachado/NCafe/blob/main/contracts/PactFiles.cs) holds
the shared helpers that build the expectations, compare with the committed file and capture a publish.

</div>

## What the contract checks, and what it does not

The contract checks:

- Every property in the consumer's record, by name and JSON type.
- That GUID properties hold hyphenated GUIDs, and that arrays have at least one element.
- The exchange and the routing key, exactly.
- That the consumer can read such a message and that its handler sends the right command.
- That the provider's real aggregate, mapper and publisher produce such a message.

The contract does not check:

- Exact values. The provider may send any price, any name and any GUID, as long as the types match.
- Extra properties. The provider may send fields the consumer does not read.
- Message properties. `MessageId` and `CorrelationId` sit outside the pact. The provider test checks them
  separately, and RabbitMQ.Client adds the `traceparent` tracing header.
- The broker. Queues, bindings, retries and dead letters are not part of the pact. The RabbitMQ tests in
  `NCafe.Infrastructure.Tests` cover them against a real RabbitMQ.
- What the command does next. The consumer test stops at the command it sends. The domain tests cover the rest.
- Which versions run together. A pact describes the code in one commit. NCafe has no Pact Broker, the server that
  records which versions are deployed, so nothing checks that an older Cashier and a newer Barista still match.

## Why no broker is needed

A message pact never needs RabbitMQ:

- The consumer test passes the message body straight to the handler.
- The provider test runs the real publisher against a fake connection, so nothing leaves the test process.
- PactNet's verifier asks the provider test for each message by its description, through a small HTTP server that
  PactNet runs inside the test.

NCafe also needs no Pact Broker. The pact files are committed next to the code, and both sides read them from the
repository.

::: details Deeper: the port PactNet picks, and the mutex
The small HTTP server needs a free port. PactNet 5.0.1 scans for a free port starting at 49152 and only then binds it.
When the Admin, Barista and Cashier test projects run in parallel, two of them could pick the same port, and one
failed to bind. `PactFiles.VerifyExclusively` fixes this with a named
[mutex](https://learn.microsoft.com/dotnet/standard/threading/mutexes), `Global\NCafe.PactMessageVerifier`, that the
three provider tests take in turn. A regression test, `PactMessageVerifierTests`, checks that the mutex is held while
PactNet picks its port.

PactNet 5.0.1 also needs `WithHttpEndpoint` before `WithMessages` to verify messages
([pact-net issue 530](https://github.com/pact-foundation/pact-net/issues/530)), so each provider test passes a dummy
`http://localhost` endpoint first.
:::

<div class="deeper">

**Go deeper:** [Change a message contract](/contributing/contracts) shows how to change a message safely, regenerate a
pact and add a new one.

</div>

## Learn more

- Ian Robinson, [Consumer-Driven Contracts: A Service Evolution Pattern](https://martinfowler.com/articles/consumerDrivenContracts.html)
- Pact, [How Pact works](https://docs.pact.io/getting_started/how_pact_works), including message pacts
- Pact, [Matching](https://docs.pact.io/getting_started/matching)
- [PactNet on GitHub](https://github.com/pact-foundation/pact-net)
