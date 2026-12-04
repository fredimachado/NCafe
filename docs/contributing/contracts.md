# Change a message contract

::: tip In short
Every message between NCafe services has a pact, a committed file that records what the receiving service needs. When
you change a message, you change its pact in the same commit, in the right order, so no service ever receives a
message it cannot read. This page gives the order, the commands and the steps for new messages and new pairs.
:::

If pacts, consumers and providers are new to you, read [contract testing](/concepts/contract-testing) first. In short,
the **consumer** receives a message and the **provider** sends it. Each side declares its own copy of the message
record. The pact in [`contracts/pacts`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts) pins what
the consumer reads, and a test on each side checks it.

| Pact file | Consumer and its test project | Provider and its test project |
|---|---|---|
| `Barista-Cashier.json` | Barista, `src/Barista/NCafe.Barista.Api.Tests` | Cashier, `src/Cashier/NCafe.Cashier.Api.Tests` |
| `Cashier-Admin.json` | Cashier, `src/Cashier/NCafe.Cashier.Api.Tests` | Admin, `src/Admin/NCafe.Admin.Api.Tests` |
| `Cashier-Barista.json` | Cashier, `src/Cashier/NCafe.Cashier.Api.Tests` | Barista, `src/Barista/NCafe.Barista.Api.Tests` |

## Who changes first

Admin, Cashier and Barista are published as separate Docker images by separate [CI workflows](/contributing/ci).
For a while, an old version of one side can run next to a new version of the other, and a queue can still hold
messages the old provider sent. So a change to a message has to work in both orders. Two rules cover it:

- **Provider first** when the consumer starts reading a field. The provider starts sending the field. Extra fields do
  not break the pact, so the provider's tests still pass. Then the consumer adds the field to its record and updates
  the pact.
- **Consumer first** when a field the consumer reads goes away. The consumer stops reading it and updates the pact.
  Then the provider stops sending it. For a rename, the provider can instead send the old and the new name side by
  side until the consumer has moved to the new one.

| Change | Order |
|---|---|
| The consumer needs a new field | Provider, then consumer |
| The provider removes or renames a field the consumer reads | Consumer, then provider, or provider sends both names for a while |
| The provider adds a field nobody reads | Provider only. The pact does not change. |
| The consumer stops reading a field | Consumer only. Update the pact. |

Commit the changed message record and the changed pact file together.

## Update a pact after changing the consumer

1. Change the consumer's record in its `Domain/Messages` folder, and its handler if needed.
2. Run the consumer's tests. If the expectations changed, the consumer test fails with:

   ```text
   The consumer's expectations changed: <path>/contracts/pacts/Cashier-Admin.json no longer matches. Run the consumer tests with --environment NCAFE_UPDATE_CONTRACTS=true, run the provider tests, and commit the file.
   ```

3. Run the consumer's tests again with `NCAFE_UPDATE_CONTRACTS=true`. The consumer test then copies the pact it
   generated over the committed file instead of comparing them.
4. Run the provider's tests. They verify the provider against the new pact. If they fail on a new field, the provider
   has to send that field first (see above).
5. Check the change with `git diff contracts/pacts`, then commit the record and the pact.

Run these from the repository root. They are the same in Bash and PowerShell:

```sh
# Barista-Cashier.json: Barista is the consumer
dotnet test src/Barista/NCafe.Barista.Api.Tests --environment NCAFE_UPDATE_CONTRACTS=true
dotnet test src/Cashier/NCafe.Cashier.Api.Tests

# Cashier-Admin.json and Cashier-Barista.json: Cashier is the consumer
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --environment NCAFE_UPDATE_CONTRACTS=true
dotnet test src/Admin/NCafe.Admin.Api.Tests
dotnet test src/Barista/NCafe.Barista.Api.Tests
```

`--environment` sets the variable only for the test process of that one run. It never stays set in your shell, so a
later run compares against the file again. The flag affects only the consumer tests. The provider tests always read
the committed file.

