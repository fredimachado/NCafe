# Portas e URLs

::: tip Em resumo
Esta página lista onde cada parte do NCafe escuta em cada jeito de rodar o app, mais os logins de desenvolvimento do
RabbitMQ, do Redis e do KurrentDB. Use-a como tabela de consulta. [Rode o NCafe](/pt-BR/run/prerequisites) explica cada
configuração.
:::

Uma **porta** é o número que escolhe um programa em uma máquina, o `5050` em `http://localhost:5050`. `localhost`
significa a sua própria máquina. Sob o [Aspire](/pt-BR/run/aspire), as APIs, os workers e o gateway mantêm as portas dos
seus launch profiles, enquanto a web UI e os três stores recebem portas novas a cada execução. Leia os endereços atuais
na página **Resources** do painel ou rode `aspire describe`.

## Os programas do NCafe {#ncafe-s-programs}

| Programa | [Docker Compose](/pt-BR/run/docker) | [Standalone](/pt-BR/run/standalone) | Aspire |
|---|---|---|---|
| Web UI | `http://localhost:5000` | `http://localhost:5173` | Porta nova a cada execução, resource `web-ui` |
| Gateway | `http://localhost:5050` | `http://localhost:5050` | `http://localhost:5050`, resource `gateway`. O AppHost o inicia com o launch profile `aspire`. |
| API do Admin | `http://localhost:5010` | `http://localhost:5010` | `http://localhost:5010`, resource `admin-api` |
| API do Cashier | `http://localhost:5020` | `http://localhost:5020` | `http://localhost:5020`, resource `cashier-api` |
| API do Barista | `http://localhost:5030` e `http://localhost:5031`, uma por cópia | `http://localhost:5030` | `http://localhost:5030`, resource `barista-api`. O proxy do Aspire nessa porta distribui as requisições entre as duas cópias. |
| Worker do Admin | Não publicado | `http://localhost:5015` | `http://localhost:5015`, resource `admin-worker` |
| Worker do Cashier | Não publicado | `http://localhost:5025` | `http://localhost:5025`, resource `cashier-worker` |
| Worker do Barista | Não publicado | `http://localhost:5035` | `http://localhost:5035`, resource `barista-worker` |

