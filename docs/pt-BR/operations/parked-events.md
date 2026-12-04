# Eventos estacionados

::: tip Em resumo
O relay do outbox de cada worker transforma eventos armazenados em mensagens no RabbitMQ. Quando ele não consegue enviar
um, ele o estaciona (park). O KurrentDB então põe o evento de lado para que o relay continue com o resto. Esta página
explica quando isso acontece, onde encontrar eventos estacionados, como reprocessá-los e como mudar as configurações do
relay sem perder nada.
:::

## O que é um evento estacionado {#what-a-parked-event-is}

Imagine um mensageiro que leva as comandas do balcão até o bar. Um dia o bar fica fechado por uma hora. O mensageiro
tenta cada comanda de novo e de novo e, por fim, deixa as que não consegue entregar numa bandeja marcada "não entregue",
para que as próximas comandas possam andar. Quando o bar abre, alguém devolve a bandeja ao mensageiro.

No NCafe, o mensageiro é o **relay do outbox**, uma tarefa em segundo plano no [worker](/pt-BR/services/workers) de cada
serviço. Ele lê os eventos do serviço no KurrentDB, o event store, e publica aqueles de que outros serviços precisam
como mensagens no [RabbitMQ](/pt-BR/concepts/messaging), o message broker.
[O outbox](/pt-BR/concepts/outbox) explica por que ele funciona assim. O KurrentDB se chamava EventStoreDB, por isso o
código diz `EventStore`.

O relay lê por meio de um **grupo de assinatura persistente** do KurrentDB. Um grupo é um leitor que o KurrentDB
acompanha. O KurrentDB lembra até onde o grupo chegou, entrega os eventos um de cada vez e espera uma resposta para cada
um. O relay responde de uma de três formas:

- **Confirmar (ack).** O RabbitMQ confirmou a mensagem, ou o evento não é destinado a outros serviços.
- **Tentar de novo (retry).** A publicação falhou. O KurrentDB entrega o mesmo evento de novo.
- **Estacionar (park).** O relay desiste deste evento. O KurrentDB o move para o **stream de estacionados** do grupo e
  segue para o próximo.

Um evento estacionado não se perde. Ele continua armazenado no seu próprio stream, como `order-...`. Estacionar só
significa que a mensagem dele nunca foi enviada.

```mermaid
stateDiagram-v2
  state "Entregue" as Delivered
  state "Enviado" as Sent
  state "Esperando" as Waiting
  state "Estacionado" as Parked
  [*] --> Delivered
  Delivered --> Sent: o RabbitMQ confirma
  Delivered --> Waiting: a publicação falha
  Waiting --> Delivered: o KurrentDB entrega de novo
  Delivered --> Parked: a última tentativa falha, ou não dá para mapear
  Parked --> Delivered: você reprocessa
  Sent --> [*]
```

## Quando o relay estaciona um evento {#when-the-relay-parks-an-event}

Há três casos. Cada um registra um erro no log do worker.

**O evento não pode virar uma mensagem.** O relay não consegue ler os dados do evento, ou o mapper do serviço, o código
que decide em qual mensagem um evento se transforma, lança uma exceção. Tentar de novo daria o mesmo resultado, então o
relay estaciona o evento na hora:

```text
Parking {EventType} {EventId}: it cannot be mapped to an integration message.
```

**A publicação continuou falhando.** Depois de cada publicação que falha, o relay registra um aviso, espera e pede ao
KurrentDB que entregue o evento de novo. Ele espera 1, 2, 4, 8 e 16 segundos, e daí em diante 30 segundos a cada vez. O
grupo permite 60 novas tentativas por padrão, então um evento recebe 61 entregas e cerca de 28 minutos de espera. Se a
última também falha, o relay o estaciona:

```text
Parking {EventType} {EventId} for {CorrelationId} after {Attempts} failed publish attempts. Replay it as described at https://fredimachado.github.io/NCafe/operations/parked-events
```

Uma publicação falha quando o RabbitMQ está fora do ar, quando ele recusa a mensagem, quando não confirma em até 10
segundos, ou quando ainda não existe fila para a mensagem. O último caso acontece num RabbitMQ novo, antes de a API que
recebe ter iniciado uma vez e criado suas filas. `{CorrelationId}` é o id do pedido ou do produto, o que ajuda você a ver
quem foi afetado.

**O stream do evento foi apagado.** O relay lê um stream de categoria, como `$ce-order`, que o KurrentDB monta ligando
cada evento de cada stream de pedido. Esse stream de categoria ainda aponta para o evento, mas o evento em si sumiu. Não
há nada para publicar, então o relay estaciona o link:

