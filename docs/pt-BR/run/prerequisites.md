# O que instalar

::: tip Em resumo
O NCafe precisa de até cinco ferramentas na sua máquina: o .NET SDK, o Node.js, o Docker, o Aspire CLI e o Git. Esta
página diz para que serve cada uma, como instalar e como conferir se está funcionando. Quais delas você precisa depende
de como você vai rodar o NCafe.
:::

## As ferramentas num relance {#the-tools-at-a-glance}

| Ferramenta | Versão | Para que o NCafe usa |
|---|---|---|
| [.NET SDK](#net-sdk) | 11 | Compila e roda os serviços em C#: as três APIs, os três workers, o gateway e o app Aspire. |
| [Node.js](#node-js) | 24 | Roda o servidor de desenvolvimento da interface web e instala os pacotes dela. |
| [Docker](#docker) | Docker Desktop ou outro Docker engine | Roda KurrentDB, RabbitMQ e Redis em contêineres e, com o Docker Compose, também os serviços. |
| [Aspire CLI](#aspire-cli) | 17 | Sobe o sistema inteiro com um comando e oferece um painel para você acompanhar. |
| [Git](#git) | Qualquer versão recente | Baixa o código. |

Você não precisa das cinco para todos os jeitos de rodar o NCafe:

| Como você roda | .NET SDK | Node.js | Docker | Aspire CLI | Git |
|---|---|---|---|---|---|
| [Com Aspire](/pt-BR/run/aspire), o jeito mais fácil | sim | sim | sim | sim | sim |
| [Com Docker Compose](/pt-BR/run/docker) | sim | só para a variante Vite | sim | não | sim |
| [Cada peça por conta própria](/pt-BR/run/standalone) | sim | sim | sim | não | sim |
| [Num servidor, com o Berthy](/pt-BR/run/berthy) | não | não | não | não | sim |

O Docker Compose ainda precisa do .NET SDK porque um script publica os serviços na sua máquina antes de o Docker
empacotá-los em imagens. Ele não precisa do Node.js, porque a imagem da interface web instala e compila os pacotes dela
dentro do Docker.

Publicar com o Berthy só precisa do Git e do CLI do Berthy na sua máquina. As imagens vêm dos workflows do repositório,
e o Berthy instala o Docker no servidor. [Publique com o Berthy](/pt-BR/run/berthy#before-you-start) lista o que o
servidor precisa.

Um editor é opcional. Visual Studio, Visual Studio Code e JetBrains Rider abrem a solution `NCafe.slnx`.

## .NET SDK {#net-sdk}

O [.NET SDK](https://learn.microsoft.com/dotnet/core/sdk) é o conjunto de ferramentas que compila e roda código C#. O
NCafe usa o .NET 11. O [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json) do repositório pede o
SDK `11.0.100` e aceita qualquer SDK 11.0 mais novo, então um patch posterior também funciona.

Instale pela [página de download do .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0). Depois confira:

```sh
dotnet --list-sdks
```

Deve aparecer uma linha que começa com `11.0.`.

## Node.js {#node-js}

O [Node.js](https://nodejs.org/) roda JavaScript fora do navegador. A interface web do NCafe é um app
[React](https://react.dev/), e o servidor de desenvolvimento dela, o [Vite](https://vite.dev/), roda no Node.js. O
Node.js vem com o [npm](https://docs.npmjs.com/about-npm), a ferramenta que baixa os pacotes da interface web. As
verificações automáticas do NCafe no GitHub, a [integração contínua](/pt-BR/contributing/ci), e a imagem Docker da
interface web usam o Node.js 24.

Instale pela [página de download do Node.js](https://nodejs.org/en/download). Depois confira:

```sh
node --version
npm --version
```

O primeiro comando deve mostrar uma versão que começa com `v24`.

## Docker {#docker}

Um [contêiner](https://docs.docker.com/get-started/docker-overview/) é um programa empacotado que roda isolado do resto
da sua máquina, com tudo de que precisa dentro dele. O [Docker](https://www.docker.com/) roda contêineres. O
[Docker Compose](https://docs.docker.com/compose/) sobe vários contêineres de uma vez a partir de um arquivo. O NCafe
roda KurrentDB, RabbitMQ e Redis como contêineres em todas as formas de execução, então você não instala esses três.

No Windows e no macOS, instale o [Docker Desktop](https://docs.docker.com/desktop/). No Linux, você pode instalar o
[Docker Engine](https://docs.docker.com/engine/install/) e o
[plugin do Compose](https://docs.docker.com/compose/install/linux/) no lugar dele. Depois confira se o Docker está
instalado e rodando:

```sh
docker --version
docker compose version
docker info
```

O `docker info` mostra detalhes sobre o engine. Se ele mostrar um erro, abra o Docker Desktop ou inicie o serviço do
Docker e tente de novo.

::: info Podman no lugar do Docker
O Aspire também suporta o [Podman](https://podman.io/). Defina a variável de ambiente `ASPIRE_CONTAINER_RUNTIME` como
`podman`. A documentação do Aspire pede que você instale só um runtime de contêiner. Os comandos do Compose neste site
usam `docker compose`.
:::

## Aspire CLI {#aspire-cli}

O [Aspire](https://aspire.dev/) é um conjunto de ferramentas para rodar na sua própria máquina uma aplicação feita de
muitos programas. O Aspire CLI é a ferramenta de linha de comando dele. No NCafe, ele sobe cada contêiner e serviço na
ordem certa e mostra um link para o painel do Aspire, onde você acompanha logs e traces. O NCafe usa o Aspire 17.

Instale com o script oficial:

::: code-group
```powershell [PowerShell]
irm https://aspire.dev/install.ps1 | iex
```
```sh [Bash]
curl -sSL https://aspire.dev/install.sh | bash
```
:::

A [página de instalação](https://aspire.dev/get-started/install-cli/) lista outros jeitos, por exemplo:

```sh
dotnet tool install -g Aspire.Cli
```

Depois confira. Se o comando não for encontrado, abra um terminal novo para ele pegar o `PATH` atualizado.

```sh
aspire --version
```

Ele mostra uma versão como `17.0.0+` seguida do id de um commit. O `aspire doctor` confere toda a sua configuração,
incluindo o Docker, e avisa o que estiver faltando.

## Git {#git}

O [Git](https://git-scm.com/) guarda o histórico do código e o baixa do GitHub. Instale pela
[página de download do Git](https://git-scm.com/downloads). No Windows, o Git for Windows também instala o Git Bash, um
terminal que roda o script `build.sh` do repositório e os comandos Bash deste site.

Confira, depois baixe o NCafe:

```sh
git --version
git clone https://github.com/fredimachado/NCafe.git
cd NCafe
```

Rode todos os comandos das próximas páginas a partir desta pasta `NCafe`, a raiz do repositório, a menos que a página
diga outra coisa.

<div class="deeper">

**Para ir mais fundo:** [Rode com o Aspire](/pt-BR/run/aspire) sobe tudo com um comando.

</div>

## Saiba mais {#learn-more}

- Microsoft, [.NET SDK overview](https://learn.microsoft.com/dotnet/core/sdk)
- Microsoft, [Select the .NET version to use with global.json](https://learn.microsoft.com/dotnet/core/tools/global-json)
- Docker, [Get Docker](https://docs.docker.com/get-started/get-docker/)
- Aspire, [Prerequisites](https://aspire.dev/get-started/prerequisites/)
