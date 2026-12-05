# O outbox

::: tip Em resumo
Quando o Cashier registra um pedido, duas coisas precisam acontecer. O Cashier guarda o pedido, e o Barista fica sabendo
dele. Fazer as duas coisas na mesma requisição pode deixar uma feita e a outra não. O NCafe evita isso com um outbox. Um
comando só armazena eventos, e um relay em cada worker publica as mensagens depois. Esta página mostra o problema, o
padrão e como o relay do NCafe publica, tenta de novo e desiste.
:::

## Duas escritas, uma queda {#two-writes-one-crash}

Imagine que o handler de registrar pedido do Cashier fizesse os dois trabalhos sozinho:

1. Anexar `OrderPlaced` ao [stream](/pt-BR/concepts/event-sourcing) do pedido, a sua lista de eventos, no KurrentDB, o
   banco de dados que guarda todos os eventos.
2. Publicar `OrderPlacedMessage` no [RabbitMQ](/pt-BR/concepts/messaging), o message broker que leva as mensagens entre
   os serviços.

Agora pense numa manhã movimentada. O caixa registra o pedido de latte do Sam, e o KurrentDB guarda `OrderPlaced`. Bem
nessa hora a API do Cashier reinicia, antes de o passo 2 rodar. A tela do caixa mostra o pedido como registrado, o Sam
paga e espera no balcão. O Barista nunca recebeu a mensagem, então ninguém faz a bebida.

Inverta os passos e dá errado para o outro lado. O Barista recebe a mensagem e começa o latte, mas aí a escrita falha
porque alguém mudou o pedido um instante antes. O Barista faz uma bebida para um pedido que nunca foi registrado.

Esse é o **problema da escrita dupla** (dual-write problem). Uma ação escreve em dois sistemas, e nada faz as duas
escritas darem certo ou falharem juntas. Uma queda, um timeout ou uma falha rápida de rede entre elas deixa os dois
sistemas discordando.

## O transactional outbox {#the-transactional-outbox}

O padrão [transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html) tira a segunda
escrita da requisição:

