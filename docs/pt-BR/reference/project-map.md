# Mapa do projeto

::: tip Em resumo
O NCafe é um único repositório Git com 27 projetos .NET, um app React, contratos de mensagens, duas pequenas ferramentas
e este site. Esta página lista cada pasta com o seu papel em uma linha, para você achar onde mora cada parte do NCafe.
Ela também mostra que tipo de código vai em qual pasta dentro de um serviço.
:::

## Como o repositório está organizado {#how-the-repository-is-laid-out}

Um [repositório](https://en.wikipedia.org/wiki/Repository_(version_control)) é a pasta que o Git acompanha, com todo o
histórico. O NCafe guarda tudo em um único repositório. Isso inclui os três serviços, o código compartilhado, a web UI,
os testes, os scripts de build e a documentação. Um único commit pode mudar um serviço e os testes dele juntos.

O código .NET é dividido em [projetos](https://learn.microsoft.com/dotnet/core/project-sdk/overview). Um projeto é um
arquivo `.csproj` mais o código ao lado dele, e o build dele gera um assembly (uma `.dll`). O arquivo de solução
`NCafe.slnx` lista todos os projetos .NET, para que `dotnet build` e `dotnet test` na raiz alcancem todos eles. A web UI
não é um projeto .NET, então a solução não a lista.

Esta página cita muitas ferramentas. Se alguma for nova para você, a [stack de tecnologia](/pt-BR/reference/tech-stack)
diz o que ela é e o que o NCafe faz com ela.

```mermaid
flowchart LR
  root["Raiz do repositório"]
  src["src/<br/>todo o código"]
  contracts["contracts/<br/>pacts das mensagens"]
  tools["tools/<br/>scripts de diagramas, GIF e ícones"]
  images["images/<br/>diagramas e capturas de tela"]
  docs["docs/<br/>este site"]
  gh[".github/workflows/<br/>CI"]
  root --> src & contracts & tools & images & docs & gh
```

## Arquivos na raiz {#files-at-the-root}

| Arquivo | Papel |
|---|---|
| [`NCafe.slnx`](https://github.com/fredimachado/NCafe/blob/main/NCafe.slnx) | O arquivo de solução. Ele lista todos os projetos .NET, agrupados por serviço. |
| [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json) | Fixa a versão do .NET SDK que faz o build do código. |
| [`Directory.Build.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Build.props) | Configurações para todos os projetos: `net11.0`, warnings como erros e, nos projetos que viram imagens, o [MinVer](/pt-BR/contributing/ci#versions-and-tags), que tira os números de versão das tags do Git. |
| [`Directory.Packages.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Packages.props) | A versão de cada pacote [NuGet](https://www.nuget.org/), em um só lugar. Veja a [stack de tecnologia](/pt-BR/reference/tech-stack). |
| [`aspire.config.json`](https://github.com/fredimachado/NCafe/blob/main/aspire.config.json) | Diz à CLI do [Aspire](/pt-BR/run/aspire) onde fica o projeto do AppHost. |
| [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) | Arquivo do [Docker Compose](/pt-BR/run/docker) para KurrentDB, RabbitMQ e Redis. |
| [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) | Arquivo do Docker Compose para as três APIs, os três workers, o gateway e a web UI. |
| [`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local) | Connection strings e URLs do gateway para os containers do Compose. |
| [`.berthy/`](https://github.com/fredimachado/NCafe/tree/main/.berthy) | Os manifestos do [Berthy](/pt-BR/run/berthy) e os arquivos do Compose dos bancos de dados, que publicam o NCafe num servidor. |
| [`Build.ps1`](https://github.com/fredimachado/NCafe/blob/main/Build.ps1), [`build.sh`](https://github.com/fredimachado/NCafe/blob/main/build.sh) | Publicam as APIs, os workers e o gateway em pastas `output/` antes de um build do Compose. |
| [`.editorconfig`](https://github.com/fredimachado/NCafe/blob/main/.editorconfig) | Estilo de código C# para os editores. |
| [`.gitignore`](https://github.com/fredimachado/NCafe/blob/main/.gitignore) | Arquivos que o Git ignora, como a saída do build e `node_modules/`. |
| [`README.md`](https://github.com/fredimachado/NCafe/blob/main/README.md) | A página que o GitHub mostra na página inicial do repositório. |

## Os serviços {#the-services}

[`src/Admin`](https://github.com/fredimachado/NCafe/tree/main/src/Admin),
[`src/Cashier`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier) e
[`src/Barista`](https://github.com/fredimachado/NCafe/tree/main/src/Barista) guardam um serviço cada. Os três têm os
mesmos seis projetos. Aqui estão os do Cashier. Troque o nome para os outros dois.

| Projeto | Papel |
|---|---|
| [`NCafe.Cashier.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain) | As regras de negócio: o agregado, os eventos dele, os comandos e consultas e os records das mensagens. Ele não sabe nada sobre KurrentDB, RabbitMQ ou Redis. |
| [`NCafe.Cashier.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api) | O serviço web. Ele liga os endpoints HTTP aos comandos e consultas. No Cashier e no Barista, ele também consome mensagens de outros serviços. |
| [`NCafe.Cashier.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker) | O programa em segundo plano. Ele mantém os modelos de leitura no Redis atualizados e publica as mensagens do serviço. |
| [`NCafe.Cashier.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain.Tests) | Testes de unidade do projeto Domain. As pastas dele espelham as pastas do Domain. |
| [`NCafe.Cashier.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api.Tests) | Testes que rodam a API real em memória, mais a pasta `Contracts` com os [testes de contrato](/pt-BR/concepts/contract-testing). |
| [`NCafe.Cashier.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker.Tests) | Testes do que o worker registra e dos mapeamentos das projeções dele. |

A divisão segue a [Clean Architecture](/pt-BR/concepts/clean-architecture). O Domain fica no meio, e a Api e o Worker
dependem dele, nunca o contrário. As setas abaixo significam "referencia".

```mermaid
flowchart LR
  Api["NCafe.Cashier.Api"] --> Domain["NCafe.Cashier.Domain"]
  Worker["NCafe.Cashier.Worker"] --> Domain
  Api --> Infra["NCafe.Infrastructure"]
  Worker --> Infra
  Api --> SD["NCafe.ServiceDefaults"]
  Worker --> SD
  Domain --> Core["NCafe.Core"]
  Infra --> Core
```

O `NCafe.Barista.Api` também referencia o `NCafe.Shared`, pelos tipos que ele envia para a tela do Barista.

### Dentro de um projeto Domain {#inside-a-domain-project}

Cada pasta guarda um tipo de código. Uma pasta só existe no serviço que precisa dela.

| Pasta | O que vai nela | Exemplo |
|---|---|---|
| `Entities` | O [agregado](https://martinfowler.com/bliki/DDD_Aggregate.html), o objeto cujos métodos verificam as regras e geram eventos. | `Order.cs` no Cashier, `BaristaOrder.cs` no Barista, `Product.cs` no Admin |
| `Events` | Um record por [evento](/pt-BR/concepts/event-sourcing), os fatos que o agregado armazena no KurrentDB. | `OrderPlaced.cs`, `ProductChanged.cs` |
| `Commands` | Um arquivo por comando. Ele tem o record da requisição e o handler dele, que normalmente carrega o agregado, chama o agregado e o salva. | `PlaceOrder.cs` tem `PlaceOrder` e `PlaceOrderHandler` |
| `Queries` | Um arquivo por consulta. Ele tem o record da requisição e o handler que lê um modelo de leitura. | `GetOrders.cs`, `GetReadyOrders.cs` |
| `ReadModels` | Os formatos de dados que as telas leem do Redis. Veja [projeções](/pt-BR/concepts/projections). | `ReadModels/Order.cs` no Cashier |
| `Messages` | As [mensagens de integração](/pt-BR/concepts/messaging) que este serviço envia, as cópias próprias das que ele recebe e o mapper do outbox que transforma eventos armazenados em mensagens. | `OrderPlacedMessage.cs`, `CashierOutboxMapper.cs` |
| `Exceptions` | Erros de domínio. Cada um deriva de uma categoria em `NCafe.Core` que decide o status HTTP. | `CannotPlaceEmptyOrderException.cs` |
| `ValueObjects` | Valores pequenos e imutáveis, com as próprias verificações. O Barista e o Cashier têm. | `Customer.cs`, `PaymentToken.cs` |
| `Payments` | Só no Cashier. A interface do gateway de pagamento e os records de cobrança e reembolso. | `IPaymentGateway.cs` |
| `Projections` | Só no Cashier. A lista de qual evento muda qual campo da visão de pedidos. O worker a roda, e os testes do Domain a reproduzem. | `OrderProjection.cs` |

### Dentro de um projeto Api {#inside-an-api-project}

| Caminho | O que vai nele |
|---|---|
| `Program.cs` | Os endpoints, os registros de dependências e as assinaturas de mensagens. |
| `Messaging/` | Assinantes de mensagens de outros serviços. O Cashier tem `ProductMessagesSubscriber` e `BaristaMessagesSubscriber`, o Barista tem `CashierMessagesSubscriber`. O Admin não recebe mensagens, então não tem nenhum. |
| `Hubs/` | Só no Barista. O hub do [SignalR](/pt-BR/concepts/real-time) que envia os pedidos para as telas do Barista. |
| `Payments/` | Só no Cashier. O `FakePaymentGateway`, o provedor de pagamento de demonstração. |
| `Properties/launchSettings.json` | A porta local e o ambiente para o `dotnet run`. |
| `appsettings.json` | Connection strings, o prefixo das chaves do Redis e, no Cashier e no Barista, o prefixo das filas do RabbitMQ. |
| `Dockerfile` | Faz o build da imagem do container a partir da pasta publicada `output/`. |

### Dentro de um projeto Worker {#inside-a-worker-project}

| Caminho | O que vai nele |
|---|---|
| `Program.cs` | Registra a projeção e o [relay do outbox](/pt-BR/concepts/outbox) deste serviço. |
| `Projections/` | O serviço em segundo plano que mapeia eventos para modelos de leitura, por exemplo `ProductProjectionService`. |
| `appsettings.json` | O stream e o grupo que o relay lê e a exchange do RabbitMQ em que ele publica. |

<div class="deeper">

**Para ir mais fundo:** [Workers](/pt-BR/services/workers) explica o que cada worker faz.

</div>

## Common {#common}

[`src/Common`](https://github.com/fredimachado/NCafe/tree/main/src/Common) guarda o código que todos os serviços
compartilham.

| Projeto ou pasta | Papel |
|---|---|
| [`NCafe.Core`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Core) | Os tipos base contra os quais todo serviço escreve código. Não tem código de banco de dados nem de rede. |
| `NCafe.Core/Domain` | `AggregateRoot`, o record base `Event` e `IEvent`. |
| `NCafe.Core/Exceptions` | As categorias de erro `NotFoundException`, `ConflictException` e `InvalidInputException`, mais `AggregateConflictException` e `InvalidVersionException`. |
| `NCafe.Core/MessageBus` | `IBusMessage`, o atributo `[Message]`, `IMessageSubscriber` e `IOutboxMessageMapper`. |
| `NCafe.Core/Projections` | `IProjectionService`, o contrato contra o qual uma projeção é escrita. |
| `NCafe.Core/ReadModels` | `ReadModel`, `AggregateReadModel`, `IReadModelRepository` e `IReadModelWriter`. |
| `NCafe.Core/Repositories` | `IRepository`, que carrega e salva agregados. |
| [`NCafe.Infrastructure`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Infrastructure) | As implementações reais sobre KurrentDB, RabbitMQ, Redis, MediatR e ASP.NET Core. Só `DependencyRegistration` é público. |
| `NCafe.Infrastructure/EventStore` | O repositório do KurrentDB, o serviço de projeção e o relay do outbox. |
| `NCafe.Infrastructure/MessageBrokers/RabbitMQ` | O publisher, o consumidor, o formato na rede e as regras de nova tentativa. |
| `NCafe.Infrastructure/ReadModels` | O store, o repositório e o writer dos modelos de leitura no Redis. |
| `NCafe.Infrastructure/Http` | `ProblemDetailsExceptionHandler`, que transforma exceções em erros HTTP. |
| `NCafe.Infrastructure/Behaviors` | Um passo do MediatR que registra cada requisição no log. |
| [`NCafe.Shared`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared) | Os tipos do hub do SignalR `Order`, `CompletedOrder` e `CanceledOrder`, em `Hubs/`. |
| [`NCafe.Infrastructure.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Infrastructure.Tests) | Testes do código de Infrastructure, quase todos em pastas que espelham esse código, mais `Fixtures`. Muitos sobem containers reais de KurrentDB, Redis e RabbitMQ. |
| [`NCafe.Common.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Common.Tests) | O teste de arquitetura, em `Architecture/`. |

## Gateway {#gateway}

[`src/Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway)

| Projeto | Papel |
|---|---|
| [`NCafe.Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway) | O [gateway](/pt-BR/services/gateway). Ele encaminha `/admin`, `/cashier` e `/barista` para a API certa e cuida do CORS. |
| [`NCafe.Gateway.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway.Tests) | Roteamento, CORS, verificação de origem e reuso de conexões, testados contra serviços upstream falsos. |

## Aspire {#aspire}

[`src/Aspire`](https://github.com/fredimachado/NCafe/tree/main/src/Aspire)

| Projeto | Papel |
|---|---|
| [`NCafe.AppHost`](https://github.com/fredimachado/NCafe/tree/main/src/Aspire/NCafe.AppHost) | O app do [Aspire](/pt-BR/run/aspire). Ele sobe KurrentDB, RabbitMQ, Redis, todos os serviços .NET e a web UI. Cada API e cada worker espera até que os stores que usa estejam prontos. |
| [`NCafe.ServiceDefaults`](https://github.com/fredimachado/NCafe/tree/main/src/Aspire/NCafe.ServiceDefaults) | Configuração compartilhada por todas as APIs, todos os workers e o gateway. Ele adiciona telemetria, health checks, service discovery e resiliência HTTP. |

## Web UI {#web-ui}

[`src/UI/NCafe.Web`](https://github.com/fredimachado/NCafe/tree/main/src/UI/NCafe.Web) é o app
[React](https://react.dev/). Veja [Web UI](/pt-BR/services/web-ui/).

| Pasta | Papel |
|---|---|
| `src/features/` | Uma pasta por tela: `home`, `admin`, `cashier`, `barista` e `pickup`, com os testes ao lado. |
| `src/components/` | O layout da página, a barra lateral, o cabeçalho e o seletor de tema. |
| `src/components/ui/` | Os blocos de montagem do [shadcn/ui](https://ui.shadcn.com/), como botões, diálogos e tabelas. |
| `src/lib/` | Código compartilhado, como o cliente da API, o carregador do `config.json`, a formatação e os nomes das estações. |
| `src/hooks/` | Hooks pequenos do React, como o breakpoint de celular. |
| `src/test/` | O arquivo de setup dos testes do [Vitest](https://vitest.dev/guide/), o test runner da web UI. |
| `src/assets/` | A imagem da página inicial. |
| `public/` | Arquivos servidos como estão, incluindo o `config.json` padrão. |
| `docker-entrypoint.d/` | O script que escreve o `config.json` quando o container Docker inicia. |

## Contratos {#contracts}

[`contracts`](https://github.com/fredimachado/NCafe/tree/main/contracts) guarda o formato combinado de cada mensagem
entre serviços. Veja [testes de contrato](/pt-BR/concepts/contract-testing).

| Caminho | Papel |
|---|---|
| [`contracts/pacts/`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts) | Os três arquivos de pact, com nomes no formato `{Consumer}-{Provider}.json`. |
| `contracts/PactFiles.cs` | Helpers que os testes de contrato compartilham. Eles comparam um pact com o que está commitado, capturam uma publicação real e pegam o mutex do verificador. |
| `contracts/RepositoryFiles.cs` | Encontra a raiz do repositório e lê o `appsettings.json` de um worker. |
| `contracts/contracts.runsettings` | Configurações de teste que desligam o rastreamento de uso do Pact. |

Os dois arquivos `.cs` não são um projeto. Os três projetos `*.Api.Tests` os compilam como arquivos linkados.

## Ferramentas {#tools}

[`tools`](https://github.com/fredimachado/NCafe/tree/main/tools) guarda scripts que desenham as imagens de `images/` e
os ícones da web UI. Veja [diagramas e o GIF de demonstração](/pt-BR/contributing/diagrams).

| Pasta | Papel |
|---|---|
| [`tools/diagrams`](https://github.com/fredimachado/NCafe/tree/main/tools/diagrams) | `animations.mjs` desenha os quatro diagramas de fluxo animados, `cqrs.mjs` desenha o diagrama de CQRS. |
| [`tools/demo-gif`](https://github.com/fredimachado/NCafe/tree/main/tools/demo-gif) | `record.mjs` grava o GIF de demonstração com o [Playwright](https://playwright.dev/), uma biblioteca que controla um navegador real. Tem o próprio `package.json`. |
| [`tools/icons`](https://github.com/fredimachado/NCafe/tree/main/tools/icons) | `render.mjs` desenha o favicon e os ícones do manifest da web UI com o Playwright. Tem o próprio `package.json`. |

## Imagens {#images}

[`images`](https://github.com/fredimachado/NCafe/tree/main/images) guarda os diagramas, as capturas de tela e o GIF de
demonstração que este site mostra. Os arquivos `ncafe-*.svg` e o `ncafe-in-action.gif` são gerados pelas ferramentas
acima, então mude os scripts, não os arquivos.

## Documentação {#docs}

[`docs`](https://github.com/fredimachado/NCafe/tree/main/docs) é este site, feito com
[VitePress](https://vitepress.dev/). Veja [edite este site](/pt-BR/contributing/docs).

## Workflows do GitHub {#github-workflows}

[`.github/workflows`](https://github.com/fredimachado/NCafe/tree/main/.github/workflows) guarda os workflows de
[integração contínua](/pt-BR/contributing/ci).

| Arquivo | Papel |
|---|---|
| `pr.yml` | Faz o build e testa a solução .NET e a web UI em pull requests para `main`. |
| `admin-api.yml`, `cashier-api.yml`, `barista-api.yml` | Em um push para `main`, testam o serviço e o código compartilhado em `src/Common` e publicam as imagens da API e do worker. |
| `gateway.yml` | Em um push para `main`, testa e publica a imagem do gateway. |
| `web-ui.yml` | Em um push para `main`, testa e publica a imagem da web UI. |
| `docs.yml` | Faz o build deste site em pull requests e o publica no GitHub Pages a partir de `main`. |
