# HTTP APIs

::: tip In short
The web UI talks to Admin, Cashier and Barista over HTTP, the same protocol your browser uses to load pages. Each
service exposes a handful of endpoints such as `POST /orders/place`. This page explains requests, responses and status
codes, shows how an endpoint hands its work to a handler, and lists which error becomes which status code.
:::

## Requests and responses

[HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview) is a conversation of one question and one answer. The
browser sends a **request**: a method such as `GET` or `POST`, a path such as `/orders`, and sometimes a body of
[JSON](https://developer.mozilla.org/docs/Glossary/JSON). The server sends back a
**response**: a status code such as `200` or `409`, and usually a JSON body.

At the café counter it goes like this. The cashier says "place Sam's order, version 3". The kitchen answers "accepted,
it is now version 4", or "no, someone changed that order since you looked". The status code is the short form of that
answer.

An **API** is the set of requests a program answers. An **endpoint** is one of them, one method on one path.

## NCafe's endpoints

Each service has its own API. The web UI never calls them directly. It calls the [gateway](/services/gateway), which
strips the first part of the path and forwards the request, so `/cashier/orders/place` reaches Cashier as
`/orders/place`.

Some typical endpoints:

| Service | Endpoint | What it does | Success answer |
|---|---|---|---|
| Admin | `GET /products` | Lists the menu | `200 OK` with the products |
| Admin | `POST /products` | Creates a product | `201 Created` |
| Admin | `PUT /products/{id}` | Edits a product | `200 OK` with the new `version` |
| Admin | `DELETE /products/{id}?version=3` | Deletes a product | `204 No Content` |
| Cashier | `POST /orders` | Starts a cart | `201 Created` with `id` and `version` |
| Cashier | `POST /orders/place` | Places the cart as an order | `202 Accepted` with `version` and `total` |
| Barista | `POST /orders/started` | Records that a barista started a drink | `202 Accepted` with `version` |

The full lists are in the reference: [Admin](/reference/admin), [Cashier](/reference/cashier) and
[Barista](/reference/barista).

Admin's product endpoints follow the [REST](https://en.wikipedia.org/wiki/REST) style closely. There is one path for the
thing, `/products`, and the HTTP method says what to do with it. Cashier and Barista mostly use one `POST` per action, such as
`/orders/place`, `/orders/pay` and `/orders/cancel`. Each of those is a command, an instruction to change something,
which fits how the code is built. See [CQRS](/concepts/cqrs).

## How an endpoint is written

NCafe uses ASP.NET Core [minimal APIs](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis). Each
endpoint is one line that maps a method and a path to a small function. Here is Cashier's place endpoint:

```csharp
app.MapPost("/orders/place", async (IMediator mediator, PlaceOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("PlaceOrder");
```

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Program.cs)

ASP.NET Core fills in the function's parameters for you. This is called binding:

- `PlaceOrder command` is a record, so ASP.NET Core reads it from the JSON body.
- `IMediator mediator` is a registered service, so it comes from
  [dependency injection](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection), which hands a
  function the objects it asks for.
- A `Guid id` that matches `{id}` in the path comes from the route, and a simple value like `long version` that is not
  in the path comes from the query string.

