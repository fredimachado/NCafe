# Continuous integration

::: tip In short
GitHub runs NCafe's checks for you. Every pull request to `main` is built and tested. Every push to `main` tests the
part that changed, builds its Docker images and pushes them to GitHub's container registry. Changes to this site are
built on pull requests and published to GitHub Pages from `main`.
:::

## What CI is

[Continuous integration](https://en.wikipedia.org/wiki/Continuous_integration), or CI, means that every change is
built and tested by a machine as soon as someone pushes it. Think of a café where every new recipe is made once in the
back kitchen before it goes on the menu. A recipe that fails there never reaches a customer.

NCafe's CI runs on [GitHub Actions](https://docs.github.com/actions). A few words you will see on this page:

- A **pull request** is a request to merge the changes on a branch into `main`. Reviewers and CI check it first.
- A **workflow** is a [YAML](https://en.wikipedia.org/wiki/YAML) file in
  [`.github/workflows`](https://github.com/fredimachado/NCafe/tree/main/.github/workflows) that says what to run and
  when.
- A **trigger** is the event that starts a workflow, such as a pull request or a push to `main`. A `paths` filter
  limits it to changes in certain files.
- A **job** is a list of steps that runs on a fresh virtual machine, the **runner**. NCafe's jobs all use
  `ubuntu-latest`, which comes with Docker installed.
- A **step** runs one command, or a ready-made **action** such as `actions/checkout`, which fetches the code.
- An **artifact** is a file a run keeps for you to download afterwards, such as test results.

## NCafe's workflows

| File | Name on GitHub | Starts on | What it does |
|---|---|---|---|
| [`pr.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/pr.yml) | PRs | A pull request to `main` | Builds and tests all .NET projects, lints, tests and builds the web UI |
| [`admin-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/admin-api.yml) | Admin API | A push to `main` that touches Admin | Tests Admin and the shared code in `src/Common`, pushes the Admin API and worker images |
| [`cashier-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/cashier-api.yml) | Cashier API | A push to `main` that touches Cashier | Tests Cashier and the shared code in `src/Common`, pushes the Cashier API and worker images |
| [`barista-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/barista-api.yml) | Barista API | A push to `main` that touches Barista | Tests Barista and the shared code in `src/Common`, pushes the Barista API and worker images |
| [`gateway.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/gateway.yml) | Gateway | A push to `main` that touches the gateway | Tests the gateway, pushes its image |
| [`web-ui.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/web-ui.yml) | Web UI | A push to `main` that touches the web UI | Tests the web UI, pushes its image |
| [`docs.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) | Docs | A pull request or a push to `main` that touches the docs | Builds this site, and publishes it from `main` |

Every workflow except `pr.yml` also has a `workflow_dispatch` trigger. That adds a **Run workflow** button on the
workflow's page in the **Actions** tab, so you can
[start it by hand](https://docs.github.com/actions/how-tos/manage-workflow-runs/manually-run-a-workflow).

```mermaid
flowchart LR
  PR["Pull request<br/>to main"] --> PRs["PRs<br/>build and test"]
  PR --> DocsPR["Docs<br/>build only"]
  Main["Push to main"] --> Svc["Admin API, Cashier API,<br/>Barista API, Gateway, Web UI"]
  Main --> DocsMain["Docs<br/>build and deploy"]
  Svc --> GHCR[("ghcr.io images")]
  DocsMain --> Pages[("GitHub Pages")]
```

## Pull requests run `pr.yml`

The PRs workflow runs on every pull request to `main`. It skips a pull request whose changes are all in `.md`,
`.gitignore` or `.gitattributes` files, so a change to the docs pages alone runs only the Docs workflow.

It has two jobs that run side by side:

- `build` installs the .NET SDK version from `global.json`, then runs `dotnet restore`, a Release `dotnet build`, and
  `dotnet test` over the whole solution. That includes the Testcontainers tests, which start KurrentDB, Redis and
  RabbitMQ in Docker on the runner. It uploads the test results as an artifact named `TestResults`, even when a test
  failed.
- `web-ui` installs Node.js 24 and, in `src/UI/NCafe.Web`, runs `npm ci`, `npm run lint`, `npm test` and
  `npm run build`.

A pull request should be green on both before it is merged. [Run the checks](/contributing/checks) gives the same
commands for your machine.

## Pushes to `main` run one workflow per part

When a change lands on `main`, each workflow whose `paths` match the change runs. Each one tests its part, then builds
and pushes [Docker](https://docs.docker.com/) images to the
[GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry),
`ghcr.io`. An image is a packaged program, with everything it needs to run, that Docker can start as a container.

Every workflow also runs when its own workflow file, `global.json` or a `Directory.*.props` file changes. The other
paths are:

| Workflow | Other paths that start it | Tag prefix | Images it pushes |
|---|---|---|---|
| Admin API | `src/Admin/**`, `src/Common/**`, `src/Aspire/NCafe.ServiceDefaults/**`, `contracts/**` | `adm-` | `ghcr.io/fredimachado/ncafe-admin-api`, `ghcr.io/fredimachado/ncafe-admin-worker` |
| Cashier API | `src/Cashier/**`, `src/Common/**`, `src/Aspire/NCafe.ServiceDefaults/**`, `contracts/**` | `cas-` | `ghcr.io/fredimachado/ncafe-cashier-api`, `ghcr.io/fredimachado/ncafe-cashier-worker` |
| Barista API | `src/Barista/**`, `src/Common/**`, `src/Aspire/NCafe.ServiceDefaults/**`, `contracts/**` | `bar-` | `ghcr.io/fredimachado/ncafe-barista-api`, `ghcr.io/fredimachado/ncafe-barista-worker` |
| Gateway | `src/Gateway/**`, `src/Aspire/NCafe.ServiceDefaults/**` | `gw-` | `ghcr.io/fredimachado/ncafe-gateway` |
| Web UI | `src/UI/**` | `ui-` | `ghcr.io/fredimachado/ncafe-web-ui` |

So a change in `src/Common` runs the three API workflows but not the gateway's, which uses no Common project. A change
to a pact in `contracts/` runs the same three, because each of them sends or receives messages.
[Change a message contract](/contributing/contracts) explains why.

### The steps of a .NET service workflow

Admin API, Cashier API, Barista API and Gateway follow the same steps:

1. Check out the full git history (`fetch-depth: 0`), so the tags are there.
2. Install the .NET SDK from `global.json`, and the `minver-cli` tool, version 5.0.0.
3. Work out the version from the latest tag with the workflow's prefix. See [Versions and tags](#versions-and-tags).
4. Restore the packages and run the tests in Release. See [the test step](#the-test-step) below.
5. Upload the test results as the `TestResults` artifact, even when a test failed.
6. Build in Release, then `dotnet publish` each project that becomes an image into an `output` folder inside it. For
   a service that is the API and the worker. For the gateway it is the gateway alone.
7. Log in to `ghcr.io` with the run's own `GITHUB_TOKEN`. The job has the `packages: write` permission for this.
8. Build each image from its project folder and push it, tagged with the version.

The .NET Dockerfiles do not compile anything. They start from `mcr.microsoft.com/dotnet/aspnet:11.0-alpine` and copy
the `output` folder in. That is why the workflow publishes before it builds the images.

### The test step

The four workflows run the same test script from the repository root. It runs `dotnet test -c Release` on each test
project of the service, `src/<Service>/*.Tests/*.csproj`. A failing project does not stop the others: the step fails
at the end, so one run shows every failure.

Admin API, Cashier API and Barista API also test the shared code, `src/Common/*.Tests/*.csproj`, because their images
contain `NCafe.Infrastructure` and `NCafe.Core`. So `NCafe.Infrastructure.Tests` and `NCafe.Common.Tests` run whenever
one of those images is built. The gateway uses no Common project, so its workflow tests only `src/Gateway/*.Tests`.
Every pull request runs all of them through `pr.yml`.

::: details Deeper: code coverage
Each `dotnet test` also asks [coverlet](https://github.com/coverlet-coverage/coverlet) for
[code coverage](https://en.wikipedia.org/wiki/Code_coverage) with `--collect "XPlat Code Coverage"`. Every test
project references `coverlet.collector`, which writes one Cobertura file per project into the `TestResults` artifact.
Nothing reads the files yet. Download the artifact to look at them.
:::

### The web UI workflow

The Web UI workflow installs .NET only to run `minver-cli`. In `src/UI/NCafe.Web` it then runs `npm ci` and
`npm test`. It does not run the linter. Only `pr.yml` does. Then it builds the image from
[`src/UI/NCafe.Web/Dockerfile`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/Dockerfile) in two
stages. The first stage, on `node:24-alpine`, runs `npm ci` and `npm run build`. The second, on `nginx:1.30-alpine`,
serves the built files.

## Versions and tags

Each image is tagged with a version number in [semantic versioning](https://semver.org/) form,
`MAJOR.MINOR.PATCH`, such as `0.1.0`. The versions come from
[git tags](https://git-scm.com/book/en/v2/Git-Basics-Tagging), labels that point at one commit. The tool
[MinVer](https://github.com/adamralph/minver) reads them.

Each part has its own **tag prefix**, so the five parts get their own version numbers in one repository. The Admin API
workflow runs `minver -p alpha -t adm-`, which looks only at tags that start with `adm-`:

| Situation | Version |
|---|---|
| The commit has the tag `adm-0.2.0` | `0.2.0` |
| The latest `adm-` tag is `adm-0.1.0`, 127 commits back | `0.1.1-alpha.127` |
| There is no tag with the prefix | `0.0.0-alpha.` plus the number of commits since the first one |

The repository has the tags `adm-0.1.0`, `bar-0.1.0` and `cas-0.1.0`. There are no `gw-` or `ui-` tags yet, so the
gateway and web UI images get `0.0.0-alpha` versions.

To publish a release version, tag the latest commit on `main` and push the tag, then start the workflow by hand on
`main`. A tag on an older commit gives a pre-release version instead, because MinVer counts the commits after it. A
tag push on its own does not start these workflows, because their `push` trigger only lists the `main` branch:

```sh
git tag adm-0.2.0
git push origin adm-0.2.0
```

::: details Deeper: the version inside the assemblies
The workflow writes the version into two environment variables, `VERSION` for the image tag and
`MINVERVERSIONOVERRIDE` for the build. [`Directory.Build.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Build.props)
adds the MinVer package to every project whose name ends in `.Api`, `.Worker` or `.Gateway`. MinVer reads the
override, so the assemblies inside the image carry the same version as its tag.
:::

## The Docs workflow

[`docs.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) builds this site with
[VitePress](https://vitepress.dev/). It starts on a pull request or a push to `main` that touches `docs/**`,
`images/**` or the workflow file, and it can be started by hand.

- The `build` job checks out the full history, because each page shows when it was last updated. In `docs/` it
  installs Node.js 24, runs `npm ci` and `npm run build`. The build copies `images/` into the site first. VitePress
  fails the build on a dead internal link, so a pull request with a broken link fails this check.
- Off pull requests, `build` also uploads `docs/.vitepress/dist` as the site artifact.
- The `deploy` job runs only off pull requests, after `build`. It publishes the artifact to
  [GitHub Pages](https://docs.github.com/pages) with `actions/deploy-pages`. It needs the `pages: write` and
  `id-token: write` permissions, and it runs in the `github-pages` environment, which links the run to the site's
  address.

The deploy job is in the `pages` [concurrency](https://docs.github.com/en/actions/concepts/workflows-and-actions/concurrency)
group with `cancel-in-progress: false`. Only one deployment runs at a time, and a newer one waits instead of
canceling one that is halfway done. [Edit this site](/contributing/docs#how-the-site-is-published) covers the one-time
Pages setting.

## When a run fails

1. Open the run from the pull request's checks, or from the **Actions** tab.
2. Read the run summary. The `GitHubActions` test logger writes the passed, failed and skipped tests there.
3. Open the failed step's log for the error. For test failures, download the `TestResults` artifact. It holds a
   `.trx` file and an HTML report per test project.
4. Run the same check on your machine with the commands in [Run the checks](/contributing/checks), fix it, and push
   again. The workflow runs again on the new commit.

<div class="deeper">

**Go deeper:** [Run the checks](/contributing/checks) lists every kind of test and how to run one project.
[Change a message contract](/contributing/contracts) explains the contract tests that run in these workflows.

</div>

## Learn more

- GitHub, [Understanding GitHub Actions](https://docs.github.com/actions)
- GitHub, [Workflow syntax](https://docs.github.com/actions/writing-workflows/workflow-syntax-for-github-actions)
- GitHub, [Events that trigger workflows](https://docs.github.com/actions/using-workflows/events-that-trigger-workflows)
- [MinVer on GitHub](https://github.com/adamralph/minver)
