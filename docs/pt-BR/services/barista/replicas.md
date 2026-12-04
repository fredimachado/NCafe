# Duas instâncias do Barista

::: tip Em resumo
A API do Barista roda como duas cópias do mesmo programa. Elas compartilham uma fila por mensagem, uma lista de
comandas e um canal de atualizações ao vivo, então não importa qual cópia pega uma mensagem ou um clique. Esta página
mostra como esse compartilhamento funciona, o que acontece quando duas cópias mudam a mesma comanda ao mesmo tempo e o
que acontece quando uma cópia para ou cai.
:::

## Dois baristas, um trilho {#two-baristas-one-rail}

Imagine dois baristas trabalhando com um único trilho de comandas. Cada um pega a próxima comanda. Os dois nunca fazem
a mesma bebida, e se um sai para um intervalo no meio de uma bebida, a comanda volta para o trilho para o outro.

A API do Barista funciona assim. Rodar mais cópias de uma parte muito usada se chama
[escalar horizontalmente](https://en.wikipedia.org/wiki/Scalability) (scaling out). O NCafe roda duas cópias para
mostrar como um serviço continua correto quando faz isso:

- No [Aspire](/pt-BR/run/aspire), a ferramenta .NET que sobe o NCafe inteiro na sua máquina, o programa host pede duas
  com `WithReplicas(2)` em
  [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs). O comentário
  acima diz "Two competing instances: one shared queue, one read model, hub messages through Redis" (duas instâncias
  concorrentes: uma fila compartilhada, um modelo de leitura, mensagens do hub pelo Redis).
- No [Docker Compose](/pt-BR/run/docker), que roda cada parte em um contêiner,
  [`services-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml) define
  `deploy: { replicas: 2 }` e expõe as duas cópias nas portas 5030 e 5031.
- No [Berthy](/pt-BR/run/berthy), que publica o NCafe num servidor, o
  [`.berthy/berthy.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.yml) define `replicas: 2` no
  papel `api` do app `barista`.

Só a API roda duas vezes. O `barista-worker`, que monta a lista de comandas e publica o andamento para o Cashier, roda
uma vez só.

## O que as duas cópias compartilham {#what-the-two-copies-share}

```mermaid
flowchart LR
  MQ[["RabbitMQ<br/>uma fila por mensagem"]] -- "cada mensagem para uma cópia" --> B1["Barista cópia 1"]
  MQ -- "cada mensagem para uma cópia" --> B2["Barista cópia 2"]
  B1 -- "mensagens do hub" --> BP[("Redis<br/>backplane")]
  B2 -- "mensagens do hub" --> BP
  BW["barista-worker"] -- "projeção" --> RM[("Redis<br/>barista:baristaOrder")]
  RM -- "GET /orders" --> B1
  RM -- "GET /orders" --> B2
  B1 -- "WebSocket" --> T1["Aba A"]
  B2 -- "WebSocket" --> T2["Aba B"]
```

O backplane e a lista de comandas ficam no mesmo servidor Redis. Eles aparecem separados no desenho porque fazem
trabalhos diferentes.

## Uma fila, consumidores concorrentes {#one-queue-competing-consumers}

O [RabbitMQ](/pt-BR/concepts/messaging) é o message broker que leva as mensagens entre os serviços do NCafe. As duas
cópias leem as mesmas configurações, incluindo `RabbitMq:QueuePrefix`, que é `barista-service`. Então as duas declaram
e leem as mesmas três filas, como `barista-service.cashier.order_placed_message`. Elas não ganham uma fila cada.

O RabbitMQ entrega cada mensagem de uma fila para um único consumidor. Dois programas se revezando em uma fila é o
padrão [competing consumers](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers)
(consumidores concorrentes). Cada cópia pede uma mensagem de cada vez (um **prefetch** de 1) e só diz ao RabbitMQ que
terminou depois que o handler dá certo. Se uma cópia morre enquanto segura uma mensagem, o RabbitMQ entrega a mensagem
para a outra cópia.

Essa segunda entrega é segura porque todo handler é [idempotente](/pt-BR/concepts/idempotency). Um pedido,
cancelamento ou remake repetido não grava nada novo.

<div class="deeper">

**Para ir mais fundo:** [Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica filas e confirmações (acks).

</div>

## Uma lista de comandas {#one-list-of-tickets}

As duas cópias respondem `GET /orders` a partir do mesmo hash do Redis, `barista:baristaOrder`.
O [Redis](https://redis.io/) é um banco de dados rápido em memória, e um hash é uma chave do Redis que guarda vários
campos, aqui um por comanda. Nenhuma das cópias escreve nele. Só o `barista-worker` escreve, a partir dos eventos no
KurrentDB, o event store onde o Barista grava cada mudança. Por isso as duas cópias sempre devolvem a mesma lista,
qualquer que seja a escolhida pelo gateway.

A **projeção** do worker transforma eventos na lista, e o **checkpoint** dela registra o último evento aplicado. O
worker roda uma vez só, mas o código dele observa que um worker antigo e um novo podem se sobrepor durante um restart.
A projeção só confirma uma mudança se o checkpoint gravado ainda for o que ela espera. Assim, um evento muda a lista no
máximo uma vez, "even with several instances of the service sharing the store" (mesmo com várias instâncias do serviço
compartilhando o armazenamento), como diz o comentário no código.

<div class="deeper">

**Para ir mais fundo:** [Projeções e modelos de leitura](/pt-BR/concepts/projections) explica os checkpoints.

</div>

## Um canal para atualizações ao vivo {#one-channel-for-live-updates}

Cada aba do navegador mantém um [WebSocket](https://developer.mozilla.org/docs/Web/API/WebSockets_API), uma conexão que
fica aberta, com uma cópia. A cópia envia **mensagens do hub** por ele, como `ReceiveOrder` para uma comanda nova. Cada
cópia só envia para os navegadores conectados a ela. A cópia que pega o pedido do Sam na fila pode não ser a cópia a
que a sua aba está conectada. O **backplane do Redis** resolve isso. Uma cópia publica cada mensagem do hub no Redis, e
as duas cópias a repassam para os seus próprios navegadores. Os canais usam o prefixo `barista`.

A conexão ao vivo usa o [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction), a biblioteca da
Microsoft para mensagens do servidor para o navegador. Normalmente, um navegador com SignalR primeiro faz uma
requisição de negociação (negotiate) e só depois abre o WebSocket. Essas duas requisições podem chegar a cópias
diferentes, então a página do NCafe pula a negociação e abre o WebSocket direto.

<div class="deeper">

**Para ir mais fundo:** [Atualizações ao vivo](/pt-BR/concepts/real-time) explica o backplane e por que o navegador
pula a negociação.

</div>

## Duas telas, uma comanda {#two-screens-one-ticket}

Dois baristas clicam em **Start** na comanda do Sam no mesmo instante. O gateway manda um clique para cada cópia. As
duas telas mostravam a versão 0.

```mermaid
sequenceDiagram
  actor A as Aba A
  actor B as Aba B
  participant B1 as Barista cópia 1
  participant B2 as Barista cópia 2
  participant K as KurrentDB
  A->>B1: Start Sam, versão 0
  B->>B2: Start Sam, versão 0
  B1->>K: append, esperando a versão 0
  K-->>B1: gravado como versão 1
  B2->>K: append, esperando a versão 0
  K-->>B2: recusado, o stream está na versão 1
  B1-->>A: 202, versão 1
  B2-->>B: 409 conflito de versão
```

Cada cópia carrega a comanda na versão que a tela enviou. Os dois carregamentos dão certo, porque nenhuma gravação
aconteceu ainda. Depois as duas tentam adicionar `OrderPreparationStarted`. O KurrentDB confere a versão esperada em
cada append, então aceita o primeiro e recusa o segundo.

A aba A recebe a sua resposta. A aba B recebe o [código de status HTTP](/pt-BR/concepts/http-apis) `409 Conflict` com o
tipo de problema `/problems/version-conflict`, mostra "Sam's order was changed elsewhere" com "Reloading the orders." e
carrega a lista de novo. O `OrderStarted` da cópia 1 também chega à aba B pelo backplane. Só um
`OrderPreparationStarted` é gravado, então o Cashier fica sabendo de um único início.

<div class="deeper">

**Para ir mais fundo:** [Versões e conflitos](/pt-BR/concepts/concurrency) explica a verificação de versão.

</div>

## O gateway distribui as requisições {#the-gateway-spreads-the-requests}

O navegador fala com o [gateway](/pt-BR/services/gateway), e o gateway repassa cada requisição para uma cópia do
Barista.

No Aspire, um [proxy](https://en.wikipedia.org/wiki/Proxy_server), um programa que repassa tráfego, fica na frente das
duas cópias. Ele escolhe uma cópia para cada nova conexão TCP, o canal de rede por onde passam as requisições HTTP, e
não para cada requisição. Normalmente o gateway mantém as conexões abertas e as reutiliza, uma técnica chamada
[connection pooling](https://en.wikipedia.org/wiki/Connection_pool) (pool de conexões). Com a reutilização, a maioria
das requisições passaria pela mesma conexão até a mesma cópia.

Por isso o host do Aspire diz ao gateway para não reutilizar conexões:

```csharp
// src/Aspire/NCafe.AppHost/Program.cs
// Aspire's proxy spreads Barista's replicas per TCP connection; without reuse every forwarded request picks a replica.
gateway.WithEnvironment("Upstream__PooledConnectionLifetime", "00:00:00");
```

Assim, cada requisição repassada e cada conexão do hub abre uma conexão nova, e o proxy as distribui entre as duas
cópias.

No Berthy, o Docker Swarm põe um endereço virtual na frente das duas cópias, e ele também escolhe uma cópia por
conexão. Por isso o manifesto do Berthy dá ao gateway a mesma configuração.

## Inicialização {#starting-up}

As cópias precisam das suas ferramentas antes de trabalhar, então o host do Aspire só sobe a `barista-api` depois que
Redis, KurrentDB e RabbitMQ estão prontos.

As mensagens também precisam de uma fila vinculada. O RabbitMQ só entrega uma mensagem para filas vinculadas à
**exchange** dela, o ponto de entrada com nome para o qual os publicadores enviam. O NCafe publica com **roteamento
obrigatório** (mandatory routing). Se nenhuma fila está vinculada, o RabbitMQ devolve a mensagem e a publicação conta
como falha. Tanto o publicador quanto os consumidores declaram a exchange, então qualquer um dos lados pode subir
primeiro em um broker vazio.

- O `cashier-worker` publica os pedidos que o Barista consome. Ele não espera pelo Barista. O comentário no host diz
  "Waiting for Barista would block on both replicas." (esperar pelo Barista travaria nas duas réplicas). Em vez disso,
  o relay dele tenta de novo uma mensagem cuja fila ainda não está vinculada, até que uma das cópias suba e vincule as
  filas compartilhadas.
- O `barista-worker` publica o andamento que o Cashier consome, então o host só o sobe depois que a `cashier-api` está
  no ar.

<div class="deeper">

**Para ir mais fundo:** [O outbox](/pt-BR/concepts/outbox) explica como o relay tenta uma publicação de novo.

</div>

## Desligando com cuidado {#shutting-down-cleanly}

Quando uma cópia para, por um restart ou uma nova publicação, o consumidor de mensagens dela termina o que está
segurando antes de largar:

1. Ele para de começar novas tentativas, incluindo os retries.
2. Ele cancela as suas assinaturas, para que o RabbitMQ não mande mais nada novo.
3. Ele espera as mensagens que está tratando terminarem e serem confirmadas.
4. Ele fecha os seus canais, as vias leves que usa dentro da sua única conexão com o RabbitMQ.

O prazo de desligamento do host limita cada espera. Se o prazo chega antes, o consumidor registra um Warning no log,
"Stop deadline reached with {InFlight} message(s) in flight; the broker redelivers them.", e aborta os seus canais. O
RabbitMQ devolve para a fila toda mensagem que não foi confirmada, e a outra cópia a pega. Uma mensagem cujo retry foi
interrompido pelo desligamento volta do mesmo jeito.

::: details Para ir mais fundo: por que parar exige cuidado
Uma mensagem confirmada cedo demais poderia se perder se a cópia morresse logo depois. Uma mensagem nunca confirmada
está segura, porque o RabbitMQ a entrega de novo, e os handlers são idempotentes. Por isso, em todo caminho duvidoso, o
consumidor deixa a mensagem sem confirmação. O código é o `StopAsync` em
[`RabbitMqConsumerService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
:::

## Uma queda entre gravar e avisar {#a-crash-between-saving-and-announcing}

Às vezes uma cópia morre na pior hora, depois de gravar uma mudança e antes de avisar as telas.

**Durante o tratamento de uma mensagem.** A cópia 1 grava o `OrderPlaced` do Sam e cai antes de enviar `ReceiveOrder`
e antes de confirmar a mensagem. O RabbitMQ entrega a mensagem para a cópia 2. A cópia 2 tenta criar a comanda,
descobre que ela já está gravada e a carrega. A comanda está aberta, então a cópia 2 não grava nada, envia
`ReceiveOrder` com o estado atual da comanda e confirma. Todas as telas veem o pedido do Sam.

**Durante a resposta a um clique.** A cópia 1 grava `OrderPreparationStarted` e cai antes de enviar `OrderStarted` e
antes de responder. A aba que clicou não recebe uma resposta de sucesso, mas o início está gravado. O `barista-worker`
lê o evento gravado, então o Cashier ainda fica sabendo do início. Todas as telas do Barista veem a comanda como
iniciada no próximo recarregamento da lista, em uns 10 segundos enquanto a aba está visível.

<div class="deeper">

**Para ir mais fundo:** [Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board) explica esses
recarregamentos. [O que acontece quando uma parte falha](/pt-BR/operations/failures) trata de Redis, KurrentDB e dos
workers.

</div>

## Saiba mais {#learn-more}

- Microsoft, [Competing Consumers pattern](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers)
- Microsoft, [ASP.NET Core SignalR hosting and scaling](https://learn.microsoft.com/aspnet/core/signalr/scale)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- Microsoft, [.NET Aspire orchestration overview](https://learn.microsoft.com/dotnet/aspire/fundamentals/app-host-overview)