The function does almost nothing. It sends the command through [MediatR](https://github.com/jbogard/MediatR), which
finds the command's handler in the service's Domain project, and wraps the result in a status code. All the rules live
in the handler and the aggregate. [Clean Architecture](/concepts/clean-architecture) explains why.

```mermaid
sequenceDiagram
  participant UI as Web UI
  participant GW as Gateway
  participant API as Cashier API
  participant H as PlaceOrderHandler
  UI->>GW: POST /cashier/orders/place
  GW->>API: POST /orders/place
  API->>H: mediator.Send(PlaceOrder)
  H-->>API: PlacedOrder(version, total)
  API-->>UI: 202 Accepted
```

## Status codes NCafe uses

A [status code](https://developer.mozilla.org/docs/Web/HTTP/Status) is a three-digit number at the start of every
response. The first digit gives the family: 2 means it worked, 4 means the request was wrong, 5 means the server
failed.

| Code | Meaning | When NCafe sends it |
|---|---|---|
| `200 OK` | Here is what you asked for | Every `GET`, and Admin's product edit |
| `201 Created` | A new thing exists | Creating a product or a cart, completing a Barista order |
| `202 Accepted` | The change is stored | Most Cashier and Barista commands, often with the new `version` |
| `204 No Content` | Done, nothing to return | Deleting a product |
| `400 Bad Request` | The request itself is wrong | A missing `version`, unreadable JSON, a price of zero |
| `404 Not Found` | That thing does not exist | An unknown product or order |
| `409 Conflict` | The request clashes with the current state | A stale version, or a rule such as "cannot place an empty order" |
| `500 Internal Server Error` | The server failed | Any error NCafe has not mapped |

## Problem details: errors in a standard shape

When something goes wrong, every NCafe API answers with a
[problem details](https://www.rfc-editor.org/rfc/rfc9457) body. This is a small JSON format, defined by an internet
standard, so every error has the same fields wherever it comes from:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Product '0f8fad5b-d9cb-469f-a165-70867728950e' was changed by someone else."
}
```

`type` names the kind of problem, `title` is the short text for the status, and `detail` explains this case. ASP.NET
Core may add a few more fields. The web UI reads `detail` and shows it in its error message
([source](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/api.ts)).

### From exception to status code

Code in the Domain reports a broken rule by throwing an exception. One class in Infrastructure,
`ProblemDetailsExceptionHandler`, catches those exceptions on their way out and picks the status code. A Domain
exception picks its category by the class it derives from:

| Exception | Status | `type` | Example `detail` |
|---|---|---|---|
| A `NotFoundException`, such as `OrderNotFoundException` | `404` | default for 404 | `Order '…' was not found.` |
| A `ConflictException`, such as `CannotPlaceEmptyOrderException` | `409` | default for 409 | `Cannot place order '…' when item list is empty.` |
| `AggregateConflictException` | `409` | `/problems/version-conflict` | `Order '…' was changed by someone else.` |
| An `InvalidInputException`, such as `InvalidProductPriceException` | `400` | default for 400 | `The price '0' must be greater than zero.` |
| `BadHttpRequestException`, thrown by ASP.NET Core | Its own status, `400` in most cases | default | ASP.NET Core's message |
| Anything else, `ArgumentException` included | `500` | default for 500 | None |

Two `409` answers look alike but mean different things, so only one gets a custom `type`. `/problems/version-conflict`
means that what the screen showed is out of date. The screen reloads and never sends the write again. A plain `409`
means the current state forbids the action, and the screen shows the reason. [Versions and conflicts](/concepts/concurrency)
covers what each screen does.

The mapping in code is a short `switch`:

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

[Source](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs)

`null` means "not mine". ASP.NET Core then logs the exception and answers `500` with no `detail`, so internal error
messages never reach the browser.

::: details Deeper: how an API switches this on
Each API's `Program.cs` makes two calls:

```csharp
builder.Services.AddExceptionProblemDetails();
// ...
app.UseExceptionHandler();
```

`AddExceptionProblemDetails` registers ASP.NET Core's problem details service and the handler. `UseExceptionHandler`
puts the [exception handling middleware](https://learn.microsoft.com/aspnet/core/fundamentals/error-handling) into the
request pipeline.

A Domain class cannot derive from `DomainException` directly, because its constructor is `private protected`. It has to
pick `NotFoundException`, `ConflictException` or `InvalidInputException`, so every rule the Domain enforces gets a
status code. For guards on request values, the Domain uses
[Ardalis.GuardClauses](https://github.com/ardalis/GuardClauses) with an `exceptionCreator`, for example
`Guard.Against.NullOrEmpty(createdBy, exceptionCreator: () => new InvalidOrderCreatorException())` in Cashier's `Order`.
A guard without `exceptionCreator` throws `ArgumentException`, which becomes a `500`.

The handler sets the status code even when the request's `Accept` header rules out a JSON body, so the client still
learns the right status.
:::

### Missing or broken request data

Commands that change an existing order or product must carry the `version` the screen saw. The command records mark it
required, for example `[property: JsonRequired] long Version` on `PlaceOrder`. A body without it fails to bind, and
ASP.NET Core throws `BadHttpRequestException`. Admin's delete takes `version` as a non-nullable query parameter, so a
delete without `?version=` fails the same way.

By default, minimal APIs throw on bad requests only in the Development environment. Elsewhere they answer `400`
quietly, with no body, and the exception handler never sees it. NCafe sets
[`RouteHandlerOptions.ThrowOnBadRequest`](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.routing.routehandleroptions.throwonbadrequest)
to `true` in `AddExceptionProblemDetails`. Binding failures then reach the handler in every environment and come back
as problem details, like every other error.

## Trying the APIs with Swagger

[Swagger UI](https://learn.microsoft.com/aspnet/core/tutorials/web-api-help-pages-using-swagger) is a web page that
lists an API's endpoints and lets you send requests from the browser. Each API turns it on with
`AddEndpointsApiExplorer`, `AddSwaggerGen`, `UseSwagger` and `UseSwaggerUI`, and only in the Development environment.

Swagger is served by each API at its own address, not through the gateway. Run standalone, the APIs listen on these
addresses:

- Admin: `http://localhost:5010/swagger`
- Cashier: `http://localhost:5020/swagger`
- Barista: `http://localhost:5030/swagger`

Under Docker Compose, the two Barista copies use ports `5030` and `5031`. Under Aspire, take each API's address from
the dashboard. [Ports and URLs](/reference/ports) lists them all.

<div class="deeper">

**Go deeper:** [CQRS](/concepts/cqrs) shows what a handler does once a command arrives, and
[Versions and conflicts](/concepts/concurrency) explains the `version` every write carries.

</div>

## Learn more

- MDN, [An overview of HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview)
- MDN, [HTTP response status codes](https://developer.mozilla.org/docs/Web/HTTP/Status)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
- Microsoft, [Handle errors in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/error-handling)
- RFC 9457, [Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
