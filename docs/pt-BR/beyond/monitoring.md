# O que vigiar em produção

::: tip Em resumo
[Observabilidade](/pt-BR/concepts/observability) explica como o NCafe reporta logs, métricas e traces. Esta página
trata de quais números um NCafe de verdade vigiaria, como medir cada um e quando acordar uma pessoa. Ela também explica
os health checks de liveness e de readiness. Hoje o NCafe não define nenhuma métrica própria, e seu único health check
é um que sempre diz sim.
:::

## Sintomas e causas {#symptoms-and-causes}

A gerente de um café não fica atrás de cada barista com um cronômetro. Ela vigia duas coisas: o tamanho da fila no
balcão e quanto tempo os clientes esperam no quadro de retirada. Quando um desses números sobe, ela vai até os fundos
procurar o motivo, como um moedor travado.

Os dois números são **sintomas**: o que os clientes sentem. O moedor é uma **causa**. Um bom monitoramento alerta sobre
sintomas e deixa as causas num painel onde quem recebeu o alerta possa encontrá-las. Alertar sobre cada causa acorda
gente por coisas que os clientes nunca percebem, e ainda deixa passar a causa em que ninguém pensou.

## Quatro números para todo serviço {#four-numbers-for-every-service}

Duas listas curtas são um bom ponto de partida para qualquer serviço que responde a requisições.

