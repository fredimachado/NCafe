# Clean Architecture

::: tip Em resumo
Cada serviço do NCafe é dividido em camadas, e o código só pode depender para dentro, em direção às regras de
negócio. As regras de negócio nunca mencionam KurrentDB, Redis ou RabbitMQ. Elas conversam com interfaces pequenas, e
um projeto separado, o Infrastructure, encaixa as ferramentas reais quando o programa inicia. Esta página mostra as
camadas, a regra que as mantém unidas e o teste que garante essa regra.
:::

## A ideia em termos de café {#the-idea-in-cafe-terms}

A ficha de receita de um café diz "vaporize 200 ml de leite e despeje sobre duas doses". Ela não diz qual máquina de
espresso usar. Quando o café compra uma máquina nova, as receitas continuam as mesmas. Só quem instala a máquina
precisa conhecer os botões dela.

Software pode ser construído do mesmo jeito. As regras de negócio ficam no meio, como as receitas. As ferramentas
ficam na borda, como as máquinas: o banco de dados, o message broker, o framework web. O meio nunca cita uma
ferramenta, então você pode trocar uma ferramenta sem mexer nas regras. Robert C. Martin chama isso de
[Clean Architecture](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html).

## As camadas no NCafe {#the-layers-in-ncafe}

![Anéis da Clean Architecture: Web API por fora, Application Domain no meio, Core no centro, Infrastructure no anel externo apontando para o Core](/images/architecture.png)

A figura mostra os anéis. Cada seta aponta de uma camada para uma camada da qual ela depende, e todas as setas apontam
para dentro. Os workers ficam no anel externo, ao lado das Web APIs.

| Camada | Projetos | O que contém | Referencia |
|---|---|---|---|
| Core | `src/Common/NCafe.Core` | Tipos base e interfaces que todo serviço compartilha: `AggregateRoot`, `Event`, `IRepository`, `IReadModelRepository<T>`, `IProjectionService<T>`, `IBusMessage` e as categorias de exceção | Nenhum projeto do NCafe |
| Domain | `NCafe.Admin.Domain`, `NCafe.Cashier.Domain`, `NCafe.Barista.Domain` | Agregados, eventos, comandos, consultas e seus handlers, modelos de leitura, mensagens e o mapper de outbox | Core |
| Infrastructure | `src/Common/NCafe.Infrastructure` | O código real para KurrentDB, Redis, RabbitMQ, MediatR e erros HTTP | Core |
| Api e Worker | `NCafe.<Service>.Api`, `NCafe.<Service>.Worker` | `Program.cs`, que registra tudo e mapeia os endpoints ou inicia o trabalho em segundo plano | Domain, Infrastructure, ServiceDefaults |
| Shared | `src/Common/NCafe.Shared` | Os tipos de atualização ao vivo `Order`, `CompletedOrder` e `CanceledOrder` | Nenhum projeto do NCafe |

Só o `NCafe.Barista.Api` referencia o Shared, porque só o Barista envia atualizações ao vivo.

```mermaid
flowchart LR
  Api["Api e Worker"] --> Domain
  Api --> Infra["Infrastructure"]
  Domain --> Core
  Infra --> Core
```

Os projetos Domain também contêm os casos de uso: os comandos, as consultas e os handlers deles. A Clean Architecture
chama essa parte de camada de aplicação. O NCafe mantém as duas num só projeto por serviço, então a pasta diz `Domain`,
mas o projeto também contém a camada de aplicação.

## A regra de dependência {#the-dependency-rule}

A única regra é que o código-fonte só depende para dentro. Um projeto Domain lista exatamente um projeto do NCafe no
seu arquivo `.csproj`, o Core
([código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/NCafe.Cashier.Domain.csproj)).
Ele não tem referência ao Infrastructure, então um handler não consegue usar o cliente do KurrentDB nem por acidente.
O compilador se recusa a compilar código que cita um tipo que ele não enxerga.

O meio continua pequeno e fácil de testar. Os testes das regras do Cashier montam um `Order` em memória e chamam os
métodos dele, sem nenhum banco de dados rodando.

## Inversão de dependência: como o meio usa um banco de dados que ele não enxerga {#dependency-inversion-how-the-middle-uses-a-database-it-cannot-see}

