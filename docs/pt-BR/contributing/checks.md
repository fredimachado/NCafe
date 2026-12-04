# Rode as verificações

::: tip Em resumo
Antes de abrir um pull request, rode as mesmas verificações que o GitHub roda nele na CI, sigla em inglês para
integração contínua. Faça o build e teste a solução .NET, depois rode o lint, os testes e o build da web UI. Esta página
traz os comandos exatos do workflow de pull request, explica os tipos de testes que o NCafe tem e onde eles ficam, e
mostra como rodar só uma parte deles.
:::

## O que são as verificações {#what-the-checks-are}

Uma **verificação** (check) é um comando que passa ou falha sem que ninguém precise olhar o app. O NCafe tem três tipos:

- Um [build](https://en.wikipedia.org/wiki/Software_build) transforma o código em programas. Ele falha em qualquer erro
  de compilação e, no NCafe, também em qualquer aviso do compilador, porque o
  [`Directory.Build.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Build.props) define
  `TreatWarningsAsErrors`.
- Um **teste** roda um pedaço do código e confere o resultado. O NCafe tem 12 projetos de teste .NET e um conjunto de
  testes da web UI, desde pequenos testes unitários até testes contra bancos de dados reais em contêineres.
- Um [linter](https://en.wikipedia.org/wiki/Lint_(software)) lê o código da web UI e aponta erros e padrões arriscados
  sem executá-lo.

Um [pull request](https://docs.github.com/pull-requests/collaborating-with-pull-requests/proposing-changes-to-your-work-with-pull-requests/about-pull-requests)
pede para fazer merge das suas mudanças na `main`. O [workflow de pull request](/pt-BR/contributing/ci) roda todas
essas verificações em cada pull request para a `main`. Rodá-las antes na sua máquina poupa uma ida e volta.

## O que você precisa {#what-you-need}

- O SDK do .NET 11, versão 11.0.100 ou uma versão 11.0 mais recente. O [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json)
  fixa essa versão.
- O [Docker](https://docs.docker.com/), rodando. O Docker executa programas em contêineres. Os testes em
  `NCafe.Infrastructure.Tests` sobem o KurrentDB, o Redis e o RabbitMQ em contêineres com o
  [Testcontainers](https://dotnet.testcontainers.org/).
- O [Node.js](https://nodejs.org/) 24, para a web UI.

[O que instalar](/pt-BR/run/prerequisites) traz os detalhes.

## As verificações do .NET {#the-net-checks}

Rode estes comandos na raiz do repositório. Eles baixam os pacotes do [NuGet](https://www.nuget.org/), fazem o build de
todos os projetos em modo Release, o build otimizado que o workflow de pull request usa, e rodam todos os projetos de
teste da solução:

```sh
dotnet restore
dotnet build -c Release --no-restore -p:CopyLocalLockFileAssemblies=true
dotnet test -c Release --no-build
```

`--no-restore` e `--no-build` pulam o trabalho que o passo anterior já fez. Uma execução do `dotnet test` imprime um
resumo por projeto de teste e falha se algum teste falhar.

Para ficar idêntico à CI, adicione os mesmos loggers e opções do
[`pr.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/pr.yml). Só as quebras de linha mudam
entre os shells:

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

Os loggers `trx` e `html` gravam arquivos de resultado em `./TestResults`. `--blame` registra qual teste estava
rodando se um processo de teste travar. O logger `GitHubActions` escreve o resumo que você vê em uma execução do
workflow.

::: details Para ir mais fundo: por que `-p:` e não `/p:`
O `pr.yml` escreve a propriedade de build como `/p:CopyLocalLockFileAssemblies=true`. No Windows, o Git Bash transforma
um argumento que começa com `/` em um caminho do Windows, e isso o quebra. `-p:` significa a mesma coisa para o
`dotnet` e funciona em qualquer shell.
:::

## As verificações da web {#the-web-checks}

Rode estes comandos em `src/UI/NCafe.Web`. Eles são iguais no Bash e no PowerShell:

```sh
npm ci
npm run lint
npm test
npm run build
```

| Comando | O que faz |
|---|---|
| `npm ci` | Instala do zero as versões exatas dos pacotes que estão no `package-lock.json`. |
| `npm run lint` | Roda o [ESLint](https://eslint.org/docs/latest/) no código TypeScript e React. |
| `npm test` | Roda cada teste do [Vitest](https://vitest.dev/guide/) uma vez (`vitest run`). |
| `npm run build` | Verifica os tipos do código com `tsc -b`, o compilador do TypeScript, e depois faz o build do app com o [Vite](https://vite.dev/) em `dist/`. |

## Os tipos de testes {#the-kinds-of-tests}

| Tipo | O que verifica | Onde fica | Precisa de Docker |
|---|---|---|---|
| Testes unitários de domínio | Agregados, handlers de comandos e consultas, mappers do outbox e a projeção do Cashier. | `src/*/NCafe.*.Domain.Tests` | Não |
| Testes de infraestrutura | O repositório do KurrentDB, as projeções, o relay do outbox, o publicador e o consumidor do RabbitMQ, os stores do Redis e o backplane do SignalR. | `src/Common/NCafe.Infrastructure.Tests` | Sim, na maioria |
| Testes de API | Os endpoints de cada API, os status codes, os formatos de JSON e os assinantes de mensagens. | `src/*/NCafe.*.Api.Tests` | Não |
| Testes de worker | O que cada worker registra e os mapeamentos das suas projeções. | `src/*/NCafe.*.Worker.Tests` | Não |
| Testes do gateway | Roteamento, CORS, verificação de origem e reaproveitamento de conexões. | `src/Gateway/NCafe.Gateway.Tests` | Não |
| Testes de contrato | Que o remetente e o destinatário de cada mensagem concordam. | Pasta `Contracts` de cada projeto `*.Api.Tests` | Não |
| Teste de arquitetura | Que todo tipo de `NCafe.Infrastructure`, exceto `DependencyRegistration`, é internal. | `src/Common/NCafe.Common.Tests/Architecture` | Não |
| Testes da web UI | As telas, o cliente da API, o carregador de configuração e a lógica de cache. | `src/UI/NCafe.Web/src/**/*.test.ts(x)` e `vite.config.test.ts` | Não |

### Testes unitários {#unit-tests}

Um [teste unitário](https://en.wikipedia.org/wiki/Unit_testing) verifica um pedaço pequeno de código isoladamente. Os
projetos de teste de domínio testam agregados, como o `Order` do Cashier, e os handlers de comandos, com fakes do
[FakeItEasy](https://fakeiteasy.github.io/) no lugar do repositório e do gateway de pagamento. Todos os testes .NET
usam [xUnit](https://xunit.net/), e a maioria usa [Shouldly](https://github.com/shouldly/shouldly) nas asserções.

### Testes de integração com Testcontainers {#integration-tests-with-testcontainers}

Um [teste de integração](https://en.wikipedia.org/wiki/Integration_testing) verifica o código junto com a coisa real
com que ele conversa. O `NCafe.Infrastructure.Tests` sobe `docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1`,
`redis:8.10` e `rabbitmq:4.4-management` em contêineres pelo Testcontainers, roda o código real de KurrentDB, Redis e
RabbitMQ contra eles e remove os contêineres no final. As fixtures ficam na pasta `Fixtures` dele. Este é o único
projeto que precisa de Docker.

### Testes de API com `WebApplicationFactory` {#api-tests-with-webapplicationfactory}

O [`WebApplicationFactory`](https://learn.microsoft.com/aspnet/core/test/integration-tests) roda o `Program.cs` real de
uma API em memória, e o teste manda requisições HTTP para ela sem passar pela rede. As factories, como
`CashierWebApplicationFactory`, mudam para o ambiente `Tests` e trocam o repositório, os modelos de leitura e a conexão
com o RabbitMQ por fakes. Os testes do worker e do gateway usam a mesma ferramenta. Os testes do gateway apontam para
serviços upstream falsos.

### Testes de contrato {#contract-tests}

As pastas `Contracts` guardam os testes [Pact](https://docs.pact.io/) que verificam cada mensagem entre os serviços.
Eles não precisam de broker. Veja [testes de contrato](/pt-BR/concepts/contract-testing) e
[mude um contrato de mensagem](/pt-BR/contributing/contracts).

### Teste de arquitetura {#architecture-test}

O `NCafe.Common.Tests` tem uma regra, escrita com [ArchUnitNET](https://archunitnet.readthedocs.io/). Todo tipo em
`NCafe.Infrastructure`, exceto `DependencyRegistration`, tem que ser internal. Isso faz os serviços programarem contra
as interfaces de `NCafe.Core`. Veja [Clean Architecture](/pt-BR/concepts/clean-architecture).

### Testes da web UI {#web-ui-tests}

Os testes da web UI usam o Vitest com o [jsdom](https://github.com/jsdom/jsdom), uma página de navegador simulada, e a
[Testing Library](https://testing-library.com/docs/react-testing-library/intro/), que renderiza componentes e clica
neles como um usuário faria. Eles trocam o `fetch` por um stub que devolve objetos `Response` reais, e os testes da
página Barista trocam o cliente SignalR por um fake, então nenhum serviço do NCafe precisa estar rodando. Um teste, o
`vite.config.test.ts`, sobe um servidor de desenvolvimento Vite real para verificar o `/config.json` que ele serve sob o
Aspire. Cada arquivo de teste fica ao lado do código que testa.

## Rode só uma parte dos testes {#run-only-part-of-the-tests}

Passe a pasta de um projeto para o `dotnet test` para rodar só esse projeto:

```sh
dotnet test src/Cashier/NCafe.Cashier.Domain.Tests
```

Adicione `--filter` para rodar só alguns testes. `FullyQualifiedName~` casa com parte do nome do namespace, da classe
ou do método ([mais opções de filtro](https://learn.microsoft.com/dotnet/core/testing/selective-unit-tests)):

```sh
dotnet test src/Cashier/NCafe.Cashier.Domain.Tests --filter "FullyQualifiedName~OrderTests"
dotnet test src/Cashier/NCafe.Cashier.Api.Tests --filter "FullyQualifiedName~Contracts"
```

Se o Docker não estiver rodando, rode um por um os projetos que você mudou e deixe de fora o
`NCafe.Infrastructure.Tests`. Todos os outros projetos rodam sem Docker.

Na web UI, passe o caminho de um arquivo para o Vitest, ou inicie-o em modo watch, que roda os testes de novo quando
você salva:

```sh
npx vitest run src/features/cashier/cart.test.ts
npx vitest
```

Esses comandos são iguais no Bash e no PowerShell.

<div class="deeper">

**Para ir mais fundo:** [Integração contínua](/pt-BR/contributing/ci) mostra qual workflow roda cada uma dessas
verificações, e quando.

</div>

## Saiba mais {#learn-more}

- Microsoft, [`dotnet test`](https://learn.microsoft.com/dotnet/core/tools/dotnet-test)
- Microsoft, [Integration tests in ASP.NET Core](https://learn.microsoft.com/aspnet/core/test/integration-tests)
- [Testcontainers for .NET](https://dotnet.testcontainers.org/)
- [Vitest guide](https://vitest.dev/guide/)
