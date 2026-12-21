# Olhe por dentro

::: tip Em resumo
O NCafe vem com ferramentas para você vê-lo trabalhar: o painel do Aspire para logs e traces, a interface web do
KurrentDB para os eventos guardados, a página de gerenciamento do RabbitMQ para as filas, o `redis-cli` para os modelos
de leitura e o Swagger para cada API. Esta página mostra onde fica cada uma e o que procurar, incluindo como acompanhar
um pedido da tela Cashier até o quadro do Barista num único trace.
:::

## Por que olhar por dentro {#why-look-inside}

Quando você faz um pedido, muita coisa acontece longe dos olhos. O Cashier guarda um evento, um worker publica uma
mensagem, o Barista a recebe e todas as telas Barista se atualizam. Se algo dá errado, a página web só mostra o
resultado final.

Essas ferramentas deixam você ver cada passo. Pense nelas como os bastidores da cafeteria: o caderno de pedidos, o
trilho das comandas e a prateleira das bebidas prontas, tudo aberto para você ler.

| Ferramenta | O que você vê | Disponível com |
|---|---|---|
| [Painel do Aspire](#the-aspire-dashboard) | Cada programa, com os logs, traces e métricas dele | Aspire e Kedgr |
| [Interface web do KurrentDB](#kurrentdb-stored-events) | Cada evento guardado | Todas as formas |
| [Página de gerenciamento do RabbitMQ](#rabbitmq-exchanges-and-queues) | Exchanges, filas e mensagens esperando | Todas as formas |
| [Redis](#redis-read-models) | Os modelos de leitura que as telas mostram | Todas as formas |
| [Swagger](#swagger) | Os endpoints de cada API, que você pode chamar à mão | Todas as formas |

## O painel do Aspire {#the-aspire-dashboard}

O painel abre pelo link que o `aspire run` mostra. [Rode com o Aspire](/pt-BR/run/aspire#the-dashboard) traz o endereço.
Num servidor, o Kedgr roda o painel sozinho, sem as páginas Resources e Console:
[Publique com o Kedgr](/pt-BR/run/kedgr#the-aspire-dashboard) mostra como abri-lo.

- **Resources** lista cada peça do NCafe: os três contêineres, as APIs, os workers, o gateway e o `web-ui`. Cada linha
  mostra o estado do resource e os endpoints dele. Selecione um resource para ver os detalhes, incluindo as variáveis de
  ambiente. A Barista API aparece como duas cópias, cada uma com o seu próprio nome.
- **Console** mostra o que cada programa imprime, como num terminal. Para a Barista API, você pode escolher uma cópia
  ou todas.
- **Structured logs** mostra as mesmas entradas de log como registros com campos. Cada serviço envia os logs com a
  mensagem, os valores e os [scopes](https://learn.microsoft.com/dotnet/core/extensions/logging#log-scopes) deles. O
  consumidor de mensagens acrescenta `MessageId` e `CorrelationId` ao scope, então cada linha de log sobre uma mensagem
  leva o id da mensagem e o id do pedido ou produto dela.
- **Traces** mostra cada requisição e o trabalho que ela causou, passando por vários programas. A próxima seção
  acompanha um trace.
- **Metrics** mostra números ao longo do tempo. Os serviços do NCafe enviam métricas de requisições do ASP.NET Core,
  métricas do cliente HTTP e métricas do runtime .NET, como o uso de memória.

Docker Compose e `dotnet run` não têm painel.
[Rodar as peças por conta própria](/pt-BR/run/standalone#why-there-is-no-telemetry-here) explica por que eles não enviam
telemetria.

## Acompanhe um pedido num trace {#follow-one-order-in-a-trace}

Um **trace** é o registro de um trabalho enquanto ele passa pelo sistema. Cada passo dentro dele é um **span**, com um
nome, um horário de início e uma duração. [Observabilidade](/pt-BR/concepts/observability) explica os dois do zero.

Fazer um pedido gera um único trace que vai do gateway até o Barista, mesmo que o trabalho aconteça em cinco programas
e em momentos diferentes. Para encontrá-lo:

1. Faça um pedido na interface web, como mostra [Experimente](/pt-BR/run/try-it).
2. Abra **Traces** no painel.
3. Digite `POST /cashier` na caixa de filtro. O filtro procura nos nomes dos traces, e cada requisição ao Cashier é um
   trace com o nome do span do gateway: `gateway: POST /cashier/{**catch-all}`.
4. Abra o trace mais recente cuja coluna **Spans** mostra uma cópia do `barista-api`. Fazer um pedido é a única
   requisição ao Cashier cujo trabalho chega ao Barista.

![O trace de um pedido no painel do Aspire: dezesseis spans do gateway, da API do Cashier, do worker do Cashier, de uma cópia do Barista e do worker do Barista, desenhados como barras numa linha do tempo](/images/aspire-trace.png)

### Leia a tela do trace {#read-the-trace-view}

O painel desenha o trace como uma cascata, uma linha por span. Leia assim:

- **O recuo mostra o que causou o quê.** Uma linha abaixo de outra e empurrada para a direita é filha dela: trabalho
  feito por causa dela. `POST /orders/place` no `cashier-api` fica abaixo da chamada que o gateway encaminhou, e a
  gravação no KurrentDB fica abaixo da requisição.
- **As barras mostram o tempo.** Cada barra começa quando o seu span começou e tem o comprimento da duração dele, na
  escala do alto. Na imagem, o pedido inteiro levou 0,84 segundo, mas a requisição ao Cashier terminou em 17
  milissegundos. O resto é a viagem do pedido pelo outbox e pelo RabbitMQ até o Barista, depois que o caixa já tinha
  uma resposta.
- **O prefixo diz o tipo de trabalho.** O painel põe `DATA` na frente de uma chamada a banco de dados, `MSG` na frente
  de mensageria e `HTTP` na frente de uma chamada HTTP de saída, e dá a alguns spans o nome do sistema com que eles
  falam. A primeira linha `MSG rabbitmq` é o span do relay, `OrderPlaced relay`. Os detalhes do span mostram o nome
  completo.
- **Os círculos são linhas de log.** Cada círculo numa barra é uma entrada de log escrita durante aquele span. Passe o
  mouse sobre ele para ler.
- **O cabeçalho resume tudo**: a duração, o número de resources, a profundidade dos spans e quantos eles são.

Selecione uma linha para abrir os detalhes do span ao lado da cascata: o nome, o tipo, quanto tempo levou e cada tag
que ele leva. Este é o span do relay:

![Os detalhes do span OrderPlaced relay: o nome, o tipo Consumer e tags como messaging.destination cashier, messaging.message.conversation_id e messaging.rabbitmq.routing_key order_placed_message](/images/aspire-trace-span.png)

Essa imagem responde às perguntas que são difíceis num sistema distribuído. O pedido chegou ao Barista? Qual cópia
pegou? Para onde foi o tempo? Algum passo falhou? Um passo que falhou aparece marcado em vermelho, com as linhas de log
do seu programa na barra. Sem o trace, você leria os logs de cinco programas e os casaria pelo horário.

O trace tem spans destes resources, nesta ordem:

| Resource | Span | Criado por |
|---|---|---|
| `gateway` | O `POST` do navegador para `/cashier/orders/place` e a chamada que ele encaminha | Instrumentação do ASP.NET Core e do cliente HTTP |
| `cashier-api` | A requisição `POST /orders/place` e a gravação do `OrderPlaced` no KurrentDB | Instrumentação do ASP.NET Core e o cliente do KurrentDB |
| `cashier-worker` | O evento chegando nas suas assinaturas, `OrderPlaced relay`, e dentro dele a publicação no RabbitMQ | O cliente do KurrentDB, o source `NCafe.MessageBus.OutboxRelay` e o cliente do RabbitMQ |
| `barista-api` | A entrega pelo RabbitMQ e `order_placed_message receive`, numa das duas cópias, com a gravação da nova comanda no KurrentDB | O cliente do RabbitMQ, o source `NCafe.MessageBus.Consumer` e o cliente do KurrentDB |
| `barista-worker` | O evento da comanda chegando nas suas assinaturas | O cliente do KurrentDB |

As últimas linhas, `HTTP POST 200` para `eventstore`, são chamadas que o cliente do KurrentDB faz por HTTP/2,
registradas pela instrumentação do cliente HTTP do .NET.

Os dois spans do NCafe levam tags que você pode ler nos detalhes do span:

| Tag | Em `OrderPlaced relay` | Em `order_placed_message receive` |
|---|---|---|
| `messaging.message.id` | O id do evento no KurrentDB | O mesmo id, lido da mensagem |
| `messaging.message.conversation_id` | O id do pedido | O mesmo id de pedido |
| `messaging.destination` | `cashier`, a exchange | `cashier` |
| `messaging.rabbitmq.routing_key` | `order_placed_message` | `order_placed_message` |

Pode haver um intervalo na linha do tempo entre a requisição ao Cashier e o span do relay. A requisição termina assim
que o evento é guardado. O worker pega o evento um instante depois.

<div class="deeper">

**Para ir mais fundo:** [Observabilidade](/pt-BR/concepts/observability#how-one-trace-crosses-three-programs) explica
como o id do trace viaja pelos metadados do evento no KurrentDB e pelos headers da mensagem no RabbitMQ.

</div>

## KurrentDB: eventos guardados {#kurrentdb-stored-events}

O KurrentDB é o event store. Ele se chamava EventStoreDB, e por isso o resource dele no Aspire se chama `eventstore`.
Ele tem uma interface web na porta HTTP dele:

- **Docker Compose e execuções por conta própria:** `http://localhost:2113`.
- **Aspire:** o endpoint do resource `eventstore` no painel.
- **Kedgr:** `https://ncafe-kurrentdb-dev.skynet.homes` em `dev`, atrás de um login do Cloudflare Access, ou
  `http://localhost:2113` por um túnel SSH até o servidor.
  [Publique com o Kedgr](/pt-BR/run/kedgr#the-kurrentdb-and-rabbitmq-pages) mostra os dois, e como abri-la pela rede
  de casa.

O KurrentDB 26.1 tem duas interfaces web. A página na raiz é a interface embutida mais nova. A interface antiga, em
`/web` no mesmo endereço, tem as abas **Stream Browser** e **Persistent Subscriptions** que esta seção usa. O NCafe liga
o AtomPub over HTTP (`KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true`) tanto no Aspire quanto no Compose, porque o navegador
de streams lê os streams por ele.

**Streams.** Um stream é uma lista ordenada de eventos sobre uma coisa. O NCafe dá a cada stream o nome do tipo do
agregado e o id dele, sem os hífens no id:

| Serviço | Nome do stream | Stream de categoria |
|---|---|---|
| Admin | `product-<id>` | `$ce-product` |
| Cashier | `order-<id>` | `$ce-order` |
| Barista | `baristaOrder-<id>` | `$ce-baristaOrder` |

Um **stream de categoria**, como `$ce-order`, guarda links para os eventos de todos os streams daquela categoria, aqui
todos os pedidos do Cashier. As projeções padrão do KurrentDB montam esses streams, e os workers do NCafe os leem. Abra
um evento para ver os dados e os metadados dele. Os metadados guardam `EventClrTypeName`, o tipo .NET do evento, e
normalmente `$traceId` e `$spanId`, o trace em que o evento foi guardado.

**Assinaturas persistentes.** O relay do outbox de cada worker lê o stream de categoria dele por um grupo de assinatura
persistente. O KurrentDB acompanha, no servidor, quais eventos o grupo já tratou:

| Stream | Grupo |
|---|---|
| `$ce-product` | `admin-outbox-relay` |
| `$ce-order` | `cashier-outbox-relay` |
| `$ce-baristaOrder` | `barista-outbox-relay` |

A aba Persistent Subscriptions mostra o progresso de cada grupo e as mensagens estacionadas (parked) dele, os eventos
que o relay desistiu de enviar. [Eventos estacionados](/pt-BR/operations/parked-events) explica quando isso acontece e
como reprocessá-los.

## RabbitMQ: exchanges e filas {#rabbitmq-exchanges-and-queues}

A página de gerenciamento do RabbitMQ mostra como as mensagens andam entre os serviços.

| Forma de rodar | Endereço | Login |
|---|---|---|
| Docker Compose e execuções por conta própria | `http://localhost:15672` | `myuser` / `mypassword` |
| Aspire | O endpoint de gerenciamento do resource `rabbitmq` no painel | `guest` e a senha que o Aspire criou, veja [Dados e senhas](/pt-BR/run/aspire#data-and-passwords) |
| Kedgr | `https://ncafe-rabbitmq-dev.skynet.homes` em `dev`, atrás de um login do Cloudflare Access, ou `http://localhost:15672` por um túnel SSH, veja [Publique com o Kedgr](/pt-BR/run/kedgr#the-kurrentdb-and-rabbitmq-pages) | `ncafe` e a senha que você guardou em `RABBITMQ_PASSWORD` |

**Exchanges.** Uma exchange é para onde um publicador envia as mensagens. Cada serviço que publica tem uma topic
exchange com o nome dele: `admin`, `cashier` e `barista`.

**Filas.** Uma fila guarda as mensagens até um consumidor pegá-las. Cada assinatura no NCafe tem a sua própria fila,
com o nome `<prefix>.<exchange>.<routing key>`:

| Fila | Consumidor | Mensagens |
|---|---|---|
| `barista-service.cashier.order_placed_message` | Barista API | `OrderPlacedMessage` |
| `barista-service.cashier.order_canceled_message` | Barista API | `OrderCanceledMessage` |
| `barista-service.cashier.order_remake_requested_message` | Barista API | `OrderRemakeRequestedMessage` |
| `cashier-service.admin.product_created_message` | Cashier API | `ProductCreatedMessage` |
| `cashier-service.admin.product_changed_message` | Cashier API | `ProductChangedMessage` |
| `cashier-service.admin.product_deleted_message` | Cashier API | `ProductDeletedMessage` |
| `cashier-service.barista.order_preparation_started_message` | Cashier API | `OrderPreparationStartedMessage` |
| `cashier-service.barista.order_prepared_message` | Cashier API | `OrderPreparedMessage` |

Cada fila tem uma parceira chamada `<queue>.dead-letter`. Uma mensagem que continua falhando vai parar lá em vez de se
perder. [Mensagens em dead letter](/pt-BR/operations/dead-letters) explica o que fazer com ela. Todas são
[quorum queues](https://www.rabbitmq.com/docs/quorum-queues) duráveis.

Abra uma fila do Barista com o Aspire ou o Compose e você vê dois consumidores, um para cada cópia do Barista. O
RabbitMQ entrega cada mensagem a um deles. Na maior parte do tempo as filas estão vazias, porque um consumidor pega cada
mensagem assim que ela chega.

## Redis: modelos de leitura {#redis-read-models}

O Redis guarda os modelos de leitura, os dados no formato que as telas precisam. Cada projeção guarda os dados dela num
[hash](https://redis.io/docs/latest/develop/data-types/hashes/) do Redis, uma chave com muitos campos. Cada campo é um
produto ou pedido guardado como JSON, além de um campo `$checkpoint` que registra até onde a projeção já leu.

| Chave | Guarda |
|---|---|
| `admin:product` | Os produtos do Admin |
| `cashier:product` | A cópia do cardápio do próprio Cashier, mantida a partir das mensagens do Admin, sem `$checkpoint` |
| `cashier:order` | Os pedidos que as telas do Cashier mostram |
| `barista:baristaOrder` | As comandas no quadro do Barista |

Use o `redis-cli`, a ferramenta de linha de comando do Redis, dentro do contêiner do Redis. Com o Docker Compose, o
contêiner se chama `redis` e não tem senha:

```sh
docker exec -it redis redis-cli HGETALL cashier:order
docker exec -it redis redis-cli --scan
```

O `HGETALL` mostra cada campo do hash e o valor dele. O `--scan` lista todas as chaves.

Com o Aspire, o Redis tem senha e o contêiner tem um nome gerado. Encontre o nome e depois passe a senha com `-a`:

```sh
docker ps --filter name=redis
docker exec -it <container> redis-cli -a <password> HGETALL cashier:order
```

[Dados e senhas](/pt-BR/run/aspire#data-and-passwords) mostra como ler a senha.

## Swagger {#swagger}

Cada API serve o [Swagger](https://swagger.io/tools/swagger-ui/), uma página que lista os endpoints dela e deixa você
enviar requisições à mão. O Swagger só fica ligado no ambiente `Development`, que todas as formas de rodar na sua
máquina usam. Uma publicação com o [Kedgr](/pt-BR/run/kedgr) roda em `Production`, então não tem Swagger.

| Forma de rodar | Admin | Cashier | Barista |
|---|---|---|---|
| Docker Compose | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` e `http://localhost:5031/swagger` |
| Por conta própria | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` |
| Aspire | O endpoint da API no painel, mais `/swagger` | igual | igual |

Abra o Swagger no endereço da própria API, não pelo gateway. A página do Swagger carrega os arquivos dela a partir da
raiz do endereço da API, e o gateway só encaminha caminhos que começam com `/admin`, `/cashier` ou `/barista`.

## Endpoints de saúde {#health-endpoints}

Cada programa também responde a pequenas requisições de saúde (health checks). Com o Aspire, a Cashier API e os três
workers são verificados em `/alive`, como explica [Rode com o Aspire](/pt-BR/run/aspire#what-starts-and-in-what-order).
Você também pode abrir esses caminhos:

| Caminho | Quem responde | Quando |
|---|---|---|
| `/health` | APIs, workers e o gateway | Só em `Development`. Roda todos os health checks. |
| `/alive` | APIs, workers e o gateway | Só em `Development`. Responde enquanto o programa estiver respondendo. |
| `/healthz` | As APIs, os workers e o gateway respondem `OK`, o nginx da interface web responde `Ok` | Sempre |

<div class="deeper">

**Para ir mais fundo:** [Observabilidade](/pt-BR/concepts/observability) explica logs, métricas e traces, e
[Quando algo dá errado](/pt-BR/operations/failures) usa essas ferramentas para acompanhar falhas.

</div>

[O que vigiar em produção](/pt-BR/beyond/monitoring) explica a diferença entre um check de liveness e um de readiness,
e quais números um sistema de verdade vigia.

## Saiba mais {#learn-more}

- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
- Kurrent, [KurrentDB embedded web UI](https://docs.kurrent.io/server/v26.1/features/admin-ui)
- RabbitMQ, [Management plugin](https://www.rabbitmq.com/docs/management)
- Redis, [redis-cli](https://redis.io/docs/latest/develop/tools/cli/)