Um handler do Domain ainda precisa carregar e salvar agregados. Ele pede uma interface que o Core define. Este é o
handler do Admin para editar um produto:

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

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Commands/ChangeProduct.cs)

`IRepository` diz do que o handler precisa: buscar um agregado, salvar um agregado. Não diz nada sobre o KurrentDB. O
Infrastructure tem a classe que faz o trabalho, `EventStoreRepository`, e um método de registro que liga tudo:

```csharp
public static IHostApplicationBuilder AddEventStore(this IHostApplicationBuilder builder, string connectionName)
{
    builder.AddKurrentDBClient(connectionName);
    builder.Services.AddTransient<IRepository, EventStoreRepository>();

    return builder;
}
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/DependencyRegistration.cs)

O `Program.cs` de cada API chama `builder.AddEventStore("eventstore")`. A partir daí, quando um handler pede um
`IRepository`, o contêiner de
[injeção de dependência](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection) entrega um
`EventStoreRepository`. Injeção de dependência quer dizer que uma classe recebe de fora os objetos de que precisa, em
vez de criá-los.

Esse é o [princípio da inversão de dependência](https://en.wikipedia.org/wiki/Dependency_inversion_principle). O
código de negócio é dono da interface, e o código da ferramenta a implementa. A seta no código aponta da ferramenta
para as regras, nunca ao contrário.

| Interface no Core | Implementação | Registrada por |
|---|---|---|
| `IRepository` | `EventStoreRepository` (Infrastructure) | `AddEventStore` |
| `IReadModelRepository<T>` | `RedisReadModelRepository<T>` (Infrastructure) | `AddRedisReadModels` |
| `IReadModelWriter<T>` | `RedisReadModelWriter<T>` (Infrastructure) | `AddReadModelWriter<T>` |
| `IProjectionService<T>` | `EventStoreProjectionService<T>` (Infrastructure) | `AddEventStoreProjectionService<T>` |
| `IMessageSubscriber` | `RabbitMqMessageSubscriber` (Infrastructure) | `AddRabbitMqConsumerService` |
| `IOutboxMessageMapper` | `AdminOutboxMapper`, `CashierOutboxMapper`, `BaristaOutboxMapper` (cada Domain) | `AddEventStoreOutboxRelay<TMapper>` |

A última linha funciona ao contrário. O Domain implementa uma interface do Core, e o Infrastructure a chama. O
[relay do outbox](/pt-BR/concepts/outbox), no Infrastructure, sabe ler eventos e publicar mensagens, mas só o Domain
sabe quais eventos são públicos. Então o Domain fornece essa única decisão pela interface.

## Por que os tipos do Infrastructure são internos {#why-infrastructure-types-are-internal}

Todo tipo em `NCafe.Infrastructure` é
[`internal`](https://learn.microsoft.com/dotnet/csharp/language-reference/keywords/internal), menos a classe estática
`DependencyRegistration`. Um tipo internal só é visível dentro do próprio projeto. Então nenhum `Program.cs` e nenhum
handler consegue escrever `new EventStoreRepository(...)` ou depender de `RabbitMqPublisher`. A única porta de entrada
são os métodos de registro, e a única coisa que o resto do código enxerga são as interfaces do Core.

Um teste garante isso. Ele usa o [ArchUnitNET](https://archunitnet.readthedocs.io/), uma biblioteca que verifica regras
sobre a estrutura do código:

```csharp
IArchRule typesShouldBeInternal = Types().That().Are(CommonInfrastructure)
    .And().AreNot(DependencyRegistrationClass).Should().BeInternal()
    .Because("Other layers should not depend on implementation details, only interfaces.");
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Common.Tests/Architecture/InfrastructureTests.cs)

Se alguém adicionar uma classe pública ao Infrastructure, esse teste falha nas verificações (checks) do pull request.
Ele verifica tipos aninhados também, então uma classe declarada dentro de outra classe também precisa ser internal. É
a única regra de arquitetura do repositório. As referências entre projetos já impedem o Domain de chegar ao
Infrastructure em tempo de compilação.

