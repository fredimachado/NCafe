# Integração contínua

::: tip Em resumo
O GitHub roda as verificações do NCafe por você. Todo pull request para a `main` passa por build e testes. Todo push na
`main` testa a parte que mudou, faz o build das imagens Docker dela e as envia para o registro de contêineres do GitHub.
Mudanças neste site passam por build nos pull requests e são publicadas no GitHub Pages a partir da `main`.
:::

## O que é CI {#what-ci-is}

[Integração contínua](https://en.wikipedia.org/wiki/Continuous_integration), ou CI (do inglês continuous integration),
significa que toda mudança passa por build e testes em uma máquina assim que alguém faz push dela. Pense em um café onde
toda receita nova é preparada uma vez na cozinha dos fundos antes de entrar no cardápio. Uma receita que dá errado ali
nunca chega a um cliente.

A CI do NCafe roda no [GitHub Actions](https://docs.github.com/actions). Algumas palavras que você vai ver nesta página:

- Um **pull request** é um pedido para fazer merge das mudanças de um branch na `main`. Revisores e a CI o verificam
  antes.
- Um **workflow** é um arquivo [YAML](https://en.wikipedia.org/wiki/YAML) em
  [`.github/workflows`](https://github.com/fredimachado/NCafe/tree/main/.github/workflows) que diz o que rodar e
  quando.
- Um **trigger** (gatilho) é o evento que inicia um workflow, como um pull request ou um push na `main`. Um filtro
  `paths` limita o trigger a mudanças em certos arquivos.
- Um **job** é uma lista de passos que roda em uma máquina virtual nova, o **runner**. Todos os jobs do NCafe usam
  `ubuntu-latest`, que já vem com o Docker instalado.
- Um **step** (passo) roda um comando, ou uma **action** pronta, como `actions/checkout`, que baixa o código.
- Um **artifact** (artefato) é um arquivo que a execução guarda para você baixar depois, como os resultados dos testes.

## Os workflows do NCafe {#ncafe-s-workflows}

| Arquivo | Nome no GitHub | Começa com | O que faz |
|---|---|---|---|
| [`pr.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/pr.yml) | PRs | Um pull request para a `main` | Faz o build e testa todos os projetos .NET; roda o lint, os testes e o build da web UI |
| [`admin-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/admin-api.yml) | Admin API | Um push na `main` que mexe no Admin | Testa o Admin e o código compartilhado em `src/Common`, envia as imagens da API e do worker do Admin |
| [`cashier-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/cashier-api.yml) | Cashier API | Um push na `main` que mexe no Cashier | Testa o Cashier e o código compartilhado em `src/Common`, envia as imagens da API e do worker do Cashier |
| [`barista-api.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/barista-api.yml) | Barista API | Um push na `main` que mexe no Barista | Testa o Barista e o código compartilhado em `src/Common`, envia as imagens da API e do worker do Barista |
| [`gateway.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/gateway.yml) | Gateway | Um push na `main` que mexe no gateway | Testa o gateway, envia a imagem dele |
| [`web-ui.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/web-ui.yml) | Web UI | Um push na `main` que mexe na web UI | Testa a web UI, envia a imagem dela |
| [`docs.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) | Docs | Um pull request ou um push na `main` que mexe na documentação | Faz o build deste site e o publica a partir da `main` |

Todo workflow, exceto o `pr.yml`, também tem um trigger `workflow_dispatch`. Ele adiciona um botão **Run workflow** na
página do workflow, na aba **Actions**, para você
[iniciá-lo manualmente](https://docs.github.com/actions/how-tos/manage-workflow-runs/manually-run-a-workflow).

```mermaid
flowchart LR
  PR["Pull request<br/>para a main"] --> PRs["PRs<br/>build e testes"]
  PR --> DocsPR["Docs<br/>só build"]
  Main["Push na main"] --> Svc["Admin API, Cashier API,<br/>Barista API, Gateway, Web UI"]
  Main --> DocsMain["Docs<br/>build e deploy"]
  Svc --> GHCR[("imagens no ghcr.io")]
  DocsMain --> Pages[("GitHub Pages")]
```

## Pull requests rodam o `pr.yml` {#pull-requests-run-pr-yml}

O workflow PRs roda em todo pull request para a `main`. Ele pula um pull request cujas mudanças estão todas em arquivos
`.md`, `.gitignore` ou `.gitattributes`, então uma mudança só nas páginas da documentação roda apenas o workflow Docs.

Ele tem dois jobs que rodam lado a lado:

- `build` instala a versão do SDK do .NET definida no `global.json` e depois roda `dotnet restore`, um `dotnet build`
  em Release e `dotnet test` na solução inteira. Isso inclui os testes com Testcontainers, que sobem o KurrentDB, o
  Redis e o RabbitMQ no Docker do runner. Ele envia os resultados dos testes como um artifact chamado `TestResults`,
  mesmo quando algum teste falhou.
- `web-ui` instala o Node.js 24 e, em `src/UI/NCafe.Web`, roda `npm ci`, `npm run lint`, `npm test` e
  `npm run build`.

Um pull request deve estar verde nos dois antes do merge. [Rode as verificações](/pt-BR/contributing/checks) traz os
mesmos comandos para a sua máquina.

## Pushes na `main` rodam um workflow por parte {#pushes-to-main-run-one-workflow-per-part}

Quando uma mudança chega na `main`, roda cada workflow cujos `paths` batem com a mudança. Cada um testa a sua parte,
depois faz o build e envia imagens [Docker](https://docs.docker.com/) para o
[GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry),
o `ghcr.io`. Uma imagem é um programa empacotado, com tudo o que ele precisa para rodar, que o Docker consegue iniciar
como um contêiner.

Todo workflow também roda quando o seu próprio arquivo de workflow, o `global.json` ou um arquivo `Directory.*.props`
muda. Os outros caminhos são:

| Workflow | Outros caminhos que o iniciam | Prefixo da tag | Imagens que envia |
|---|---|---|---|
| Admin API | `src/Admin/**`, `src/Common/**`, `src/Aspire/NCafe.ServiceDefaults/**`, `contracts/**` | `adm-` | `ghcr.io/fredimachado/ncafe-admin-api`, `ghcr.io/fredimachado/ncafe-admin-worker` |
| Cashier API | `src/Cashier/**`, `src/Common/**`, `src/Aspire/NCafe.ServiceDefaults/**`, `contracts/**` | `cas-` | `ghcr.io/fredimachado/ncafe-cashier-api`, `ghcr.io/fredimachado/ncafe-cashier-worker` |
| Barista API | `src/Barista/**`, `src/Common/**`, `src/Aspire/NCafe.ServiceDefaults/**`, `contracts/**` | `bar-` | `ghcr.io/fredimachado/ncafe-barista-api`, `ghcr.io/fredimachado/ncafe-barista-worker` |
| Gateway | `src/Gateway/**`, `src/Aspire/NCafe.ServiceDefaults/**` | `gw-` | `ghcr.io/fredimachado/ncafe-gateway` |
| Web UI | `src/UI/**` | `ui-` | `ghcr.io/fredimachado/ncafe-web-ui` |

Então uma mudança em `src/Common` roda os três workflows das APIs, mas não o do gateway, que não usa nenhum projeto do
Common. Uma mudança em um pact em `contracts/` roda os mesmos três, porque cada um deles envia ou recebe mensagens.
[Mude um contrato de mensagem](/pt-BR/contributing/contracts) explica por quê.

### Os passos de um workflow de serviço .NET {#the-steps-of-a-net-service-workflow}

Admin API, Cashier API, Barista API e Gateway seguem os mesmos passos:

1. Fazem checkout do histórico completo do git (`fetch-depth: 0`), para que as tags estejam lá.
2. Instalam o SDK do .NET definido no `global.json` e a ferramenta `minver-cli`, versão 5.0.0.
3. Calculam a versão a partir da tag mais recente com o prefixo do workflow. Veja [Versões e tags](#versions-and-tags).
4. Restauram os pacotes e rodam os testes em Release. Veja [o passo de testes](#the-test-step) abaixo.
5. Enviam os resultados dos testes como o artifact `TestResults`, mesmo quando algum teste falhou.
6. Fazem o build em Release e depois rodam `dotnet publish` em cada projeto que vira imagem, para uma pasta `output`
   dentro dele. Em um serviço, são a API e o worker. No gateway, é só o gateway.
7. Fazem login no `ghcr.io` com o próprio `GITHUB_TOKEN` da execução. O job tem a permissão `packages: write` para
   isso.
8. Fazem o build de cada imagem a partir da pasta do projeto e a enviam, com a versão como tag.

Os Dockerfiles do .NET não compilam nada. Eles partem de `mcr.microsoft.com/dotnet/aspnet:11.0-alpine` e copiam a pasta
`output` para dentro. Por isso o workflow publica antes de fazer o build das imagens.

### O passo de testes {#the-test-step}

Os quatro workflows rodam o mesmo script de teste a partir da raiz do repositório. Ele roda `dotnet test -c Release` em
cada projeto de teste do serviço, `src/<Service>/*.Tests/*.csproj`. Um projeto que falha não interrompe os outros: o
passo falha no final, então uma execução mostra todas as falhas.

Admin API, Cashier API e Barista API também testam o código compartilhado, `src/Common/*.Tests/*.csproj`, porque as
imagens deles contêm `NCafe.Infrastructure` e `NCafe.Core`. Assim, `NCafe.Infrastructure.Tests` e `NCafe.Common.Tests`
rodam sempre que o build de uma dessas imagens acontece. O gateway não usa nenhum projeto do Common, então o workflow
dele testa só `src/Gateway/*.Tests`. Todo pull request roda todos eles pelo `pr.yml`.

::: details Para ir mais fundo: cobertura de código
Cada `dotnet test` também pede ao [coverlet](https://github.com/coverlet-coverage/coverlet) a
[cobertura de código](https://en.wikipedia.org/wiki/Code_coverage) com `--collect "XPlat Code Coverage"`. Todo projeto
de teste referencia `coverlet.collector`, que grava um arquivo Cobertura por projeto no artifact `TestResults`. Nada lê
esses arquivos ainda. Baixe o artifact para olhar.
:::

### O workflow da web UI {#the-web-ui-workflow}

O workflow Web UI instala o .NET só para rodar o `minver-cli`. Em `src/UI/NCafe.Web`, ele roda `npm ci` e `npm test`.
Ele não roda o linter. Só o `pr.yml` roda. Depois ele faz o build da imagem a partir do
[`src/UI/NCafe.Web/Dockerfile`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/Dockerfile) em dois
estágios. O primeiro estágio, em `node:24-alpine`, roda `npm ci` e `npm run build`. O segundo, em `nginx:1.30-alpine`,
serve os arquivos gerados.

## Versões e tags {#versions-and-tags}

Cada imagem recebe como tag um número de versão no formato de [versionamento semântico](https://semver.org/),
`MAJOR.MINOR.PATCH`, como `0.1.0`. As versões vêm de [tags do git](https://git-scm.com/book/en/v2/Git-Basics-Tagging),
rótulos que apontam para um commit. A ferramenta [MinVer](https://github.com/adamralph/minver) lê essas tags.

Cada parte tem o seu próprio **prefixo de tag**, então as cinco partes têm números de versão próprios em um único
repositório. O workflow Admin API roda `minver -p alpha -t adm-`, que olha só para as tags que começam com `adm-`:

| Situação | Versão |
|---|---|
| O commit tem a tag `adm-0.2.0` | `0.2.0` |
| A tag `adm-` mais recente é `adm-0.1.0`, 127 commits atrás | `0.1.1-alpha.127` |
| Não existe tag com o prefixo | `0.0.0-alpha.` mais o número de commits desde o primeiro |

O repositório tem as tags `adm-0.1.0`, `bar-0.1.0` e `cas-0.1.0`. Ainda não existem tags `gw-` nem `ui-`, então as
imagens do gateway e da web UI recebem versões `0.0.0-alpha`.

Para publicar uma versão de release, crie a tag no commit mais recente da `main` e faça push dela, depois inicie o
workflow manualmente na `main`. Uma tag em um commit mais antigo gera uma versão de pré-release, porque o MinVer conta
os commits depois dela. Um push de tag sozinho não inicia esses workflows, porque o trigger `push` deles lista só o
branch `main`:

```sh
git tag adm-0.2.0
git push origin adm-0.2.0
```

::: details Para ir mais fundo: a versão dentro dos assemblies
O workflow grava a versão em duas variáveis de ambiente: `VERSION`, para a tag da imagem, e `MINVERVERSIONOVERRIDE`,
para o build. O [`Directory.Build.props`](https://github.com/fredimachado/NCafe/blob/main/Directory.Build.props)
adiciona o pacote MinVer a todo projeto cujo nome termina em `.Api`, `.Worker` ou `.Gateway`. O MinVer lê o override,
então os assemblies dentro da imagem levam a mesma versão da tag dela.
:::

## O workflow Docs {#the-docs-workflow}

O [`docs.yml`](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) faz o build deste site com o
[VitePress](https://vitepress.dev/). Ele começa com um pull request ou um push na `main` que mexe em `docs/**`,
`images/**` ou no próprio arquivo do workflow, e pode ser iniciado manualmente.

- O job `build` faz checkout do histórico completo, porque cada página mostra quando foi atualizada pela última vez. Em
  `docs/`, ele instala o Node.js 24 e roda `npm ci` e `npm run build`. O build copia `images/` para o site primeiro. O
  VitePress falha o build quando encontra um link interno quebrado, então um pull request com um link quebrado falha
  nesta verificação.
- Fora dos pull requests, o `build` também envia `docs/.vitepress/dist` como o artifact do site.
- O job `deploy` roda só fora dos pull requests, depois do `build`. Ele publica o artifact no
  [GitHub Pages](https://docs.github.com/pages) com `actions/deploy-pages`. Ele precisa das permissões `pages: write` e
  `id-token: write`, e roda no ambiente `github-pages`, que liga a execução ao endereço do site.

O job de deploy fica no grupo de [concorrência](https://docs.github.com/en/actions/concepts/workflows-and-actions/concurrency)
`pages`, com `cancel-in-progress: false`. Só um deploy roda por vez, e um mais novo espera em vez de cancelar um que
está pela metade. [Edite este site](/pt-BR/contributing/docs#how-the-site-is-published) explica a configuração do Pages
que se faz uma vez só.

## Quando uma execução falha {#when-a-run-fails}

1. Abra a execução pelas verificações do pull request ou pela aba **Actions**.
2. Leia o resumo da execução. O logger de testes `GitHubActions` escreve ali os testes que passaram, falharam e foram
   pulados.
3. Abra o log do passo que falhou para ver o erro. Em falhas de teste, baixe o artifact `TestResults`. Ele tem um
   arquivo `.trx` e um relatório HTML por projeto de teste.
4. Rode a mesma verificação na sua máquina com os comandos de [Rode as verificações](/pt-BR/contributing/checks),
   corrija e faça push de novo. O workflow roda de novo no novo commit.

<div class="deeper">

**Para ir mais fundo:** [Rode as verificações](/pt-BR/contributing/checks) lista todos os tipos de teste e mostra como
rodar um projeto. [Mude um contrato de mensagem](/pt-BR/contributing/contracts) explica os testes de contrato que rodam
nesses workflows.

</div>

## Saiba mais {#learn-more}

- GitHub, [Understanding GitHub Actions](https://docs.github.com/actions)
- GitHub, [Workflow syntax](https://docs.github.com/actions/writing-workflows/workflow-syntax-for-github-actions)
- GitHub, [Events that trigger workflows](https://docs.github.com/actions/using-workflows/events-that-trigger-workflows)
- [MinVer no GitHub](https://github.com/adamralph/minver)
