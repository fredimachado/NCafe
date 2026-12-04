# APIs HTTP

::: tip Em resumo
A web UI conversa com Admin, Cashier e Barista por HTTP, o mesmo protocolo que o seu navegador usa para carregar
páginas. Cada serviço expõe alguns endpoints, como `POST /orders/place`. Esta página explica requisições, respostas e
códigos de status, mostra como um endpoint passa o trabalho para um handler e lista qual erro vira qual código de
status.
:::

## Requisições e respostas {#requests-and-responses}

[HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview) é uma conversa de uma pergunta e uma resposta. O
navegador envia uma **requisição**: um método, como `GET` ou `POST`, um caminho, como `/orders`, e às vezes um corpo
em [JSON](https://developer.mozilla.org/docs/Glossary/JSON). O servidor devolve uma **resposta**: um código de status,
como `200` ou `409`, e normalmente um corpo em JSON.

No balcão do café é assim. O caixa diz "faça o pedido de Sam, versão 3". A cozinha responde "aceito, agora está na
versão 4", ou "não, alguém mudou esse pedido depois que você olhou". O código de status é a forma curta dessa
resposta.

Uma **API** é o conjunto de requisições que um programa responde. Um **endpoint** é uma delas, um método num caminho.

## Os endpoints do NCafe {#ncafe-s-endpoints}

Cada serviço tem a própria API. A web UI nunca chama essas APIs diretamente. Ela chama o
[gateway](/pt-BR/services/gateway), que tira a primeira parte do caminho e repassa a requisição, então
`/cashier/orders/place` chega ao Cashier como `/orders/place`.

Alguns endpoints típicos:

| Serviço | Endpoint | O que faz | Resposta de sucesso |
|---|---|---|---|
| Admin | `GET /products` | Lista o cardápio | `200 OK` com os produtos |
| Admin | `POST /products` | Cria um produto | `201 Created` |
| Admin | `PUT /products/{id}` | Edita um produto | `200 OK` com a nova `version` |
| Admin | `DELETE /products/{id}?version=3` | Apaga um produto | `204 No Content` |
| Cashier | `POST /orders` | Abre um carrinho | `201 Created` com `id` e `version` |
| Cashier | `POST /orders/place` | Transforma o carrinho em pedido | `202 Accepted` com `version` e `total` |
| Barista | `POST /orders/started` | Registra que um barista começou uma bebida | `202 Accepted` com `version` |

As listas completas estão na referência: [Admin](/pt-BR/reference/admin), [Cashier](/pt-BR/reference/cashier) e
[Barista](/pt-BR/reference/barista).

Os endpoints de produto do Admin seguem de perto o estilo [REST](https://en.wikipedia.org/wiki/REST). Há um caminho
para a coisa, `/products`, e o método HTTP diz o que fazer com ela. Cashier e Barista usam, na maioria, um `POST` por
ação, como `/orders/place`, `/orders/pay` e `/orders/cancel`. Cada um deles é um comando, uma instrução para mudar
algo, o que combina com a forma como o código é construído. Veja [CQRS](/pt-BR/concepts/cqrs).

## Como um endpoint é escrito {#how-an-endpoint-is-written}

O NCafe usa as [minimal APIs](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis) do ASP.NET Core. Cada
endpoint é uma linha que liga um método e um caminho a uma função pequena. Este é o endpoint de fazer pedido do
Cashier:

```csharp
app.MapPost("/orders/place", async (IMediator mediator, PlaceOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("PlaceOrder");
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Program.cs)

O ASP.NET Core preenche os parâmetros da função para você. Isso se chama binding:

- `PlaceOrder command` é um record, então o ASP.NET Core o lê do corpo JSON.
- `IMediator mediator` é um serviço registrado, então ele vem da
  [injeção de dependência](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection), que entrega a uma
  função os objetos que ela pede.
- Um `Guid id` que corresponde a `{id}` no caminho vem da rota, e um valor simples como `long version` que não está no
  caminho vem da query string.

A função quase não faz nada. Ela envia o comando pelo [MediatR](https://github.com/jbogard/MediatR), que encontra o
handler do comando no projeto Domain do serviço, e embrulha o resultado num código de status. Todas as regras ficam no
handler e no agregado. [Clean Architecture](/pt-BR/concepts/clean-architecture) explica por quê.

```mermaid
sequenceDiagram
  participant UI as Web UI
  participant GW as Gateway
  participant API as API do Cashier
  participant H as PlaceOrderHandler
  UI->>GW: POST /cashier/orders/place
  GW->>API: POST /orders/place
  API->>H: mediator.Send(PlaceOrder)
  H-->>API: PlacedOrder(version, total)
  API-->>UI: 202 Accepted
```

## Códigos de status que o NCafe usa {#status-codes-ncafe-uses}

Um [código de status](https://developer.mozilla.org/docs/Web/HTTP/Status) é um número de três dígitos no começo de
toda resposta. O primeiro dígito dá a família: 2 quer dizer que funcionou, 4 quer dizer que a requisição estava
errada, 5 quer dizer que o servidor falhou.

| Código | Significado | Quando o NCafe envia |
|---|---|---|
| `200 OK` | Aqui está o que você pediu | Todo `GET`, e a edição de produto do Admin |
| `201 Created` | Uma coisa nova passou a existir | Criar um produto ou um carrinho, concluir um pedido do Barista |
| `202 Accepted` | A mudança está guardada | A maioria dos comandos do Cashier e do Barista, muitas vezes com a nova `version` |
| `204 No Content` | Feito, nada a devolver | Apagar um produto |
| `400 Bad Request` | A própria requisição está errada | Uma `version` faltando, um JSON ilegível, um preço zero |
| `404 Not Found` | Essa coisa não existe | Um produto ou pedido desconhecido |
| `409 Conflict` | A requisição bate de frente com o estado atual | Uma versão desatualizada, ou uma regra como "não dá para fazer um pedido vazio" |
| `500 Internal Server Error` | O servidor falhou | Qualquer erro que o NCafe não mapeou |

## Problem details: erros num formato padrão {#problem-details-errors-in-a-standard-shape}

Quando algo dá errado, toda API do NCafe responde com um corpo
[problem details](https://www.rfc-editor.org/rfc/rfc9457). É um formato JSON pequeno, definido por um padrão da
internet, então todo erro tem os mesmos campos, venha de onde vier:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Product '0f8fad5b-d9cb-469f-a165-70867728950e' was changed by someone else."
}
```

`type` dá nome ao tipo de problema, `title` é o texto curto do status e `detail` explica este caso. O ASP.NET Core
pode adicionar mais alguns campos. A web UI lê `detail` e o mostra na sua mensagem de erro
([código](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/api.ts)).

### De exceção a código de status {#from-exception-to-status-code}

O código no Domain avisa que uma regra foi quebrada lançando uma exceção. Uma classe no Infrastructure,
`ProblemDetailsExceptionHandler`, captura essas exceções na saída e escolhe o código de status. Uma exceção do Domain
escolhe a sua categoria pela classe da qual deriva:

| Exceção | Status | `type` | Exemplo de `detail` |
|---|---|---|---|
| Uma `NotFoundException`, como `OrderNotFoundException` | `404` | padrão para 404 | `Order '…' was not found.` |
| Uma `ConflictException`, como `CannotPlaceEmptyOrderException` | `409` | padrão para 409 | `Cannot place order '…' when item list is empty.` |
| `AggregateConflictException` | `409` | `/problems/version-conflict` | `Order '…' was changed by someone else.` |
| Uma `InvalidInputException`, como `InvalidProductPriceException` | `400` | padrão para 400 | `The price '0' must be greater than zero.` |
| `BadHttpRequestException`, lançada pelo ASP.NET Core | O próprio status, `400` na maioria dos casos | padrão | A mensagem do ASP.NET Core |
| Qualquer outra, inclusive `ArgumentException` | `500` | padrão para 500 | Nenhum |

Duas respostas `409` parecem iguais, mas querem dizer coisas diferentes, então só uma ganha um `type` próprio.
`/problems/version-conflict` quer dizer que o que a tela mostrava está desatualizado. A tela recarrega e nunca envia a
escrita de novo. Um `409` simples quer dizer que o estado atual proíbe a ação, e a tela mostra o motivo.
[Versões e conflitos](/pt-BR/concepts/concurrency) mostra o que cada tela faz.

O mapeamento no código é um `switch` curto:

```csharp
private static int? StatusCodeFor(Exception exception) => exception switch
{
    NotFoundException => StatusCodes.Status404NotFound,
    ConflictException or AggregateConflictException => StatusCodes.Status409Conflict,
    InvalidInputException => StatusCodes.Status400BadRequest,
    BadHttpRequestException badRequest => badRequest.StatusCode,
    _ => null,
};
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs)

`null` quer dizer "não é comigo". O ASP.NET Core então registra a exceção no log e responde `500` sem `detail`, então
mensagens de erro internas nunca chegam ao navegador.

::: details Para ir mais fundo: como uma API liga isso
O `Program.cs` de cada API faz duas chamadas:

```csharp
builder.Services.AddExceptionProblemDetails();
// ...
app.UseExceptionHandler();
```

`AddExceptionProblemDetails` registra o serviço de problem details do ASP.NET Core e o handler. `UseExceptionHandler`
coloca o [middleware de tratamento de exceções](https://learn.microsoft.com/aspnet/core/fundamentals/error-handling)
no pipeline de requisições.

Uma classe do Domain não pode derivar de `DomainException` diretamente, porque o construtor dela é
`private protected`. Ela precisa escolher `NotFoundException`, `ConflictException` ou `InvalidInputException`, então
toda regra que o Domain impõe ganha um código de status. Para validar valores da requisição, o Domain usa o
[Ardalis.GuardClauses](https://github.com/ardalis/GuardClauses) com um `exceptionCreator`, por exemplo
`Guard.Against.NullOrEmpty(createdBy, exceptionCreator: () => new InvalidOrderCreatorException())` no `Order` do
Cashier. Uma guarda sem `exceptionCreator` lança `ArgumentException`, que vira um `500`.

O handler define o código de status mesmo quando o cabeçalho `Accept` da requisição descarta um corpo JSON, então o
cliente ainda recebe o status certo.
:::

### Dados da requisição faltando ou quebrados {#missing-or-broken-request-data}

Comandos que mudam um pedido ou produto existente precisam levar a `version` que a tela viu. Os records de comando a
marcam como obrigatória, por exemplo `[property: JsonRequired] long Version` em `PlaceOrder`. Um corpo sem ela falha no
binding, e o ASP.NET Core lança `BadHttpRequestException`. O delete do Admin recebe `version` como um parâmetro de
query não anulável, então um delete sem `?version=` falha do mesmo jeito.

Por padrão, as minimal APIs só lançam exceção em requisições ruins no ambiente Development. Nos outros ambientes, elas
respondem `400` em silêncio, sem corpo, e o handler de exceções nem fica sabendo. O NCafe define
[`RouteHandlerOptions.ThrowOnBadRequest`](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.routing.routehandleroptions.throwonbadrequest)
como `true` em `AddExceptionProblemDetails`. Assim, falhas de binding chegam ao handler em qualquer ambiente e voltam
como problem details, como qualquer outro erro.

## Testando as APIs com o Swagger {#trying-the-apis-with-swagger}

O [Swagger UI](https://learn.microsoft.com/aspnet/core/tutorials/web-api-help-pages-using-swagger) é uma página web que
lista os endpoints de uma API e deixa você enviar requisições pelo navegador. Cada API o liga com
`AddEndpointsApiExplorer`, `AddSwaggerGen`, `UseSwagger` e `UseSwaggerUI`, e só no ambiente Development.

Cada API serve o Swagger no próprio endereço, não pelo gateway. Rodando de forma avulsa, as APIs escutam nestes
endereços:

- Admin: `http://localhost:5010/swagger`
- Cashier: `http://localhost:5020/swagger`
- Barista: `http://localhost:5030/swagger`

No Docker Compose, as duas cópias do Barista usam as portas `5030` e `5031`. No Aspire, pegue o endereço de cada API
no painel. [Portas e URLs](/pt-BR/reference/ports) lista todos.

<div class="deeper">

**Para ir mais fundo:** [CQRS](/pt-BR/concepts/cqrs) mostra o que um handler faz quando um comando chega, e
[Versões e conflitos](/pt-BR/concepts/concurrency) explica a `version` que toda escrita leva.

</div>

## Para saber mais {#learn-more}

- MDN, [An overview of HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview)
- MDN, [HTTP response status codes](https://developer.mozilla.org/docs/Web/HTTP/Status)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
- Microsoft, [Handle errors in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/error-handling)
- RFC 9457, [Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
