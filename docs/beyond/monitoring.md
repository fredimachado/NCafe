# What to watch in production

::: tip In short
[Observability](/concepts/observability) explains how NCafe reports logs, metrics and traces. This page is about which
numbers a real NCafe would watch, how each could be measured, and when a person should be woken up. It also explains
liveness and readiness checks. NCafe defines no metrics of its own today, and its only health check is one that always
says yes.
:::

## Symptoms and causes

A café manager does not stand behind each barista with a stopwatch. They watch two things: how long the line at the
counter is, and how long customers wait at the pickup board. When either number goes up, they walk to the back and look
for the reason, such as a jammed grinder.

The two numbers are **symptoms**: what customers feel. The grinder is a **cause**. Good monitoring alerts on symptoms
and keeps the causes on a dashboard where the person who got the alert can find them. Alerting on every cause wakes
people up for things customers never notice, and still misses the cause nobody thought of.

## Four numbers for every service

Two short lists are a good starting point for any service that answers requests.

Google's [four golden signals](https://sre.google/sre-book/monitoring-distributed-systems/) are **latency** (how long a
request takes), **traffic** (how many requests come in), **errors** (how many fail) and **saturation** (how full the
service is, such as memory or a queue). The [RED method](https://grafana.com/blog/2018/08/02/the-red-method-how-to-instrument-your-services/)
is a shorter version for each endpoint: **rate**, **errors** and **duration**.

NCafe already reports these for HTTP. The ASP.NET Core request metrics that
[the service defaults](/concepts/observability#what-ncafe-s-service-defaults-add) turn on count requests by route and
status code and time each one.

## The numbers that matter in NCafe

Most of NCafe's work happens after the request has answered: a worker publishes a message, another service handles it,
a projection updates a list. A failure there shows no error in the request metrics. The order was placed, then quietly
never reached Barista. These numbers would show it:

| Number | What it tells you | Where it could come from |
|---|---|---|
| Messages in [dead-letter queues](/operations/dead-letters) | A service gave up on a message. Each one is an order or a product change that did not arrive. | RabbitMQ, per queue |
| [Parked events](/operations/parked-events) | A relay gave up on publishing an event. Nothing downstream will hear about it until someone replays it. | KurrentDB, per subscription group |
| Projection lag | How far a read model is behind its events. A stalled projection shows as lag that only grows. | The checkpoint in Redis against the end of the category stream |
| Relay retries and failures | RabbitMQ refuses or does not confirm messages. Retries are normal for a few seconds and a warning sign after minutes. | The relay, which today only logs them |
| Queue depth and consumer count | Messages waiting, and how many programs are reading them. A queue that grows with zero consumers means a service is down. | RabbitMQ, per queue |
| Payment declines, [unresolved charges](/services/cashier/payment#unresolved-charges) and **Refund due** orders | Money the café may owe or may have lost. | Cashier's events, which today only show on the Orders list |

Projection lag needs a word more. Each projection stores a `$checkpoint` field next to its read model, such as in the
`cashier:order` hash, which holds the position of the last event it applied in `$ce-order`.
[Projections and read models](/concepts/projections#the-checkpoint-and-the-commit-script) explains it. The lag is the
last event number of `$ce-order` minus that checkpoint. Lag that keeps growing means the projection is stuck on one
event, which today shows only as the same Error in the worker's log, again and again.

## How each number could be measured

A real setup would use three sources. Two of them serve their numbers for
[Prometheus](https://prometheus.io/docs/introduction/overview/), a widely used tool that collects metrics by reading an
HTTP endpoint every few seconds.

- **NCafe's own code.** .NET has a metrics API in
  [System.Diagnostics.Metrics](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation). Code
  creates a `Meter`, then counters and gauges from it, and OpenTelemetry exports them once the meter's name is added
  with `AddMeter`. The relay could count publish failures, the projection could report its checkpoint, and Cashier
  could count declines. NCafe has none of this.
- **RabbitMQ.** Its [Prometheus plugin](https://www.rabbitmq.com/docs/prometheus) serves metrics over HTTP on port
  15692. The per-queue numbers, such as `rabbitmq_detailed_queue_messages_ready` and
  `rabbitmq_detailed_queue_consumers`, come from `/metrics/detailed`, which returns only the metric families you ask
  for. Every dead-letter queue's name ends in `.dead-letter`, so one query can cover all eight.
- **KurrentDB.** It serves [Prometheus metrics](https://docs.kurrent.io/server/v26.0/diagnostics/metrics.html) at
  `/metrics`. With persistent subscription statistics turned on, `kurrentdb_persistent_sub_parked_messages` counts
  parked events for each group, such as `cashier-outbox-relay`.

## Alert on what a person must act on

An **alert** sends a message to a person, often at night. It should fire only when someone has to do something. For
NCafe that list is short:

- A message is in any dead-letter queue. Someone has to read it and move it back.
- An event is parked. Someone has to replay it.
- A queue has messages and no consumers for more than a few minutes. A service is down.
- Projection lag has grown for more than a few minutes. A projection is stalled, and a screen shows old data.
- An order shows **Refund due**. A customer is owed money.

Relay retries and a short lag belong on a dashboard. They mostly fix themselves.

A **service level objective**, or [SLO](https://sre.google/sre-book/service-level-objectives/), turns a symptom into a
target, such as "99% of orders reach the Barista board within 5 seconds". The team alerts when the target is at risk,
not on every slow order.

## Liveness, readiness and startup

A program can be running and still not be useful. An orchestrator such as
[Kubernetes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/), the program that
starts and restarts containers, asks three different questions, called **probes**:

| Probe | The question | What happens on "no" |
|---|---|---|
| Liveness | Is this program still working? | Kill it and start a new one. |
| Readiness | Can it take work right now? | Send it no traffic until it says yes. Do not restart it. |
| Startup | Has it finished starting? | Wait, and hold the other two probes back until it has. |

The difference matters when a dependency fails. If every API's liveness check pinged Redis, a Redis outage would get
every API restarted, again and again, and the restarts would fix nothing. So a liveness check should check only the
program itself. A readiness check may check its dependencies, because "not ready" only takes the
copy out of traffic until Redis is back.

## Where NCafe stands today

NCafe's [service defaults](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs)
register one check of their own, `self`, tagged `live`, which always answers healthy.

- `/alive` runs only checks tagged `live`, so it is a liveness check. It answers as soon as the program serves HTTP.
- `/health` runs every registered check. That includes `self` and the checks that Aspire's client packages for
  KurrentDB, RabbitMQ and Redis add by default, each of which tries to reach its store. So `/health` behaves like a
  readiness check. The gateway uses none of those clients, so its `/health` checks only `self`.
- Both are mapped only in the `Development` environment. Each program also maps `/healthz`, which always answers `OK`.
  The [Kedgr](/run/kedgr) manifest runs the services in `Production` and points each container's health check at
  `/healthz`.

Under Aspire, `cashier-api` and the three workers are checked on `/alive`, and `WaitFor` holds `admin-worker` and
`barista-worker` back until `cashier-api` answers. The `self` check knows nothing about queues. It works as a readiness
signal because the Cashier API creates and binds its queues while it starts, before it answers any request.
[Run with Aspire](/run/aspire#what-starts-and-in-what-order) explains the order. That is a startup gate built from a
liveness check.

## What NCafe would add first

1. Alerts on dead-letter queue depth and parked events, read from RabbitMQ and KurrentDB, with no new code.
2. A `Meter` in the projection that reports its checkpoint, so a stalled projection raises an alert.
3. Readiness and liveness endpoints mapped in every environment, with liveness as simple as `self`.
4. A count of **Refund due** orders and unresolved charges, so money problems reach a person.

<div class="deeper">

**Go deeper:** [When things go wrong](/operations/failures) lists what each failure looks like today, and
[Look inside](/run/look-inside#health-endpoints) shows the health endpoints.

</div>

## Learn more

- Google SRE book, [Monitoring Distributed Systems](https://sre.google/sre-book/monitoring-distributed-systems/)
- Grafana, [The RED Method: how to instrument your services](https://grafana.com/blog/2018/08/02/the-red-method-how-to-instrument-your-services/)
- Kubernetes, [Liveness, Readiness, and Startup Probes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/)
- Microsoft, [Creating metrics](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation)
- Microsoft, [Health checks in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks)
