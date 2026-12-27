# Stack de tecnologia

::: tip Em resumo
Esta página lista todas as ferramentas e bibliotecas que o NCafe usa, com a versão que o repositório fixa, o que é a
ferramenta e o que o NCafe faz com ela. Use-a quando for atualizar um pacote, quando aparecer um erro de versão ou
quando você encontrar um nome no código e quiser saber o que é.
:::

## Onde as versões são fixadas {#where-versions-are-pinned}

Uma versão fixada (version pin) é a versão exata escrita no repositório, para que toda máquina faça o build com as
mesmas peças. O NCafe guarda essas versões em alguns lugares:

| Tipo | Onde a versão está escrita |
|---|---|
| .NET SDK | [`global.json`](https://github.com/fredimachado/NCafe/blob/main/global.json) |
| Pacotes [NuGet](https://www.nuget.org/) para .NET | [`Directory.Packages.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Packages.props), usando o [gerenciamento central de pacotes](https://learn.microsoft.com/nuget/consume-packages/central-package-management). Cada `.csproj` cita um pacote sem versão. |
| Pacotes npm para JavaScript | `package.json` em [`src/UI/NCafe.Web`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/package.json), [`docs`](https://github.com/fredimachado/NCafe/blob/main/docs/package.json), [`tools/demo-gif`](https://github.com/fredimachado/NCafe/blob/main/tools/demo-gif/package.json) e [`tools/icons`](https://github.com/fredimachado/NCafe/blob/main/tools/icons/package.json) |
| Imagens Docker | A linha `FROM` de cada `Dockerfile`, as linhas `image:` de [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) e as fixtures de teste em `NCafe.Infrastructure.Tests` |
| Node.js | O `node-version` nos workflows e a imagem `node:24-alpine` |

O `package.json` da web UI usa faixas de versão. `^19` quer dizer "qualquer 19.x", e `~6.0.0` quer dizer "qualquer
6.0.x". O `package-lock.json` ao lado dele registra a versão exata de cada pacote, e o `npm ci` instala exatamente
essas versões.

## Backend {#backend}

| Ferramenta | Versão | O que é | Para que o NCafe usa |
|---|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/) | `11.0.100`, `rollForward: latestFeature` | O compilador e as ferramentas de linha de comando do .NET. | Faz o build e roda os testes de todos os projetos. Qualquer SDK 11.0 a partir do 11.0.100 é aceito ([global.json](https://learn.microsoft.com/dotnet/core/tools/global-json)). Todo projeto tem como alvo `net11.0`. |
| [ASP.NET Core Minimal APIs](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis) | Parte do .NET 11 | O framework web do .NET, no estilo curto em que cada endpoint é uma chamada `Map...`. | Os endpoints HTTP das três APIs, em cada `Program.cs`. |
| [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) | Parte do .NET 11 | Uma biblioteca que mantém uma conexão ao vivo aberta entre um servidor e um navegador. | Envia os pedidos novos, iniciados, concluídos e cancelados para as telas do Barista. Veja [atualizações ao vivo](/pt-BR/concepts/real-time). |
| [Microsoft.AspNetCore.SignalR.StackExchangeRedis](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane) | 11.0.0 | Um complemento do SignalR que passa as mensagens do hub pelo Redis. | Permite que as duas cópias da API do Barista alcancem toda tela do Barista aberta. |
| [MediatR](https://github.com/LuckyPennySoftware/MediatR) | 12.5.0 | Uma biblioteca que envia um objeto de requisição para o único handler dele. | Cada endpoint envia um comando ou uma consulta, e o MediatR encontra o handler no projeto Domain. Um passo do pipeline registra cada requisição no log. O NCafe fica na 12.5.0, a última versão sob a licença Apache 2.0: a 13.0.0 e as seguintes exigem uma chave de licença comercial, então não atualize. |
| [Ardalis.GuardClauses](https://github.com/ardalis/GuardClauses) | 6.0.0 | Verificações de uma linha que lançam exceção quando um valor está errado. | Verificações de entrada nos agregados, nos value objects e em alguns command handlers. |
| [ReflectionMagic](https://github.com/ReflectionMagic/ReflectionMagic) | 6.0.0 | Um helper para chamar métodos privados por meio de `dynamic`. | O `AggregateRoot` em `NCafe.Core` chama o método `Apply` certo para cada evento, tanto quando o agregado gera um evento novo quanto quando ele é reconstruído a partir dos eventos armazenados. |
| [Swashbuckle.AspNetCore](https://github.com/domaindrivendev/Swashbuckle.AspNetCore) | 11.0.1 | Gera uma página Swagger que lista os endpoints de uma API e permite testá-los. | A Swagger UI de cada API, só no ambiente Development. |
| [YARP](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview) (`Yarp.ReverseProxy`) | 2.3.0 | Uma biblioteca para construir um [proxy reverso](https://en.wikipedia.org/wiki/Reverse_proxy). | O [gateway](/pt-BR/services/gateway), que encaminha `/admin`, `/cashier` e `/barista` para as APIs. |
| [Microsoft.Extensions.ServiceDiscovery.Yarp](https://learn.microsoft.com/dotnet/core/extensions/service-discovery) | 11.0.1 | Permite que o YARP procure o endereço de um serviço pelo nome. | O gateway resolve `http://admin-api:8080` e os outros dois nomes para endereços reais. |

## Dados e mensageria {#data-and-messaging}

| Ferramenta | Versão | O que é | Para que o NCafe usa |
|---|---|---|---|
| [KurrentDB](https://www.kurrent.io/) | Imagem `docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1` | Um event store, um banco de dados que guarda cada mudança como um evento. Ele se chamava EventStoreDB. | Guarda os eventos de todos os serviços. Veja [event sourcing](/pt-BR/concepts/event-sourcing). |
| CommunityToolkit.Aspire.KurrentDB | 17.0.0 | Um pacote cliente do Aspire que registra o [cliente .NET do KurrentDB](https://docs.kurrent.io/clients/dotnet/). | Como o `NCafe.Infrastructure` se conecta ao KurrentDB. |
| [RabbitMQ](https://www.rabbitmq.com/) | Imagem `rabbitmq:4.4-management-alpine` no Compose, `rabbitmq:4.4-management` nos testes | Um [message broker](https://en.wikipedia.org/wiki/Message_broker) que guarda mensagens em filas até que um destinatário as pegue. | Leva as mensagens entre os serviços. Veja [mensageria](/pt-BR/concepts/messaging). |
| Aspire.RabbitMQ.Client | 17.0.0 | Um pacote cliente do Aspire que registra o [cliente .NET do RabbitMQ](https://www.rabbitmq.com/client-libraries/dotnet). | Como o `NCafe.Infrastructure` se conecta ao RabbitMQ para publicar e consumir. |
| [Redis](https://redis.io/) | Imagem `redis:8.10` | Um banco de dados chave-valor rápido que guarda os dados em memória e pode gravá-los em disco. | Guarda os modelos de leitura e os checkpoints das projeções, e liga as cópias do Barista para o SignalR. Veja [projeções](/pt-BR/concepts/projections). |
| Aspire.StackExchange.Redis | 17.0.0 | Um pacote cliente do Aspire que registra o [StackExchange.Redis](https://github.com/StackExchange/StackExchange.Redis). | Como o `NCafe.Infrastructure` lê e grava no Redis. |

Sob o Aspire, são os pacotes de hosting do Aspire que escolhem as imagens do KurrentDB, do RabbitMQ e do Redis, não o
repositório.

## Hosting {#hosting}

| Ferramenta | Versão | O que é | Para que o NCafe usa |
|---|---|---|---|
| [.NET Aspire](https://aspire.dev/) | 17.0.0 (`Aspire.Hosting.AppHost`, `.Dotnet`, `.JavaScript`, `.RabbitMQ`, `.Redis`) | Uma ferramenta .NET que sobe um sistema inteiro de serviços e containers com um comando e mostra tudo em um painel. | O `NCafe.AppHost` sobe tudo. Veja [rodar com o Aspire](/pt-BR/run/aspire). |
| CommunityToolkit.Aspire.Hosting.KurrentDB | 17.0.0 | O pacote de hosting do Aspire para o KurrentDB, do [Aspire Community Toolkit](https://github.com/CommunityToolkit/Aspire). | Adiciona o container `eventstore` ao AppHost. |
| YamlDotNet | 18.1.2 | Lê e escreve arquivos YAML. O Aspire precisa dele. | Está no AppHost só para substituir a versão que o Aspire traz, que tem uma [vulnerabilidade conhecida](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). |
| [Aspire CLI](https://aspire.dev/get-started/install-cli/) | Não fixada | O comando `aspire`. | Roda o AppHost a partir de um terminal. O `aspire.config.json` aponta a CLI para o projeto do AppHost. |
| [OpenTelemetry](https://opentelemetry.io/docs/languages/dotnet/) | 1.21.0 (`Extensions.Hosting`, `Exporter.OpenTelemetryProtocol`, `Instrumentation.AspNetCore`, `.Http`, `.Runtime`) | Um padrão para logs, métricas e traces, e as bibliotecas .NET que os produzem. | O `NCafe.ServiceDefaults` envia telemetria para o painel do Aspire. Veja [observabilidade](/pt-BR/concepts/observability). |
| [Microsoft.Extensions.Http.Resilience](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) | 11.0.1 | Regras de nova tentativa e de timeout para chamadas HTTP de saída. | Registrado pelo `NCafe.ServiceDefaults` para todo `HttpClient`. |
| [Microsoft.Extensions.ServiceDiscovery](https://learn.microsoft.com/dotnet/core/extensions/service-discovery) | 11.0.1 | Encontra o endereço de um serviço a partir do nome e da configuração. | Registrado pelo `NCafe.ServiceDefaults`. |
| [Docker](https://docs.docker.com/) e [Docker Compose](https://docs.docker.com/compose/) | Não fixadas | O Docker roda programas em containers. O Compose sobe vários containers a partir de um arquivo. | Roda KurrentDB, RabbitMQ e Redis, e o app inteiro no [modo Compose](/pt-BR/run/docker). O Testcontainers e o Aspire também precisam dele. |
| `mcr.microsoft.com/dotnet/aspnet` | `11.0-alpine` | A imagem oficial do runtime .NET, sobre Alpine Linux. | A base dos sete Dockerfiles .NET. |
| `node` | `24-alpine` | A imagem oficial do Node.js. | Faz o build da web UI dentro do Dockerfile dela. |
| [nginx](https://nginx.org/en/docs/) | `1.30-alpine` | Um servidor web pequeno e rápido. | Serve a web UI já compilada na imagem Docker dela. |
| [Kedgr](https://kedgr.com/) | 3.3.0 ou mais nova, a `min_version` em `.kedgr/kedgr.yml` | Uma ferramenta que publica imagens nos seus próprios servidores, como serviços do Docker Swarm e apps do Compose. | Publica o NCafe num servidor. Veja [Publique com o Kedgr](/pt-BR/run/kedgr). |
| [`cloudflare/cloudflared`](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/) | `2026.11.0` | O conector de um Cloudflare Tunnel. | Traz o tráfego público para a web UI, o gateway, o painel do Aspire e as páginas web dos bancos de dados quando o Kedgr publica o NCafe. |
| [Painel do Aspire](https://aspire.dev/dashboard/standalone/) | `mcr.microsoft.com/aspire/dashboard:17.0.0` | O painel do Aspire sozinho, sem o AppHost. | Mostra a telemetria dos serviços quando o Kedgr publica o NCafe. |
| [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) | `otel/opentelemetry-collector:0.159.0` | Um programa que recebe telemetria e a repassa. | Repassa a telemetria do próprio Kedgr para o painel do Aspire. |
| [Cloudflare Access](https://developers.cloudflare.com/cloudflare-one/access-controls/policies/) | Serviço da Cloudflare, configurado pelo Kedgr | Pede um login antes que um visitante chegue a um hostname. | Protege o painel do Aspire e as páginas web dos bancos de dados quando o Kedgr publica o NCafe. |
| [Trivy](https://trivy.dev/) | `0.77.0`, a versão que o Kedgr instala | Um scanner que encontra vulnerabilidades conhecidas em imagens de contêiner. | Examina toda noite as imagens que rodam no servidor, quando a varredura diária do Kedgr está ligada. |

## Web UI {#web-ui}

Todas as versões vêm de [`src/UI/NCafe.Web/package.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/package.json).

| Ferramenta | Versão | O que é | Para que o NCafe usa |
|---|---|---|---|
| [Node.js](https://nodejs.org/) | 24 | Um runtime JavaScript fora do navegador. | Roda o build, o dev server e os testes. Os workflows e o Dockerfile usam a 24; o `package.json` não exige essa versão. |
| [React](https://react.dev/) (`react`, `react-dom`) | `^19` | Uma biblioteca para montar telas a partir de componentes. | Todas as telas da web UI. |
| [TypeScript](https://www.typescriptlang.org/) | `~6.0.0` | JavaScript com tipos, verificados antes de o código rodar. | Todo o código da web UI. O `npm run build` verifica os tipos primeiro. |
| [Vite](https://vite.dev/) | `^8.4.0` | Um dev server e uma ferramenta de build para apps web. | `npm run dev` e `npm run build`. No Aspire, ele serve o `/config.json` com o endereço do gateway. |
| `@vitejs/plugin-react` | `^6.3.0` | O plugin do Vite para React. | Compila o código React. |
| [React Router](https://reactrouter.com/) | `^7.18.7` | Liga endereços do navegador a telas. | As rotas `/admin`, `/cashier`, `/barista`, `/pickup` e as demais. |
| [TanStack Query](https://tanstack.com/query/latest) | `^5.108.4` | Busca dados do servidor, guarda em cache e busca de novo. | Todas as listas de todas as telas, e o polling da lista Orders do Cashier e do quadro Pickup. |
| [`@microsoft/signalr`](https://learn.microsoft.com/aspnet/core/signalr/javascript-client) | `^11.0.0` | O cliente SignalR para o navegador. | A conexão ao vivo da tela do Barista com `/barista/orderHub`. |
| [Zod](https://zod.dev/) | `^4.6.7` | Verifica se os dados têm o formato esperado. | Verifica o `config.json`, as respostas da API e as mensagens do hub. |
| [React Hook Form](https://react-hook-form.com/) e `@hookform/resolvers` | `^7.92.0` e `^7.0.10` | Estado e validação de formulários para React. | O diálogo de produto no Admin e o diálogo de fazer pedido no Cashier. |
| [Tailwind CSS](https://tailwindcss.com/) e `@tailwindcss/vite` | `^4.3.5` | Estilos por meio de pequenas classes utilitárias. | Todos os estilos. |
| `tw-animate-css` | `^1.4.0` | Classes de animação para o Tailwind. | As animações de abrir e fechar de diálogos, menus, sheets e tooltips. |
| [shadcn](https://ui.shadcn.com/) | `^4.23.1` | Uma coleção de componentes de UI para copiar para o projeto, e a ferramenta que os adiciona. | Os componentes em `src/components/ui`. |
| [Radix UI](https://www.radix-ui.com/) (`radix-ui`) | `^1.8.1` | Blocos de UI acessíveis e sem estilo. | Por baixo dos diálogos, menus e tooltips do shadcn. |
| `class-variance-authority` e `cn` | `^0.7.1` e `^0.5.2` | Helpers para montar e mesclar nomes de classes CSS. | As variantes de botões e badges, e a mesclagem de classes nos componentes. |
| [Lucide](https://lucide.dev/) (`lucide-react`) | `^1.85.0` | Um conjunto de ícones. | Todos os ícones. |
| [Sonner](https://sonner.emilkowal.ski/) | `^2.0.8` | Notificações toast. | Toda mensagem de sucesso e de erro que aparece na tela. |
| [Geist](https://fontsource.org/fonts/geist) (`@fontsource-variable/geist`, `geist-mono`) | `^5.3.0` | Uma família de fontes, empacotada para hospedar você mesmo. | As fontes sem serifa e monoespaçada da web UI. |

## Testes {#testing}

| Ferramenta | Versão | O que é | Para que o NCafe usa |
|---|---|---|---|
| [xUnit](https://xunit.net/) e `xunit.runner.visualstudio` | 2.9.3 e 4.0.1 | Um framework de testes .NET e o runner dele. | Todos os testes .NET. |
| `Microsoft.NET.Test.Sdk` | 18.12.0 | O pacote base que permite ao `dotnet test` rodar um projeto de testes. | Todos os projetos de testes .NET. |
| [Shouldly](https://github.com/shouldly/shouldly) | 4.3.0 | Asserções legíveis, como `value.ShouldBe(3)`. | A maioria dos testes .NET. |
| [FakeItEasy](https://fakeiteasy.github.io/) | 9.0.1 | Cria objetos falsos que substituem os reais em um teste. | Fakes de repositórios, modelos de leitura, MediatR e da conexão com o RabbitMQ. |
| [Microsoft.AspNetCore.Mvc.Testing](https://learn.microsoft.com/aspnet/core/test/integration-tests) | 11.0.0 | `WebApplicationFactory`, que roda um app ASP.NET Core real em memória. | Testes das APIs, dos workers e do gateway. |
| `Microsoft.AspNetCore.SignalR.Client` | 11.0.0 | O cliente SignalR para .NET. | Testes que se conectam ao hub do Barista e ao backplane do Redis. |
| [Microsoft.Extensions.TimeProvider.Testing](https://learn.microsoft.com/dotnet/standard/datetime/timeprovider-overview) | 11.0.1 | `FakeTimeProvider`, um relógio que o teste controla. | Os testes de domínio do Cashier. |
| [Testcontainers](https://dotnet.testcontainers.org/) (`Testcontainers.RabbitMq`, `Testcontainers.Redis`) | 4.17.0 | Sobe serviços reais em containers Docker para um teste e os remove depois. | `NCafe.Infrastructure.Tests`, contra KurrentDB, Redis e RabbitMQ reais. |
| [PactNet](https://github.com/pact-foundation/pact-net) | 5.0.1 | A biblioteca .NET para testes de contrato com o [Pact](https://docs.pact.io/). | Os [testes de contrato](/pt-BR/concepts/contract-testing) das mensagens. |
| [ArchUnitNET](https://archunitnet.readthedocs.io/) (`TngTech.ArchUnitNET.xUnit`) | 0.13.5 | Testa regras sobre a estrutura do código. | Verifica que todo tipo do `NCafe.Infrastructure`, exceto `DependencyRegistration`, é internal. |
| [coverlet](https://github.com/coverlet-coverage/coverlet) (`coverlet.collector`, `coverlet.msbuild`) | 10.1.1 | Mede quais linhas os testes executaram. | O `coverlet.collector` gera os arquivos de cobertura dos workflows dos serviços. Os projetos de testes do Domain também referenciam o `coverlet.msbuild`, que nenhum workflow usa. |
| [Vitest](https://vitest.dev/guide/) | `^5.1.2` | Um test runner para código feito com Vite. | `npm test` na web UI. |
| [jsdom](https://github.com/jsdom/jsdom) | `^31.0.1` | Uma página de navegador simulada no Node.js. | A página em que os testes da web UI renderizam. |
| [Testing Library](https://testing-library.com/docs/react-testing-library/intro/) (`@testing-library/react`, `user-event`, `jest-dom`) | `^16.3.3`, `^14.6.14`, `^8.0.0` | Helpers que renderizam componentes React e clicam neles como um usuário faria. | Todos os testes de tela da web UI. |

## CI e ferramentas {#ci-and-tooling}

| Ferramenta | Versão | O que é | Para que o NCafe usa |
|---|---|---|---|
| [GitHub Actions](https://docs.github.com/actions) | `actions/checkout@v4`, `actions/setup-dotnet@v4`, `actions/setup-node@v4`, `actions/upload-artifact@v4`, `docker/login-action@v3`, `docker/metadata-action@v5`, `docker/build-push-action@v5` | O serviço do GitHub que roda workflows nas máquinas dele. | Todas as verificações e todas as imagens. Veja [integração contínua](/pt-BR/contributing/ci). |
| GitHub Actions do site | `actions/checkout@v7`, `actions/setup-node@v7`, `actions/upload-pages-artifact@v5`, `actions/deploy-pages@v5` | O mesmo serviço, em `docs.yml`. | Faz o build deste site e o publica no GitHub Pages. |
| [GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry) | Não se aplica | O repositório de imagens Docker do GitHub, em `ghcr.io`. | Guarda as imagens publicadas do NCafe. |
| [MinVer](https://github.com/adamralph/minver) e `minver-cli` | 8.0.0 e 5.0.0 | Calcula um número de versão a partir das tags do Git. | Dá a versão de cada imagem publicada a partir do prefixo da tag dela. O pacote é adicionado a todo projeto cujo nome termina em `.Api`, `.Worker` ou `.Gateway`. |
| [GitHubActionsTestLogger](https://github.com/Tyrrrz/GitHubActionsTestLogger) | 3.0.6 | Um logger do `dotnet test` que escreve os resultados na execução do GitHub Actions. | O resumo dos testes em cada execução de workflow. |
| [ESLint](https://eslint.org/docs/latest/) com `@eslint/js`, [typescript-eslint](https://typescript-eslint.io/), `eslint-plugin-react-hooks`, `eslint-plugin-react-refresh` e `globals` | `^10.16.0`, `^10.0.1`, `^8.74.0`, `^7.1.1`, `^0.5.8`, `^17.15.0` | Um [linter](https://en.wikipedia.org/wiki/Lint_(software)) que aponta JavaScript e TypeScript suspeitos. | `npm run lint` na web UI. |
| `@types/node`, `@types/react`, `@types/react-dom` | `^26.6.6`, `^19`, `^19` | Definições de tipos para TypeScript. | Verificação de tipos na web UI. |
| [EditorConfig](https://editorconfig.org/) | Não se aplica | Um arquivo que diz aos editores como formatar o código. | Estilo C# em `.editorconfig`, como espaços, chaves na própria linha e namespaces com escopo de arquivo. |
| [VitePress](https://vitepress.dev/) | 1.6.4 | Um gerador de sites que transforma Markdown em um site. | Este site. |
| [Mermaid](https://mermaid.js.org/) e [vitepress-plugin-mermaid](https://github.com/emersonbottero/vitepress-plugin-mermaid) | 11.17.2 e 2.0.17 | Desenha diagramas a partir de texto. | Os diagramas deste site. |
| [Playwright](https://playwright.dev/) | 1.65.2 | Controla um navegador real a partir de código. | Grava o GIF de demonstração em `tools/demo-gif` e desenha os ícones da web UI em `tools/icons`. |
| [ffmpeg](https://ffmpeg.org/) | Não fixada | Uma ferramenta de linha de comando que converte vídeo. | Transforma o vídeo gravado em `images/ncafe-in-action.gif`. |

Os scripts de diagramas em `tools/diagrams` usam só o próprio Node.js, sem pacotes.

## Para saber mais {#learn-more}

- Microsoft, [Central package management](https://learn.microsoft.com/nuget/consume-packages/central-package-management)
- Microsoft, [Select the .NET version to use (global.json)](https://learn.microsoft.com/dotnet/core/tools/global-json)
- npm, [`npm ci`](https://docs.npmjs.com/cli/commands/npm-ci)
- [Semantic versioning](https://semver.org/)
