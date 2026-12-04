# Rode com o Docker Compose

::: tip Em resumo
O Docker Compose roda o NCafe inteiro em contêineres, sem o Aspire. Você sobe os bancos de dados, publica os serviços
.NET com um script de build e depois sobe os serviços. A interface web abre em `http://localhost:5000`. Essa forma não
tem painel, então serve mais para uma demonstração rápida do que para depurar.
:::

## O que é o Docker Compose {#what-docker-compose-is}

Um [contêiner](https://docs.docker.com/get-started/docker-overview/) é um programa empacotado com tudo de que precisa,
rodando isolado do resto da sua máquina. Uma **imagem** é o pacote a partir do qual um contêiner sobe. O
[Docker Compose](https://docs.docker.com/compose/) sobe vários contêineres a partir de um arquivo YAML que lista os
contêineres, as portas e as configurações deles.

O NCafe tem dois arquivos Compose. Você sempre sobe o primeiro e acrescenta o segundo quando quer os serviços em
contêineres também.

| Arquivo | O que ele sobe |
|---|---|
| [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) | Os três bancos de dados: KurrentDB (`eventstore`), RabbitMQ (`rabbitmq`) e Redis (`redis`) |
| [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) | As três APIs, os três workers, o gateway e a interface web |

Os dois arquivos colocam os contêineres numa única rede Docker chamada `ncafe`. Nessa rede, os contêineres se encontram
pelo nome, por exemplo `rabbitmq:5672`.

## Passo 1: suba os bancos de dados {#step-1-start-the-data-stores}

Na raiz do repositório:

```sh
docker compose -f infrastructure-compose.yaml up -d
```

O `up -d` sobe os contêineres em segundo plano. O Docker baixa as imagens na primeira vez.

| Contêiner | Imagem | Portas na sua máquina |
|---|---|---|
| `eventstore` | `docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1` | `2113`, para a conexão do cliente e a interface web |
| `rabbitmq` | `rabbitmq:4.4-management-alpine` | `5672` para as mensagens, `15672` para a página de gerenciamento |
| `redis` | `redis:8.10` | `6379`, só em `127.0.0.1` |

Aqui o Redis não tem senha, então o arquivo Compose publica a porta dele só em `127.0.0.1`. Outras máquinas da sua rede
não conseguem acessá-lo.

::: details Para ir mais fundo: como o arquivo Compose configura os bancos de dados
- O **KurrentDB** é o event store. Ele se chamava EventStoreDB, então o código e o contêiner ainda dizem `eventstore`.
  Ele roda como um único nó com `KURRENTDB_INSECURE=true`, que desliga o TLS, a criptografia das conexões dele. É por
  isso que toda connection string termina em `tls=false`. Ele roda todas as projeções e inicia as projeções padrão
  (`KURRENTDB_RUN_PROJECTIONS=All`, `KURRENTDB_START_STANDARD_PROJECTIONS=true`). As projeções padrão montam os streams
  de categoria `$ce-` que os workers do NCafe leem. O `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true` mantém funcionando o
  navegador de streams da interface web.
- O **RabbitMQ** cria o usuário `myuser` com a senha `mypassword`.
- O **Redis** roda `redis-server --save 60 1 --appendonly yes --appendfsync everysec`. Ele grava um append-only file,
  um log de cada mudança, e o salva em disco a cada segundo. Ele também salva um snapshot a cada 60 segundos quando pelo
  menos uma chave mudou.
- Cada banco guarda os dados em volumes Docker com nome, então os dados sobrevivem a `down` e `up`.
:::

## Passo 2: publique os serviços .NET {#step-2-publish-the-net-services}

Os Dockerfiles dos serviços .NET não compilam código. Cada um copia uma pasta `output` já pronta para dentro da imagem
`mcr.microsoft.com/dotnet/aspnet:11.0-alpine`. O script de build preenche essas pastas. Ele restaura os pacotes, compila
em modo Release e publica as três APIs, os três workers e o gateway, cada um na sua própria pasta `output`.

::: code-group
```sh [Bash]
chmod +x build.sh
./build.sh
```
```powershell [PowerShell]
.\Build.ps1
```
:::

Rode o script de novo depois de cada mudança no código. Senão o Docker monta as imagens a partir das pastas `output`
antigas. O Git ignora essas pastas.

## Passo 3: suba os serviços {#step-3-start-the-services}

Passe os dois arquivos Compose, para o Compose conhecer os bancos de dados e os serviços juntos:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build
```

O `--build` monta as imagens antes de subi-las. Este comando é igual no Bash e no PowerShell.

| Serviço | Contêiner | Porta na sua máquina |
|---|---|---|
| Web UI | `ncafe-ui` | `5000` |
| Gateway | `ncafe-gateway` | `5050` |
| Admin API | `ncafe-admin` | `5010` |
| Cashier API | `ncafe-cashier` | `5020` |
| Barista API | duas cópias, com nomes dados pelo Compose | `5030` e `5031` |
| Workers do Admin, do Cashier e do Barista | `ncafe-admin-worker`, `ncafe-cashier-worker`, `ncafe-barista-worker` | nenhuma |

O Compose roda duas cópias da Barista API (`deploy: { replicas: 2 }`) e dá a elas as portas `5030` e `5031` na sua
máquina. Os workers não publicam nenhuma porta, porque nada fora do Docker precisa chamá-los.

O Compose não tem uma ordem de inicialização para o NCafe. Cada serviço reinicia sozinho se parar
(`restart: unless-stopped`), e os relays do outbox dos workers tentam enviar uma mensagem de novo até a fila dela existir.

::: details Para ir mais fundo: como os contêineres se encontram
Todo contêiner de serviço, menos o gateway, lê as configurações do
[`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local):

- `ASPNETCORE_ENVIRONMENT=Development`, que liga o Swagger e os endpoints `/health` e `/alive`.
- As connection strings, usando os nomes dos contêineres: `esdb://eventstore:2113?tls=false`,
  `amqp://myuser:mypassword@rabbitmq:5672` e `redis:6379`.
- `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` e `BARISTA_BASE_ADDRESS`, todos em `http://localhost:5050`. O contêiner
  da interface web grava esses valores no `config.json` quando sobe
  ([`40-write-config.sh`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/docker-entrypoint.d/40-write-config.sh)),
  e a página lê esse arquivo para encontrar o gateway.

O gateway tem as suas próprias configurações em `services-compose.yaml`. Ele acessa as APIs em `http://admin:8080`,
`http://cashier:8080` e `http://barista:8080`, e aceita chamadas de páginas servidas em `http://localhost:5000` e
`http://localhost:5173`. Dentro dos contêineres, os serviços .NET escutam na porta `8080` e rodam com um usuário que não
é root.

A imagem da interface web é montada em duas etapas. Uma etapa `node:24-alpine` instala os pacotes e compila o app, e
depois uma etapa `nginx:1.30-alpine` serve os arquivos compilados na porta `80`.
:::

## Abra o app {#open-the-app}

Abra `http://localhost:5000`. A página chama o gateway em `http://localhost:5050`. Depois siga
[Experimente](/pt-BR/run/try-it).

Cada API também serve o [Swagger](https://swagger.io/tools/swagger-ui/), uma página que lista os endpoints dela e deixa
você chamá-los:

- Admin: `http://localhost:5010/swagger`
- Cashier: `http://localhost:5020/swagger`
- Barista: `http://localhost:5030/swagger` e `http://localhost:5031/swagger`

Para ler a saída de um contêiner, por exemplo a da Cashier API:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml logs -f cashier
```

Esta forma de rodar não envia traces nem métricas para lugar nenhum.
[Rodar as peças por conta própria](/pt-BR/run/standalone#why-there-is-no-telemetry-here) explica por quê.

## Variante: a interface web com Vite {#variant-the-web-ui-with-vite}

Se você está mexendo na interface web, rode-a com o servidor de desenvolvimento dela, o [Vite](https://vite.dev/), e
deixe todo o resto no Docker. O Vite recarrega a página assim que você salva um arquivo.

Primeiro, suba tudo menos o contêiner `web-ui`:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build --scale web-ui=0
```

Depois suba o Vite. Para isso você precisa do Node.js 24. Estes comandos são iguais no Bash e no PowerShell.

```sh
cd src/UI/NCafe.Web
npm install
npm run dev
```

Abra `http://localhost:5173`. A página usa o mesmo gateway na porta `5050`, indicado no
[`public/config.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json) da interface
web, e o gateway no Compose já aceita esse endereço.

## Pare o sistema {#stop-it}

```sh
docker compose -f services-compose.yaml -f infrastructure-compose.yaml down
```

O `down` remove os contêineres e mantém os volumes, então os seus produtos e pedidos continuam lá na próxima vez. Para
começar de novo com os dados vazios, veja [Apague e reconstrua os dados](/pt-BR/operations/reset). Os três bancos
precisam ser apagados juntos.

<div class="deeper">

**Para ir mais fundo:** [Experimente](/pt-BR/run/try-it) guia você por um pedido. [Portas e URLs](/pt-BR/reference/ports)
lista todos os endereços numa só tabela.

</div>

## Saiba mais {#learn-more}

- Docker, [Docker Compose overview](https://docs.docker.com/compose/)
- Docker, [Volumes](https://docs.docker.com/engine/storage/volumes/)
- Docker, [Networking overview](https://docs.docker.com/engine/network/)