Os [quatro sinais de ouro](https://sre.google/sre-book/monitoring-distributed-systems/) do Google são **latência**
(quanto tempo uma requisição leva), **tráfego** (quantas requisições chegam), **erros** (quantas falham) e
**saturação** (quão cheio o serviço está, como a memória ou uma fila). O
[método RED](https://grafana.com/blog/2018/08/02/the-red-method-how-to-instrument-your-services/) é uma versão mais
curta para cada endpoint: **rate** (taxa), **errors** (erros) e **duration** (duração).

O NCafe já reporta isso para HTTP. As métricas de requisição do ASP.NET Core que
[os service defaults](/pt-BR/concepts/observability#what-ncafe-s-service-defaults-add) ligam contam as requisições por
rota e código de status e medem o tempo de cada uma.

## Os números que importam no NCafe {#the-numbers-that-matter-in-ncafe}

A maior parte do trabalho do NCafe acontece depois que a requisição já respondeu: um worker publica uma mensagem,
outro serviço a trata, uma projeção atualiza uma lista. Uma falha ali não mostra erro nenhum nas métricas de
requisição. O pedido foi feito e, sem barulho, nunca chegou ao Barista. Estes números mostrariam isso:

| Número | O que ele diz | De onde poderia vir |
|---|---|---|
| Mensagens nas [filas de dead letters](/pt-BR/operations/dead-letters) | Um serviço desistiu de uma mensagem. Cada uma é um pedido ou uma mudança de produto que não chegou. | RabbitMQ, por fila |
| [Eventos estacionados](/pt-BR/operations/parked-events) | Um relay desistiu de publicar um evento. Ninguém adiante vai saber dele até alguém reprocessá-lo. | KurrentDB, por grupo de assinatura |
| Atraso da projeção | Quão atrás dos eventos está um modelo de leitura. Uma projeção travada aparece como um atraso que só cresce. | O checkpoint no Redis comparado ao fim do stream de categoria |
| Novas tentativas (retries) e falhas do relay | O RabbitMQ recusa ou não confirma mensagens. Retries são normais por alguns segundos e um sinal de alerta depois de minutos. | O relay, que hoje só registra isso no log |
| Profundidade da fila e número de consumidores | Mensagens esperando, e quantos programas as estão lendo. Uma fila que cresce com zero consumidores quer dizer que um serviço caiu. | RabbitMQ, por fila |
| Pagamentos recusados, [cobranças sem resposta](/pt-BR/services/cashier/payment#unresolved-charges) e pedidos com **Refund due** | Dinheiro que o café pode dever ou pode ter perdido. | Os eventos do Cashier, que hoje só aparecem na lista Orders |

O atraso da projeção merece uma palavra a mais. Cada projeção guarda um campo `$checkpoint` ao lado do seu modelo de
leitura, por exemplo no hash `cashier:order`, com a posição do último evento que ela aplicou em `$ce-order`.
[Projeções e modelos de leitura](/pt-BR/concepts/projections#the-checkpoint-and-the-commit-script) explica isso. O atraso
é o número do último evento de `$ce-order` menos esse checkpoint. Um atraso que não para de crescer quer dizer que a
projeção está presa num evento, e hoje isso aparece só como o mesmo Error no log do worker, de novo e de novo.

## Como medir cada número {#how-each-number-could-be-measured}

Um sistema de verdade usaria três fontes. Duas delas servem seus números para o
[Prometheus](https://prometheus.io/docs/introduction/overview/), uma ferramenta muito usada que coleta métricas lendo um
endpoint HTTP a cada poucos segundos.

- **O código do próprio NCafe.** O .NET tem uma API de métricas em
  [System.Diagnostics.Metrics](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation). O código
  cria um `Meter`, depois contadores e medidores a partir dele, e o OpenTelemetry os exporta depois que o nome do meter
  entra com `AddMeter`. O relay poderia contar falhas de publicação, a projeção poderia reportar seu checkpoint, e o
  Cashier poderia contar recusas. O NCafe não tem nada disso.
- **O RabbitMQ.** O [plugin de Prometheus](https://www.rabbitmq.com/docs/prometheus) dele serve métricas por HTTP na
  porta 15692. Os números por fila, como `rabbitmq_detailed_queue_messages_ready` e
  `rabbitmq_detailed_queue_consumers`, vêm de `/metrics/detailed`, que devolve só as famílias de métricas que você pede. O
  nome de toda fila de dead letters termina em `.dead-letter`, então uma consulta cobre as oito.
- **O KurrentDB.** Ele serve [métricas de Prometheus](https://docs.kurrent.io/server/v26.0/diagnostics/metrics.html) em
  `/metrics`. Com as estatísticas de assinaturas persistentes ligadas, `kurrentdb_persistent_sub_parked_messages` conta
  os eventos estacionados de cada grupo, como `cashier-outbox-relay`.

## Alerte sobre o que exige uma pessoa {#alert-on-what-a-person-must-act-on}

Um **alerta** manda uma mensagem para uma pessoa, muitas vezes de madrugada. Ele só deve disparar quando alguém precisa
fazer alguma coisa. Para o NCafe a lista é curta:

- Há uma mensagem em alguma fila de dead letters. Alguém precisa lê-la e devolvê-la à fila.
- Há um evento estacionado. Alguém precisa reprocessá-lo.
- Uma fila tem mensagens e nenhum consumidor por mais de alguns minutos. Um serviço caiu.
- O atraso de uma projeção cresceu por mais de alguns minutos. A projeção travou, e uma tela mostra dados velhos.
- Um pedido mostra **Refund due**. Um cliente tem dinheiro a receber.

Retries do relay e um atraso curto pertencem a um painel. Quase sempre eles se resolvem sozinhos.

Um **objetivo de nível de serviço**, ou [SLO](https://sre.google/sre-book/service-level-objectives/) (service level
objective), transforma um sintoma numa meta, como "99% dos pedidos chegam ao quadro do Barista em até 5 segundos". A
equipe alerta quando a meta está em risco, e não a cada pedido lento.

## Liveness, readiness e startup {#liveness-readiness-and-startup}

Um programa pode estar rodando e ainda assim não servir para nada. Um orquestrador como o
[Kubernetes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/), o programa que
inicia e reinicia containers, faz três perguntas diferentes, chamadas **probes**:

| Probe | A pergunta | O que acontece com um "não" |
|---|---|---|
| Liveness | Este programa ainda funciona? | Mata o programa e inicia um novo. |
| Readiness | Ele pode receber trabalho agora? | Não manda tráfego para ele até que diga sim. Não reinicia. |
| Startup | Ele terminou de iniciar? | Espera, e segura as outras duas probes até que termine. |

A diferença importa quando uma dependência falha. Se o check de liveness de cada API testasse o Redis, uma queda do
Redis faria todas as APIs serem reiniciadas, de novo e de novo, e os reinícios não consertariam nada. Por isso um check
de liveness deve verificar só o próprio programa. Um check de readiness pode verificar as dependências, porque
"não está pronto" só tira aquela cópia do tráfego até o Redis voltar.

## Onde o NCafe está hoje {#where-ncafe-stands-today}

Os [service defaults](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs) do
NCafe registram um único check próprio, `self`, com a tag `live`, que sempre responde saudável.

- `/alive` roda só os checks com a tag `live`, então é um check de liveness. Ele responde assim que o programa serve
  HTTP.
- `/health` roda todos os checks registrados. Isso inclui `self` e os checks que os pacotes de cliente do Aspire para
  KurrentDB, RabbitMQ e Redis acrescentam por padrão, e cada um deles tenta alcançar o seu armazenamento. Então `/health`
  se comporta como um check de readiness. O gateway não usa nenhum desses clientes, então o `/health` dele verifica só
  `self`.
- Os dois só existem no ambiente `Development`. Cada programa também mapeia `/healthz`, que sempre responde `OK`. O
  manifesto do [Kedgr](/pt-BR/run/kedgr) roda os serviços em `Production` e aponta o health check de cada container
  para `/healthz`.

No Aspire, `cashier-api` e os três workers são verificados em `/alive`, e o `WaitFor` segura `admin-worker` e
`barista-worker` até `cashier-api` responder. O check `self` não sabe nada de filas. Ele funciona como sinal de
readiness porque a Cashier API cria e faz o binding das suas filas enquanto inicia, antes de responder a qualquer
requisição. [Rode com o Aspire](/pt-BR/run/aspire#what-starts-and-in-what-order) explica a ordem. É uma porta de
startup feita com um check de liveness.

## O que o NCafe acrescentaria primeiro {#what-ncafe-would-add-first}

1. Alertas sobre a profundidade das filas de dead letters e sobre eventos estacionados, lidos do RabbitMQ e do
   KurrentDB, sem código novo.
2. Um `Meter` na projeção que reporte seu checkpoint, para que uma projeção travada gere um alerta.
3. Endpoints de readiness e de liveness mapeados em todos os ambientes, com o de liveness tão simples quanto `self`.
4. Uma contagem de pedidos com **Refund due** e de cobranças sem resposta, para que problemas de dinheiro cheguem a uma
   pessoa.

<div class="deeper">

**Para ir mais fundo:** [Quando algo dá errado](/pt-BR/operations/failures) lista como cada falha aparece hoje, e
[Olhe por dentro](/pt-BR/run/look-inside#health-endpoints) mostra os endpoints de health.

</div>

## Saiba mais {#learn-more}

- Google SRE book, [Monitoring Distributed Systems](https://sre.google/sre-book/monitoring-distributed-systems/)
- Grafana, [The RED Method: how to instrument your services](https://grafana.com/blog/2018/08/02/the-red-method-how-to-instrument-your-services/)
- Kubernetes, [Liveness, Readiness, and Startup Probes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/)
- Microsoft, [Creating metrics](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation)
- Microsoft, [Health checks in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks)