```text
Parking link {LinkEventId} at {LinkStream}/{LinkNumber}: its target {Target} no longer exists.
```

O NCafe nunca apaga um stream, então você só vê isso se alguém tiver apagado um à mão.

## O que um evento estacionado significa para o café {#what-a-parked-event-means-for-the-cafe}

O serviço que recebe nunca ficou sabendo da novidade. Por exemplo:

- Um `OrderPlaced` estacionado no Cashier significa que o pedido nunca chega à página Barista.
- Um `ProductDeleted` estacionado no Admin significa que o produto ainda pode ser pedido no balcão.
- Um `OrderPrepared` estacionado no Barista significa que o Cashier nunca marca o pedido como Completed, então ele nunca
  chega à página Pickup.

[Mensagens em dead letter](/pt-BR/operations/dead-letters) tem a lista completa do que significa cada mensagem que
falta. O efeito é o mesmo, seja a mensagem estacionada antes do envio ou mandada para dead letter depois.

## Os três streams de estacionados {#the-three-parked-streams}

Cada grupo de relay tem seu próprio stream de estacionados, chamado `$persistentsubscription-{stream}::{group}-parked`.

| Worker | Stream e grupo | Stream de estacionados |
|---|---|---|
| `admin-worker` | `$ce-product`, `admin-outbox-relay` | `$persistentsubscription-$ce-product::admin-outbox-relay-parked` |
| `cashier-worker` | `$ce-order`, `cashier-outbox-relay` | `$persistentsubscription-$ce-order::cashier-outbox-relay-parked` |
| `barista-worker` | `$ce-baristaOrder`, `barista-outbox-relay` | `$persistentsubscription-$ce-baristaOrder::barista-outbox-relay-parked` |

## Inspecione os eventos estacionados {#inspect-parked-events}

Abra a interface do KurrentDB. Com Docker Compose, ela fica em http://localhost:2113. No Aspire, abra o endpoint
`eventstore` pelo painel. O KurrentDB 26 abre nas suas novas páginas de status. Clique em **Legacy UI** no menu da
esquerda para chegar às duas páginas abaixo.

- **Persistent Subscriptions** lista cada grupo com suas estatísticas, incluindo quantos eventos estão estacionados.
  Clique em **+** ao lado de um stream para mostrar o grupo dele e depois em **View Parked Messages** para listar os
  eventos estacionados daquele grupo.
- **Stream Browser** mostra os próprios eventos. Digite o nome do stream de estacionados da tabela acima.

Para cada evento estacionado, anote o tipo e o id do pedido ou do produto que está nele. Depois encontre o erro
correspondente no log do worker para saber por que ele foi estacionado. [Workers](/pt-BR/services/workers) mostra como
ler os logs.

## Reprocesse os eventos estacionados {#replay-parked-events}

Primeiro corrija a causa. Confira se o RabbitMQ está de pé e se a API que recebe já iniciou, para que as filas dela
existam. Se o evento não pôde ser mapeado, corrija o código e rode a nova versão do worker. O worker precisa estar
rodando para receber o reprocessamento.

### Na interface do KurrentDB {#in-the-kurrentdb-ui}

Na **Legacy UI**, abra **Persistent Subscriptions** e clique em **+** ao lado do stream, por exemplo `$ce-order`.
Abaixo do grupo dele, aqui `cashier-outbox-relay`, clique em **Replay Parked Messages**.

### Com curl {#with-curl}

Envie um `POST` vazio para o endereço `replayParked` do grupo. `%24` é o sinal `$`, escrito de um jeito que pode ir numa
URL. Estes endereços usam a porta 2113 do Compose. No Aspire, use o endpoint `eventstore` do painel no lugar de
`http://localhost:2113`.

```sh
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-order/cashier-outbox-relay/replayParked
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-product/admin-outbox-relay/replayParked
curl -X POST -H "Content-Length: 0" http://localhost:2113/subscriptions/%24ce-baristaOrder/barista-outbox-relay/replayParked
```

