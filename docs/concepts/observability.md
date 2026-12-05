# Observability

::: tip In short
Observability means you can see what a running system is doing from the logs, metrics and traces it reports. NCafe's
services report all three through OpenTelemetry, and Aspire's dashboard shows them, on your machine and on the server
that [Berthy](/run/berthy) deploys to. NCafe also
carries one trace from the Cashier request, through KurrentDB and RabbitMQ, to Barista, so you can follow one order
across three programs.
:::

## Why you need it

In a single program, you can follow a bug with a debugger, one line at a time. NCafe is about a dozen programs, and
one order passes through several of them at different moments. If an order never reaches the Barista board, which
program dropped it? The [gateway](/services/gateway), the Cashier API, the [worker](/services/workers) that publishes
the message, [RabbitMQ](/concepts/messaging), or the Barista API?

[Observability](https://en.wikipedia.org/wiki/Observability_(software)) is the answer. Each program reports what it
does, in a standard shape, to one place where you can search it. Then you read the reports instead of guessing.

## Logs, metrics and traces

Programs report three kinds of data, often called **signals**. A café keeps the same three kinds of record.

| Signal | What it is | In the café | In NCafe |
|---|---|---|---|
| **Logs** | Lines that record one thing that happened, with a time | The manager's diary: "10:02, the milk delivery was late" | `Relayed OrderPlaced ... as OrderPlacedMessage.` from a worker |
| **Metrics** | Numbers measured over time | The till's count of drinks sold per hour | HTTP requests per second, memory used |
| **Traces** | The path of one piece of work through every program it touched | The order slip, stamped by each person who handled it | One order, from the Cashier request to Barista's consumer |

A **structured log** keeps its values as separate fields as well as text. The worker's log line above carries the event
type and event id as fields, so you can search for every line about one event.

A **trace** is made of **spans**. A span is one step, with a name, a start time, a duration and some tags. Spans
nest. For example, the Cashier request's span is the parent of the span that saves the order's event to KurrentDB,
NCafe's event database. Every span in a trace shares one
**trace id**, a random id written as 32 hexadecimal characters. That shared id is what lets a tool draw the whole path.

## OpenTelemetry

[OpenTelemetry](https://opentelemetry.io/docs/what-is-opentelemetry/) is an open standard for producing and sending
these signals. It defines what a span or a metric looks like, how a trace id travels between programs, and a protocol,
[OTLP](https://opentelemetry.io/docs/specs/otlp/), for sending the data to a tool that stores and shows it. Because it is
a standard, any OpenTelemetry tool can read NCafe's data.

.NET has spans built in. A span is an `Activity`, and code creates activities from a named `ActivitySource`. The
OpenTelemetry packages collect the activities from the sources you list and export them.
[Distributed tracing in .NET](https://learn.microsoft.com/dotnet/core/diagnostics/distributed-tracing) explains the
.NET side.

## What NCafe's service defaults add

Every API, every worker and the gateway call `builder.AddServiceDefaults()` at startup. The method lives in
[`NCafe.ServiceDefaults`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs),
a small shared project, so all services report the same way.

| Area | What it turns on |
|---|---|
| Logs | Sends .NET logs through OpenTelemetry, with the formatted message and the log [scopes](https://learn.microsoft.com/dotnet/core/extensions/logging#log-scopes) |
| Metrics | ASP.NET Core request metrics, HTTP client metrics and .NET runtime metrics |
| Traces | Spans for incoming ASP.NET Core requests and outgoing HTTP calls, plus NCafe's two own sources, described below |
| Export | Sends everything over OTLP, but only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set |
| Health checks | A `self` check, and the endpoints `/health` and `/alive` in the `Development` environment. Each program maps `/healthz` itself, in every environment. |
| Service discovery | Lets a service find another by name, which the [gateway](/services/gateway) uses |

[Aspire](/run/aspire), the tool that starts all of NCafe on your machine, sets `OTEL_EXPORTER_OTLP_ENDPOINT` for
every service it starts and points it at its dashboard. It also sets
`OTEL_SERVICE_NAME` and a `service.instance.id`, so the dashboard can tell the two Barista copies apart. The
[Berthy](/run/berthy) manifest sets the same variables and points them at a dashboard that runs on its own. Under Docker
Compose or `dotnet run` nothing sets the endpoint, so the services export nothing.

Aspire's client packages for RabbitMQ and KurrentDB add spans of their own, for example when the RabbitMQ client
publishes a message.

::: details Deeper: the parts of ServiceDefaults that NCafe does not use yet
`AddServiceDefaults()` also gives every `HttpClient` made through `IHttpClientFactory` the standard
[resilience handler](https://learn.microsoft.com/dotnet/core/resilience/http-resilience), with retries and timeouts,
and service discovery. NCafe's own code makes no such HTTP calls, because services talk through RabbitMQ. The gateway
forwards requests with YARP's own client, which this handler does not wrap.

The file also has commented-out lines for a Prometheus endpoint and for Azure Monitor. NCafe uses neither.
:::

## NCafe's own spans

Two parts of NCafe have no ready-made instrumentation, because they are NCafe's own code. Each creates its own spans
from its own `ActivitySource`, and the service defaults list both sources.

| Source | Span name | Where it runs | What it covers |
|---|---|---|---|
| `NCafe.MessageBus.OutboxRelay` | `{event type} relay`, for example `OrderPlaced relay` | The three workers | Publishing one stored event as a message |
| `NCafe.MessageBus.Consumer` | `{routing key} receive`, for example `order_placed_message receive` | The Cashier and Barista APIs | Handling one message from a queue |

Both spans carry the tags `messaging.message.id` and `messaging.message.conversation_id`. The message id is the id of
the stored event the message came from. The conversation id is the id of the order or product the message is about.
Both spans also carry `messaging.system` (`rabbitmq`), `messaging.destination` (the exchange) and
`messaging.rabbitmq.routing_key`, and a `message` tag with the whole message as text. That makes a span easy to read in
the dashboard, but it also copies the message's data, such as a customer's name, into the telemetry.
[Personal data in an event log](/beyond/personal-data) explains why a real system would think twice about that.

The consumer also puts `MessageId` and `CorrelationId` in its log scope. Every log line written while it handles a
message carries the same two ids, so you can find them in the structured logs.

The sources are created in
[`EventStoreOutboxRelay.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs)
and
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).

## How one trace crosses three programs

Inside one program, .NET keeps track of the current span by itself. Between programs, the trace id has to travel with
the data. Over HTTP this is standard. The caller adds a `traceparent` header, defined by
[W3C Trace Context](https://www.w3.org/TR/trace-context/), and the receiver continues the trace.

NCafe's path is harder. When you place an order, the Cashier API stores an `OrderPlaced` event and answers. The message
to Barista goes out later, from a different program, the Cashier worker's [outbox relay](/concepts/outbox). So the
trace has to wait inside KurrentDB, then ride inside the RabbitMQ message.

```mermaid
sequenceDiagram
  participant GW as Gateway
  participant CA as Cashier API
  participant K as KurrentDB
  participant CW as Cashier worker
  participant R as RabbitMQ
  participant BA as Barista API
  GW->>CA: POST /orders/place<br/>traceparent header
  CA->>K: append OrderPlaced<br/>$traceId, $spanId in metadata
  K-->>CW: OrderPlaced, later
  Note over CW: span "OrderPlaced relay"<br/>parent from the metadata
  CW->>R: OrderPlacedMessage<br/>traceparent header
  R-->>BA: deliver the message
  Note over BA: span<br/>"order_placed_message receive"
```

Step by step:

1. **Gateway to Cashier API.** ASP.NET Core and .NET's HTTP client pass the trace in the `traceparent` header.
2. **Into KurrentDB.** When the Cashier API appends `OrderPlaced`, the KurrentDB .NET client writes the current trace id
   and span id into the event's metadata, as `$traceId` and `$spanId`. NCafe's own metadata holds only
   `EventClrTypeName`.
3. **Out of KurrentDB.** The Cashier worker's relay receives the event. It reads `$traceId` and `$spanId` and starts its
   `OrderPlaced relay` span with them as the parent. The relay span joins the request's trace.
4. **Into RabbitMQ.** The relay publishes `OrderPlacedMessage` inside that span. The RabbitMQ .NET client adds a
   `traceparent` header to the message.
5. **Out of RabbitMQ.** The RabbitMQ client on the Barista side reads the header when it delivers the message, and
   Barista's `order_placed_message receive` span joins the same trace.

The test `RelayedMessage_ContinuesTheTraceOfTheAppend` in
[`EventStoreOutboxRelayTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure.Tests/EventStore/EventStoreOutboxRelayTests.cs)
checks steps 2 to 4. It appends an event inside a span and checks that the published message's `traceparent` carries
the same trace id.

::: details Deeper: what happens with bad trace metadata
`ReadTraceParent` in
[`EventExtensions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventExtensions.cs)
accepts the metadata only if both values are strings in W3C form. Both must be lowercase hexadecimal, 32 characters
for the trace id and 16 for the span id, and not all zeros. Anything else, including metadata that is not valid JSON, gives no
parent. The relay span then starts a new trace, and the event is still published. Losing a trace link is better than
losing an order.

The KurrentDB client writes `$traceId` and `$spanId` only when its tracing is on. Aspire's KurrentDB client package
turns it on in every NCafe service that uses KurrentDB.
:::

The trace id and the message's ids do different jobs. The trace id links the spans of one request's work. The
`MessageId` and `CorrelationId` on every RabbitMQ message link the log lines about one event and one order, even in a
setup that exports no traces. [Messaging with RabbitMQ](/concepts/messaging) explains how the messages themselves travel.

## Where to see it

Under Aspire, the dashboard shows all three signals. [Look inside](/run/look-inside#follow-one-order-in-a-trace) shows
how to find the trace of one order and read its spans.

On the server, Berthy runs the same dashboard, which also shows Berthy's own metrics and a record of each deploy.
[Deploy with Berthy](/run/berthy#the-aspire-dashboard) shows how to open it.

Under Docker Compose or `dotnet run`, the services send nothing.
[Run the pieces yourself](/run/standalone#why-there-is-no-telemetry-here) shows how to point them at Aspire's
standalone dashboard if you want traces there too.

<div class="deeper">

**Go deeper:** [Look inside](/run/look-inside) walks through the dashboard, and
[`Extensions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs) is
the whole telemetry setup in about a hundred lines.

</div>

## OpenTelemetry beyond the dashboard

Aspire's dashboard is made for one developer's machine. It keeps the telemetry in memory, so it is gone when the
dashboard stops, and it has no alerts. A real system sends the same data somewhere that keeps it. Because NCafe speaks
OpenTelemetry, that is a change of settings, not of code.

- **The Collector.** The [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) is a program that receives
  OTLP from every service, then filters, batches and forwards it. Services point `OTEL_EXPORTER_OTLP_ENDPOINT` at the
  Collector, and the Collector decides where the data goes. Changing the tool later means changing the Collector's
  settings, not every service.
- **Any backend.** The same traces can go to [Jaeger](https://www.jaegertracing.io/) or Grafana Tempo, metrics to
  Prometheus, logs to Loki, or all three to a hosted service such as Azure Monitor, Honeycomb or Datadog. Each one reads
  OTLP.
- **Shared names.** OpenTelemetry's
  [semantic conventions](https://opentelemetry.io/docs/specs/semconv/) fix the names of common tags, such as
  `http.request.method` or `messaging.destination`. NCafe's own spans use them, which is why the dashboard knows the
  relay span is messaging and shows it with `MSG` in front. Any other tool reads them the same way.
- **Sampling.** A busy system makes far more traces than anyone reads. **Head sampling** decides at the start of a
  request to keep, say, one trace in ten. **Tail sampling**, done in the Collector, waits until a trace is complete and
  keeps every trace with an error or a slow step. NCafe keeps every trace, which is right for a demo.

[What to watch in production](/beyond/monitoring) says which of these numbers matter once real customers depend on the
system.

## Learn more

- OpenTelemetry, [What is OpenTelemetry?](https://opentelemetry.io/docs/what-is-opentelemetry/)
- W3C, [Trace Context](https://www.w3.org/TR/trace-context/)
- Microsoft, [Distributed tracing in .NET](https://learn.microsoft.com/dotnet/core/diagnostics/distributed-tracing)
- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