::: tip Run only the contract tests
The contract tests live in each project's `Contracts` folder, so a filter on the namespace picks them out:

```sh
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --filter "FullyQualifiedName~Contracts"
```
:::

## Change a provider

Change the provider's record or its outbox mapper, then run the provider's tests. They check the provider's real
publish against the committed pact:

```sh
dotnet test src/Admin/NCafe.Admin.Api.Tests
```

If the verification fails, your change would break a consumer. Change the consumer first, or keep sending the old
field next to the new one.

## Add a message between two services that already talk

Say Cashier wants to send Barista a new message. The steps are the same for any pair.

1. On the provider, add the message record to its `Domain/Messages` folder, and map the event to it in the
   provider's outbox mapper, for example `CashierOutboxMapper`.
2. On the consumer, add its own copy of the record to its `Domain/Messages` folder, with the provider's exchange
   in `[Message("cashier")]`. Handle it in the consumer's subscriber class and subscribe to it in the consumer API's
   `Program.cs`, next to the other `Subscribe<...>` calls.
3. In the pair's consumer test, add one expectation for the new message with a new description,
   such as `"an order ... message"`. Cashier's tests use `MessageExpectations.Expect<T>(...)`. Barista's test writes
   the `pact.ExpectsToReceive(...)` block in full. Check that the handler sent the right command.
4. In the pair's provider test, publish an example through `PublishCapture.PublishAsync` and add a
   scenario with exactly the same description:
   `.Add("an order ... message", builder => Scenario(builder, published))`. The description is what links the two
   sides.
5. Update the pact with `NCAFE_UPDATE_CONTRACTS=true` on the consumer, run the provider tests, and commit.

