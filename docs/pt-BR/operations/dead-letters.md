# Mensagens em dead letter

::: tip Em resumo
Quando um serviço não consegue tratar uma mensagem do RabbitMQ, ele não joga a mensagem fora. Ele a move para uma fila
de dead letters, onde você pode olhá-la e devolvê-la mais tarde. Esta página explica quais falhas vão parar lá, como
encontrar e ler uma mensagem em dead letter, como devolvê-la e o que cada uma significa para o café.
:::

## O que é uma fila de dead letters {#what-a-dead-letter-queue-is}

Imagine uma comanda que o barista não consegue ler. Jogá-la no lixo perde o pedido de um cliente. Deixá-la no topo da
pilha trava todas as comandas que vêm atrás. Então o barista prende a comanda num quadro separado, prepara as outras
bebidas, e o gerente resolve depois. Esse quadro separado é uma fila de dead letters.

No RabbitMQ, uma **fila** é uma fileira de mensagens esperando que um programa as pegue. O programa pega uma, trata e
envia uma **confirmação** (ack) que diz ao RabbitMQ que ele pode apagar a mensagem. Uma
[fila de dead letters](https://en.wikipedia.org/wiki/Dead_letter_queue) (dead-letter queue) é uma segunda fila para onde
o RabbitMQ move uma mensagem da qual o programa desistiu. Nada a lê automaticamente. Ela espera lá até uma pessoa
decidir o que fazer.

Cada fila que o NCafe lê tem sua própria fila de dead letters. [Mensageria com RabbitMQ](/pt-BR/concepts/messaging)
explica filas e confirmações com mais detalhes.

## Quais falhas vão para lá {#which-failures-go-there}

O código que recebe mensagens é o mesmo em todos os serviços:
[RabbitMqConsumerService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqConsumerService.cs).
Ele classifica cada falha em um de dois tipos.

- **Permanente.** Tentar de novo não adianta. O corpo da mensagem não pode ser lido como a mensagem esperada, ou o
  handler lança um dos erros de negócio do NCafe (`DomainException`), uma `ArgumentException` ou uma `JsonException`. O
  consumidor move a mensagem para a fila de dead letters na hora.
- **Transitória.** A falha pode passar, por exemplo um banco de dados que ficou fora do ar por um momento, ou outra
  alteração que chegou primeiro no mesmo pedido. Todo outro erro conta como transitório. O consumidor tenta de novo, até
  esgotar seu **limite de tentativas**, e só então move a mensagem para a fila de dead letters.

```mermaid
flowchart LR
  M[Mensagem chega] --> R{"Corpo legível?"}
  R -- "não" --> DL[(Fila de dead letters)]
  R -- sim --> H[Roda o handler]
  H -- funciona --> A[Confirma]
  H -- erro permanente --> DL
  H -- "erro transitório" --> T{Ainda tem tentativas?}
  T -- "sim, espera" --> H
  T -- "não" --> DL
```

O limite é de quatro tentativas no total. Entre as tentativas, o consumidor espera 200, depois 400, depois 800
milissegundos, então a espera soma 1,4 segundo, mais o tempo que cada tentativa leva. O limite é curto de propósito.
Enquanto uma mensagem está sendo tentada de novo, a próxima mensagem da mesma fila espera atrás dela.

Estes são os casos que você tem mais chance de encontrar no NCafe:

| Dono da fila | Vai para dead letter na hora | Vai para dead letter depois de esgotar as tentativas |
|---|---|---|
| Cashier, mensagens de produto | Um produto com id ou nome vazio, preço zero ou menor, ou versão negativa. Uma mensagem sem `Version`. | O Redis está fora do ar, o Redis não gravou a alteração em disco em até 2 segundos, ou o Redis roda sem seu arquivo append-only. |
| Cashier, mensagens de andamento | Um pedido que o Cashier não conhece, um pedido que nunca foi feito, um número de remake maior que o do pedido, ou uma mensagem sem `Remake`. | O KurrentDB está fora do ar. |
| Barista, mensagens de pedido | Uma mensagem para refazer sem `Remake`, ou um cancelamento sem id ou sem horário. | O KurrentDB está fora do ar, ou o Redis está fora do ar e por isso o envio ao vivo para as telas falha. |

O log diz o motivo. O consumidor registra um destes erros, com o id da mensagem:

- `Dead-lettering message {MessageId} because the body could not be deserialized as {MessageType}.`
- `Dead-lettering message {MessageId} after {Attempt} attempt(s).`

::: details Para ir mais fundo: quando o próprio RabbitMQ manda uma mensagem para dead letter
As filas do NCafe são [quorum queues](https://www.rabbitmq.com/docs/quorum-queues), um tipo de fila do RabbitMQ que
guarda cópias de cada mensagem em segurança no disco. Uma quorum queue conta quantas vezes entregou uma mensagem que
nunca foi confirmada, por exemplo porque o programa caiu enquanto a tratava. No RabbitMQ 4, o limite padrão é de 20
entregas. Depois disso, o próprio RabbitMQ move a mensagem para a fila de dead letters, então uma mensagem que derruba um
programa toda vez não consegue mantê-lo fora do ar para sempre. Isso acontece sem nenhuma linha de log do NCafe.

Dá para distinguir os dois tipos. O RabbitMQ adiciona um cabeçalho `x-death` a toda mensagem em dead letter. O `reason`
dele é `rejected` quando foi o NCafe que desistiu da mensagem, e `delivery_limit` quando foi o RabbitMQ.
:::

::: details Para ir mais fundo: como as filas são configuradas
Cada API declara suas filas quando inicia, antes de responder ao seu health check. A fila principal recebe estes
argumentos:

- `x-queue-type: quorum`
- `x-dead-letter-exchange` com a string vazia, a exchange padrão do RabbitMQ, que entrega direto na fila com o nome
  indicado pela routing key
- `x-dead-letter-routing-key` com o nome da fila de dead letters
- `x-dead-letter-strategy: at-least-once`, para que o RabbitMQ não perca a mensagem no caminho até a fila de dead
  letters
- `x-overflow: reject-publish`, porque com qualquer outra configuração o RabbitMQ volta em silêncio para dead-lettering
  at-most-once (no máximo uma vez)

O RabbitMQ não deixa um programa mudar os argumentos de uma fila que já existe. Se eles forem diferentes, a API para na
inicialização com um erro `PRECONDITION_FAILED`. Para mudá-los, use um novo nome de fila ou apague a fila antiga antes.
[RabbitMQ: dead letter exchanges](https://www.rabbitmq.com/docs/dlx) tem os detalhes.
:::

## Nomes das filas {#queue-names}

Todo nome de fila segue um padrão:

```text
{QueuePrefix}.{exchange}.{routing key}
```

- `QueuePrefix` é a configuração `RabbitMq:QueuePrefix` da API que recebe: `cashier-service` ou `barista-service`.
- `exchange` é a exchange do serviço que envia: `admin`, `cashier` ou `barista`.
- `routing key` é o nome do tipo da mensagem em snake_case, por exemplo `order_placed_message` para
  `OrderPlacedMessage`.

A fila de dead letters tem o mesmo nome com `.dead-letter` no final. O NCafe tem oito filas, então tem oito filas de
dead letters:

| Fila | Lida por |
|---|---|
| `cashier-service.admin.product_created_message` | API do Cashier |
| `cashier-service.admin.product_changed_message` | API do Cashier |
| `cashier-service.admin.product_deleted_message` | API do Cashier |
| `cashier-service.barista.order_preparation_started_message` | API do Cashier |
| `cashier-service.barista.order_prepared_message` | API do Cashier |
| `barista-service.cashier.order_placed_message` | As duas cópias do Barista |
| `barista-service.cashier.order_canceled_message` | As duas cópias do Barista |
| `barista-service.cashier.order_remake_requested_message` | As duas cópias do Barista |

## Olhe dentro de uma fila de dead letters {#look-inside-a-dead-letter-queue}

O RabbitMQ tem uma página web para isso, a [management UI](https://www.rabbitmq.com/docs/management) (interface de
gerenciamento).

1. Abra a management UI.
   - Com Docker Compose, abra http://localhost:15672. O login é `myuser` com a senha `mypassword`, definidos em
     `infrastructure-compose.yaml`.
   - No [Aspire](/pt-BR/run/aspire), abra o endpoint de gerenciamento do RabbitMQ pelo painel. O Aspire gera o login.
     O usuário e a senha estão no endereço em `ConnectionStrings__rabbitmq`, que o painel lista junto com as variáveis
     de ambiente de `cashier-api`.
2. Vá em **Queues and Streams** e digite `dead-letter` no filtro. A coluna **Ready** mostra quantas mensagens cada fila
   de dead letters tem.
3. Abra uma fila que tenha mensagens. Em **Get messages**, defina **Ack Mode** como **Nack message requeue true** e
   clique em **Get Message(s)**. Nesse modo, o RabbitMQ mostra a mensagem e a deixa na fila.

Cada mensagem mostra seu corpo como JSON e estas propriedades:

- `message_id` é o id do evento armazenado no KurrentDB, o event store, de onde a mensagem veio.
- `correlation_id` é o id do pedido ou do produto.
- `x-death` diz quando e por que a mensagem foi para dead letter.

Procure o `message_id` nos logs para encontrar o erro. No Aspire, os logs estruturados no painel trazem `MessageId` em
cada linha que o consumidor escreveu para aquela mensagem.

## O que uma mensagem em dead letter significa para o café {#what-a-dead-lettered-message-means-for-the-cafe}

Uma mensagem numa fila de dead letters é uma notícia que um serviço nunca recebeu. Até você devolvê-la, os dois
serviços discordam.

| Mensagem | Até ser devolvida |
|---|---|
| `ProductCreatedMessage` | O produto não aparece no cardápio do Cashier, então ninguém consegue pedi-lo. |
| `ProductChangedMessage` | O cardápio do Cashier mostra o nome, a descrição ou o preço antigo do produto. |
| `ProductDeletedMessage` | O produto ainda pode ser pedido no balcão. |
| `OrderPlacedMessage` | O pedido nunca chega à página Barista, a menos que o Barista já o tivesse armazenado antes da falha. O cliente fica esperando. |
| `OrderCanceledMessage` | A comanda fica na página Barista, então um barista pode preparar uma bebida que ninguém quer. O Cashier já cancelou o pedido e pediu o reembolso, se ele estava pago. |
| `OrderRemakeRequestedMessage` | O pedido para refazer nunca chega à página Barista. O Cashier mostra o pedido como Placed com um selo **Remake**, e ele nunca volta para a página Pickup. |
| `OrderPreparationStartedMessage` | O Cashier mostra o pedido como Placed em vez de Preparing. Nada mais é afetado. |
| `OrderPreparedMessage` | O Cashier nunca marca o pedido como Completed, então ele nunca aparece na página Pickup e não pode ser entregue. |

Uma mensagem de produto que falhou na verificação de durabilidade pode já estar visível no cardápio, porque o Redis
aplicou a gravação antes de a verificação falhar. Devolvê-la ainda é o certo. O Cashier guarda a revisão mais alta de
cada produto, então uma mensagem antiga ou repetida não muda nada.

## Devolva as mensagens {#move-messages-back}

Primeiro corrija a causa. Uma mensagem que falhou por ser inválida, como um número de remake que o Cashier nunca
emitiu, falha de novo no momento em que volta. Uma mensagem que falhou porque o Redis ou o KurrentDB estava fora do ar
pode voltar assim que o armazenamento estiver de pé.

A ordem em que você devolve não importa, porque todo handler do NCafe aceita mensagens em qualquer ordem e mais de uma
vez. O cardápio guarda a revisão mais alta de cada produto. O Cashier nunca faz um pedido andar para trás. O Barista
trata um cancelamento que chega antes do pedido.

### Com o plugin shovel {#with-the-shovel-plugin}

Um **shovel** é um plugin do RabbitMQ que move mensagens de uma fila para outra. Habilite-o uma vez e depois crie um
shovel por fila de dead letters. Estes comandos devolvem as três filas de produto do Cashier com Docker Compose. Rode-os
na pasta raiz do repositório, no Bash.

```sh
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-created '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_created_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_created_message","src-delete-after":"queue-length"}'
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-changed '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_changed_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_changed_message","src-delete-after":"queue-length"}'
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-product-deleted '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"cashier-service.admin.product_deleted_message.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"cashier-service.admin.product_deleted_message","src-delete-after":"queue-length"}'
```

Para qualquer outra fila, use o mesmo comando com o nome da fila da tabela acima no lugar de `<queue>`. Dê um nome a
cada shovel, como `move-order-placed`:

```sh
docker compose -f infrastructure-compose.yaml exec rabbitmq rabbitmqctl set_parameter shovel move-order-placed '{"src-protocol":"amqp091","src-uri":"amqp://","src-queue":"<queue>.dead-letter","dest-protocol":"amqp091","dest-uri":"amqp://","dest-queue":"<queue>","src-delete-after":"queue-length"}'
```

No Aspire, o RabbitMQ roda num contêiner que o Aspire nomeia. Descubra o nome dele e troque
`docker compose -f infrastructure-compose.yaml exec rabbitmq` por `docker exec <container>` nos comandos acima:

```sh
docker ps --filter name=rabbitmq
```

Cada shovel conta as mensagens na fila de dead letters quando começa, move essa quantidade e depois se apaga. Por isso
você pode rodar o mesmo comando de novo mais tarde. As mensagens movidas mantêm suas propriedades, incluindo o
`message_id`.

### Com a management UI {#with-the-management-ui}

Depois que `rabbitmq_shovel_management` estiver habilitado, a página de cada fila na management UI tem uma seção
**Move messages**. Abra a fila de dead letters, digite o nome da fila principal como destino e clique em
**Move messages**. Isso faz o mesmo que os comandos acima.

<div class="deeper">

**Para ir mais fundo:** [O que acontece quando uma parte falha](/pt-BR/operations/failures) mostra quais quedas enchem
quais filas de dead letters. [Eventos estacionados](/pt-BR/operations/parked-events) cobre o outro lugar onde o NCafe
deixa coisas de lado, do lado de quem envia. [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que
devolver uma mensagem duas vezes não faz mal.

</div>

## Saiba mais {#learn-more}

- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
- RabbitMQ, [Quorum queues: poison message handling](https://www.rabbitmq.com/docs/quorum-queues#poison-message-handling)
- RabbitMQ, [Dynamic shovels](https://www.rabbitmq.com/docs/shovel-dynamic)
- Enterprise Integration Patterns, [Dead Letter Channel](https://www.enterpriseintegrationpatterns.com/patterns/messaging/DeadLetterChannel.html)