1. A requisição escreve só no seu próprio banco de dados. Ela guarda ali também a mensagem de saída, em um "outbox"
   (caixa de saída), na mesma [transação](https://en.wikipedia.org/wiki/Database_transaction) da mudança. Uma
   transação é um grupo de escritas que o banco de dados mantém por inteiro ou não mantém nada.
2. Um processo separado, o **relay**, lê o outbox e publica cada mensagem. Ele só marca uma mensagem como enviada
   depois que o broker a confirma.

Agora há uma escrita por requisição, então ela acontece ou não acontece. Se o relay cair, ele recomeça da primeira
mensagem que ainda não marcou, então toda mudança armazenada é publicada.

## O event store é o outbox {#the-event-store-is-the-outbox}

O NCafe não precisa de uma tabela de outbox. Os eventos armazenados já são a lista de tudo o que aconteceu, em ordem.
Então o relay lê os próprios eventos, e cada serviço decide quais deles os outros serviços devem ficar sabendo.

```mermaid
flowchart LR
  H["Handler de comando"] -- "anexa OrderPlaced" --> K[("KurrentDB<br/>$ce-order")]
  K -- "assinatura persistente" --> R["Relay do outbox<br/>no worker do Cashier"]
  R -- "OrderPlacedMessage" --> MQ{{"RabbitMQ<br/>exchange cashier"}}
```

Um handler de comando nunca toca no RabbitMQ. Ele anexa eventos e retorna. O relay roda no
[worker](/pt-BR/services/workers) de cada serviço, o programa em segundo plano que roda ao lado da API. Ele fica ao
lado da [projeção](/pt-BR/concepts/projections) e lê o mesmo **category stream** (stream de categoria). O KurrentDB
monta um category stream sozinho. Por exemplo, `$ce-order` aponta para cada evento de cada stream `order-...`, então
um único leitor vê todos os pedidos do Cashier na ordem em que foram armazenados.

### Quais eventos viram mensagens {#which-events-become-messages}

A maioria dos eventos é privada do seu serviço. Os poucos de que outros serviços precisam se chamam **eventos de
integração** (integration events). Cada projeto Domain tem um **outbox mapper** que olha um evento e responde com um de
três resultados:

| Resultado | Significado | O relay então |
|---|---|---|
| `Publish(message)` | Outros serviços precisam dele | Publica a mensagem e depois confirma o evento |
| `Skip(reason)` | Um evento de integração que não deve ser publicado | Registra o motivo no log e confirma o evento |
| `Ignore` | Não é um evento de integração | Confirma o evento |

Este é o mapper do Cashier:

```csharp
public OutboxMapping Map(Event @event) => @event switch
{
    // Order.PlaceOrder rejects an empty order, so null Items can only mean a legacy event.
    OrderPlaced { Items: null } => new OutboxMapping.Skip(
        "OrderPlaced was stored before it carried its items; skipped."),
    OrderPlaced placed => new OutboxMapping.Publish(new OrderPlacedMessage(
        placed.Id,
        placed.Items.Select(i => new OrderItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray(),
        placed.Customer.Name)),
    OrderCanceled canceled => new OutboxMapping.Publish(new OrderCanceledMessage(canceled.Id, canceled.CanceledAt)),
    OrderRemakeRequested remake => new OutboxMapping.Publish(
        new OrderRemakeRequestedMessage(remake.Id, remake.Remake, remake.RequestedAt)),
    _ => new OutboxMapping.Ignore(),
};
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/CashierOutboxMapper.cs)

O mapper não faz entrada nem saída. Se ele lançar uma exceção, o evento nunca vai poder ser mapeado, e o relay o
estaciona. O mapper do Admin publica os três eventos de produto. O do Barista publica `OrderPreparationStarted` e
`OrderPrepared`.

Outra forma de construir um relay é o change data capture, que lê o próprio log de mudanças de um banco de dados.
[Filas e logs](/pt-BR/beyond/log-brokers) explica como funciona e por que o NCafe não precisa dele.

## Como o relay lê os eventos {#how-the-relay-reads-events}

O relay lê por uma **assinatura persistente** (persistent subscription) do KurrentDB. O servidor guarda a posição da
assinatura, em um **grupo** com nome, e espera o relay responder cada evento:

- **Ack** quer dizer pronto. O servidor segue em frente.
- **Nack com retry** quer dizer tente de novo. O servidor entrega o evento de novo e conta a entrega.
- **Nack com park** quer dizer desista por enquanto. O servidor move o evento para a lista de eventos estacionados
  (parked) do grupo e continua com o próximo.

Isso é diferente da projeção, que guarda a própria posição no Redis, onde ficam os modelos de leitura. O grupo de cada
worker lê o category stream do seu serviço:

| Worker | Stream | Grupo |
|---|---|---|
| Admin | `$ce-product` | `admin-outbox-relay` |
| Cashier | `$ce-order` | `cashier-outbox-relay` |
| Barista | `$ce-baristaOrder` | `barista-outbox-relay` |

As configurações são `EventStore:OutboxRelay:Stream` e `EventStore:OutboxRelay:GroupName`. Um grupo novo começa no
primeiro evento do stream, então um grupo recém-criado publica de novo todos os eventos armazenados.

## Publicar, depois confirmar {#publish-then-acknowledge}

Para cada evento, o relay publica primeiro e só confirma o evento depois que o RabbitMQ confirma a mensagem:

```mermaid
sequenceDiagram
  participant K as KurrentDB
  participant R as Relay do outbox
  participant MQ as RabbitMQ
  K->>R: OrderPlaced, entrega 0
  R->>R: mapper diz Publish
  R->>MQ: OrderPlacedMessage
  MQ-->>R: confirmado
  R->>K: ack
```

Se o relay cair depois do confirm e antes do ack, o KurrentDB entrega o evento de novo e o relay publica a mensagem uma
segunda vez. Então uma mensagem pode ser publicada duas vezes, mas um evento armazenado nunca fica sem publicar. Isso é
entrega pelo menos uma vez (at-least-once). Toda cópia leva o id do evento como `MessageId`, e todo consumidor é feito
para lidar com a mesma mensagem duas vezes. Veja [Duplicatas e idempotência](/pt-BR/concepts/idempotency).

### Quando a publicação falha {#when-publishing-fails}

Se o RabbitMQ estiver fora do ar, não tiver fila para a mensagem, recusá-la ou não confirmar em 10 segundos, o relay
espera e depois faz nack do evento com retry. A espera começa em 1 segundo e dobra a cada entrega do mesmo evento, até
30 segundos.

Quando um evento já teve tantas novas tentativas quanto o grupo permite, 60 por padrão, a próxima falha o estaciona. O
relay registra um Error como "Parking OrderPlaced ... after 61 failed publish attempts." e os próximos eventos voltam a
fluir. Um evento estacionado continua estacionado até alguém reenviá-lo. [Eventos estacionados](/pt-BR/operations/parked-events)
mostra como.

O relay também estaciona eventos que nunca vai conseguir publicar. São eles: um evento que ele não consegue ler de
volta, um evento em que o mapper lança exceção e um link cujo stream de destino foi apagado. Ele confirma, sem publicar,
os eventos de sistema do próprio KurrentDB, cujo tipo começa com `$`.

::: details Para ir mais fundo: o orçamento de tempo e o buffer de um evento por vez
O KurrentDB dá ao relay um tempo fixo para responder cada evento, o message timeout do grupo. Se o relay demorar mais,
o KurrentDB supõe que ele morreu e entrega o evento de novo, talvez para outro relay, enquanto o primeiro ainda está com
ele. Então o pior caso do relay precisa caber dentro desse timeout:

| Parte | Tempo |
|---|---|
| Uma tentativa de publicação, incluindo a limpeza do canal | 10 s |
| A maior espera antes do nack, `MaxRetryDelay` | no máximo 30 s |
| Uma margem para o nack e os acks | 20 s |
| Message timeout definido no grupo | 60 s |

O relay assina com um buffer de tamanho 1, então segura um evento por vez. Um evento lento nunca faz outros eventos
esperarem no buffer até estourar o tempo.

A espera vem antes do nack de propósito. O KurrentDB entrega de novo um evento com retry em milissegundos, então uma
espera depois do nack chegaria tarde demais. Se o worker parar durante a espera, o relay deixa o evento sem resposta, e
o próximo assinante o recebe.

As configurações e os seus limites, todos verificados na inicialização:

- `EventStore:OutboxRelay:InitialRetryDelay`, padrão 1 segundo, acima de zero e no máximo `MaxRetryDelay`.
- `EventStore:OutboxRelay:MaxRetryDelay`, padrão 30 segundos, no máximo 30 segundos.
- `EventStore:OutboxRelay:MaxRetryCount`, padrão 60, de 1 a 100.

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/OutboxRelaySettings.cs)
:::

::: details Para ir mais fundo: as configurações do grupo são verificadas a cada assinatura
O KurrentDB guarda as configurações de um grupo quando o grupo é criado, e o relay nunca muda um grupo existente. Antes
de cada assinatura, o relay cria o grupo se ele não existe, com estas configurações: resolver links, começar do primeiro
evento, message timeout de 60 segundos, o `MaxRetryCount` configurado e a estratégia `DispatchToSingle`. Se o grupo já
existe, o relay o deixa como está.

Depois ele lê de volta as configurações armazenadas e as verifica:

- Se o KurrentDB não devolver configurações, o relay registra um Error e não consome.
- Se resolver links estiver desligado, ele registra um Error e não consome. Sem isso, o relay receberia os eventos de
  link crus em vez dos eventos para onde eles apontam.
- Se o message timeout for menor que 10 s mais `MaxRetryDelay` mais 20 s, ele registra um Error e não consome.
- Se o `MaxRetryCount` armazenado for diferente da configuração, ele registra um Warning e usa o valor armazenado,
  porque é esse que o KurrentDB aplica.

Depois de um Error, o relay pergunta de novo após o backoff de sempre, então começa a consumir assim que alguém
corrigir o grupo. O log pede para você atualizar o grupo existente no lugar em vez de apagá-lo.
[Eventos estacionados](/pt-BR/operations/parked-events#update-the-group-in-place) mostra como.
([código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs))
:::

## Um trace da requisição até o Barista {#one-trace-from-request-to-barista}

O [tracing distribuído](https://opentelemetry.io/docs/concepts/signals/traces/) acompanha uma unidade de trabalho entre
serviços, como uma árvore de passos cronometrados chamados spans. O outbox poderia quebrar essa árvore, porque a
publicação acontece depois, em outro processo.

O NCafe mantém a árvore inteira. Quando a API anexa um evento, o cliente .NET do KurrentDB grava o `$traceId` e o
`$spanId` do trace atual nos metadados do evento. O relay os lê de volta e começa o seu span "OrderPlaced relay" como
filho desse trace. Assim o trace vai da requisição HTTP que registrou o pedido, passa pelo relay e segue até o Barista.
[Observabilidade](/pt-BR/concepts/observability) mostra como isso aparece.

::: details Para ir mais fundo: o que o relay acrescenta a cada mensagem
O relay monta dois ids para cada mensagem:

- `MessageId` é o id do evento resolvido, não do link no category stream. Ele é o mesmo qualquer que seja o stream que
  aponta para o evento.
- `CorrelationId` é o `Id` do evento, o id do pedido ou do produto. Todo evento do NCafe o carrega.

O span do relay carrega os dois, como `messaging.message.id` e `messaging.message.conversation_id`. Se os metadados não
tiverem um trace válido, o relay começa um trace novo, e a mensagem é publicada mesmo assim.
:::

<div class="deeper">

**Para ir mais fundo:** [Mensageria com RabbitMQ](/pt-BR/concepts/messaging) explica o que acontece depois da
publicação, e [Eventos estacionados](/pt-BR/operations/parked-events) mostra como reenviar um evento de que o relay
desistiu.

</div>

## Saiba mais {#learn-more}

- microservices.io, [Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html)
- Microsoft, [Transactional Outbox pattern with Azure Cosmos DB](https://learn.microsoft.com/azure/architecture/databases/guide/transactional-outbox-cosmos)
- [Documentação do KurrentDB](https://docs.kurrent.io/), a seção sobre persistent subscriptions
- OpenTelemetry, [Traces](https://opentelemetry.io/docs/concepts/signals/traces/)