::: details Deeper: declare interactions in description order
Every consumer test declares its interactions in alphabetical order of description. PactNet 5.0.1 writes the pact
file after each interaction, merging it into the file it wrote before, and its merge expects both lists sorted by
description. Out of order, it can write an interaction twice. Declared as placed, canceled, remake, Barista's test wrote
"an order canceled message" into `Barista-Cashier.json` twice. `PactFiles.MatchCommitted` now fails when a generated
pact lists an interaction twice, and says to fix the order. The bug is
[pact-reference#550](https://github.com/pact-foundation/pact-reference/issues/550), fixed in a later pact_models than
the one PactNet 5.0.1 ships.
:::

## Add a new pair of services

When two services start talking for the first time, set up both test projects, then write the two tests.

1. In both `*.Api.Tests` projects, reference PactNet, point the run settings at `contracts/contracts.runsettings`, and
   compile in the two shared files. Copy these lines from an existing project such as
   [`NCafe.Admin.Api.Tests.csproj`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api.Tests/NCafe.Admin.Api.Tests.csproj):

   ```xml
   <PropertyGroup>
     <RunSettingsFilePath>$(MSBuildProjectDirectory)/../../../contracts/contracts.runsettings</RunSettingsFilePath>
   </PropertyGroup>

   <ItemGroup>
     <PackageReference Include="PactNet" />
   </ItemGroup>

   <ItemGroup>
     <Compile Include="..\..\..\contracts\PactFiles.cs" Link="Contracts\PactFiles.cs" />
     <Compile Include="..\..\..\contracts\RepositoryFiles.cs" Link="Contracts\RepositoryFiles.cs" />
   </ItemGroup>
   ```

2. `PactFiles.cs` uses internal types from `NCafe.Infrastructure`, such as `RabbitMqPublisher`. If a test project is
   new, add an `InternalsVisibleTo` line for it in
   [`NCafe.Infrastructure.csproj`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/NCafe.Infrastructure.csproj).
   That line lets the named project use the internal types. `PactFiles.cs` also needs FakeItEasy, Shouldly and xUnit,
   which every API test project already references.
3. Write the consumer test in the consumer's `Contracts` folder. Start with `PactFiles.RequireUsageTrackingDisabled()`,
   build the pact with `Pact.V4("<Consumer>", "<Provider>", config).WithMessageInteractions()` in a temporary folder,
   and end with `PactFiles.MatchCommitted(...)` against `PactFiles.Committed("<Consumer>", "<Provider>")`.
4. Write the provider test in the provider's `Contracts` folder. Capture each message with
   `PublishCapture.PublishAsync(RepositoryFiles.WorkerSettings("<Provider>"), ...)`, so the exchange comes from the
   provider worker's `appsettings.json`. Verify inside `PactFiles.VerifyExclusively(...)`, call `WithHttpEndpoint`
   before `WithMessages`, and read the pact with `WithFileSource(PactFiles.Committed(...))`.
5. Run the consumer's tests with `NCAFE_UPDATE_CONTRACTS=true` to create the file. Without the flag, the first run
   fails with "No committed contract at ...".
6. Make sure the workflows of both services list `contracts/**` in their `paths`, as
   [`admin-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/admin-api.yml) does. Then a
   change to the pact runs the tests on both sides.

The existing classes are the best template. Copy the shape of
[`AdminContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/AdminContractTests.cs)
for a consumer and
[`CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api.Tests/Contracts/CashierContractTests.cs)
in Admin for a provider.

## When CI runs the contract tests

CI, short for [continuous integration](/contributing/ci), is the set of checks GitHub runs on pull requests and on
pushes to `main`. It runs the contract tests in both cases:

- On a pull request to `main`, [`pr.yml`](/contributing/ci) runs every test in the solution, the contract tests
  included. It skips pull requests that change only `.md`, `.gitignore` or `.gitattributes` files.
- On a push to `main`, `admin-api.yml`, `cashier-api.yml` and `barista-api.yml` list `contracts/**` in their `paths`.
  A change to a pact therefore runs the tests of all three services. `gateway.yml` and `web-ui.yml` do not, because
  neither sends nor receives messages.

## `PACT_DO_NOT_TRACK`

PactNet runs a native Pact library that sends anonymous usage data unless the environment variable
`PACT_DO_NOT_TRACK` is `true`. [`contracts/contracts.runsettings`](https://github.com/fredimachado/NCafe/blob/main/contracts/contracts.runsettings)
sets it in the test process before it starts, and each contract test project points `RunSettingsFilePath` at that
file. A [.runsettings file](https://learn.microsoft.com/visualstudio/test/configure-unit-tests-by-using-a-dot-runsettings-file)
is a settings file that `dotnet test` and IDEs read before running tests.

Every contract test checks the variable before it calls PactNet. If it is missing, the test fails with:

```text
Set PACT_DO_NOT_TRACK=true in the test host with contracts/contracts.runsettings before calling PactNet.
```

Fix it by adding the `RunSettingsFilePath` line to the test project.

## The verifier mutex

A provider verification starts a small HTTP server inside the test, and PactNet 5.0.1 picks its port before it binds
it. When the three API test projects run at the same time, two could pick the same port. So every provider
verification runs inside `PactFiles.VerifyExclusively`, which holds a named
[mutex](https://learn.microsoft.com/dotnet/standard/threading/mutexes), `Global\NCafe.PactMessageVerifier`. A mutex
is a lock that only one process can hold at a time, so the verifications take turns.

- It waits up to two minutes. After that it fails with "Timed out after 00:02:00 waiting for the Pact message
  verifier mutex."
- If the process that held the mutex died, the next one takes it over.
- It releases the mutex when the verification ends, even if it failed.

Any new provider test must call `PactFiles.VerifyExclusively` too.

<div class="deeper">

**Go deeper:** [Troubleshooting](/operations/troubleshooting#pact-tests-fight-over-a-port) covers the port error and
the mutex timeout. The helpers are in
[`contracts/PactFiles.cs`](https://github.com/fredimachado/NCafe/blob/main/contracts/PactFiles.cs).

</div>
