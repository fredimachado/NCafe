# Run the checks

::: tip In short
Before you open a pull request, run the same checks that GitHub runs on it in CI, short for continuous integration.
Build and test the .NET solution, then lint, test and build the web UI. This page gives the exact commands from the pull request workflow, explains the kinds of
tests NCafe has and where they live, and shows how to run only part of them.
:::

## What the checks are

A **check** is a command that passes or fails without anyone looking at the app. NCafe has three kinds:

- A [build](https://en.wikipedia.org/wiki/Software_build) turns the code into programs. It fails on any compile error,
  and in NCafe on any compiler warning too, because
  [`Directory.Build.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Build.props) sets
  `TreatWarningsAsErrors`.
- A **test** runs a piece of the code and checks the result. NCafe has 12 .NET test projects and a set of web UI
  tests, from small unit tests to tests against real databases in containers.
- A [linter](https://en.wikipedia.org/wiki/Lint_(software)) reads the web UI's code and flags mistakes and risky
  patterns without running it.

A [pull request](https://docs.github.com/pull-requests/collaborating-with-pull-requests/proposing-changes-to-your-work-with-pull-requests/about-pull-requests)
asks to merge your changes into `main`. The [pull request workflow](/contributing/ci) runs all of these checks on
every pull request to `main`. Running them first on your machine saves a round trip.

## What you need

- The .NET 11 SDK, version 11.0.100 or a later 11.0 release. [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json)
  pins it.
- [Docker](https://docs.docker.com/), running. Docker runs programs in containers. The tests in
  `NCafe.Infrastructure.Tests` start KurrentDB, Redis and RabbitMQ in containers with
  [Testcontainers](https://dotnet.testcontainers.org/).
- [Node.js](https://nodejs.org/) 24, for the web UI.

[What to install](/run/prerequisites) has the details.

## The .NET checks

Run these from the repository root. They download the [NuGet](https://www.nuget.org/) packages, build every project in
Release mode, the optimized build that the pull request workflow uses, and run every test project in the solution:

```sh
dotnet restore
dotnet build -c Release --no-restore -p:CopyLocalLockFileAssemblies=true
dotnet test -c Release --no-build
```

`--no-restore` and `--no-build` skip work the step before already did. A run of `dotnet test` prints a summary per
test project, and fails if any test fails.

To match CI exactly, add the same loggers and options as
[`pr.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/pr.yml). Only the line breaks differ
between the shells:

::: code-group
```sh [Bash]
dotnet restore
dotnet build -c Release --no-restore -p:CopyLocalLockFileAssemblies=true
dotnet test -c Release --no-build \
  --logger console --logger trx --logger html \
  --logger "GitHubActions;summary.includePassedTests=true;summary.includeSkippedTests=true" \
  --results-directory ./TestResults --blame \
  -- RunConfiguration.CollectSourceInformation=true
```
```powershell [PowerShell]
dotnet restore
dotnet build -c Release --no-restore -p:CopyLocalLockFileAssemblies=true
dotnet test -c Release --no-build `
  --logger console --logger trx --logger html `
  --logger "GitHubActions;summary.includePassedTests=true;summary.includeSkippedTests=true" `
  --results-directory ./TestResults --blame `
  -- RunConfiguration.CollectSourceInformation=true
```
:::

The `trx` and `html` loggers write result files into `./TestResults`. `--blame` records which test was running if a
test process crashes. The `GitHubActions` logger writes the summary you see on a workflow run.

::: details Deeper: why `-p:` and not `/p:`
`pr.yml` writes the build property as `/p:CopyLocalLockFileAssemblies=true`. On Windows, Git Bash turns an argument
that starts with `/` into a Windows path, which breaks it. `-p:` means the same to `dotnet` and survives every shell.
:::

## The web checks

Run these from `src/UI/NCafe.Web`. They are the same in Bash and PowerShell:

```sh
npm ci
npm run lint
npm test
npm run build
```

| Command | What it does |
|---|---|
| `npm ci` | Installs the exact package versions in `package-lock.json`, from scratch. |
| `npm run lint` | Runs [ESLint](https://eslint.org/docs/latest/) over the TypeScript and React code. |
| `npm test` | Runs every [Vitest](https://vitest.dev/guide/) test once (`vitest run`). |
| `npm run build` | Type-checks the code with `tsc -b`, the TypeScript compiler, then builds the app with [Vite](https://vite.dev/) into `dist/`. |

## The kinds of tests

| Kind | What it checks | Where it lives | Needs Docker |
|---|---|---|---|
| Domain unit tests | Aggregates, command and query handlers, outbox mappers, and Cashier's projection. | `src/*/NCafe.*.Domain.Tests` | No |
| Infrastructure tests | The KurrentDB repository, projections, outbox relay, RabbitMQ publisher and consumer, Redis stores and the SignalR backplane. | `src/Common/NCafe.Infrastructure.Tests` | Yes, for most |
| API tests | Each API's endpoints, status codes, JSON shapes and message subscribers. | `src/*/NCafe.*.Api.Tests` | No |
| Worker tests | What each worker registers, and its projection mappings. | `src/*/NCafe.*.Worker.Tests` | No |
| Gateway tests | Routing, CORS, origin checks and connection reuse. | `src/Gateway/NCafe.Gateway.Tests` | No |
| Contract tests | That each message's sender and receiver agree. | `Contracts` folder of each `*.Api.Tests` project | No |
| Architecture test | That every `NCafe.Infrastructure` type except `DependencyRegistration` is internal. | `src/Common/NCafe.Common.Tests/Architecture` | No |
| Web UI tests | The screens, the API client, the config loader and the cache logic. | `src/UI/NCafe.Web/src/**/*.test.ts(x)` and `vite.config.test.ts` | No |

### Unit tests

A [unit test](https://en.wikipedia.org/wiki/Unit_testing) checks one small piece of code on its own. The Domain test
projects test aggregates such as Cashier's `Order` and the command handlers, with
[FakeItEasy](https://fakeiteasy.github.io/) fakes in place of the repository and the payment gateway. All .NET tests
use [xUnit](https://xunit.net/) and most use [Shouldly](https://github.com/shouldly/shouldly) for assertions.

### Integration tests with Testcontainers

An [integration test](https://en.wikipedia.org/wiki/Integration_testing) checks code together with the real thing it
talks to. `NCafe.Infrastructure.Tests` starts `docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1`, `redis:8.10` and
`rabbitmq:4.4-management` in containers through Testcontainers, runs the real KurrentDB, Redis and RabbitMQ code
against them, and removes the containers afterwards. The fixtures are in its `Fixtures` folder. This is the only
project that needs Docker.

### API tests with `WebApplicationFactory`

[`WebApplicationFactory`](https://learn.microsoft.com/aspnet/core/test/integration-tests) runs an API's real
`Program.cs` in memory, and a test sends it HTTP requests without a network. The factories, such as
`CashierWebApplicationFactory`, switch to the `Tests` environment and replace the repository, read models and RabbitMQ
connection with fakes. The worker and gateway tests use the same tool. The gateway tests point it at fake upstream
services.

### Contract tests

The `Contracts` folders hold the [Pact](https://docs.pact.io/) tests that check each message between services. They
need no broker. See [contract testing](/concepts/contract-testing) and
[change a message contract](/contributing/contracts).

### Architecture test

`NCafe.Common.Tests` has one rule, written with [ArchUnitNET](https://archunitnet.readthedocs.io/). Every type in
`NCafe.Infrastructure` except `DependencyRegistration` must be internal. That keeps services coding against the
interfaces in `NCafe.Core`. See [Clean Architecture](/concepts/clean-architecture).

### Web UI tests

The web UI tests use Vitest with [jsdom](https://github.com/jsdom/jsdom), a simulated browser page, and
[Testing Library](https://testing-library.com/docs/react-testing-library/intro/), which renders components and clicks
them as a user would. They replace `fetch` with a stub that returns real `Response` objects, and the Barista page
tests replace the SignalR client with a fake, so no NCafe service has to run. One test, `vite.config.test.ts`, starts a
real Vite dev server to check the `/config.json` it serves under Aspire. Each test file sits next to the code it tests.

## Run only part of the tests

Pass a project folder to `dotnet test` to run one project:

```sh
dotnet test src/Cashier/NCafe.Cashier.Domain.Tests
```

Add `--filter` to run only some tests. `FullyQualifiedName~` matches part of the namespace, class or method name
([more filter options](https://learn.microsoft.com/dotnet/core/testing/selective-unit-tests)):

```sh
dotnet test src/Cashier/NCafe.Cashier.Domain.Tests --filter "FullyQualifiedName~OrderTests"
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --filter "FullyQualifiedName~Contracts"
```

If Docker is not running, run the projects you changed one by one and leave out `NCafe.Infrastructure.Tests`. Every
other project runs without Docker.

For the web UI, pass a file path to Vitest, or start it in watch mode, which reruns the tests when you save:

```sh
npx vitest run src/features/cashier/cart.test.ts
npx vitest
```

These commands are the same in Bash and PowerShell.

<div class="deeper">

**Go deeper:** [Continuous integration](/contributing/ci) shows which workflow runs which of these checks, and when.

</div>

## Learn more

- Microsoft, [`dotnet test`](https://learn.microsoft.com/dotnet/core/tools/dotnet-test)
- Microsoft, [Integration tests in ASP.NET Core](https://learn.microsoft.com/aspnet/core/test/integration-tests)
- [Testcontainers for .NET](https://dotnet.testcontainers.org/)
- [Vitest guide](https://vitest.dev/guide/)
