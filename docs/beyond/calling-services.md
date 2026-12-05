# Calling another service directly

::: tip In short
NCafe's services never call each other, but a real system sometimes must, because someone is waiting for the answer.
A direct call ties your service to the health of the one you call. This page explains how one slow service can bring
down others, the usual defences (timeouts, retries with backoff and jitter, circuit breakers, bulkheads and fallbacks),
the .NET package that bundles them, and where NCafe stands.
:::

## When waiting is the right choice

In the café, the cashier writes an order on a cup and moves on. Nobody waits for the barista to say "got it". That is
how NCafe's services talk, through messages in [RabbitMQ](/concepts/messaging), as
[Talking without waiting](/concepts/microservices#talking-without-waiting) explains.

Taking a card payment is different. The customer stands at the till with their card. The cashier cannot hand over the
receipt until the card machine says yes or no, so the cashier waits. A call where the caller stops and waits for the
answer is called **synchronous**.

A synchronous call is the right choice when the caller cannot go on without the answer, and a person is waiting for it
now. Payment is the classic case. If nobody is waiting, a message is usually better, because the receiver can be down
for a while without anyone noticing. The price of waiting is that your service is now only as healthy as the one it
calls.

## How one slow service takes down others

Picture a busy morning. The card machine stops answering, but it does not say no either. It just hangs. The first
cashier waits, and the line behind grows. The second till sends its payment to the same machine and hangs too. Soon
every till is stuck, even for customers who wanted to pay in cash.

Software fails the same way. Each request that waits holds a connection, some memory and a thread, and a server has a
limited number of each. If a dependency hangs, requests pile up until the server runs out, and then it cannot answer
anything, even requests that never touch the broken dependency. Its own callers now wait on it, and the failure
spreads upstream, one service at a time. This is a **cascading failure**. Google's
[chapter on cascading failures](https://sre.google/sre-book/addressing-cascading-failures/) describes real ones.

A service that fails fast is far less dangerous than one that hangs. Most of the techniques below turn a hang into a
quick, clear failure.

## The usual defences

### Timeouts

A **timeout** is the longest a caller will wait for an answer before it gives up. Every call across a network needs
one, because without it a hung call waits forever.

Timeouts must also fit together. A request often passes through several layers: the browser calls the gateway, the
gateway calls the API, the API calls the payment provider. Each layer's timeout should be shorter than its caller's.
If the gateway gives up after 30 seconds but the API waits 60 seconds for the provider, the API keeps working on a
request nobody is waiting for. Worse, the payment may succeed after the cashier already saw an error. Some systems
pass a **deadline** along with the request, so each layer knows how much time is left.

### Retries with backoff and jitter

Many failures are **transient**: a dropped connection or a server that restarted a moment ago. Trying again a little
later often works. A **retry** does exactly that.

Two things make retries polite. [Exponential backoff](https://en.wikipedia.org/wiki/Exponential_backoff) doubles the
wait after each failure, so a struggling service gets more room each time. **Jitter** adds a random amount to each
wait. Without it, a thousand clients that failed at the same second all retry at the same second, again and again.
AWS's article on [timeouts, retries and backoff with jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/)
shows why this matters.

Only retry what can succeed later. A declined card is an answer, not a failure, and retrying it is pointless.

### Retry storms and retry budgets

Retries multiply. Suppose the browser, the gateway and the API each try a failing call 3 times in total. One click
becomes 3 × 3 × 3 = 27 calls to the provider, at the very moment it is struggling. This is a **retry storm**, and it
can keep a service down that would otherwise recover. Microsoft describes it as the
[Retry Storm antipattern](https://learn.microsoft.com/azure/architecture/antipatterns/retry-storm/).

The usual cures are to retry at one layer only, usually the one closest to the failing call, and to set a **retry
budget**: a cap on retries as a share of all requests, such as 10 percent. When the budget runs out, a call fails at
once instead of retrying.

### Idempotency keys make retries safe

Retrying a read is harmless. Retrying a charge is not, unless the provider can tell that the second request is the
same charge. An [idempotency key](/concepts/idempotency) does that: the caller sends the same key with every try, and
the provider answers a repeated key with its first answer. NCafe's payment already works this way. Each charge carries
the key `{orderId}-{attempt}`, as [Idempotency keys](/services/cashier/payment#idempotency-keys) shows.

### Circuit breakers

If a provider failed the last 20 calls, the 21st will almost certainly fail too. Waiting for its timeout only wastes
time. A [circuit breaker](https://martinfowler.com/bliki/CircuitBreaker.html), named after the electrical switch,
watches the failures and stops calling for a while.

```mermaid
stateDiagram-v2
  state "Closed, calls go through" as Closed
  state "Open, calls fail at once" as Open
  state "Half-open, one trial call" as HalfOpen
  [*] --> Closed
  Closed --> Open: too many failures
  Open --> HalfOpen: break time is over
  HalfOpen --> Closed: trial call works
  HalfOpen --> Open: trial call fails
```

While the breaker is open, callers get an error at once, the provider gets time to recover, and nothing piles up.

### Bulkheads

A ship is split into watertight compartments called bulkheads, so one hole does not sink the whole ship. The
[Bulkhead pattern](https://learn.microsoft.com/azure/architecture/patterns/bulkhead) does the same for a service. Each
dependency gets its own limited pool of connections or concurrent calls. If the payment provider hangs, it can use up
only the payment pool, and requests that never touch payment keep working. In the café, the card machine gets its own
till, so customers paying cash never queue behind it.

### Fallbacks

A **fallback** is what you do when the call fails anyway, such as showing a cached price. Payment has no honest
fallback answer, because you cannot pretend a card was approved. The fallback is a different path for the person: tell
the cashier that card payments are down, and let the customer pay later.

## The standard resilience handler in .NET

.NET bundles these defences in the
[`Microsoft.Extensions.Http.Resilience`](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) package,
built on [Polly](https://www.pollydocs.org/), a .NET library of resilience strategies. Its standard resilience handler
wraps every call an `HttpClient` makes in five strategies, from the outermost to the innermost:

| Order | Strategy | Default |
|---|---|---|
| 1 | Rate limiter, a cap on calls in flight | 1,000 at a time, none queued |
| 2 | Total timeout, for the call and all its retries | 30 seconds |
| 3 | Retry | 3 retries, exponential backoff with jitter, starting at 2 seconds |
| 4 | Circuit breaker | Opens for 5 seconds when 10% of at least 100 calls in 30 seconds fail |
| 5 | Attempt timeout, for each single try | 10 seconds |

The rate limiter acts as a simple bulkhead. The timeouts already nest: each attempt gets 10 seconds, all of them
together 30.

NCafe already has this handler. `AddServiceDefaults()` in
[`Extensions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs)
calls `AddStandardResilienceHandler()` for every `HttpClient` made through `IHttpClientFactory`. But NCafe's code makes
no such calls, so the handler never runs. [Observability](/concepts/observability) notes this too.

::: details Deeper: the standard handler retries a POST
By default the standard handler retries every HTTP method, `POST` included. It retries on HTTP 408, 429 and any 500 or
above, and on `HttpRequestException` and Polly's `TimeoutRejectedException`. A retried `POST` that creates something
can create it twice. Either send an idempotency key the server honours, or turn retries off for such calls with
`options.Retry.DisableForUnsafeHttpMethods()`, which skips `POST`, `PUT`, `PATCH`, `DELETE` and `CONNECT`.
:::

## Where NCafe stands

NCafe has two places where one program waits for another.

**The payment gateway.** Cashier's `PayForOrderHandler` awaits `gateway.Charge(...)` while the cashier waits at the
**Take payment** dialog. The gateway is
[`FakePaymentGateway`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Payments/FakePaymentGateway.cs),
which runs inside the Cashier API and answers at once, so no network is involved. The call has no timeout of its own.
The `/orders/pay` endpoint also calls `mediator.Send(command)` without the request's cancellation token, so nothing
cancels the call if the browser gives up. If the gateway throws, Cashier answers 500 and keeps the stored charge
request. Nothing retries in the background and nothing opens a circuit: the cashier tries again with **Take payment**,
and the idempotency key keeps that safe. The unreachable test card, which [Break it yourself](/run/break-it) uses,
shows this path. [The payment gateway cannot be reached](/operations/failures#the-payment-gateway-cannot-be-reached)
describes what the cashier sees, and **Pay later** in the dialog is the fallback.

**The gateway in front of the APIs.** The gateway forwards each browser request with YARP's own HTTP client, which the
standard handler does not wrap. NCafe sets no timeout on its routes, so only YARP's default
[activity timeout](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/timeouts) of 100 seconds applies.
That is why a request to a stopped Barista waits 100 seconds before it fails with 504, as
[Troubleshooting](/operations/troubleshooting#barista-requests-wait-100-seconds-then-fail-with-504) describes. The web
UI sets no timeout on its requests either. Apart from YARP's 100 seconds, no layer has a timeout at all, so none is
shorter than its caller's.

## What NCafe would add first

If NCafe took real card payments, the first steps would be these.

1. **A real adapter with a typed `HttpClient`.** The standard handler would wrap it at once. Its timeouts would be
   tuned so the whole charge, retries included, finishes well before NCafe's gateway gives up. Each request would carry
   the provider's idempotency key header, such as Stripe's `Idempotency-Key`, so the handler's retries cannot charge
   twice.
2. **Timeouts on the gateway's routes**, with the
   [request timeouts middleware](https://learn.microsoft.com/aspnet/core/performance/timeouts) and a `Timeout` on each
   route, shorter than the browser's patience and longer than the API's own deadline.
3. **A clear message when the breaker is open**, such as "Card payments are unavailable, take payment later", instead
   of a generic error, with **Pay later** as the way forward.
4. **Telemetry on the breaker and the timeouts**, as [What to watch in production](/beyond/monitoring) describes.

<div class="deeper">

**Go deeper:** [Payment](/services/cashier/payment) shows how Cashier stores each charge before it calls the gateway,
and [Load and backpressure](/beyond/load) covers what happens when one service sends more work than another can take.

</div>

## Learn more

- Martin Fowler, [CircuitBreaker](https://martinfowler.com/bliki/CircuitBreaker.html)
- Amazon Builders' Library, [Timeouts, retries, and backoff with jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/)
- Microsoft, [Build resilient HTTP apps](https://learn.microsoft.com/dotnet/core/resilience/http-resilience)
- Google SRE book, [Addressing Cascading Failures](https://sre.google/sre-book/addressing-cascading-failures/)
- Microsoft, [Retry Storm antipattern](https://learn.microsoft.com/azure/architecture/antipatterns/retry-storm/)
