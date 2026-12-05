# Mensageria com RabbitMQ

::: tip Em resumo
Os serviços do NCafe nunca chamam uns aos outros. Quando acontece algo que interessa a outro serviço, o serviço envia
uma mensagem pelo RabbitMQ, e o outro serviço a pega quando puder. Esta página explica exchanges, filas e confirmações
(acks), como o NCafe dá nome a eles e o que acontece quando uma mensagem não pode ser tratada.
:::

## Comandas no trilho {#tickets-on-the-rail}

Num café movimentado, o caixa não vai até o barista esperar a bebida ficar pronta. Ele prende uma comanda no trilho e
atende o próximo cliente. O barista tira as comandas do trilho conforme fica livre. Se o barista sair um pouco, as
comandas esperam no trilho.

Uma **mensagem** é essa comanda: um pequeno dado que diz o que aconteceu, como "o pedido 17 foi feito". Um
[message broker](https://en.wikipedia.org/wiki/Message_broker) (broker de mensagens) é o trilho. É um programa que
guarda as mensagens até o destinatário pegá-las. O NCafe usa o [RabbitMQ](https://www.rabbitmq.com/). A configuração do
[Docker Compose](/pt-BR/run/docker) roda o RabbitMQ 4.4.

Como as mensagens esperam no broker, um serviço pode ficar lento, reiniciar ou ficar fora do ar por um tempo, e nada se
perde. Quem envia nunca espera quem recebe. Veja [Microsserviços](/pt-BR/concepts/microservices) para entender por que
os serviços ficam separados.

## As partes do RabbitMQ {#the-parts-of-rabbitmq}

Uma mensagem passa por quatro partes no caminho de um serviço para outro:

- Uma **exchange** é onde quem envia publica. Ela não guarda mensagens. Só decide quais filas recebem uma cópia.
- Uma **routing key** (chave de roteamento) é um rótulo em cada mensagem. A exchange usa esse rótulo para escolher as
  filas.
- Uma **fila** guarda as mensagens, em ordem, até um destinatário pegá-las.
- Um **binding** é uma regra que liga uma fila a uma exchange. Ele diz "me mande as mensagens com esta routing key".

Quem recebe é um **consumidor**. Ele lê de uma fila.

```mermaid
flowchart LR
  P["worker do Cashier"] -- "routing key<br/>order_placed_message" --> X{{"exchange<br/>cashier"}}
  X -- "binding" --> Q[("fila<br/>barista-service.cashier.<br/>order_placed_message")]
  Q --> C1["API do Barista 1"]
  Q --> C2["API do Barista 2"]
```

As exchanges do NCafe são [topic exchanges](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet), que comparam as
routing keys com cada binding. No NCafe, cada binding indica uma routing key exata.

## O que o NCafe envia {#what-ncafe-sends}

Cada serviço publica na sua própria exchange, e só o seu [worker](/pt-BR/services/workers), o programa em segundo plano
que roda ao lado da API, publica. As APIs do Cashier e do Barista consomem.

| Exchange | Mensagem | Consumida por |
|---|---|---|
| `admin` | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` | API do Cashier, para manter o seu [catálogo](/pt-BR/services/cashier/catalog) |
| `cashier` | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` | API do Barista |
| `barista` | `OrderPreparationStartedMessage`, `OrderPreparedMessage` | API do Cashier |

Toda mensagem é um record C# que implementa `IBusMessage`. Quem envia e quem recebe têm cada um a sua própria cópia do
record, no seu próprio projeto Domain. As duas cópias precisam concordar nos nomes e nos campos, e os
[testes de contrato](/pt-BR/concepts/contract-testing) verificam isso. [Mensagens entre serviços](/pt-BR/reference/messages) lista todos os campos.

## O que uma mensagem leva {#what-a-message-carries}

Uma mensagem pode dizer muito pouco ou bastante. Martin Fowler
[descreve dois estilos](https://martinfowler.com/articles/201701-event-driven.html), entre outros:

- Uma **notificação de evento** (event notification) é magra. Ela diz "o produto 42 mudou", e quem recebe e quer os
  detalhes pergunta a quem enviou. A mensagem fica pequena e quem recebe sempre lê os dados mais recentes. Mas quem
  recebe depende de quem envia estar no ar, e cada mudança custa uma chamada de volta.
- A **transferência de estado levada pelo evento** (event-carried state transfer) é gorda. A mensagem leva os dados de
  que quem recebe precisa, então quem recebe guarda a sua própria cópia e nunca chama de volta. Ele continua
  funcionando enquanto quem envia está fora do ar. Em troca, a cópia só tem
  [consistência eventual](/pt-BR/concepts/consistency), os mesmos dados ficam em dois lugares, e cada campo da mensagem
  é algo que quem envia precisa continuar enviando.

A [regra de integração](/pt-BR/concepts/microservices) do NCafe proíbe chamar de volta, então as mensagens levam o que
quem recebe precisa. Um `ProductChangedMessage` leva o produto inteiro, nome, descrição, preço e `Version`, mesmo
quando a edição mudou só o preço. O [catálogo](/pt-BR/services/cashier/catalog) do Cashier é montado só com essas
mensagens, o que é transferência de estado levada pelo evento. `OrderPlacedMessage` leva cada linha, com o id do
produto, o nome, a quantidade e o preço, e o nome do cliente, então o Barista nunca precisa do cardápio.
`OrderCanceledMessage` leva só o id do pedido e o horário, porque o fato em si é tudo de que o Barista precisa.

Uma mensagem também não é o evento por trás dela. O [outbox mapper](/pt-BR/concepts/outbox#which-events-become-messages)
de cada serviço transforma alguns eventos privados em records de mensagem. O `OrderPlaced` do Cashier guarda um
`Customer`, e o mapper envia só `CustomerName`. O domain-driven design chama esse formato compartilhado e documentado
entre serviços de [published language](https://www.domainlanguage.com/ddd/reference/) (linguagem publicada). Um
serviço pode mudar os próprios eventos à vontade, desde que o mapper continue produzindo as mesmas mensagens. Mudar as
próprias mensagens pede mais cuidado, porque o código de outro time as lê.
[Mudar eventos e mensagens](/pt-BR/beyond/changing-events) trata disso.

## Como o NCafe dá nome às coisas {#how-ncafe-names-things}

O NCafe monta todos os nomes a partir da classe da mensagem, então nada precisa ser configurado por mensagem:

| Nome | Regra | Exemplo |
|---|---|---|
| Exchange | A configuração `RabbitMq:ExchangeName` do serviço que publica | `cashier` |
| Routing key | O nome da classe da mensagem em snake case | `order_placed_message` |
| Fila | `<RabbitMq:QueuePrefix>.<exchange>.<routing key>` | `barista-service.cashier.order_placed_message` |
| Fila de dead letters | O nome da fila mais `.dead-letter` | `barista-service.cashier.order_placed_message.dead-letter` |

O prefixo da fila é `barista-service` para o Barista e `cashier-service` para o Cashier. A cópia de uma mensagem no
consumidor indica a exchange de onde ela vem com um [atributo](https://learn.microsoft.com/dotnet/csharp/advanced-topics/reflection-and-attributes/)
C#, um rótulo entre colchetes na classe:

```csharp
[Message("cashier")]
public sealed record OrderPlacedMessage(Guid Id, [property: JsonRequired] OrderItem[] OrderItems, string CustomerName) : IBusMessage;
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Messages/OrderPlacedMessage.cs)
e [código de nomes](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqWireFormat.cs)

## Recebendo mensagens {#receiving-messages}

Uma API assina cada tipo de mensagem no seu `Program.cs`. Este é o do Barista:

```csharp
app.UseMessageSubscriber()
   .Subscribe<OrderPlacedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message))
   .Subscribe<OrderCanceledMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message))
   .Subscribe<OrderRemakeRequestedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message));
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Program.cs)

