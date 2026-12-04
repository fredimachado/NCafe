# Clean Architecture

::: tip In short
Each NCafe service is split into layers, and code may only depend inward, toward the business rules. The business
rules never mention KurrentDB, Redis or RabbitMQ. They talk to small interfaces, and a separate Infrastructure project
plugs the real tools in when the program starts. This page shows the layers, the rule that holds them together, and
the test that keeps that rule true.
:::

## The idea in café terms

A café's recipe card says "steam 200 ml of milk and pour it over two shots". It does not say which espresso machine to
use. When the café buys a new machine, the recipes stay the same. Only the person who installs the machine needs to
know its buttons.

Software can be built the same way. The business rules sit in the middle, like the recipes. The tools sit at the edge,
like the machines: the database, the message broker, the web framework. The middle never names a tool, so you can
swap a tool without touching the rules. Robert C. Martin calls this
[Clean Architecture](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html).

## The layers in NCafe

![Clean Architecture rings: Web API outside, Application Domain in the middle, Core at the center, Infrastructure on the outer ring pointing at Core](/images/architecture.png)

The picture shows the rings. Each arrow points from a layer to a layer it depends on, and every arrow points inward.
The workers sit in the outer ring next to the Web APIs.

| Layer | Projects | What it holds | It references |
|---|---|---|---|
| Core | `src/Common/NCafe.Core` | Base types and interfaces every service shares: `AggregateRoot`, `Event`, `IRepository`, `IReadModelRepository<T>`, `IProjectionService<T>`, `IBusMessage` and the exception categories | No NCafe project |
| Domain | `NCafe.Admin.Domain`, `NCafe.Cashier.Domain`, `NCafe.Barista.Domain` | Aggregates, events, commands, queries and their handlers, read models, messages and the outbox mapper | Core |
| Infrastructure | `src/Common/NCafe.Infrastructure` | The real code for KurrentDB, Redis, RabbitMQ, MediatR and HTTP errors | Core |
| Api and Worker | `NCafe.<Service>.Api`, `NCafe.<Service>.Worker` | `Program.cs`, which registers everything and maps the endpoints or starts the background work | Domain, Infrastructure, ServiceDefaults |
| Shared | `src/Common/NCafe.Shared` | The live-update types `Order`, `CompletedOrder` and `CanceledOrder` | No NCafe project |

Only `NCafe.Barista.Api` references Shared, because only Barista pushes live updates.

```mermaid
flowchart LR
  Api["Api and Worker"] --> Domain
  Api --> Infra["Infrastructure"]
  Domain --> Core
  Infra --> Core
```

The Domain projects also hold the use cases: the commands, the queries and their handlers. Clean Architecture calls
that part the application layer. NCafe keeps both in one project per service, so the folder says `Domain` but the
project holds the application layer too.

## The dependency rule

The one rule is that source code only depends inward. A Domain project lists exactly one NCafe project in its
`.csproj` file, Core
([source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/NCafe.Cashier.Domain.csproj)).
It has no reference to Infrastructure, so a handler cannot use the KurrentDB client even by accident. The compiler
refuses to build code that names a type it cannot see.

The middle stays small and easy to test. The tests for Cashier's rules build an `Order` in memory and call its methods,
with no database running.

## Dependency inversion: how the middle uses a database it cannot see

A Domain handler still has to load and save aggregates. It asks for an interface that Core defines. Here is Admin's
handler for editing a product:

```csharp
internal sealed class ChangeProductHandler(IRepository repository) : IRequestHandler<ChangeProduct, ProductVersion>
{
    private readonly IRepository _repository = repository;

    public async Task<ProductVersion> Handle(ChangeProduct command, CancellationToken cancellationToken)
    {
        var product = await _repository.GetById<Product>(command.Id, command.Version) ?? throw new ProductNotFound(command.Id);

        product.Change(command.Name, command.Description, command.Price);

        return new ProductVersion(await _repository.Save(product));
    }
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Commands/ChangeProduct.cs)

`IRepository` says what the handler needs: get an aggregate, save an aggregate. It says nothing about KurrentDB.
Infrastructure has the class that does the work, `EventStoreRepository`, and a registration method that wires it up:

```csharp
public static IHostApplicationBuilder AddEventStore(this IHostApplicationBuilder builder, string connectionName)
{
    builder.AddKurrentDBClient(connectionName);
    builder.Services.AddTransient<IRepository, EventStoreRepository>();

    return builder;
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/DependencyRegistration.cs)

Each API's `Program.cs` calls `builder.AddEventStore("eventstore")`. From then on, when a handler asks for an
`IRepository`, the [dependency injection](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection)
container hands it an `EventStoreRepository`. Dependency injection means a class receives the objects it needs from
outside instead of creating them.

