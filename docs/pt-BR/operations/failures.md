# O que acontece quando uma parte falha

::: tip Em resumo
O NCafe é feito de vários programas e três armazenamentos de dados, e qualquer um deles pode parar. Esta página trata de
uma falha por vez. Para cada uma, ela diz o que as pessoas no café veem, o que o NCafe faz a respeito, e o que se
resolve sozinho e o que precisa de você. Uma tabela de resumo fecha a página.
:::

## Três ideias por trás de cada resposta {#three-ideas-behind-every-answer}

As mesmas três regras decidem o que acontece em cada caso abaixo.

- **Primeiro armazena, depois envia.** Um serviço armazena seus eventos no KurrentDB, o event store, antes de qualquer
  outra coisa. As mensagens para outros serviços saem depois, pelo relay do outbox no
  [worker](/pt-BR/services/workers) de cada serviço, um programa em segundo plano que roda ao lado da API. Um fato nunca
  se perde porque uma mensagem não pôde ser enviada. [O outbox](/pt-BR/concepts/outbox) explica isso.
- **Tenta de novo, depois deixa de lado.** Um programa tenta de novo um passo que falhou e espera mais a cada vez. Isso
  se chama [exponential backoff](https://en.wikipedia.org/wiki/Exponential_backoff) (backoff exponencial). Se o passo
  continua falhando, o NCafe coloca o item onde uma pessoa possa encontrá-lo. Uma mensagem vai para uma
  [fila de dead letters](/pt-BR/operations/dead-letters) no RabbitMQ. Um evento vai para um
  [stream de eventos estacionados](/pt-BR/operations/parked-events) no KurrentDB.
- **Fazer duas vezes não faz mal.** Depois de uma queda, uma mensagem ou um evento pode ser tratado uma segunda vez.
  Todo handler é [idempotente](/pt-BR/concepts/idempotency), ou seja, uma segunda cópia não muda nada.

## O RabbitMQ caiu {#rabbitmq-is-down}

O RabbitMQ é o message broker. Ele guarda as filas que levam mensagens entre os serviços.
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica como ele funciona.

![Com o RabbitMQ fora do ar, as APIs continuam funcionando, o relay do outbox tenta de novo até o broker voltar, e uma mensagem entregue de novo não muda nada](/images/ncafe-when-things-fail.svg)

**O que as pessoas veem.**

- O caixa ainda consegue montar, fazer e cobrar pedidos. Eles aparecem na lista Orders da página Cashier como Placed.
- Novos pedidos, cancelamentos e pedidos para refazer não chegam à página Barista.
- Os baristas ainda conseguem iniciar e concluir as comandas que já estão na tela. O Cashier não fica sabendo, então
  esses pedidos não avançam na página Cashier e não chegam à página Pickup.
- Um produto criado ou alterado no Admin aparece no Admin, mas não no cardápio do Cashier.

**O que o NCafe faz.**

- As APIs nunca enviam mensagens enquanto tratam um clique, então todo clique que só armazena eventos continua
  funcionando.
- O relay do outbox de cada worker tenta publicar, falha, registra um aviso no log e espera. Ele tenta de novo depois de
  1, 2, 4, 8 e 16 segundos, e daí em diante a cada 30 segundos. Ele só marca um evento como enviado depois que o
  RabbitMQ confirma a mensagem.
- As mensagens que já estão numa fila estão seguras. As filas são duráveis e as mensagens persistentes, então o RabbitMQ
  as guarda em disco.
- Quando o RabbitMQ volta, a biblioteca cliente do RabbitMQ em cada programa se reconecta sozinha e recria suas filas e
  consumidores. Essa é a
  [recuperação automática](https://www.rabbitmq.com/client-libraries/dotnet-api-guide#recovery) da biblioteca, que vem
  ligada por padrão.

**Resolve sozinho.** Tudo, se o RabbitMQ voltar dentro da janela de novas tentativas do relay. Com as configurações
padrão, um evento recebe 61 tentativas de entrega e cerca de 28 minutos de espera no total.

**Precisa de você.** Se o RabbitMQ ficar fora do ar por mais tempo que isso, o relay estaciona os eventos que esgotaram
as tentativas. Reprocesse-os (replay) quando o RabbitMQ voltar, como mostra
[Eventos estacionados](/pt-BR/operations/parked-events).

## O KurrentDB caiu {#kurrentdb-is-down}

O KurrentDB é o event store, o lugar onde cada serviço guarda seus eventos. Ele é a fonte da verdade. Ele se chamava
EventStoreDB, por isso o código diz `EventStore`.

**O que as pessoas veem.**

- Toda alteração falha com uma mensagem de erro. Por exemplo, "Couldn't add Latte" na página Cashier,
  "Couldn't place the order", "Couldn't take payment from Sam", "Could not start Sam's order" na página Barista e
  "Could not hand over Sam's order" na página Pickup.
- Nenhum cartão é cobrado. O Cashier armazena o pedido de cobrança antes de chamar o gateway de pagamento, e é esse
  armazenamento que falha primeiro.
- As listas ainda carregam, porque vêm do Redis. Elas só param de mudar.

**O que o NCafe faz.**

- As APIs respondem a cada alteração com um erro, HTTP 500, e não armazenam nada.
- A [projeção](/pt-BR/concepts/projections) de cada worker, o código que copia eventos para as listas no Redis,
  registra um erro e tenta de novo depois de 1 segundo, dobrando a espera até 30 segundos. Cada relay faz o mesmo, com
  um aviso. Os dois continuam de suas posições armazenadas quando o KurrentDB volta.
- A API que recebe uma mensagem não consegue armazená-la enquanto o KurrentDB está fora do ar. Ela tenta a mensagem
  quatro vezes, esperando 200, 400 e 800 milissegundos entre as tentativas, e depois a move para a fila de dead letters.
  Isso atinge as mensagens de pedido e de andamento que já estavam numa fila quando o KurrentDB parou. As mensagens de
  produto não são afetadas, porque o Cashier guarda o cardápio dele no Redis.

**Resolve sozinho.** As projeções e os relays.

**Precisa de você.** As pessoas repetem os cliques que falharam. Você move as mensagens de pedido e de andamento que
foram para dead letter de volta para suas filas, como mostra [Mensagens em dead letter](/pt-BR/operations/dead-letters).

## O Redis caiu {#redis-is-down}

O Redis é o armazenamento rápido que guarda os modelos de leitura, as listas prontas que as telas mostram. Ele também
repassa as atualizações ao vivo entre as duas cópias do Barista.
[Projeções e modelos de leitura](/pt-BR/concepts/projections) explica os modelos de leitura.

**O que as pessoas veem.**

- As listas param de carregar. A lista Orders do Cashier e o quadro Pickup mostram "Not up to date, retrying" se já
  tinham dados, ou "Couldn't load orders" e "Couldn't load ready orders" se não tinham. A página Barista mostra
  "Could not load orders".
- Adicionar um item ao carrinho falha com "Couldn't add {item}", porque o Cashier lê o preço da cópia do cardápio que
  ele mantém no Redis.
- As outras alterações continuam funcionando, porque só precisam do KurrentDB. Isso inclui fazer, pagar, cancelar,
  refazer e entregar um pedido, e também Start e Complete na página Barista.
- As telas do Barista param de receber atualizações ao vivo. Start e Complete continuam sendo salvos. A API do Barista
  registra no log "Could not broadcast the update for saved order {OrderId}. Screens catch up at their next GET."

**O que o NCafe faz.**

- Cada projeção registra um erro e tenta de novo com o mesmo backoff descrito acima. Ela continua do seu checkpoint, a
  posição do último evento que aplicou, quando o Redis volta.
- O consumidor do cardápio do Cashier, o código na API do Cashier que tira as mensagens de produto das filas, não
  consegue gravar uma mensagem de produto. Ele tenta quatro vezes e depois move a mensagem para a fila de dead letters.
- O consumidor de pedidos do Barista armazena o pedido no KurrentDB e depois falha ao enviá-lo para as telas. Ele tenta
  de novo, o que é seguro porque o pedido é armazenado uma vez só, e por fim move a mensagem para a fila de dead letters.
  O pedido fica armazenado mesmo assim.
- A página Barista recarrega sua lista a cada 10 segundos enquanto está visível, então as telas se atualizam quando o
  Redis volta.

::: details Para ir mais fundo: e se o Redis perder suas últimas gravações
O Redis grava suas alterações em disco uma vez por segundo, no seu arquivo append-only. Uma queda pode perder mais ou
menos o último segundo. Uma projeção percebe no próximo evento que seu checkpoint voltou para trás, registra um erro e
reconstrói o que se perdeu. O cardápio do Cashier é diferente. O Cashier espera o Redis gravar cada alteração do
cardápio em disco antes de confirmar a mensagem, então uma alteração confirmada sobrevive a uma queda.
[Projeções e modelos de leitura](/pt-BR/concepts/projections) tem os detalhes.
:::

**Resolve sozinho.** As projeções e as telas.

**Precisa de você.** As mensagens de produto em dead letter deixam o cardápio do Cashier desatualizado. Mova-as de
volta, como mostra [Mensagens em dead letter](/pt-BR/operations/dead-letters). As mensagens do Barista que falharam só
por causa do envio ao vivo já estão armazenadas, e os quadros as mostram na próxima recarga. Movê-las de volta não faz
mal, mas não é necessário.

## Um worker está parado {#a-worker-is-stopped}

Cada serviço tem um worker, um programa em segundo plano que preenche seus modelos de leitura e envia suas mensagens.
[Workers](/pt-BR/services/workers) explica como eles funcionam.

**O que as pessoas veem.**

| Worker parado | O que para de andar |
|---|---|
| `admin-worker` | A lista do cardápio no Admin não mostra as alterações novas, e o cardápio do Cashier não as recebe. |
| `cashier-worker` | A lista Orders do Cashier e o quadro Pickup não mostram pedidos novos nem alterações. O Barista não recebe pedidos novos, cancelamentos nem pedidos para refazer. |
| `barista-worker` | O Cashier não fica sabendo que uma bebida foi iniciada ou concluída, então o pedido nunca chega à página Pickup. Uma página Barista recarregada no navegador não mostra as comandas que chegaram depois que o worker parou. |

**O que o NCafe faz.** Nada se perde. Os eventos esperam no KurrentDB. Quando o worker volta a rodar, sua projeção
continua depois do seu checkpoint, e seu relay continua de onde seu grupo de assinatura parou. Um relay parado não gasta
as tentativas de entrega dos eventos, então nem uma parada longa estaciona nada.

**Resolve sozinho.** Tudo, quando o worker volta a rodar.

**Precisa de você.** Inicie o worker.

- O Docker Compose reinicia um worker que caiu, porque cada serviço tem `restart: unless-stopped`. Um worker que você
  mesmo parou continua parado. Inicie-o com `docker start ncafe-cashier-worker`.
- No Aspire, use **Start** na linha do worker no painel, ou rode `aspire resource cashier-worker start`.

## As cópias do Barista estão paradas {#barista-copies-are-stopped}

O Barista roda como duas cópias da mesma API. As duas pegam mensagens das mesmas filas, e o RabbitMQ entrega cada
mensagem para uma delas. [Duas instâncias do Barista](/pt-BR/services/barista/replicas) explica essa configuração.

### Uma cópia para {#one-copy-stops}

- A outra cópia passa a pegar todas as mensagens. Uma mensagem que a cópia parada segurava sem confirmar volta para a
  fila, e a cópia que está rodando a trata. Tratá-la duas vezes é seguro.
- As telas conectadas à cópia que está rodando continuam recebendo atualizações ao vivo.
- As telas cuja conexão ao vivo passava pela cópia parada mostram **Reconnecting…** e continuam tentando. Elas também
  recarregam a lista a cada 10 segundos.

### As duas cópias param {#both-copies-stop}

- A página Barista não consegue carregar seus pedidos e mostra "Could not load orders". O indicador de conexão mostra
  **Reconnecting…** ou **Offline**.
- No Aspire, uma requisição como `GET /barista/orders` espera cerca de 100 segundos antes de o gateway desistir com
  504 Gateway Timeout. 100 segundos é o
  [activity timeout](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/timeouts) padrão do YARP, a
  biblioteca sobre a qual o gateway é construído.
- O Cashier continua funcionando. Pedidos novos, cancelamentos e pedidos para refazer esperam nas filas do Barista.
- O `barista-worker` continua rodando e envia ao Cashier todo andamento que já estava armazenado.

Quando uma cópia volta, ela pega as mensagens que estavam esperando e envia as comandas para todas as páginas Barista
abertas.

**Resolve sozinho.** Tudo, quando uma cópia volta a rodar.

**Precisa de você.** Inicie uma cópia do Barista. Há uma exceção. Num RabbitMQ novinho, as filas do Barista só existem
depois que uma cópia do Barista iniciou pelo menos uma vez. Até lá, o relay do Cashier não tem para onde enviar os
pedidos, então ele tenta de novo e por fim os estaciona. Reprocesse-os como mostra
[Eventos estacionados](/pt-BR/operations/parked-events).

## O gateway de pagamento não responde {#the-payment-gateway-cannot-be-reached}

Um gateway de pagamento é o serviço externo que cobra e reembolsa cartões. O gateway do NCafe é uma simulação que roda
dentro da API do Cashier. Ele sempre responde, menos com um cartão de teste: a primeira cobrança com
**Use unreachable test card** falha como se o gateway estivesse fora de alcance. [Quebre você mesmo](/pt-BR/run/break-it)
usa esse cartão, e [Pagamento](/pt-BR/services/cashier/payment) explica o fluxo.

- **Take payment.** O Cashier armazena o pedido de cobrança, `OrderChargeRequested`, antes de chamar o gateway. A chamada
  falha e o caixa vê "Couldn't take payment from {name}". A linha mantém o status de pagamento anterior. O próximo
  **Take payment** reenvia o pedido armazenado com o mesmo token e a mesma
  [chave de idempotência](https://en.wikipedia.org/wiki/Idempotence), um rótulo que diz ao gateway "esta é a cobrança
  que você talvez já tenha visto", então um gateway que respeita a chave não cobra duas vezes.
- **Cancelar um pedido cuja cobrança ainda não teve resposta.** O cancelamento primeiro pergunta de novo ao gateway qual
  foi a resposta daquela cobrança. Se o gateway não responde, o cancelamento falha e nada é salvo. O caixa vê
  "Couldn't cancel {name}'s order" e tenta de novo mais tarde.
- **O reembolso durante um cancelamento.** O Cashier salva o cancelamento primeiro e depois pede o reembolso. Se a
  chamada de reembolso falha, o caixa ainda vê "Couldn't cancel {name}'s order", mas o cancelamento fica salvo. A linha
  mostra Canceled, com **Refund due** e **Retry refund**.

**Resolve sozinho.** Nada. O NCafe nunca tenta de novo um pagamento ou um reembolso em segundo plano.
[Processos que nunca terminam](/pt-BR/beyond/deadlines) mostra o que um sistema de verdade acrescenta.

**Precisa de você.** O caixa tenta de novo com **Take payment**, **Cancel** ou **Retry refund**.
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) cobre os casos de reembolso.

## Um handler continua falhando {#a-handler-keeps-failing}

Um handler é o código que reage a uma mensagem ou a um evento. Quando ele falha toda vez, o que acontece depende de onde
ele roda.

### Um handler de mensagem numa API {#a-message-handler-in-an-api}

O consumidor separa as falhas em dois tipos.

- **Permanente.** A mensagem nunca vai funcionar, por exemplo um produto com preço zero ou um pedido de que o Cashier
  nunca ouviu falar. O consumidor a move para a fila de dead letters na hora.
- **Transitória.** A falha pode passar, por exemplo um banco de dados que ficou fora do ar por um instante. O consumidor
  tenta quatro vezes, esperando 200, 400 e 800 milissegundos entre as tentativas, e depois a move para a fila de dead
  letters.

Nos dois casos, o log diz `Dead-lettering message {MessageId} after {Attempt} attempt(s).` Corrija a causa e depois mova
a mensagem de volta. [Mensagens em dead letter](/pt-BR/operations/dead-letters) tem o passo a passo.

### Um handler de projeção num worker {#a-projection-handler-in-a-worker}

Uma projeção nunca pula um evento. Se o código que aplica um evento lança uma exceção, o checkpoint fica onde estava. A
projeção registra um erro, espera até 30 segundos e tenta o mesmo evento de novo, para sempre. Todos os eventos
seguintes daquele serviço esperam atrás dele, então as listas daquele serviço param de mudar.

Isso é de propósito. Um modelo de leitura que pulasse um evento em silêncio estaria errado, e ninguém saberia. Corrija o
código ou os dados, e a projeção continua do seu checkpoint.

### Um evento que o relay não consegue traduzir {#an-event-the-relay-cannot-translate}

Se o relay não consegue ler um evento ou transformá-lo numa mensagem, ele estaciona o evento na hora e registra
`Parking {EventType} {EventId}: it cannot be mapped to an integration message.` Depois ele segue para o próximo evento.
Corrija o código e depois reprocesse o evento estacionado, como mostra
[Eventos estacionados](/pt-BR/operations/parked-events).

## Um programa cai no meio de uma mensagem {#a-program-crashes-in-the-middle-of-a-message}

Programas podem parar no pior momento. Cada passo no NCafe é construído para que repeti-lo seja seguro.

```mermaid
sequenceDiagram
  participant Q as Fila do Barista
  participant B1 as Barista cópia 1
  participant B2 as Barista cópia 2
  participant K as KurrentDB
  Q->>B1: OrderPlacedMessage
  B1->>K: armazena OrderPlaced
  Note over B1: cai antes de confirmar
  Q->>B2: a mesma mensagem de novo
  B2->>K: o stream já existe, não armazena nada
  B2-->>Q: confirma
```

- **Uma API cai enquanto trata uma mensagem.** Ela nunca confirmou a mensagem, então o RabbitMQ a entrega para a outra
  cópia, ou para a mesma API depois que ela reinicia. O handler é idempotente, então a segunda execução não muda nada
  que a primeira já tenha armazenado.
- **Uma API para normalmente.** Ela deixa de começar trabalho novo, espera as mensagens em andamento terminarem e as
  confirma. Se a parada demora demais, ela registra `Stop deadline reached with {InFlight} message(s) in flight; the
  broker redelivers them.`
- **Um relay cai.** Se o RabbitMQ ainda não tinha confirmado a mensagem, o KurrentDB entrega o evento de novo. Se o
  RabbitMQ confirmou, mas o relay morreu antes de avisar o KurrentDB, a mensagem sai duas vezes com o mesmo
  `MessageId`, e a segunda cópia não muda nada no destino.
- **Uma projeção cai.** Ela grava o modelo de leitura e seu checkpoint num único script do Redis, então os dois mudam ou
  nenhum muda. Depois de reiniciar, ela continua depois do checkpoint. Se a gravação aconteceu mas a resposta se perdeu,
  ela vê que o checkpoint já cobre o evento e o pula.
- **O Cashier cai depois de cobrar um cartão, mas antes de armazenar a resposta.** O pedido de cobrança foi armazenado
  primeiro. O próximo **Take payment** ou **Cancel** o reenvia com a mesma chave de idempotência. Um gateway que respeita
  a chave devolve sua primeira resposta sem cobrar de novo.

::: details Para ir mais fundo: uma mensagem que derruba seu consumidor toda vez
O RabbitMQ conta quantas vezes entrega uma mensagem que nunca foi confirmada. As filas do NCafe são
[quorum queues](https://www.rabbitmq.com/docs/quorum-queues), o tipo de fila durável do RabbitMQ, e no RabbitMQ 4 uma
quorum queue permite 20 entregas por padrão. Depois disso, o RabbitMQ move a mensagem para a fila de dead letters por
conta própria, então uma mensagem ruim não consegue derrubar um serviço para sempre.
[Mensagens em dead letter](/pt-BR/operations/dead-letters) explica como distinguir os dois tipos de dead letter.
:::

## Resumo {#summary}

| Falha | O que as pessoas veem | Resolve sozinho | Precisa de você |
|---|---|---|---|
| RabbitMQ fora do ar | Os pedidos não chegam ao Barista. Andamento e alterações do cardápio não chegam ao Cashier. | Os relays tentam de novo por cerca de 28 minutos. Os programas se reconectam. | Reprocessar os eventos estacionados depois de uma queda mais longa. |
| KurrentDB fora do ar | Toda alteração falha. As listas param de mudar. | Projeções e relays continuam. | Repetir os cliques que falharam. Mover de volta as mensagens de pedido e de andamento em dead letter. |
| Redis fora do ar | As listas não carregam. Não dá para adicionar itens. Sem atualizações ao vivo no Barista. | As projeções continuam ou reconstroem. Os quadros recarregam. | Mover de volta as mensagens de produto em dead letter. |
| Um worker parado | As listas e as mensagens de saída daquele serviço ficam em pausa. | Tudo se atualiza quando ele volta a rodar. | Iniciar o worker. |
| Uma cópia do Barista parada | Algumas telas do Barista se reconectam. | A outra cópia pega todas as mensagens. | Iniciar a cópia de novo. |
| As duas cópias do Barista paradas | A página Barista não carrega. | As mensagens esperam nas filas. | Iniciar uma cópia. |
| Gateway de pagamento fora de alcance | Pagamento, cancelamento ou reembolso mostra um erro. | Nada. | Tentar de novo com **Take payment**, **Cancel** ou **Retry refund**. |
| Um handler continua falhando | Uma mensagem para, ou as listas de um serviço congelam. | Nada. | Corrigir a causa e depois mover de volta ou reprocessar. |
| Uma queda no meio de uma mensagem | Nada, ou um pequeno atraso. | Nova entrega, e as duplicatas não mudam nada. | Só se uma mensagem continuar derrubando seu consumidor. |

<div class="deeper">

**Para ir mais fundo:** [Mensagens em dead letter](/pt-BR/operations/dead-letters),
[Eventos estacionados](/pt-BR/operations/parked-events) e [Apague e reconstrua os dados](/pt-BR/operations/reset)
cobrem os reparos. O código de novas tentativas está em
[RabbitMqConsumerService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs)
e
[EventStoreOutboxRelay.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs).

</div>

## Saiba mais {#learn-more}

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- RabbitMQ, [Reliability guide](https://www.rabbitmq.com/docs/reliability)
- Kurrent, [Persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