O handler transforma a mensagem em um [comando](/pt-BR/concepts/cqrs), um pedido para mudar algo, e o envia pelo
[MediatR](https://github.com/jbogard/MediatR), uma biblioteca que passa uma requisição para a classe que a trata, como
faz um endpoint HTTP. Quando a API inicia, o `RabbitMqConsumerService` prepara cada assinatura:

1. Abre um canal, uma sessão leve dentro da única conexão com o RabbitMQ, para esse tipo de mensagem.
2. Declara a fila de dead letters e a fila. Declarar cria as filas se elas ainda não existem.
3. Declara a exchange e liga a fila a ela com a routing key.
4. Define o prefetch como 1 e começa a consumir, com confirmações manuais.

A API do Cashier só responde ao seu health check `/alive`, o endereço que uma ferramenta chama para perguntar "você está
rodando?", depois de ligar as suas filas. A configuração do [Aspire](/pt-BR/run/aspire), que inicia todas as partes do
NCafe na sua máquina, depende disso. Ela só inicia os workers do Admin e do Barista depois que a API do Cashier está
viva, porque é o Cashier que liga as filas onde eles publicam.

### Confirmações {#acknowledgements}

Um consumidor **confirma** (faz o ack de) uma mensagem para dizer ao broker "pronto, pode apagar". O NCafe só confirma
depois que o handler termina. Se a API cair no meio, o broker nunca recebeu a confirmação, então entrega a mensagem de
novo, para esta API ou para outra cópia.

Assim, uma mensagem pode chegar mais de uma vez, mas nunca se perde. Isso se chama **entrega pelo menos uma vez**
(at-least-once), e todo handler precisa lidar com isso. [Duplicatas e idempotência](/pt-BR/concepts/idempotency) mostra
como.

### Prefetch {#prefetch}

O **prefetch** é quantas mensagens sem confirmação o broker pode entregar a um consumidor ao mesmo tempo. O NCafe usa 1.
Cada consumidor trabalha em uma mensagem por fila, e a próxima espera na fila, onde outro consumidor pode pegá-la. Veja
a [documentação do RabbitMQ sobre prefetch](https://www.rabbitmq.com/docs/consumer-prefetch).

### Consumidores concorrentes {#competing-consumers}

A API do Barista roda em duas cópias. As duas consomem das mesmas filas. O RabbitMQ entrega cada mensagem para uma
delas, nunca para as duas. Esse padrão se chama [competing consumers](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CompetingConsumers.html)
(consumidores concorrentes) e divide o trabalho. [Duas instâncias do Barista](/pt-BR/services/barista/replicas) cobre o
resto dessa configuração.

### Quorum queues {#quorum-queues}

Toda fila do NCafe é uma [quorum queue](https://www.rabbitmq.com/docs/quorum-queues). Esse é o tipo de fila durável do
RabbitMQ. Ela grava as mensagens em disco e pode manter cópias em vários servidores RabbitMQ. O NCafe declara toda fila
como durável, então as filas sobrevivem a um restart do broker.

## Quando um handler falha {#when-a-handler-fails}

Um handler pode falhar por dois tipos de motivo, e o NCafe trata cada um de um jeito:

- Uma falha **transitória** pode passar sozinha. O Redis, onde ficam as listas que as telas leem, está reiniciando. Ou o
  KurrentDB, o banco de dados que guarda todos os eventos, está inacessível por um instante. Tentar de novo um pouco
  depois muitas vezes funciona.
- Uma falha **permanente** vai falhar do mesmo jeito toda vez. A mensagem quebra uma regra de domínio, ou o corpo dela
  não é um JSON válido. Tentar de novo não adianta.

| Exceção | Tipo | O que o consumidor faz |
|---|---|---|
| Uma `DomainException`, como `OrderNotFoundException` | Permanente | Manda a mensagem para dead letter na hora |
| `ArgumentException` e as exceções derivadas dela | Permanente | Manda a mensagem para dead letter na hora |
| `JsonException`, ou um corpo que não desserializa | Permanente | Manda a mensagem para dead letter na hora |
| Qualquer outra | Transitória | Tenta de novo, até 4 tentativas no total |

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/MessageFailure.cs)

```mermaid
flowchart LR
  D["Entrega"] --> H["Executa o handler"]
  H -- "sucesso" --> A["Confirma"]
  H -- "transitória,<br/>restam tentativas" --> W["Espera 200, 400,<br/>depois 800 ms"]
  W --> H
  H -- "permanente, ou<br/>última tentativa" --> N["Dead letter"]
```

Entre as tentativas, o consumidor espera 200 ms, depois 400 ms, depois 800 ms. Cada tentativa roda em um novo escopo de
[injeção de dependência](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection). O consumidor registra
"Attempt 1 of 4 failed for message ..." como Warning a cada nova tentativa, e "Dead-lettering message ... after 4
attempt(s)." como Error quando desiste.

### Filas de dead letters {#dead-letter-queues}

Uma **fila de dead letters** (dead-letter queue) guarda as mensagens que não puderam ser tratadas, para que uma pessoa
possa examiná-las. O NCafe dá a cada fila a sua própria.

Para mandar uma mensagem para dead letter, o consumidor a rejeita sem pedir que ela volte. O RabbitMQ então a move para
a fila de dead letters, onde ela fica até alguém movê-la de volta ou apagá-la. [Mensagens em dead letter](/pt-BR/operations/dead-letters)
mostra como examiná-las e reenviá-las.

::: details Para ir mais fundo: configurações de retry e argumentos das filas
As novas tentativas vêm de duas configurações:

- `RabbitMq:Retry:MaxAttempts`, padrão 4, permitido de 1 a 10.
- `RabbitMq:Retry:InitialDelay`, padrão 200 ms, permitido de 0 a 1 segundo. A espera antes da tentativa `n` é
  `InitialDelay * 2^(n-2)`.

A API verifica as duas na inicialização. Com os valores máximos, as nove esperas somam 511 segundos. O código mantém
esse total abaixo do timeout padrão de confirmação do RabbitMQ, depois do qual o broker fecharia o canal de um
consumidor que segura uma mensagem por tempo demais. `RabbitMq:QueuePrefix` também é obrigatório para qualquer serviço
que consome.

Cada fila principal é declarada com estes argumentos:

| Argumento | Valor | Efeito |
|---|---|---|
| `x-queue-type` | `quorum` | Uma quorum queue |
| `x-dead-letter-exchange` | `""` | As mensagens rejeitadas passam pela exchange padrão, que roteia pelo nome da fila |
| `x-dead-letter-routing-key` | o nome da fila de dead letters | Assim elas caem na fila de dead letters gêmea desta fila |
| `x-dead-letter-strategy` | `at-least-once` | O RabbitMQ guarda a mensagem até a fila de dead letters confirmá-la |
| `x-overflow` | `reject-publish` | O RabbitMQ só aplica `at-least-once` com esta configuração; com o padrão `drop-head`, ele volta para at-most-once. As filas não definem limite de tamanho, então nenhuma publicação é recusada |

A fila de dead letters é uma quorum queue simples, sem outros argumentos.
([código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs))
:::

## Mensagens podem chegar fora de ordem {#messages-can-arrive-out-of-order}

Uma fila guarda as mensagens na ordem em que foram publicadas. Isso não quer dizer que elas são tratadas nessa ordem. A
página do RabbitMQ sobre a [semântica do broker](https://www.rabbitmq.com/docs/semantics) diz isso. Com mais de um
consumidor numa fila, cada consumidor pode ver as mensagens fora de ordem. No NCafe, três coisas mudam a ordem:

- **Consumidores concorrentes.** As duas cópias do Barista se revezam. A cópia A pega a mensagem 1 e a cópia B pega a
  mensagem 2. Com prefetch 1, cada uma trabalha em uma mensagem por vez, e a B pode terminar primeiro.
- **Novas tentativas.** Uma mensagem que falha espera no seu consumidor pela próxima tentativa. Enquanto isso, a outra
  cópia pega as mensagens de trás.
- **Reentrega.** Uma mensagem cujo consumidor caiu volta depois que outras mais novas já foram tratadas. Uma mensagem
  em dead letter pode ser reenviada horas depois.

Além disso, cada tipo de mensagem tem a sua própria fila, então duas mensagens sobre um pedido viajam separadas. O
NCafe não tenta restaurar a ordem. Todo handler chega ao resultado certo em qualquer ordem de chegada, como
[Duplicatas e idempotência](/pt-BR/concepts/idempotency#out-of-order-too) mostra.

Sistemas que precisam da ordem a mantêm por chave, como por id do pedido, com uma destas opções:

- **Particionar por chave.** Enviar todas as mensagens de uma chave para a mesma fila e dar a cada fila um único
  consumidor. A [consistent hash exchange](https://github.com/rabbitmq/rabbitmq-server/tree/main/deps/rabbitmq_consistent_hash_exchange)
  do RabbitMQ, um plugin que vem com o RabbitMQ mas precisa ser ativado, escolhe a fila por um hash da routing key ou
  de um header. No [Kafka](https://kafka.apache.org/documentation/), mensagens com a mesma chave vão para a mesma
  partição, e cada partição é lida em ordem por um consumidor do grupo.
- **Single active consumer.** Uma fila declarada com `x-single-active-consumer` igual a `true` entrega para um
  consumidor por vez, e outro assume se ele sair. A ordem se mantém, mas essa fila perde o trabalho em paralelo. Veja
  [Consumers](https://www.rabbitmq.com/docs/consumers#single-active-consumer).
- **Streams.** Um [stream do RabbitMQ](https://www.rabbitmq.com/docs/streams) é um log que os consumidores leem por
  posição, sem remover as mensagens. Super streams o dividem em partições, cada uma lida em ordem por um consumidor
  ativo. [Filas e logs](/pt-BR/beyond/log-brokers) compara os dois modelos.

Cada escolha tem um custo. Uma mensagem que continua falhando bloqueia todas as mensagens de trás com a mesma chave,
assim como um evento que falha trava uma [projeção](/pt-BR/concepts/projections#when-a-projection-fails). E a ordem só
vale dentro de uma chave, nunca entre chaves.

## Publicando mensagens {#publishing-messages}

Só o [relay do outbox](/pt-BR/concepts/outbox) em cada worker publica, pelo `RabbitMqPublisher`. Cada publicação segue
os mesmos passos:

1. Abre um novo canal com **publisher confirms** ligado. Um confirm é o broker dizendo "recebi esta mensagem".
2. Declara a exchange, para que ela exista mesmo que nenhum consumidor tenha iniciado ainda.
3. Publica com `mandatory` ligado, para que o broker devolva uma mensagem que nenhuma fila está ligada para receber.
4. Espera o confirm. A publicação inteira, da abertura do canal até o confirm, precisa terminar em 10 segundos.

Cada mensagem é marcada como **persistente**, então o RabbitMQ a grava em disco. Ela também leva dois ids:

- `MessageId` é o id do evento armazenado de onde a mensagem veio. Todas as cópias de uma mensagem têm o mesmo id.
- `CorrelationId` é o id do pedido ou do produto, para você encontrar todas as mensagens sobre um pedido.

Se o broker devolver a mensagem, recusá-la ou não confirmar a tempo, a publicação lança uma exceção. O relay então
mantém o evento e tenta de novo mais tarde. Uma mensagem nunca é descartada em silêncio.

O canal é fechado depois de cada publicação, então um canal que falhou nunca é usado de novo.
([código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqPublisher.cs))

## Parando de forma limpa {#stopping-cleanly}

Quando uma API desliga, o consumidor para em três passos:

1. Cancela cada consumidor no broker, para que nenhuma mensagem nova chegue.
2. Espera as mensagens que já estão em um handler terminarem e serem confirmadas.
3. Fecha os canais.

Uma mensagem que está esperando entre duas tentativas não ganha a próxima tentativa. O consumidor a deixa sem
confirmação, e o broker a entrega de novo para outra cópia ou depois do restart. Se o desligamento demorar mais do que o
host permite, o consumidor aborta os canais, e o broker entrega de novo todas as mensagens sem confirmação.

<div class="deeper">

**Para ir mais fundo:** [O outbox](/pt-BR/concepts/outbox) explica como um evento armazenado vira uma mensagem, e
[Duplicatas e idempotência](/pt-BR/concepts/idempotency) mostra por que uma mensagem que chega duas vezes não causa
problema.

</div>

## Saiba mais {#learn-more}

- RabbitMQ, [tutoriais](https://www.rabbitmq.com/tutorials)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
- Enterprise Integration Patterns, [Competing Consumers](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CompetingConsumers.html)