::: details Para ir mais fundo: como os testes e o Core ainda alcançam tipos internos
Tipos internos são invisíveis para outros projetos, a menos que um projeto declare um
[friend assembly](https://learn.microsoft.com/dotnet/standard/assembly/friend) com `InternalsVisibleTo`.

- O `NCafe.Infrastructure.csproj` declara o próprio projeto de testes e os seis projetos de testes das APIs e dos
  workers, para que esses testes possam montar um `EventStoreProjectionService` ou um `RabbitMqPublisher` diretamente.
- O `NCafe.Core.csproj` declara o `NCafe.Infrastructure`. Isso deixa o repositório chamar os métodos internos
  `AggregateRoot.ApplyEvent` e `ClearPendingEvents`, e definir a versão interna de um evento. Um projeto Domain não
  consegue chamá-los.
- `DomainException`, no Core, tem um construtor `private protected`. Só o Core e seu friend Infrastructure podem
  derivar dela diretamente. Uma exceção do Domain precisa derivar de uma das três categorias, `NotFoundException`,
  `ConflictException` ou `InvalidInputException`, e é assim que a API sabe qual status HTTP devolver. Veja
  [APIs HTTP](/pt-BR/concepts/http-apis).
:::

## MediatR: como um endpoint chega a um handler {#mediatr-how-an-endpoint-reaches-a-handler}

Um endpoint numa API não chama um handler diretamente. Ele monta um objeto de requisição e o envia pelo
[MediatR](https://github.com/jbogard/MediatR), uma biblioteca pequena que encontra o único handler registrado para
aquele tipo de requisição. Esse é o [padrão mediator](https://en.wikipedia.org/wiki/Mediator_pattern). Quem envia e o
handler só conhecem a mensagem entre eles.

```csharp
app.MapPut("/products/{id}", async (IMediator mediator, Guid id, ProductChanges changes) =>
    Results.Ok(await mediator.Send(new ChangeProduct(id, changes.Name, changes.Description, changes.Price, changes.Version))))
.WithName("ChangeProduct");
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api/Program.cs)

`ChangeProduct` é um record público que implementa `IRequest<ProductVersion>`. O handler dele é `internal sealed` no
projeto Domain. A API nunca cita o handler, então o handler pode ficar escondido dentro da sua camada.

Cada API registra o MediatR com a extensão do próprio NCafe, por exemplo `builder.Services.AddMediatR<CreateProduct>()`.
Ela procura handlers no projeto que contém `CreateProduct`, que é o Domain. Ela também adiciona um pipeline behavior.

### O behavior de logging {#the-logging-behavior}

Um pipeline behavior é um código que envolve toda requisição, do jeito que um middleware envolve toda chamada HTTP. O
NCafe adiciona o `RequestHandlerLoggingBehavior`, que escreve uma linha de log antes de o handler rodar e outra depois:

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

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Behaviors/RequestHandlerLoggingBehavior.cs)

Assim, todo comando e toda consulta aparece nos logs como um par, por exemplo "Started processing ChangeProduct
request." e "Finished processing ChangeProduct command.". A segunda linha diz "command" mesmo para uma consulta. Se o
handler lançar uma exceção, ela passa direto e a linha "Finished" nunca é escrita, então a falta da segunda linha
aponta para uma requisição que falhou.

```mermaid
sequenceDiagram
  participant E as Endpoint
  participant M as MediatR
  participant L as Behavior de logging
  participant H as Handler
  participant R as IRepository
  E->>M: Send(ChangeProduct)
  M->>L: Handle
  L->>H: next()
  H->>R: GetById, depois Save
  H-->>L: nova versão
  L-->>E: nova versão
```

<div class="deeper">

**Para ir mais fundo:** [APIs HTTP](/pt-BR/concepts/http-apis) acompanha uma requisição do navegador até um handler e
de volta, e o [mapa de projetos](/pt-BR/reference/project-map) lista todos os projetos.

</div>

## Para saber mais {#learn-more}

- Robert C. Martin, [The Clean Architecture](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html)
- Microsoft, [Common web application architectures](https://learn.microsoft.com/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures)
- [MediatR no GitHub](https://github.com/jbogard/MediatR)
- [Documentação do ArchUnitNET](https://archunitnet.readthedocs.io/)