Fontes: [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) para o Compose,
e o `Properties/launchSettings.json` de cada projeto para as execuções standalone. Um **launch profile** nesse arquivo
diz ao `dotnet run` como iniciar o projeto, incluindo o endereço. A porta standalone da web UI é a padrão do Vite,
`5173`, definida em
[`vite.config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts). Sob o Aspire, o
Vite usa a porta que o Aspire passa em `PORT`.

A web UI encontra o gateway pelo `/config.json`. Nas execuções com Compose e standalone, ele aponta para
`http://localhost:5050/admin`, `/cashier` e `/barista`.

## Stores de dados {#data-stores}

As execuções com Docker Compose e standalone usam os containers de
[`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml).

| Store | Endereço na sua máquina | Usado para |
|---|---|---|
| KurrentDB | `http://localhost:2113` | Conexões de clientes (`esdb://localhost:2113?tls=false`) e a [web UI](https://docs.kurrent.io/server/v26.1/features/admin-ui). A web UI legada fica em `/web`. |
| RabbitMQ | `localhost:5672` | Mensagens, via AMQP |
| Gerenciamento do RabbitMQ | `http://localhost:15672` | A página web de gerenciamento |
| Redis | `127.0.0.1:6379` | Modelos de leitura. Publicado só em `127.0.0.1`, porque não tem senha. |

Sob o Aspire, esses mesmos stores são os resources `eventstore`, `rabbitmq` e `redis`. O resource `rabbitmq` tem um
endpoint separado para a página de gerenciamento.

## Dentro do Docker Compose {#inside-docker-compose}

Os containers na rede `ncafe` chamam uns aos outros pelo nome. Estes são os endereços que os containers usam, não os que
você abre na sua máquina.

| Nome | Porta dentro da rede | Quem chama |
|---|---|---|
| `eventstore` | `2113` | APIs e workers |
| `rabbitmq` | `5672` | APIs e workers |
| `redis` | `6379` | APIs e workers |
| `admin`, `cashier`, `barista` | `8080` | O gateway |

Os containers .NET escutam na `8080`, e o nginx da web UI escuta na `80`. O Compose mapeia essas portas para as portas
do host da primeira tabela.

## O painel do Aspire {#the-aspire-dashboard}

O
[`launchSettings.json`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Properties/launchSettings.json)
do AppHost define os endereços do próprio painel. O `aspire run` mostra o link do painel com um token de login.

| Profile do AppHost | Painel | Endpoint OTLP, para onde os serviços enviam telemetria | Resource service, de onde o painel lê o estado dos resources |
|---|---|---|---|
| `https` | `https://localhost:17129` | `https://localhost:21182` | `https://localhost:22264` |
| `http` | `http://localhost:15064` | `http://localhost:19224` | `http://localhost:20043` |

No [Kedgr](/pt-BR/run/kedgr), o painel roda como o app `aspire-dashboard`. A página dele escuta na `18888`, que o
túnel publica atrás de um login do Cloudflare Access, e os serviços mandam OTLP por gRPC para `aspire-dashboard-web:18889`. O agente do Kedgr manda a sua
própria telemetria para o app `otel-collector` no loopback do servidor, porta `4318`.

## Caminhos que todo serviço responde {#paths-every-service-answers}

| Caminho | Respondido por | Quando |
|---|---|---|
| `/swagger` | APIs do Admin, do Cashier e do Barista | Só em `Development` |
| `/health` | APIs, workers e o gateway | Só em `Development`. Roda todos os health checks. |
| `/alive` | APIs, workers e o gateway | Só em `Development`. Roda só o check `live`, que diz que o processo está rodando. |
| `/healthz` | APIs, workers e o gateway (`OK`), o nginx do container da web UI (`Ok`) | Sempre |
| `/config.json` | A web UI | Sempre. Ele informa à página o endereço do gateway para cada serviço. |

As configurações na sua máquina rodam os serviços em `Development`. Abra o Swagger no endereço próprio de cada API, não
pelo gateway. O [Kedgr](/pt-BR/run/kedgr) os roda em `Production`, então as verificações de saúde dele chamam `/healthz`.

## Caminhos do gateway {#gateway-paths}

| Caminho no gateway | Encaminhado para |
|---|---|
| `/admin/...` | API do Admin, sem `/admin` |
| `/cashier/...` | API do Cashier, sem `/cashier` |
| `/barista/...` | API do Barista, sem `/barista`, incluindo o hub do SignalR em `/barista/orderHub` |

[Gateway](/pt-BR/services/gateway) explica as rotas.

## Logins de desenvolvimento {#development-logins}

Estes logins servem para rodar o NCafe na sua própria máquina. Eles não são secretos, e o NCafe não tem logins
próprios.

| Store | Docker Compose e standalone | Aspire |
|---|---|---|
| RabbitMQ | Usuário `myuser`, senha `mypassword` | Usuário `guest`, senha criada pelo Aspire |
| Redis | Sem senha | Senha criada pelo Aspire |
| KurrentDB | Sem login, sem TLS | Sem login, sem TLS |

- Os valores do Compose estão em
  [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml),
  [`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local) e no `appsettings.json` de cada serviço.
- Sob o Aspire, rode `aspire secret list` na raiz do repositório para ler as senhas que o Aspire criou.
  [Dados e senhas](/pt-BR/run/aspire#data-and-passwords) explica onde o Aspire as guarda.
- O KurrentDB roda em modo inseguro (`KURRENTDB_INSECURE=true` no Compose), que desliga TLS, autenticação e
  autorização. As connection strings dele terminam em `tls=false` e não levam usuário.
- Uma publicação com o [Kedgr](/pt-BR/run/kedgr) roda num servidor, então não usa esses logins. O usuário do RabbitMQ
  é `ncafe`, com a senha guardada em `RABBITMQ_PASSWORD`, e o Redis pede o `REDIS_PASSWORD`, que o Kedgr gera. Nada tem
  porta no endereço público do servidor: a web UI e o gateway têm hostnames públicos, e as interfaces do KurrentDB e do
  RabbitMQ escutam no loopback do servidor.

<div class="deeper">

**Para ir mais fundo:** [Olhe por dentro](/pt-BR/run/look-inside) mostra o que abrir em cada um desses endereços.

</div>
