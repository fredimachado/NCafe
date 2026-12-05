# Observabilidade

::: tip Em resumo
Observabilidade quer dizer que você consegue ver o que um sistema em execução está fazendo a partir dos logs, métricas
e traces que ele informa. Os serviços do NCafe informam os três pelo OpenTelemetry, e o painel do Aspire os mostra, na
sua máquina e no servidor onde o [Berthy](/pt-BR/run/berthy) publica. O NCafe também leva um único trace desde a
requisição ao Cashier, passando pelo KurrentDB e pelo RabbitMQ, até o Barista, para você acompanhar um pedido por três
programas.
:::

## Por que você precisa disso {#why-you-need-it}

Em um único programa, você pode seguir um bug com um debugger, uma linha de cada vez. O NCafe tem cerca de uma dúzia de
programas, e um pedido passa por vários deles em momentos diferentes. Se um pedido nunca chega ao quadro do Barista,
qual programa o perdeu? O [gateway](/pt-BR/services/gateway), a API do Cashier, o [worker](/pt-BR/services/workers) que
publica a mensagem, o [RabbitMQ](/pt-BR/concepts/messaging) ou a API do Barista?

A [observabilidade](https://en.wikipedia.org/wiki/Observability_(software)) é a resposta. Cada programa informa o que
faz, em um formato padrão, para um único lugar onde você pode pesquisar. Aí você lê os relatos em vez de adivinhar.

## Logs, métricas e traces {#logs-metrics-and-traces}

Os programas informam três tipos de dado, muitas vezes chamados de **sinais** (signals). Um café guarda os mesmos três
tipos de registro.

| Sinal | O que é | No café | No NCafe |
|---|---|---|---|
| **Logs** | Linhas que registram uma coisa que aconteceu, com o horário | O diário do gerente: "10:02, a entrega do leite atrasou" | `Relayed OrderPlaced ... as OrderPlacedMessage.` vindo de um worker |
| **Métricas** | Números medidos ao longo do tempo | A contagem do caixa de bebidas vendidas por hora | Requisições HTTP por segundo, memória usada |
| **Traces** | O caminho de uma unidade de trabalho por todos os programas em que ela passou | A comanda, carimbada por cada pessoa que mexeu nela | Um pedido, da requisição ao Cashier até o consumidor do Barista |

Um **log estruturado** guarda os seus valores como campos separados, além do texto. A linha de log do worker acima leva
o tipo e o id do evento como campos, para você pesquisar todas as linhas sobre um evento.

Um **trace** é feito de **spans**. Um span é um passo, com um nome, um horário de início, uma duração e algumas tags. Os
spans se aninham. Por exemplo, o span da requisição ao Cashier é o pai do span que salva o evento do pedido no
KurrentDB, o banco de eventos do NCafe. Todos os spans de um trace compartilham um **trace id**, um id aleatório escrito
como 32 caracteres hexadecimais. É esse id compartilhado que permite a uma ferramenta desenhar o caminho inteiro.

## OpenTelemetry {#opentelemetry}

O [OpenTelemetry](https://opentelemetry.io/docs/what-is-opentelemetry/) é um padrão aberto para produzir e enviar esses
sinais. Ele define como é um span ou uma métrica, como um trace id viaja entre programas e um protocolo,
[OTLP](https://opentelemetry.io/docs/specs/otlp/), para enviar os dados a uma ferramenta que os guarda e mostra. Como é
um padrão, qualquer ferramenta OpenTelemetry consegue ler os dados do NCafe.

O .NET já vem com spans. Um span é uma `Activity`, e o código cria activities a partir de um `ActivitySource` com nome.
Os pacotes do OpenTelemetry coletam as activities das fontes que você lista e as exportam.
[Distributed tracing in .NET](https://learn.microsoft.com/dotnet/core/diagnostics/distributed-tracing) explica o lado
do .NET.

## O que os service defaults do NCafe acrescentam {#what-ncafe-s-service-defaults-add}

Toda API, todo worker e o gateway chamam `builder.AddServiceDefaults()` na inicialização. O método fica em
[`NCafe.ServiceDefaults`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs),
um pequeno projeto compartilhado, para que todos os serviços informem do mesmo jeito.

| Área | O que ela liga |
|---|---|
| Logs | Envia os logs do .NET pelo OpenTelemetry, com a mensagem formatada e os [scopes](https://learn.microsoft.com/dotnet/core/extensions/logging#log-scopes) de log |
| Métricas | Métricas de requisição do ASP.NET Core, métricas do cliente HTTP e métricas do runtime .NET |
| Traces | Spans para as requisições que chegam ao ASP.NET Core e para as chamadas HTTP que saem, mais as duas fontes próprias do NCafe, descritas abaixo |
| Exportação | Envia tudo por OTLP, mas só quando `OTEL_EXPORTER_OTLP_ENDPOINT` está definido |
| Health checks | Um check `self`, e os endpoints `/health` e `/alive` no ambiente `Development`. Cada programa mapeia o próprio `/healthz`, em qualquer ambiente. |
| Service discovery | Permite a um serviço encontrar outro pelo nome, o que o [gateway](/pt-BR/services/gateway) usa |

O [Aspire](/pt-BR/run/aspire), a ferramenta que inicia todo o NCafe na sua máquina, define
`OTEL_EXPORTER_OTLP_ENDPOINT` para cada serviço que inicia e o aponta para o seu painel. Ele também define
`OTEL_SERVICE_NAME` e um `service.instance.id`, para o painel conseguir distinguir as duas cópias do Barista. O
manifesto do [Berthy](/pt-BR/run/berthy) define as mesmas variáveis e as aponta para um painel que roda sozinho. Com
Docker Compose ou `dotnet run`, nada define o endpoint, então os serviços não exportam nada.

Os pacotes de cliente do Aspire para RabbitMQ e KurrentDB acrescentam spans próprios, por exemplo quando o cliente do
RabbitMQ publica uma mensagem.

::: details Para ir mais fundo: as partes do ServiceDefaults que o NCafe ainda não usa
`AddServiceDefaults()` também dá a todo `HttpClient` criado pelo `IHttpClientFactory` o
[resilience handler](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) padrão, com novas tentativas e
timeouts, e service discovery. O código do próprio NCafe não faz chamadas HTTP desse tipo, porque os serviços conversam
pelo RabbitMQ. O gateway repassa as requisições com o cliente próprio do YARP, que esse handler não envolve.

O arquivo também tem linhas comentadas para um endpoint do Prometheus e para o Azure Monitor. O NCafe não usa nenhum
dos dois.
:::

## Os spans próprios do NCafe {#ncafe-s-own-spans}

Duas partes do NCafe não têm instrumentação pronta, porque são código do próprio NCafe. Cada uma cria os seus spans a
partir do seu próprio `ActivitySource`, e os service defaults listam as duas fontes.

| Fonte | Nome do span | Onde roda | O que cobre |
|---|---|---|---|
| `NCafe.MessageBus.OutboxRelay` | `{event type} relay`, por exemplo `OrderPlaced relay` | Os três workers | Publicar um evento armazenado como mensagem |
| `NCafe.MessageBus.Consumer` | `{routing key} receive`, por exemplo `order_placed_message receive` | As APIs do Cashier e do Barista | Tratar uma mensagem de uma fila |

Os dois spans levam as tags `messaging.message.id` e `messaging.message.conversation_id`. O message id é o id do
evento armazenado de onde a mensagem veio. O conversation id é o id do pedido ou do produto de que a mensagem trata. Os
dois spans também levam `messaging.system` (`rabbitmq`), `messaging.destination` (a exchange) e
`messaging.rabbitmq.routing_key`, e uma tag `message` com a mensagem inteira como texto. Isso deixa um span fácil de
ler no painel, mas também copia os dados da mensagem, como o nome de um cliente, para a telemetria.
[Dados pessoais num log de eventos](/pt-BR/beyond/personal-data) explica por que um sistema de verdade pensaria duas
vezes antes disso.

O consumidor também coloca `MessageId` e `CorrelationId` no seu scope de log. Toda linha de log escrita enquanto ele
trata uma mensagem leva os mesmos dois ids, para você encontrá-los nos logs estruturados.

As fontes são criadas em
[`EventStoreOutboxRelay.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs)
e
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).

## Como um trace atravessa três programas {#how-one-trace-crosses-three-programs}

Dentro de um programa, o .NET acompanha sozinho o span atual. Entre programas, o trace id precisa viajar junto com os
dados. Por HTTP isso é padrão. Quem chama acrescenta um header `traceparent`, definido pelo
[W3C Trace Context](https://www.w3.org/TR/trace-context/), e quem recebe continua o trace.

O caminho do NCafe é mais difícil. Quando você registra um pedido, a API do Cashier guarda um evento `OrderPlaced` e
responde. A mensagem para o Barista sai depois, de outro programa, o [relay do outbox](/pt-BR/concepts/outbox) do worker
do Cashier. Então o trace precisa esperar dentro do KurrentDB e depois viajar dentro da mensagem do RabbitMQ.

```mermaid
sequenceDiagram
  participant GW as Gateway
  participant CA as API do Cashier
  participant K as KurrentDB
  participant CW as worker do Cashier
  participant R as RabbitMQ
  participant BA as API do Barista
  GW->>CA: POST /orders/place<br/>header traceparent
  CA->>K: anexa OrderPlaced<br/>$traceId, $spanId nos metadados
  K-->>CW: OrderPlaced, depois
  Note over CW: span "OrderPlaced relay"<br/>pai vindo dos metadados
  CW->>R: OrderPlacedMessage<br/>header traceparent
  R-->>BA: entrega a mensagem
  Note over BA: span<br/>"order_placed_message receive"
```

Passo a passo:

1. **Do gateway para a API do Cashier.** O ASP.NET Core e o cliente HTTP do .NET passam o trace no header
   `traceparent`.
2. **Para dentro do KurrentDB.** Quando a API do Cashier anexa `OrderPlaced`, o cliente .NET do KurrentDB grava o trace
   id e o span id atuais nos metadados do evento, como `$traceId` e `$spanId`. Os metadados próprios do NCafe guardam
   só `EventClrTypeName`.
3. **Para fora do KurrentDB.** O relay do worker do Cashier recebe o evento. Ele lê `$traceId` e `$spanId` e começa o
   seu span `OrderPlaced relay` com eles como pai. O span do relay entra no trace da requisição.
4. **Para dentro do RabbitMQ.** O relay publica `OrderPlacedMessage` dentro desse span. O cliente .NET do RabbitMQ
   acrescenta um header `traceparent` à mensagem.
5. **Para fora do RabbitMQ.** O cliente do RabbitMQ do lado do Barista lê o header quando entrega a mensagem, e o span
   `order_placed_message receive` do Barista entra no mesmo trace.

O teste `RelayedMessage_ContinuesTheTraceOfTheAppend` em
[`EventStoreOutboxRelayTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure.Tests/EventStore/EventStoreOutboxRelayTests.cs)
verifica os passos 2 a 4. Ele anexa um evento dentro de um span e verifica que o `traceparent` da mensagem publicada
leva o mesmo trace id.

::: details Para ir mais fundo: o que acontece com metadados de trace ruins
O `ReadTraceParent` em
[`EventExtensions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventExtensions.cs)
só aceita os metadados se os dois valores forem strings no formato W3C. Os dois precisam ser hexadecimais em
minúsculas, com 32 caracteres para o trace id e 16 para o span id, e não podem ser só zeros. Qualquer outra coisa,
inclusive metadados que não são JSON válido, não dá pai nenhum. O span do relay então começa um trace novo, e o evento
é publicado mesmo assim. Perder um link de trace é melhor do que perder um pedido.

O cliente do KurrentDB só grava `$traceId` e `$spanId` quando o tracing dele está ligado. O pacote de cliente do
KurrentDB do Aspire o liga em todo serviço do NCafe que usa o KurrentDB.
:::

O trace id e os ids da mensagem fazem trabalhos diferentes. O trace id liga os spans do trabalho de uma requisição. O
`MessageId` e o `CorrelationId` em toda mensagem do RabbitMQ ligam as linhas de log sobre um evento e um pedido, mesmo
em uma configuração que não exporta traces. [Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica como as
próprias mensagens viajam.

## Onde ver isso {#where-to-see-it}

Com o Aspire, o painel mostra os três sinais. [Olhe por dentro](/pt-BR/run/look-inside#follow-one-order-in-a-trace)
mostra como encontrar o trace de um pedido e ler os seus spans.

No servidor, o Berthy roda o mesmo painel, que também mostra as métricas do próprio Berthy e um registro de cada
publicação. [Publique com o Berthy](/pt-BR/run/berthy#the-aspire-dashboard) mostra como abri-lo.

Com Docker Compose ou `dotnet run`, os serviços não enviam nada.
[Rode cada parte por conta própria](/pt-BR/run/standalone#why-there-is-no-telemetry-here) mostra como apontá-los para o painel
standalone do Aspire, se você quiser traces ali também.

<div class="deeper">

**Para ir mais fundo:** [Olhe por dentro](/pt-BR/run/look-inside) percorre o painel, e
[`Extensions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs) é a
configuração inteira de telemetria em umas cem linhas.

</div>

## OpenTelemetry além do painel {#opentelemetry-beyond-the-dashboard}

O painel do Aspire foi feito para a máquina de um desenvolvedor. Ele guarda a telemetria na memória, então ela some
quando o painel para, e ele não tem alertas. Um sistema de verdade manda os mesmos dados para um lugar que os guarde.
Como o NCafe fala OpenTelemetry, isso é uma mudança de configuração, não de código.

- **O Collector.** O [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) é um programa que recebe OTLP
  de todos os serviços, filtra, agrupa e repassa. Os serviços apontam `OTEL_EXPORTER_OTLP_ENDPOINT` para o Collector, e
  o Collector decide para onde os dados vão. Trocar de ferramenta depois significa mudar a configuração do Collector,
  não cada serviço.
- **Qualquer backend.** Os mesmos traces podem ir para o [Jaeger](https://www.jaegertracing.io/) ou o Grafana Tempo,
  as métricas para o Prometheus, os logs para o Loki, ou os três para um serviço pronto como Azure Monitor, Honeycomb
  ou Datadog. Todos leem OTLP.
- **Nomes compartilhados.** As
  [convenções semânticas](https://opentelemetry.io/docs/specs/semconv/) do OpenTelemetry fixam os nomes de tags comuns,
  como `http.request.method` ou `messaging.destination`. Os spans próprios do NCafe usam essas convenções, e é por isso
  que o painel sabe que o span do relay é de mensageria e o mostra com `MSG` na frente. Qualquer outra ferramenta lê
  esses nomes do mesmo jeito.
- **Amostragem.** Um sistema movimentado gera muito mais traces do que alguém consegue ler. A **amostragem na cabeça**
  (head sampling) decide no começo de uma requisição se guarda, por exemplo, um trace em cada dez. A **amostragem na
  cauda** (tail sampling), feita no Collector, espera o trace terminar e guarda todo trace com um erro ou um passo
  lento. O NCafe guarda todos os traces, o que é certo para uma demo.

[O que vigiar em produção](/pt-BR/beyond/monitoring) diz quais desses números importam quando clientes de verdade
dependem do sistema.

## Saiba mais {#learn-more}

- OpenTelemetry, [What is OpenTelemetry?](https://opentelemetry.io/docs/what-is-opentelemetry/)
- W3C, [Trace Context](https://www.w3.org/TR/trace-context/)
- Microsoft, [Distributed tracing in .NET](https://learn.microsoft.com/dotnet/core/diagnostics/distributed-tracing)
- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
