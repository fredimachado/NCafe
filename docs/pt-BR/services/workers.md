# Workers

::: tip Em resumo
Cada serviço do NCafe tem um segundo programa ao lado da API, chamado worker. O worker mantém as listas do serviço no
Redis atualizadas e envia as mensagens do serviço para o RabbitMQ. Esta página diz o que cada worker faz, por que esse
trabalho fica fora da API e como verificar se um worker está saudável.
:::

## O que é um worker {#what-a-worker-is}

Imagine os fundos do café. O caixa atende os clientes no balcão. Alguém lá nos fundos copia cada pedido novo no quadro
e leva as comandas para o barista. Ninguém no balcão espera por essa pessoa, e os fundos podem parar por um minuto sem
fechar o balcão.

No NCafe, esses fundos são um **worker**. É um pequeno programa .NET que os usuários nunca chamam. Ele roda dois
[hosted services](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services). Um hosted service é uma
tarefa em segundo plano que o .NET inicia junto com o programa e para quando o programa é encerrado. As duas tarefas de
um worker são:

- **A projeção.** Ela lê os eventos do serviço no KurrentDB, o banco de dados que guarda todos os eventos, e grava uma
  cópia dos dados pronta para leitura no [Redis](https://redis.io/docs/latest/), um armazenamento rápido em memória.
  Essa cópia se chama **modelo de leitura**. A API responde às requisições de listas a partir dela.
  [Projeções e modelos de leitura](/pt-BR/concepts/projections) explica a ideia.
- **O relay do outbox.** Ele lê os mesmos eventos e transforma os que outros serviços precisam em mensagens no
  [RabbitMQ](/pt-BR/concepts/messaging), o message broker. [O outbox](/pt-BR/concepts/outbox) explica a ideia.

O KurrentDB se chamava EventStoreDB, por isso o código e as configurações ainda dizem `EventStore`. O worker é um app
ASP.NET Core só para poder responder a health checks. Ele não tem nenhum outro endpoint.

## Os três workers {#the-three-workers}

Cada worker lê um **stream de categoria**, que o KurrentDB monta sozinho. Por exemplo, `$ce-order` aponta para cada
evento de cada stream `order-...`, então um único leitor vê todos os pedidos do Cashier na ordem em que foram
armazenados. [KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html)
explica os streams de categoria.

| Worker | Lê | Projeta no Redis | Repassa ao RabbitMQ |
|---|---|---|---|
| `admin-worker` | `$ce-product` | `admin:product`, o cardápio na página Admin | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` para o Cashier, na exchange `admin` |
| `cashier-worker` | `$ce-order` | `cashier:order`, a lista Orders e o quadro Pickup | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` para o Barista, na exchange `cashier` |
| `barista-worker` | `$ce-baristaOrder` | `barista:baristaOrder`, as comandas na página Barista | `OrderPreparationStartedMessage`, `OrderPreparedMessage` para o Cashier, na exchange `barista` |

Cada relay lê seu stream por meio de um **grupo de assinatura persistente** do KurrentDB, chamados
`admin-outbox-relay`, `cashier-outbox-relay` e `barista-outbox-relay`. É o KurrentDB, não o worker, que lembra até onde
cada grupo chegou.

Alguns eventos nunca saem do seu serviço. O relay do Cashier ignora os eventos de carrinho, pagamento e reembolso, então
o dinheiro fica dentro do Cashier. O relay do Barista nunca devolve os pedidos, cancelamentos e pedidos para refazer que
recebeu do Cashier.

O diagrama mostra o `cashier-worker`. Os outros dois têm o mesmo formato.

```mermaid
flowchart LR
  API[API do Cashier] -- "armazena eventos" --> KDB[("KurrentDB: $ce-order")]
  KDB --> P["Projeção"]
  KDB --> R[Relay do outbox]
  P -- "grava" --> RD[("Redis: cashier:order")]
  API -- "lê listas" --> RD
  R -- "publica" --> MQ[["RabbitMQ: exchange cashier"]]
  MQ --> B[API do Barista]
```

Parte do trabalho em segundo plano fica nas APIs, porque são as APIs que recebem mensagens. O Cashier recebe mensagens
de produto e de andamento dos pedidos. O Barista recebe mensagens de pedidos e as envia para as telas. A cópia do
cardápio do Cashier, `cashier:product`, é gravada pela API do Cashier conforme as mensagens de produto chegam.
[Catálogo de produtos](/pt-BR/services/cashier/catalog) explica por que ela não tem projeção.

<div class="deeper">

**Para ir mais fundo:** o código de cada worker está no seu `Program.cs`:
[admin-worker](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/Program.cs),
[cashier-worker](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Worker/Program.cs),
[barista-worker](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Worker/Program.cs). O
código compartilhado é
[EventStoreProjectionService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreProjectionService.cs)
e
[EventStoreOutboxRelay.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs).

</div>

## Por que esse trabalho roda fora das APIs {#why-this-work-runs-outside-the-apis}

O trabalho da API é responder rápido às pessoas. O trabalho do worker é acompanhar o event store. Manter os dois
separados tem três efeitos no NCafe:

- **Uma API nunca publica uma mensagem.** Fazer um pedido só armazena `OrderPlaced`. O relay publica depois, então o
  caixa consegue anotar pedidos enquanto o RabbitMQ está fora do ar. Um teste da API do Cashier faz um pedido sem
  nenhum broker para provar isso.
- **As cópias da API não repetem a leitura.** O Barista roda duas cópias da API. Se cada cópia rodasse a projeção, as
  duas leriam todos os eventos do Barista e disputariam a gravação do mesmo modelo de leitura. Com um único worker, cada
  evento é lido uma vez para a projeção. O comentário no topo do `Program.cs` de cada worker dá esse motivo.
- **Você pode reiniciar um lado sozinho.** Reiniciar o worker não afeta nenhuma requisição HTTP. Reiniciar uma API não
  impede os modelos de leitura de se atualizarem.

Os testes garantem essa divisão. O host de testes de cada API falha com "The API registered a projection or the outbox
relay; they run in the worker" se alguém levar esse trabalho de volta para uma API.

## Uma cópia de cada, e por que uma sobreposição é segura {#one-copy-of-each-and-why-an-overlap-is-safe}

O Aspire e o Docker Compose rodam exatamente uma cópia de cada worker. O Compose dá a cada worker um nome de container
fixo (`ncafe-admin-worker`, `ncafe-cashier-worker`, `ncafe-barista-worker`). O AppHost, o projeto que diz ao Aspire o
que iniciar, não pede cópias extras de nenhum worker.

Durante um reinício, a cópia antiga pode ainda estar parando enquanto a nova inicia. Por alguns segundos, as duas leem
eventos. Isso é seguro, por dois motivos.

- **A projeção.** Cada gravação no Redis é um pequeno script, que o Redis roda em um único passo. Ele salva o modelo de
  leitura e o **checkpoint** juntos. O checkpoint é a posição do último evento aplicado. O script só grava se o
  checkpoint armazenado for o que esta cópia espera. Se a outra cópia chegou antes, esta cópia vê o checkpoint mais
  novo, adota esse valor e pula o evento. O teste `TwoInstances_ApplyEachEventOnce` verifica isso.
- **O relay.** O KurrentDB entrega cada evento a um membro do grupo de assinatura, e cada relay segura um evento por
  vez. Se um relay para antes de confirmar (ack) um evento, o KurrentDB entrega esse evento ao outro. No pior caso, uma
  mensagem sai duas vezes com o mesmo `MessageId`, e a segunda cópia não muda nada no serviço que a recebe.

Mais cópias não ganhariam nada. Cada projeção extra só leria os mesmos eventos de novo.

<div class="deeper">

**Para ir mais fundo:** [Projeções e modelos de leitura](/pt-BR/concepts/projections) trata dos checkpoints e do que
acontece quando o Redis volta no tempo. [O outbox](/pt-BR/concepts/outbox) trata das novas tentativas e do
estacionamento de eventos. [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que uma segunda cópia
de uma mensagem não muda nada.

</div>

## Configurações que precisam bater com a API {#settings-that-must-match-the-api}

Um worker e sua API são dois programas que compartilham dados, então algumas configurações precisam concordar. Cada
worker as lê do seu próprio `appsettings.json`.

| Configuração | Precisa bater com | O que dá errado se não bater |
|---|---|---|
| `ReadModels:KeyPrefix` | A API do mesmo serviço: `admin`, `cashier` ou `barista` | O worker grava com um prefixo e a API lê outro. As listas ficam vazias, sem nenhum erro. |
| `ConnectionStrings:EventStore` e `ConnectionStrings:Redis` | A API do mesmo serviço | O worker acompanha um banco diferente daquele em que a API grava. |
| `RabbitMq:ExchangeName` | A exchange que o serviço receptor assina | O RabbitMQ não tem fila para a mensagem. O relay tenta de novo e depois estaciona o evento. |
| `EventStore:OutboxRelay:GroupName` | Nada, mas mantenha estável | Um nome novo cria um grupo novo, que começa do primeiro evento e publica tudo de novo. |

Cada projeto de testes de API verifica a primeira linha. O teste `TestHost_ReadsTheKeyPrefixItsWorkerWrites` compara o
prefixo da API com o `appsettings.json` do worker. O prefixo só pode ter letras minúsculas, dígitos e `-`. Qualquer
outra coisa interrompe o programa na inicialização com "ReadModels:KeyPrefix is required and may contain only
lowercase letters, digits and '-'."

[Configuração](/pt-BR/reference/configuration) lista cada configuração com seu valor padrão e a faixa permitida.

## Saúde e portas {#health-and-ports}

Um **health check** é um endpoint que uma ferramenta pode chamar para perguntar "você está rodando?". Os workers têm
dois, dos [health checks do ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks), além do
`/healthz`:

- `/alive` responde `Healthy` quando o processo está de pé.
- `/health` roda todos os health checks registrados no programa.

Os dois só existem quando o programa roda no ambiente `Development`. Os launch profiles e o arquivo `.env-local` do
Compose definem isso. Como as APIs e o gateway, cada worker também responde `OK` em `/healthz` em qualquer ambiente.
O [Berthy](/pt-BR/run/berthy) roda os workers em `Production`, então as verificações de saúde dos contêineres dele chamam
`/healthz`.

| Worker | Rodando você mesmo | Aspire | Docker Compose | Berthy |
|---|---|---|---|---|
| `admin-worker` | http://localhost:5015 | Porta no painel, saúde por `/alive` | Porta 8080 dentro do container, não publicada | Porta 8080 dentro do container, saúde por `/healthz` |
| `cashier-worker` | http://localhost:5025 | Porta no painel, saúde por `/alive` | Porta 8080 dentro do container, não publicada | Porta 8080 dentro do container, saúde por `/healthz` |
| `barista-worker` | http://localhost:5035 | Porta no painel, saúde por `/alive` | Porta 8080 dentro do container, não publicada | Porta 8080 dentro do container, saúde por `/healthz` |

Quando você roda um worker por conta própria, verifique assim:

```sh
curl http://localhost:5025/alive
```

No Aspire, o AppHost também decide quando cada worker inicia. Os três esperam o KurrentDB, o RabbitMQ e o Redis. O
`admin-worker` e o `barista-worker` também esperam a API do Cashier, porque as mensagens deles vão para as filas do
Cashier e o RabbitMQ devolve uma mensagem que não tem fila para onde ir. A API do Cashier só responde `/alive` depois
de criar essas filas. O `cashier-worker` não espera o Barista, porque isso significaria esperar as duas cópias do
Barista. O relay dele tenta de novo até uma cópia do Barista criar as filas.

<div class="deeper">

**Para ir mais fundo:** [Portas e URLs](/pt-BR/reference/ports) lista todos os endereços. A ordem de inicialização está
no [Program.cs do AppHost](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs).

</div>

## Como acompanhar um worker {#how-to-watch-a-worker}

### Leia os logs {#read-its-logs}

::: code-group
```sh [Aspire]
aspire logs cashier-worker --follow
```
```sh [Docker Compose]
docker logs -f ncafe-cashier-worker
```
:::

O painel do Aspire mostra os mesmos logs no recurso `cashier-worker`. Quando você roda o worker por conta própria, os
logs vão para o terminal dele. Estas linhas dizem o que o worker está fazendo:

| Linha de log | Significado |
|---|---|
| `Subscribing to EventStore stream '$ce-order' after checkpoint {Checkpoint}.` | A projeção está iniciando, ou reiniciando, a partir do seu checkpoint. |
| `Caught up with EventStore stream '$ce-order'.` | A projeção aplicou todos os eventos armazenados até agora. |
| `Outbox relay subscribed to $ce-order as cashier-outbox-relay.` | O relay está conectado ao seu grupo. |
| `Relayed OrderPlaced {EventId} as OrderPlacedMessage.` | O RabbitMQ confirmou uma mensagem. |
| `Publishing {EventType} {EventId} failed on delivery {RetryCount}; retrying in {Delay}.` | Um aviso. O RabbitMQ está fora do ar ou não tem fila para a mensagem. |
| `Projection of EventStore stream '$ce-order' failed; resubscribing from the last checkpoint in {Delay}.` | Um erro. O KurrentDB ou o Redis está fora do ar, ou um handler falhou. |
| `Parking {EventType} {EventId} for {CorrelationId} after {Attempts} failed publish attempts. ...` | Um erro. O relay desistiu de um evento. |

As três últimas linhas indicam que algo está errado. [O que acontece quando uma parte falha](/pt-BR/operations/failures)
explica cada caso, e [Eventos estacionados](/pt-BR/operations/parked-events) trata do último.

### Siga uma mensagem em um trace {#follow-a-message-in-a-trace}

No Aspire, abra **Traces** no painel. Cada mensagem publicada tem um span com o nome do seu evento, como
`OrderPlaced relay`. O span entra no trace da requisição que armazenou o evento, então você pode seguir um pedido desde
o clique no Cashier até o Barista recebê-lo. Só o Aspire coleta traces. [Observabilidade](/pt-BR/concepts/observability)
explica traces e spans.

### Veja as posições armazenadas {#look-at-the-stored-positions}

A projeção guarda o checkpoint no mesmo hash do Redis que os seus modelos de leitura, no campo `$checkpoint`. Com o
Docker Compose:

```sh
docker compose -f infrastructure-compose.yaml exec redis redis-cli HGET cashier:order '$checkpoint'
```

Mantenha as aspas simples. Sem elas, tanto o Bash quanto o PowerShell tratam `$checkpoint` como uma variável.

A posição do relay fica no KurrentDB. Abra a interface do KurrentDB, clique em **Legacy UI**, vá em **Persistent
Subscriptions** e abra o grupo `cashier-outbox-relay` em `$ce-order`. Ele mostra o progresso do grupo e quantos eventos
estão estacionados. Com o Compose, a interface fica em http://localhost:2113. No Aspire, abra o endpoint `eventstore`
pelo painel.

<div class="deeper">

**Para ir mais fundo:** [Configuração](/pt-BR/reference/configuration) lista as configurações de retry e backoff das
duas tarefas. [Apague e reconstrua os dados](/pt-BR/operations/reset) mostra como reconstruir um modelo de leitura de
propósito.

</div>

## Saiba mais {#learn-more}

- Microsoft, [Background tasks with hosted services in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services)
- Microsoft, [Worker services in .NET](https://learn.microsoft.com/dotnet/core/extensions/workers)
- Kurrent, [Persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html)
- Aspire, [Health checks](https://aspire.dev/fundamentals/health-checks/)