O KurrentDB entrega os eventos reprocessados ao grupo de novo. O relay trata cada um como se fosse novo. Ele publica a
mensagem, espera o RabbitMQ confirmar e confirma o evento. Se a causa ainda estiver lá, o relay tenta de novo e pode
estacionar o evento outra vez. Para reprocessar só alguns dos eventos estacionados, adicione `?stopAt={count}` ao
endereço, como descreve a
[documentação do KurrentDB](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html#parked-messages).

## Por que reprocessar é seguro {#why-a-replay-is-safe}

Um reprocessamento pode enviar uma mensagem que o destino já tem, e pode enviar uma mensagem antiga depois de outras mais
novas. As duas coisas estão bem.

- Toda mensagem leva o id do evento armazenado como seu `MessageId`, então uma mensagem reprocessada é a mesma mensagem,
  não uma nova.
- O Barista ignora um pedido, um cancelamento ou um pedido para refazer que ele já registrou.
- O cardápio do Cashier guarda a revisão mais alta de cada produto. Uma mensagem de produto antiga ou repetida o deixa
  como está.
- O Cashier ignora um andamento que o pedido já alcançou, e um andamento que pertence a um preparo anterior.
- O Barista registra um cancelamento que chega antes do pedido e depois ignora o pedido atrasado.

[Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica como cada handler faz isso.

## Mude as configurações do grupo do relay {#change-the-relay-s-group-settings}

O relay cria seu grupo na primeira vez que roda, se o grupo ainda não existe. Ele guarda estas configurações junto com o
grupo no KurrentDB:

| Configuração do grupo | Valor quando o relay o cria | Por quê |
|---|---|---|
| Posição inicial | O início do stream | Um grupo novo envia todo evento que já foi armazenado. |
| `maxRetryCount` | `EventStore:OutboxRelay:MaxRetryCount`, 60 por padrão | Quantas novas tentativas o relay permite antes de estacionar um evento. |
| Timeout da mensagem | 60 segundos | Quanto tempo o KurrentDB espera uma resposta antes de entregar o evento de novo. |
| `resolveLinkTos` | Ligado | O stream de categoria guarda links. Essa configuração faz o KurrentDB enviar o evento real por trás de cada link. |
| Estratégia de consumidor | `DispatchToSingle` | O KurrentDB envia eventos para um relay até o buffer dele encher. |

Depois disso, o relay nunca muda o grupo. Em vez disso, toda vez que assina, ele lê as configurações guardadas e as
verifica:

- Se o `maxRetryCount` guardado for diferente do configurado, ele registra um aviso e segue o valor guardado.
- Se `resolveLinkTos` estiver desligado, ele registra um erro e não lê do grupo, porque os links chegariam como eventos
  de sistema crus e seriam descartados.
- Se o timeout da mensagem for menor que 10 segundos mais `EventStore:OutboxRelay:MaxRetryDelay` mais 20 segundos, o que
  dá 60 segundos com os valores padrão, ele registra um erro e não lê do grupo. Um timeout menor faria o KurrentDB
  entregar a outro um evento que o relay ainda está segurando.
- Se ele não consegue ler as configurações de jeito nenhum, também não lê do grupo.

Em cada caso de recusa, o relay tenta de novo com backoff até alguém corrigir o grupo.

### Atualize o grupo no lugar {#update-the-group-in-place}

Altere o grupo existente em vez de apagá-lo.

- **Na interface do KurrentDB**, clique em **Legacy UI**, abra **Persistent Subscriptions** e clique em **+** ao lado do
  stream, por exemplo `$ce-order`. Clique em **Edit** abaixo do grupo, aqui `cashier-outbox-relay`. Defina o timeout da
  mensagem ou o número máximo de novas tentativas que você quer.
- **No código**, chame `KurrentDBPersistentSubscriptionsClient.UpdateToStreamAsync` com as novas configurações.

O relay pega os novos valores na próxima vez que assinar. Reinicie o worker para que isso aconteça na hora.

::: warning Não apague o grupo
Se você apagar um grupo de relay, o relay cria um novo a partir do início do stream. Aí ele publica de novo todo evento
de pedido ou de produto já armazenado, e os eventos estacionados do grupo antigo se perdem. As duplicatas não mudariam
nada nos destinos, mas é uma enxurrada de trabalho, e você perde o registro do que foi estacionado. Mudar
`EventStore:OutboxRelay:GroupName` tem o mesmo efeito que um grupo novo. [Apague e reconstrua os dados](/pt-BR/operations/reset)
usa isso de propósito, para reconstruir o cardápio do Cashier.
:::

<div class="deeper">

**Para ir mais fundo:** o relay é o
[EventStoreOutboxRelay.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs),
e o orçamento de tempo dele está em
[OutboxRelaySettings.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/OutboxRelaySettings.cs).
[Configuração](/pt-BR/reference/configuration) lista as configurações do relay e os intervalos permitidos.

</div>

## Saiba mais {#learn-more}

- Kurrent, [Persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html)
- Kurrent, [System projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html), que montam os
  streams de categoria `$ce-`
- Chris Richardson, [Pattern: Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html)
