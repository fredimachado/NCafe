# Deploying without downtime

::: tip In short
A system that never stops has to change while it runs, so for a while the old and the new version of a service work
side by side. This page explains what that means for messages, events, read models and the web UI, and the usual
techniques that keep it safe: rolling deploys, expand and contract, rebuilding a read model next to the old one,
feature flags, and Pact's `can-i-deploy`. It also says how NCafe is deployed today and which of these it skips.
:::

## Changing the café while it is open

A café does not close to train a new barista. The new barista starts on a quiet morning, next to one who knows the
job, and takes over the bar once they can keep up. For an hour, two people with different habits share the same
counter. If the cashier changes the ticket layout that same day, both baristas must still read every ticket.

Software deploys work the same way. Stopping everything, swapping the programs and starting them again is simple, but
the café is closed while you do it. To keep it open, you replace the parts one at a time. While you do, old and new
versions run together, and each one must cope with what the other writes.

## Rolling deploys and mixed versions

In a **rolling deploy**, the platform starts a copy of the new version, waits until its health check passes, sends it
traffic, and only then stops an old copy. It repeats this until no old copy is left. If the new copy never becomes
healthy, the old one keeps running. A
[blue-green deployment](https://martinfowler.com/bliki/BlueGreenDeployment.html) is a variant: you start a whole second
set of copies, then switch all traffic at once.

NCafe's server deploys roll. [Berthy](/run/berthy#ship-a-new-version) runs each API, worker, the gateway and the web UI
as a Docker Swarm service. A deploy starts the new version beside the old one and moves the traffic once the new one is
healthy. If it never becomes healthy, Berthy puts the old version back. The data stores are different: replacing the
container of KurrentDB, RabbitMQ or Redis stops that store until the new container runs, and Berthy asks for
`--allow-recreate` first. On your own machine, [Docker Compose](/run/docker) and [Aspire](/run/aspire) simply stop and
start the programs.

Versions mix even outside a deploy. Admin, Cashier and Barista have their own images, versions and workflows, and Berthy
deploys each app by name. An API and its worker are two apps too. So a new Cashier API can run next to an old Cashier
worker and an old Barista for as long as you like.

Here is what mixed versions touch in NCafe:

| Part | What can mix | What goes wrong if it is not compatible |
|---|---|---|
| Messages | An old provider and a new consumer, the reverse, and messages already in a queue | The consumer cannot read a message and dead-letters it, or the relay finds no queue and parks the event |
| Events | A new API stores an event type that the old worker does not know | The old relay parks the event, because it cannot load the class. The old projection skips it as not mapped |
| Read models | Old and new workers write the same Redis hash, and old and new APIs read it | A field changes its type or meaning, and the other version fails to read it or reads it wrongly |
| Web UI | A browser keeps the old JavaScript until someone reloads the page, and it calls the new APIs | The UI checks every answer with Zod. An extra field is dropped, a missing required one fails the check |
| Barista's two copies | During Barista's deploy, an old and a new copy take messages from the same queues | Each message must work on either copy |

[Projections and read models](/concepts/projections#two-copies-of-one-worker) shows that two copies of one worker can
safely share a read model. The shape of the data is the harder part.

### Readers before writers

One rule covers most of the table: **deploy the code that reads a new thing before the code that writes it.**

- A new event type: deploy the worker first, then the API. The new worker understands every old event, so it is safe
  to run early.
- A new message: deploy the consumer first, so that its queue exists. Then deploy the provider.
- A new field the web UI shows: deploy the API first, then the web UI.

A full `berthy deploy` with no app name goes the other way for events. It follows `depends_on`, which puts the APIs
before the workers so that the queues exist. When a change adds an event type, deploy the worker on its own first.

::: details Deeper: why an old projection loses the event for good
When a projection meets an event with no handler, it logs "Skipping event '…' because it is not mapped." and keeps its
checkpoint where it was. The next mapped event commits a later position. The skipped event is now behind the
checkpoint, so the new worker never applies it either. Only a rebuild of the read model brings it back, as
[Reset and rebuild data](/operations/reset#rebuild-one-read-model) shows. The relay is kinder: a parked event can be
replayed once the new worker runs ([Parked events](/operations/parked-events)).
:::

## Expand and contract

Some changes are not additions. To rename a field, remove one or change its type while both versions run, you split
the change into three deploys. This is **expand and contract**, also called
[parallel change](https://martinfowler.com/bliki/ParallelChange.html):

1. **Expand.** Add the new form next to the old one. Writers fill both.
2. **Migrate.** Move every reader to the new form.
3. **Contract.** Once nothing reads the old form, stop writing it and delete it.

Here it is for a rename in NCafe. Cashier sends Barista an `OrderPlacedMessage` with a `CustomerName`. Say it should
become `PickupName`.

| Step | Change | Deploy |
|---|---|---|
| Expand | Cashier's record gets `PickupName` next to `CustomerName`, and `CashierOutboxMapper` fills both. The pact does not change, because extra fields are allowed. | `cashier-worker`, where the relay builds the message |
| Migrate | Barista's record reads `PickupName`, falling back to `CustomerName` for messages sent before the expand. Update `Barista-Cashier.json`. | `barista` |
| Contract | Once those older messages have left the queues, Barista drops the fallback. Then Cashier stops sending `CustomerName`. The pact no longer names it, so Cashier's provider test still passes. | `barista`, then `cashier-worker` |

[Change a message contract](/contributing/contracts#who-changes-first) gives the same order for every kind of message
change. The idea works for any shared shape: a column in a database, a field in an HTTP answer that the web UI reads, a
field in a read model. Stored events are the exception. You cannot contract them, because the old ones stay forever.
[Changing events and messages](/beyond/changing-events) covers them.

## Rebuilding a read model side by side

When a projection changes, its read model often has to be built again from the first event. NCafe does this in place:
delete the Redis key, restart the worker, and the projection fills it again
([Reset and rebuild data](/operations/reset#rebuild-one-read-model)). The list is empty or partial until it catches up.
With a demo's few orders that takes a moment. With years of events it could take hours, and the screens would be
wrong all that time.

A real system builds the new read model next to the old one:

1. Run the new projection into a new key, such as `cashier-v2:order`, from the first event. The old projection keeps
   filling `cashier:order`, and the API keeps reading it.
2. Wait until the new projection has caught up with the stream.
3. Switch the API to read the new key.
4. Stop the old projection and delete the old key.

Nobody sees an empty list, and if the new read model turns out wrong, the old one is still there.

NCafe cannot do this as it stands. A worker runs its projection and its outbox relay together, so a second worker would
also start a second relay. The key's first part comes from the `ReadModels:KeyPrefix` setting, which the API and the
worker share. Changing it in the Cashier API would also move Cashier's menu, `cashier:product`, to a new key that
nothing fills.

## Feature flags

A **[feature flag](https://martinfowler.com/articles/feature-toggles.html)** is a setting that turns a piece of code on
or off while the program runs. It separates deploying code from releasing a feature. You deploy the new code switched
off, check that the deploy is healthy, then turn the flag on, perhaps for one café first. If something goes wrong, you
turn it off again without a new deploy. Flags also help with expand and contract, because the switch from old to new
can be one flag. NCafe has no feature flags.

## Which versions fit together: can-i-deploy

Contract tests prove that a consumer and a provider fit, but only for the code they ran against. Before a deploy, the
real question is whether the version you are about to deploy fits the versions already running.

A [Pact Broker](https://docs.pact.io/pact_broker) answers that. Each service's CI publishes its pacts and its
verification results to the broker, tagged with its version. After each deploy, the pipeline tells the broker which
version now runs where:

```sh
pact-broker record-deployment --pacticipant Barista --version 1.4.2 --environment production
```

Before the next deploy, it asks:

```sh
pact-broker can-i-deploy --pacticipant Cashier --version 1.5.0 --to-environment production
```

[`can-i-deploy`](https://docs.pact.io/pact_broker/can_i_deploy) looks up the versions running in that environment and
checks that the new version has passing verifications with each of them. It exits with 0 for yes and 1 for no, so a
pipeline can stop on a no.

NCafe has no broker. Its pacts are files in `contracts/pacts`, committed next to the code, and every pact change runs
the tests of all three services in CI. [Contract testing](/concepts/contract-testing#why-no-broker-is-needed) explains
why that is enough here: one repository, one owner, and deploys run by hand. It proves that the code in one commit fits
together. It does not prove that the versions running on the server do. The order rules in
[Change a message contract](/contributing/contracts#who-changes-first) cover that gap by hand. A broker becomes worth
its upkeep once services live in separate repositories, or teams deploy them on their own schedules.

## Where NCafe stands

NCafe already has some of the parts. Berthy rolls each service and rolls back an unhealthy version. Barista runs two
copies. Two copies of a worker share a read model safely. Pacts check every message, and the contracts page gives the
order for a message change.

It skips the rest. It has no feature flags, no side-by-side rebuild, no broker, and no data upgrades: when a format
changes, it [resets all three stores](/operations/reset). A change to a data store's container stops that store for a
moment. For a demo whose data nobody needs, that keeps the code small.

If NCafe had to stay open, it would add these first:

1. A written deploy order for every change, "readers before writers", checked in review.
2. A way to run a projection without the relay, so a new read model can be built next to the old one.
3. A Pact Broker, with `record-deployment` after each Berthy deploy and `can-i-deploy` before it.

<div class="deeper">

**Go deeper:** [Changing events and messages](/beyond/changing-events) explains how events and messages change shape
safely, and [Deploy with Berthy](/run/berthy) shows how NCafe ships a new version today.

</div>

## Learn more

- Danilo Sato, [Parallel Change](https://martinfowler.com/bliki/ParallelChange.html)
- Martin Fowler, [Blue Green Deployment](https://martinfowler.com/bliki/BlueGreenDeployment.html)
- Pete Hodgson, [Feature Toggles](https://martinfowler.com/articles/feature-toggles.html)
- Pact, [Can I Deploy](https://docs.pact.io/pact_broker/can_i_deploy)
- Docker, [Apply rolling updates to a service](https://docs.docker.com/engine/swarm/swarm-tutorial/rolling-update/)
