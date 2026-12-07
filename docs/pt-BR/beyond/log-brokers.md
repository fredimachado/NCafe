# Filas e logs

::: tip Em resumo
As filas do RabbitMQ esquecem uma mensagem assim que um consumidor a trata. Brokers de log como o Kafka guardam cada
mensagem por um tempo definido, e cada leitor guarda a própria posição, então um leitor novo pode começar do início.
Esta página compara os dois, mostra o que o replay mudaria no NCafe e quanto ele custa, e explica change data capture,
outro jeito de construir um relay de outbox.
:::

## O trilho de comandas e o caderno de pedidos {#the-ticket-rail-and-the-order-book}

Um café tem dois jeitos de passar os pedidos adiante. O primeiro é o trilho de comandas. O caixa prende uma comanda, um
barista a pega, faz a bebida e joga a comanda fora. Depois que ela está no lixo, ninguém consegue ler de novo.

O segundo é o caderno de pedidos. O caixa escreve cada pedido na próxima linha e nunca arranca uma página. Cada leitor
guarda o próprio marcador: o do barista está na linha 41, o do contador na linha 12. Um funcionário novo pode começar
da primeira página. Uma [fila de mensagens](https://en.wikipedia.org/wiki/Message_queue) funciona como o trilho, e um
log como o caderno.

## Filas: a mensagem some depois de tratada {#queues-gone-once-handled}

O NCafe usa filas do RabbitMQ, que [Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica. Quando um consumidor
confirma (acknowledge) uma mensagem, o RabbitMQ a apaga, então uma fila só guarda o trabalho que ainda falta. Por isso
as filas são boas para distribuir trabalho:

- O RabbitMQ entrega cada mensagem a um entre vários consumidores, e é assim que as duas cópias do Barista dividem os
  pedidos.
- Uma mensagem que falhou pode ganhar nova tentativa ou ir para uma
  [fila de dead letters](/pt-BR/operations/dead-letters) sozinha, enquanto as mensagens atrás dela continuam andando.
- Exchanges e bindings levam cada mensagem às filas que pediram por ela.

O que uma fila não consegue é lembrar. Um serviço que começa a consumir hoje só vê as mensagens enviadas de hoje em
diante.

## Logs: as mensagens ficam, os leitores guardam a posição {#logs-messages-stay-readers-keep-a-place}

Um broker de log anexa cada mensagem ao fim de um log e a deixa ali. O
[Apache Kafka](https://kafka.apache.org/intro) é o mais conhecido. O RabbitMQ também tem um, chamado
[RabbitMQ Streams](https://www.rabbitmq.com/docs/streams).

Ler não remove nada. Cada leitor guarda um **offset**, a sua posição no log, como um marcador. No Kafka, um grupo de
leitores com nome é um **consumer group**, e o Kafka guarda os offsets de cada grupo. Um grupo novo pode escolher
começar pela mensagem mais antiga que ainda existe e ler toda a história. Voltar a um offset anterior para ler as
mensagens de novo se chama **replay**.

| | Fila (filas do RabbitMQ) | Log (Kafka, RabbitMQ Streams) |
|---|---|---|
| Depois que a mensagem é tratada | Apagada | Guardada até a retenção removê-la |
| Onde o leitor está | O broker acompanha a confirmação de cada mensagem | O offset do leitor |
| Um leitor novo | Só vê mensagens novas | Pode começar pela mensagem mais antiga guardada |
| Uma mensagem que falhou | Ganha nova tentativa ou vai para dead letter sozinha | Segura o leitor até ser pulada ou tratada |

### Partições e ordem {#partitions-and-ordering}

Um tópico do Kafka, o nome que ele dá a um log, é dividido em **partições**, e o Kafka só mantém a ordem dentro de
uma partição. Quem envia dá a cada mensagem uma **chave**, e mensagens com a mesma chave vão para a mesma partição. Use
o id do pedido como chave e todas as mensagens de um pedido chegam em ordem, enquanto dois pedidos diferentes podem se
intercalar.

As partições também são o jeito de um log escalar. Dentro de um consumer group, cada partição tem um leitor de cada
vez, então o número de partições limita quantos consumidores dividem o trabalho. A versão do RabbitMQ
disso é o [super stream](https://www.rabbitmq.com/docs/streams), um stream lógico dividido em partições.

## O que o replay mudaria no NCafe {#what-replay-would-change-in-ncafe}

O NCafe já tem um caso em que o replay ajudaria. O Cashier guarda a própria cópia do cardápio, montada a partir das
mensagens de produto do Admin. Se essa cópia se perder, nada reenvia os produtos sozinho, porque as mensagens já
saíram das filas. [Recuperar o cardápio do Cashier](/pt-BR/operations/reset#recover-cashier-s-menu) mostra a solução:
dar ao relay do Admin um novo grupo de assinatura, para ele ler `$ce-product` desde o início e publicar de novo cada
evento de produto.

Com um broker de log, o Cashier resolveria isso sozinho. Ele voltaria o seu offset no tópico de produtos para o início
e leria todas as mensagens de novo. O mesmo vale para um serviço novo. Um serviço de fidelidade criado no ano que vem
poderia montar o seu estado a partir de todos os pedidos já feitos, em vez de precisar que alguém lhe mande uma cópia
avulsa dos dados antigos, um **backfill**.

Mas repare no que essa solução usa. Os
[streams de categoria](/pt-BR/concepts/event-sourcing#category-streams-every-order-in-one-list) do KurrentDB já são um
log. O relay lê `$ce-order` por uma assinatura persistente, em que o servidor guarda a posição do grupo, como um
consumer group do Kafka. A projeção lê o mesmo stream com o próprio checkpoint no Redis, como um leitor que guarda o
próprio offset.

A diferença é quem pode ler esse log. Os streams de categoria guardam os eventos privados de um serviço, e a
[regra de integração](/pt-BR/concepts/microservices#the-integration-rule) mantém os outros serviços longe deles. Um
broker de log daria a eles um log público de mensagens de integração para fazer replay.

## Retenção e compactação {#retention-and-compaction}

A **retenção** decide quando as mensagens antigas saem. O Kafka guarda as mensagens por sete dias por padrão, e um
tópico pode guardá-las por idade, por tamanho ou para sempre. O RabbitMQ Streams guarda tudo por padrão, e o log cresce
até o disco acabar, então você define uma idade ou um tamanho máximo.

A **compactação** é o outro jeito do Kafka de manter um log pequeno. Um tópico compactado guarda pelo menos a última
mensagem de cada chave e descarta as mais antigas. Com o id do produto como chave, um tópico compactado guarda a versão
mais recente de cada produto. Uma mensagem com chave e valor vazio é um **tombstone** (lápide), que quer dizer "esta
chave foi apagada". O Kafka remove as mensagens antigas da chave e, depois de um tempo, o próprio tombstone.

A retenção decide até onde um leitor novo consegue voltar. Sete dias de pedidos não são uma história, mas um tópico de
produtos compactado é um cardápio completo.

::: details Para ir mais fundo: as configurações por trás da retenção e do replay
No Kafka, estas são configurações do tópico:

- `retention.ms` guarda as mensagens por 604800000 ms, sete dias, por padrão. `-1` as guarda para sempre.
- `cleanup.policy` é `delete` por padrão. `compact` liga a compactação, e `compact,delete` faz as duas coisas.
- `delete.retention.ms` guarda os tombstones de um tópico compactado por 24 horas por padrão, para que um leitor lento
  ainda veja o apagamento.

Um stream do RabbitMQ recebe `x-max-age`, como `7D`, e `x-max-length-bytes` como argumentos da fila ou numa policy. Um
leitor escolhe onde começar com `x-stream-offset`: `first`, `last`, `next`, um número de offset ou um horário.
:::

## Quanto custa um log {#what-a-log-costs}

- **Operar.** O Kafka é um cluster de brokers, e as partições precisam ser planejadas, porque acrescentar partições
  depois manda algumas chaves para outras partições, o que pode quebrar a ordem delas. O RabbitMQ Streams roda dentro
  de um broker que o NCafe já tem, o que é um passo menor.
- **Cuidar dos offsets.** Um leitor só deve salvar o offset depois de tratar a mensagem, senão uma queda perde
  trabalho. A entrega continua sendo pelo menos uma vez, então os handlers continuam precisando ser
  [idempotentes](/pt-BR/concepts/idempotency).
- **Sem roteamento por mensagem.** Um leitor recebe todas as mensagens das suas partições e pula as que não quer.
- **Sem dead letter embutido.** Uma mensagem que sempre falha trava a sua partição, porque o offset não consegue passar
  dela. Os times criam os próprios tópicos de retry e de dead letter, ou um framework faz isso por eles. O RabbitMQ
  Streams também não aceita exchanges de dead letters.

O Kafka 4.2 deixou os **share groups** prontos para produção. Eles entregam registros um a um, com uma confirmação para
cada, mais parecido com uma fila, mas abrem mão da ordem dentro da partição.

## Change data capture: outro relay {#change-data-capture-another-relay}

[Change data capture](https://en.wikipedia.org/wiki/Change_data_capture) (CDC, captura de mudanças) lê cada mudança que
um banco de dados faz e a transforma numa mensagem. A maioria dos bancos mantém um
[write-ahead log](https://en.wikipedia.org/wiki/Write-ahead_logging), um registro de cada mudança escrito antes da
própria mudança, para se recuperar depois de uma queda.
O [Debezium](https://debezium.io/documentation/reference/stable/architecture.html) é uma ferramenta de CDC que lê esse
log, como o binlog do MySQL ou o stream de replicação lógica do PostgreSQL, e publica cada mudança, normalmente no
Kafka.

Isso faz do CDC um [relay de outbox](/pt-BR/concepts/outbox) pronto. O serviço escreve a sua mudança e uma linha de
outbox numa só transação. O Debezium vê a linha nova no log e a publica, e o seu
[outbox event router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html)
transforma cada linha numa mensagem no tópico certo. O relay nunca perde uma linha, porque lê o mesmo log que o banco
usa para se recuperar.

O NCafe não precisa disso. O [event store dele é o outbox](/pt-BR/concepts/outbox#the-event-store-is-the-outbox): o
relay assina os próprios eventos, e o KurrentDB já empurra cada evento novo para ele. Não há tabela para vigiar nem um
segundo log para ler.

## Onde o NCafe está {#where-ncafe-stands}

O NCafe usa quorum queues do RabbitMQ para todas as mensagens, e o KurrentDB como o log dos eventos de cada serviço.
Ele não tem broker de log. O replay acontece do lado de quem envia, lendo o event store de novo com um novo grupo de
assinatura.

Isso serve para um sistema pequeno. Se o NCafe ganhasse mais serviços que precisassem da história, o primeiro passo
seriam as mensagens de produto. Publicá-las num stream do RabbitMQ sem limite de tempo deixaria o Cashier, e
qualquer serviço novo, remontar o cardápio lendo desde o início. Os pedidos viriam depois, só quando um serviço
precisasse da história inteira deles.

<div class="deeper">

**Para ir mais fundo:** [O outbox](/pt-BR/concepts/outbox) explica o relay que o CDC substituiria, e
[Projeções e modelos de leitura](/pt-BR/concepts/projections) mostra um leitor que guarda a própria posição num log.

</div>

## Saiba mais {#learn-more}

- Apache Kafka, [Introduction](https://kafka.apache.org/intro)
- RabbitMQ, [Streams and super streams](https://www.rabbitmq.com/docs/streams)
- Confluent, [Kafka design: log compaction](https://docs.confluent.io/kafka/design/log_compaction.html)
- Debezium, [Outbox event router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html)
- Confluent, [It's okay to store data in Apache Kafka](https://www.confluent.io/blog/okay-store-data-apache-kafka/)
