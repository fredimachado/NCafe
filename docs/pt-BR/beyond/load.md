# Carga e backpressure

::: tip Em resumo
Uma fila absorve um pico de trabalho, mas não resolve um serviço mais lento que aquele que o alimenta. Aí a fila cresce
até alguma coisa ceder. Esta página explica a conta, o que o RabbitMQ faz quando uma fila não para de crescer, e as
formas de sempre de frear: limites de tamanho de fila, limitação de taxa (rate limiting), descarte de carga (load
shedding), prefetch e escala pela profundidade da fila. Ela termina com onde o NCafe está hoje.
:::

## Uma fila de copos no balcão {#a-queue-of-cups-at-the-pass}

O balcão de saída é onde as bebidas prontas esperam, e o trilho acima dele guarda as comandas que ainda falta fazer.
Digamos que o caixa faça um pedido por minuto, 60 por hora, e o barista prepare 45 bebidas por hora. A cada hora, o
trilho ganha 15 comandas. Depois de uma hora, o cliente mais recente espera 15 bebidas antes da dele, o que leva 20
minutos para o barista. Depois de duas horas, 40 minutos. A fila nunca se acomoda. Ela cresce enquanto os pedidos
chegarem mais rápido do que as bebidas saem.

A [lei de Little](https://en.wikipedia.org/wiki/Little%27s_law) resume isso numa linha. Num sistema estável, o número
médio de itens esperando é igual à taxa com que eles chegam vezes o tempo médio que cada um passa esperando. Se 30
clientes chegam por hora e cada um espera 10 minutos, um sexto de hora, há em média cerca de 5 pessoas no balcão. Ao
contrário, ela dá a espera: o acúmulo dividido pela velocidade com que ele é atendido.

A lei só vale quando o trabalho sai tão rápido quanto chega, na média. Uma fila suaviza um pico: dez pedidos num
minuto, depois um momento tranquilo, e o barista põe o trabalho em dia. Isso é o
[nivelamento de carga baseado em fila](https://learn.microsoft.com/azure/architecture/patterns/queue-based-load-leveling).
Mas quando os pedidos chegam mais rápido do que são atendidos por uma hora, nenhuma fila é grande o bastante. Alguma
coisa precisa diminuir as chegadas, acelerar o atendimento ou recusar trabalho.

## Onde a fila cresce no NCafe {#where-the-queue-grows-in-ncafe}

No NCafe, a parte lenta de fazer uma bebida é uma pessoa clicando em **Start** e **Complete** na página Barista. A API
do Barista em si é rápida. Ela tira uma `OrderPlacedMessage` da fila, armazena uma comanda no KurrentDB, o event store,
e confirma a mensagem em milissegundos. Então, quando os baristas ficam para trás, a fila do RabbitMQ fica quase vazia,
e o acúmulo aparece como comandas se empilhando na página Barista, igual ao trilho. Nada limita quantos pedidos o caixa
pode fazer.

A fila do RabbitMQ só cresce quando a API do Barista trata as mensagens mais devagar do que o
[relay do outbox](/pt-BR/concepts/outbox) do Cashier as publica. Isso acontece quando as duas cópias do Barista estão
paradas, ou quando algo de que o Barista depende, como o KurrentDB, está lento.

## Quando o Barista fica para trás por uma hora {#when-barista-falls-behind-for-an-hour}

Digamos que as duas cópias do Barista fiquem paradas durante uma hora movimentada. O Cashier continua fazendo pedidos,
e cada `OrderPlacedMessage` espera na fila `barista-service.cashier.order_placed_message`. No ritmo de um café, são
algumas dezenas de mensagens, que o RabbitMQ mal percebe. Uma loja online movimentada poderia acumular milhões.

Toda fila do NCafe é uma [quorum queue](/pt-BR/concepts/messaging#quorum-queues). Uma quorum queue grava toda mensagem
em disco e não guarda o acúmulo na memória, mas mantém na memória um índice de pelo menos 32 bytes por mensagem. Uma
fila longa custa, então, principalmente disco, mais um pouco de memória por mensagem. O próprio RabbitMQ recomenda
manter as filas curtas e, para acúmulos de milhões de mensagens, considerar um stream.

Se o acúmulo crescer o bastante, o RabbitMQ se protege com **alarmes de recursos**:

| Alarme | Dispara quando, por padrão | O que o RabbitMQ faz |
|---|---|---|
| [Alarme de memória](https://www.rabbitmq.com/docs/memory) | O nó usa 60% da RAM que ele detecta | Bloqueia toda conexão que publica |
| [Alarme de disco](https://www.rabbitmq.com/docs/disk-alarms) | O espaço livre em disco cai abaixo de 50 MB | Bloqueia toda conexão que publica |

Os [alarmes](https://www.rabbitmq.com/docs/alarms) valem para o cluster inteiro, então um nó acima do limite bloqueia
quem publica em todos os nós. As conexões que só consomem não são bloqueadas, então os consumidores podem continuar
esvaziando as filas. Além dos alarmes, o RabbitMQ também tem
[controle de fluxo](https://www.rabbitmq.com/docs/flow-control): quando quem publica envia mais rápido do que o broker
consegue aceitar, o broker passa a ler mais devagar daquela conexão.

No NCafe, só os relays do outbox nos [workers](/pt-BR/services/workers) publicam. Um relay bloqueado não recebe a
confirmação dentro do seu limite de 10 segundos, espera e tenta de novo, como
[Quando a publicação falha](/pt-BR/concepts/outbox#when-publishing-fails) descreve. Os eventos continuam seguros no
KurrentDB. Mas um alarme para todos os relays, não só o do Cashier, então as alterações do cardápio e o andamento das
bebidas também param. E se o alarme durar mais que a janela de novas tentativas do relay, cerca de 28 minutos, o relay
estaciona os eventos e alguém precisa [reprocessá-los](/pt-BR/operations/parked-events).

Quando uma cópia do Barista volta, ela esvazia a fila rapidamente, e todos os pedidos que esperavam caem de uma vez na
página Barista. As pessoas na máquina de espresso agora têm uma hora de comandas pela frente, e os clientes das comandas
mais antigas já foram embora faz tempo.

## Backpressure: avisar o produtor para ir mais devagar {#backpressure-telling-the-producer-to-slow-down}

**Backpressure** é um sinal que volta, do consumidor lento para o produtor que o alimenta, dizendo "vai mais devagar".
Os alarmes e o controle de fluxo do RabbitMQ fazem isso com quem publica. Dentro de um programa .NET, um
[canal limitado](https://learn.microsoft.com/dotnet/core/extensions/channels) (bounded channel) faz isso: quem escreve
espera enquanto o canal está cheio.

Para o backpressure ajudar, ele precisa chegar a alguém que consiga de fato ir mais devagar. Num café, é o barista
dizendo ao caixa "para de anotar pedidos de bebida por dez minutos". No NCafe, o outbox fica no meio do caminho. O
RabbitMQ consegue parar o relay, mas a API do Cashier só armazena eventos e nunca publica, então o caixa continua
anotando pedidos como se nada estivesse errado. Isso mantém o Cashier disponível, que é a razão de ser do outbox. Mas
também significa que o acúmulo vai para o KurrentDB, e o caixa nunca fica sabendo que o Barista está atrasado.

## As técnicas de sempre {#the-usual-techniques}

### Limites de tamanho de fila {#queue-length-limits}

Uma fila pode ter um tamanho máximo, em mensagens com `x-max-length` ou em bytes com `x-max-length-bytes`. O RabbitMQ
recomenda definir isso por uma [policy](https://www.rabbitmq.com/docs/policies), com as chaves `max-length` e
`max-length-bytes`, para poder mudar sem declarar a fila de novo. A configuração `x-overflow` decide o que acontece
quando a fila está cheia:

| `x-overflow` | Quando a fila está cheia | Quorum queues |
|---|---|---|
| `drop-head`, o padrão | Descarta a mensagem mais antiga, ou a manda para dead letter se a fila tiver um exchange de dead letter | Suportado |
| `reject-publish` | Recusa a mensagem mais nova. Com publisher confirms, quem publica recebe uma confirmação negativa, um `basic.nack` | Suportado, mas o limite não é exato |
| `reject-publish-dlx` | Recusa a mensagem mais nova e a manda para dead letter | Não suportado |

`reject-publish` é backpressure, porque o produtor fica sabendo que a fila está cheia. `drop-head` mantém o trabalho
mais novo e joga fora o mais antigo, o que serve para dados que envelhecem, como leituras de sensores. Um pedido de café
não é esse tipo de dado.

### Limitação de taxa {#rate-limiting}

**Limitação de taxa** (rate limiting) é um teto de quantas requisições um cliente pode fazer num intervalo de tempo. O
ASP.NET Core tem um [middleware de rate limiting](https://learn.microsoft.com/aspnet/core/performance/rate-limit),
ligado com `AddRateLimiter` e `UseRateLimiter`, com limitadores de janela fixa, janela deslizante, token bucket e
concorrência. Uma requisição recusada recebe 503 por padrão, então a maioria das aplicações define
`RejectionStatusCode` como [429 Too Many Requests](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/429),
o código que diz ao cliente para ir mais devagar. O YARP, a biblioteca sobre a qual o gateway do NCafe é construído,
consegue aplicar um limitador por rota com
[`RateLimiterPolicy`](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/rate-limiting), então a borda
recusa o trabalho extra antes que ele chegue a qualquer serviço.

### Descarte de carga {#load-shedding}

**Descarte de carga** (load shedding) é recusar parte do trabalho de propósito quando o sistema está sobrecarregado,
para que o resto continue sendo atendido. A limitação de taxa trata de um cliente usando demais. O descarte de carga
trata do sistema inteiro com trabalho demais. O serviço responde na hora com
[503 Service Unavailable](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/503), muitas vezes com um
cabeçalho `Retry-After`. Um "não" rápido custa muito menos que um "sim" lento que acaba em timeout. Um bom descarte
recusa primeiro o trabalho menos importante.

### Prefetch, um freio por consumidor {#prefetch-a-throttle-per-consumer}

O [prefetch](/pt-BR/concepts/messaging#prefetch) limita quantas mensagens não confirmadas o RabbitMQ entrega a um
consumidor de cada vez. É backpressure do consumidor para o broker. O NCafe chama `BasicQosAsync` com um prefetch count
de 1 no canal de cada consumidor, então uma cópia do Barista segura no máximo uma mensagem por fila, e as outras esperam
na fila, onde a outra cópia pode pegá-las. Um prefetch maior dá mais vazão quando os handlers são rápidos, com o custo
de um consumidor ocupado segurar mensagens que outro poderia tratar.

### Escalar os consumidores pela profundidade da fila {#scaling-consumers-on-queue-depth}

Quando o trilho enche, chame mais um barista. Com
[consumidores concorrentes](/pt-BR/concepts/messaging#competing-consumers), mais cópias de um consumidor esvaziam uma
fila mais rápido. Um autoscaler consegue fazer isso sozinho, olhando a
profundidade da fila em vez da CPU. O [KEDA](https://keda.sh/), um autoscaler para Kubernetes, tem um
[scaler do RabbitMQ](https://keda.sh/docs/latest/scalers/rabbitmq-queue/) que acrescenta cópias quando uma fila passa
de um número definido de mensagens e as remove quando ela esvazia.

Escalar só ajuda se o consumidor for o gargalo. Se todas as cópias gravam no mesmo banco de dados, mais cópias só
formam fila no banco. No NCafe, mais cópias da API do Barista não fariam bebidas mais rápido, porque o gargalo é a
pessoa na máquina de espresso.

## Onde o NCafe está {#where-ncafe-stands}

| Técnica | O NCafe hoje |
|---|---|
| Limite de tamanho de fila | Nenhum. As filas principais declaram `x-overflow: reject-publish`, necessário para o dead letter at-least-once, mas nenhum `x-max-length`, então nenhuma publicação é recusada. |
| Alarmes do RabbitMQ | Os padrões do RabbitMQ. O repositório não define nenhuma configuração própria do broker. |
| Prefetch | 1 por consumidor, por fila. |
| Limitação de taxa | Nenhuma, nem no gateway nem nas APIs. |
| Descarte de carga | Nenhum. |
| Escala | Duas cópias fixas da API do Barista, como [Duas instâncias do Barista](/pt-BR/services/barista/replicas) explica. Sem autoscaling. |
| Backpressure até o caixa | Nenhum. O relay do outbox tenta de novo e por fim estaciona, e o caixa continua fazendo pedidos. |

Os argumentos das filas estão em
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
O NCafe é uma demo, usada por uma pessoa clicando em alguns pedidos, então nada disso foi necessário.

::: details Para ir mais fundo: o que um limite de tamanho faria com o NCafe hoje
As filas já usam `reject-publish`, então uma policy de `max-length` nas filas do Barista faria o RabbitMQ responder com
nack à publicação do relay assim que uma fila enchesse. O relay trata um nack como qualquer publicação que falhou:
espera, tenta de novo e, depois de 61 tentativas de entrega, cerca de 28 minutos, estaciona o evento. O pedido está
armazenado, mas só chega ao Barista depois que alguém o reprocessa. Um limite precisaria de uma janela de novas
tentativas mais longa, ou de um alerta para que uma pessoa aja antes.
:::

## O que o NCafe acrescentaria primeiro {#what-ncafe-would-add-first}

1. **Observar o acúmulo.** A profundidade da fila, a idade da mensagem mais antiga e o número de comandas abertas na
   página Barista. [O que vigiar em produção](/pt-BR/beyond/monitoring) trata disso.
2. **Mostrar o acúmulo no caixa.** O backpressure mais barato num café é um caixa que pode dizer "uns 20 minutos para
   um latte agora". O cliente decide, e alguns preferem não pedir.
3. **Um rate limit no gateway**, respondendo 429, para que um cliente com defeito não consiga inundar o Cashier de
   pedidos.
4. **Um limite de tamanho por policy nas filas do Barista**, calculado com a lei de Little a partir da maior espera que
   o café aceita, junto com um alerta antes de o relay começar a estacionar eventos.

<div class="deeper">

**Para ir mais fundo:** [Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica as filas, o prefetch e o dead
letter, e [Chamar outro serviço diretamente](/pt-BR/beyond/calling-services) trata da sobrecarga no outro caminho, uma
chamada que espera uma resposta.

</div>

## Saiba mais {#learn-more}

- RabbitMQ, [Queue length limit](https://www.rabbitmq.com/docs/maxlength)
- RabbitMQ, [Memory and disk alarms](https://www.rabbitmq.com/docs/alarms)
- Microsoft, [Rate limiting middleware in ASP.NET Core](https://learn.microsoft.com/aspnet/core/performance/rate-limit)
- Google SRE book, [Handling Overload](https://sre.google/sre-book/handling-overload/)
- Microsoft, [Queue-Based Load Leveling pattern](https://learn.microsoft.com/azure/architecture/patterns/queue-based-load-leveling)