This is the [dependency inversion principle](https://en.wikipedia.org/wiki/Dependency_inversion_principle). The
business code owns the interface, and the tool code implements it. The arrow in the code points from the tool to the
rules, never the other way.

| Interface in Core | Implementation | Registered by |
|---|---|---|
| `IRepository` | `EventStoreRepository` (Infrastructure) | `AddEventStore` |
| `IReadModelRepository<T>` | `RedisReadModelRepository<T>` (Infrastructure) | `AddRedisReadModels` |
| `IReadModelWriter<T>` | `RedisReadModelWriter<T>` (Infrastructure) | `AddReadModelWriter<T>` |
| `IProjectionService<T>` | `EventStoreProjectionService<T>` (Infrastructure) | `AddEventStoreProjectionService<T>` |
| `IMessageSubscriber` | `RabbitMqMessageSubscriber` (Infrastructure) | `AddRabbitMqConsumerService` |
| `IOutboxMessageMapper` | `AdminOutboxMapper`, `CashierOutboxMapper`, `BaristaOutboxMapper` (each Domain) | `AddEventStoreOutboxRelay<TMapper>` |

The last row runs the other way round. The Domain implements a Core interface, and Infrastructure calls it. The
[outbox relay](/concepts/outbox) in Infrastructure knows how to read events and publish messages, but only the Domain
knows which events are public. So the Domain supplies that one decision through the interface.

## Why Infrastructure types are internal

Every type in `NCafe.Infrastructure` is
[`internal`](https://learn.microsoft.com/dotnet/csharp/language-reference/keywords/internal), except the static class
`DependencyRegistration`. An internal type is visible only inside its own project. So no `Program.cs` and no handler
can write `new EventStoreRepository(...)` or depend on `RabbitMqPublisher`. The only way in is through the registration
methods, and the only things the rest of the code sees are the Core interfaces.

A test keeps this true. It uses [ArchUnitNET](https://archunitnet.readthedocs.io/), a library that checks rules about
how code is structured:

```csharp
IArchRule typesShouldBeInternal = Types().That().Are(CommonInfrastructure)
    .And().AreNot(DependencyRegistrationClass).Should().BeInternal()
    .Because("Other layers should not depend on implementation details, only interfaces.");
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Common.Tests/Architecture/InfrastructureTests.cs)

If someone adds a public class to Infrastructure, this test fails in the pull request checks. It checks nested types
too, so a class declared inside another class must also be internal. It is the only architecture rule in the
repository. The project references already stop the Domain from reaching Infrastructure at compile time.

::: details Deeper: how tests and Core still reach internal types
Internal types are invisible to other projects unless a project names a
[friend assembly](https://learn.microsoft.com/dotnet/standard/assembly/friend) with `InternalsVisibleTo`.

- `NCafe.Infrastructure.csproj` names its own test project and the six API and worker test projects, so those tests can
  build an `EventStoreProjectionService` or a `RabbitMqPublisher` directly.
- `NCafe.Core.csproj` names `NCafe.Infrastructure`. That lets the repository call the internal
  `AggregateRoot.ApplyEvent` and `ClearPendingEvents`, and set an event's internal version. A Domain project cannot
  call them.
- `DomainException` in Core has a `private protected` constructor. Only Core and its friend Infrastructure can derive
  from it directly. A Domain exception must derive from one of the three categories, `NotFoundException`,
  `ConflictException` or `InvalidInputException`, which is how the API knows which HTTP status to return. See
  [HTTP APIs](/concepts/http-apis).
:::

## MediatR: how an endpoint reaches a handler

An endpoint in an API does not call a handler directly. It builds a request object and sends it through
[MediatR](https://github.com/jbogard/MediatR), a small library that finds the one handler registered for that request
type. This is the [mediator pattern](https://en.wikipedia.org/wiki/Mediator_pattern). The sender and the handler only
know the message between them.

```csharp
app.MapPut("/products/{id}", async (IMediator mediator, Guid id, ProductChanges changes) =>
    Results.Ok(await mediator.Send(new ChangeProduct(id, changes.Name, changes.Description, changes.Price, changes.Version))))
.WithName("ChangeProduct");
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api/Program.cs)

`ChangeProduct` is a public record that implements `IRequest<ProductVersion>`. Its handler is `internal sealed` in the
Domain project. The API never names the handler, so the handler can stay hidden inside its layer.

Each API registers MediatR with NCafe's own extension, for example `builder.Services.AddMediatR<CreateProduct>()`. It
scans the project that contains `CreateProduct`, which is the Domain, for handlers. It also adds one pipeline
behavior.

### The logging behavior

A pipeline behavior is code that wraps every request, the way middleware wraps every HTTP call. NCafe adds
`RequestHandlerLoggingBehavior`, which writes one log line before the handler runs and one after:

```csharp
public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
{
    var requestName = request.GetType().Name;

    _logger.LogInformation("Started processing {RequestName} request.", requestName);
    var response = await next();
    _logger.LogInformation("Finished processing {RequestName} command.", requestName);

    return response;
}
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Behaviors/RequestHandlerLoggingBehavior.cs)

So every command and query shows up in the logs as a pair, such as "Started processing ChangeProduct request." and
"Finished processing ChangeProduct command.". The second line says "command" even for a query. If the handler throws,
the exception passes straight through and the "Finished" line is never written, so a missing second line points at a
failed request.

```mermaid
sequenceDiagram
  participant E as Endpoint
  participant M as MediatR
  participant L as Logging behaviour
  participant H as Handler
  participant R as IRepository
  E->>M: Send(ChangeProduct)
  M->>L: Handle
  L->>H: next()
  H->>R: GetById, then Save
  H-->>L: new version
  L-->>E: new version
```

<div class="deeper">

**Go deeper:** [HTTP APIs](/concepts/http-apis) follows a request from the browser to a handler and back, and the
[project map](/reference/project-map) lists every project.

</div>

## Learn more

- Robert C. Martin, [The Clean Architecture](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html)
- Microsoft, [Common web application architectures](https://learn.microsoft.com/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures)
- [MediatR on GitHub](https://github.com/jbogard/MediatR)
- [ArchUnitNET documentation](https://archunitnet.readthedocs.io/)
