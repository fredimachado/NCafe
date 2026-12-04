# What to install

::: tip In short
NCafe needs up to five tools on your machine: the .NET SDK, Node.js, Docker, the Aspire CLI and Git. This page says
what each one is for, how to install it and how to check that it works. Which ones you need depends on how you run
NCafe.
:::

## The tools at a glance

| Tool | Version | What NCafe uses it for |
|---|---|---|
| [.NET SDK](#net-sdk) | 11 | Builds and runs the C# services: the three APIs, the three workers, the gateway and the Aspire app. |
| [Node.js](#node-js) | 24 | Runs the web UI's development server and installs its packages. |
| [Docker](#docker) | Docker Desktop or another Docker engine | Runs KurrentDB, RabbitMQ and Redis in containers, and with Docker Compose the services too. |
| [Aspire CLI](#aspire-cli) | 17 | Starts the whole system with one command and gives you a dashboard to watch it. |
| [Git](#git) | Any recent version | Downloads the code. |

You do not need all five for every way of running NCafe:

| How you run it | .NET SDK | Node.js | Docker | Aspire CLI | Git |
|---|---|---|---|---|---|
| [With Aspire](/run/aspire), the easiest way | yes | yes | yes | yes | yes |
| [With Docker Compose](/run/docker) | yes | only for the Vite variant | yes | no | yes |
| [Each piece yourself](/run/standalone) | yes | yes | yes | no | yes |
| [On a server, with Berthy](/run/berthy) | no | no | no | no | yes |

Docker Compose still needs the .NET SDK because a script publishes the services on your machine before Docker packs
them into images. It does not need Node.js, because the web UI image installs and builds its packages inside Docker.

Deploying with Berthy needs only Git and the Berthy CLI on your machine. The images come from the repository's
workflows, and Berthy installs Docker on the server. [Deploy with Berthy](/run/berthy#before-you-start) lists what the
server needs.

An editor is optional. Visual Studio, Visual Studio Code and JetBrains Rider all open the solution file `NCafe.slnx`.

## .NET SDK

The [.NET SDK](https://learn.microsoft.com/dotnet/core/sdk) is the set of tools that compiles and runs C# code. NCafe
targets .NET 11. The repository's
[`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json) asks for SDK `11.0.100` and accepts any
newer 11.0 SDK, so a later patch also works.

Install it from the [.NET 11 download page](https://dotnet.microsoft.com/download/dotnet/11.0). Then check it:

```sh
dotnet --list-sdks
```

You should see a line that starts with `11.0.`.

## Node.js

[Node.js](https://nodejs.org/) runs JavaScript outside a browser. NCafe's web UI is a [React](https://react.dev/) app,
and its development server, [Vite](https://vite.dev/), runs on Node.js. Node.js comes with
[npm](https://docs.npmjs.com/about-npm), the tool that downloads the web UI's packages. NCafe's automated checks on
GitHub, its [continuous integration](/contributing/ci), and the web UI's Docker image both use Node.js 24.

Install it from the [Node.js download page](https://nodejs.org/en/download). Then check it:

```sh
node --version
npm --version
```

The first command should print a version that starts with `v24`.

## Docker

A [container](https://docs.docker.com/get-started/docker-overview/) is a packaged program that runs isolated from the
rest of your machine, with everything it needs inside. [Docker](https://www.docker.com/) runs containers.
[Docker Compose](https://docs.docker.com/compose/) starts several containers at once from one file. NCafe runs
KurrentDB, RabbitMQ and Redis as containers in every setup, so you do not install those three yourself.

On Windows and macOS, install [Docker Desktop](https://docs.docker.com/desktop/). On Linux you can install
[Docker Engine](https://docs.docker.com/engine/install/) and the
[Compose plugin](https://docs.docker.com/compose/install/linux/) instead. Then check that Docker is installed and
running:

```sh
docker --version
docker compose version
docker info
```

`docker info` prints details about the engine. If it prints an error instead, start Docker Desktop or the Docker
service and try again.

::: info Podman instead of Docker
Aspire also supports [Podman](https://podman.io/). Set the environment variable `ASPIRE_CONTAINER_RUNTIME` to
`podman`. Aspire's documentation asks you to install only one container runtime. The Compose commands on this site use
`docker compose`.
:::

## Aspire CLI

[Aspire](https://aspire.dev/) is a set of tools for running an application made of many programs on your own machine.
The Aspire CLI is its command-line tool. In NCafe it starts every container and service in the right order and prints
a link to the Aspire dashboard, where you can watch logs and traces. NCafe uses Aspire 17.

Install it with the official script:

::: code-group
```powershell [PowerShell]
irm https://aspire.dev/install.ps1 | iex
```
```sh [Bash]
curl -sSL https://aspire.dev/install.sh | bash
```
:::

The [install page](https://aspire.dev/get-started/install-cli/) lists other ways, for example:

```sh
dotnet tool install -g Aspire.Cli
```

Then check it. If the command is not found, open a new terminal so it picks up the updated `PATH`.

```sh
aspire --version
```

It prints a version such as `17.0.0+` followed by a commit id. `aspire doctor` checks your whole setup, Docker
included, and reports anything missing.

## Git

[Git](https://git-scm.com/) keeps the history of the code and downloads it from GitHub. Install it from the
[Git download page](https://git-scm.com/downloads). On Windows, Git for Windows also installs Git Bash, a terminal that
runs the repository's `build.sh` script and the Bash commands on this site.

Check it, then download NCafe:

```sh
git --version
git clone https://github.com/fredimachado/NCafe.git
cd NCafe
```

Run every command on the next pages from this `NCafe` folder, the repository root, unless a page says otherwise.

<div class="deeper">

**Go deeper:** [Run with Aspire](/run/aspire) starts everything with one command.

</div>

## Learn more

- Microsoft, [.NET SDK overview](https://learn.microsoft.com/dotnet/core/sdk)
- Microsoft, [Select the .NET version to use with global.json](https://learn.microsoft.com/dotnet/core/tools/global-json)
- Docker, [Get Docker](https://docs.docker.com/get-started/get-docker/)
- Aspire, [Prerequisites](https://aspire.dev/get-started/prerequisites/)
