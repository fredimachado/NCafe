# Idempotência

::: tip Em resumo
O NCafe pode entregar a mesma mensagem mais de uma vez, e as mensagens sobre um pedido podem chegar em qualquer ordem.
Todo handler de mensagem é escrito para que uma repetição ou uma mensagem atrasada não mude nada. Esta página explica
por que as duplicatas acontecem no NCafe e como cada handler as torna inofensivas.
:::

## Fazer a mesma coisa duas vezes {#doing-the-same-thing-twice}

Um barista recebe duas comandas do latte do Sam, porque a impressora travou e imprimiu de novo. Um barista atento
confere o número do pedido, vê que o pedido 17 já está no balcão e faz um latte, não dois.

Uma operação é [idempotente](https://en.wikipedia.org/wiki/Idempotence) quando fazê-la duas vezes tem o mesmo efeito de
fazê-la uma vez. "Acender a luz" é idempotente. Aperte duas vezes e a luz fica acesa. "Alternar a luz" não é. Aperte
duas vezes e a luz volta a ficar apagada.

Um handler de mensagem idempotente pode receber a mesma mensagem qualquer número de vezes e deixar o sistema como se
tivesse recebido uma vez só.

## Por que o NCafe vê a mesma mensagem duas vezes {#why-ncafe-sees-the-same-message-twice}

A mensageria do NCafe promete **entrega pelo menos uma vez** (at-least-once). Toda mensagem chega, mas algumas chegam
mais de uma vez. A outra opção, no máximo uma vez (at-most-once), poderia perder uma mensagem, e um
`OrderPlacedMessage` perdido é uma bebida que ninguém faz.

Veja de onde vem a segunda cópia:

1. **O relay publica de novo.** O [relay do outbox](/pt-BR/concepts/outbox), a parte de cada worker que transforma
   eventos armazenados em mensagens, publica uma mensagem. O RabbitMQ, o message broker, a confirma. Então o worker
   para antes de confirmar o evento. O KurrentDB, o banco de dados que guarda os eventos, entrega o evento de novo, e
   o relay o publica de novo.
2. **Uma publicação atrasada chega.** Uma tentativa de publicação que passou do prazo de 10 segundos ainda pode chegar
   ao RabbitMQ mais tarde, depois que o relay já tentou de novo.
3. **O consumidor nunca confirmou.** O consumidor da API, o código que tira as mensagens de uma fila, trata uma
   mensagem e para antes de confirmá-la. O RabbitMQ a entrega de novo, para esta cópia ou para outra.
4. **Um passo seguinte falhou.** O handler guardou a sua mudança, e depois algo falhou. A escrita no catálogo do Cashier
   foi feita, mas o Redis, onde ficam os modelos de leitura, não confirmou a tempo que ela estava em disco. Ou o
   Barista guardou um cancelamento, mas não conseguiu avisar os quadros abertos. O consumidor executa o handler inteiro
   de novo.
5. **Alguém reenvia.** Uma pessoa move [mensagens em dead letter](/pt-BR/operations/dead-letters) de volta, reenvia
   [eventos estacionados](/pt-BR/operations/parked-events) ou cria um novo grupo do relay, que publica de novo todos os
   eventos armazenados.

Todas as cópias de uma mensagem levam o mesmo `MessageId`, o id do evento de onde ela veio.

## E fora de ordem também {#out-of-order-too}

Cada tipo de mensagem tem a sua própria fila. Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging). Então as
mensagens sobre o mesmo pedido viajam em filas diferentes e podem passar umas na frente das outras:

- `OrderPreparedMessage` pode chegar ao Cashier antes de `OrderPreparationStartedMessage`.
- `OrderCanceledMessage` pode chegar ao Barista antes de `OrderPlacedMessage`.
- `ProductChangedMessage` pode chegar ao Cashier antes de `ProductCreatedMessage`.

As novas tentativas deixam isso mais provável. Uma mensagem que falha e espera a próxima tentativa deixa as mensagens
seguintes passarem na frente.

## Por que a entrega exatamente uma vez não existe {#why-exactly-once-delivery-does-not-exist}

Seria mais simples se toda mensagem chegasse exatamente uma vez (exactly-once). Nenhum broker consegue prometer isso,
e um quebra-cabeça antigo chamado
[problema dos dois generais](https://en.wikipedia.org/wiki/Two_Generals%27_Problem) mostra por quê.

Dois generais em dois morros precisam atacar ao mesmo tempo. O único jeito de se falarem é um mensageiro que atravessa
um vale onde pode ser capturado. O general A envia "atacar ao amanhecer". O general B responde "combinado", mas B não
tem como saber se a resposta chegou, então não tem certeza de que A vai atacar. A poderia confirmar a resposta, mas
então A não sabe se essa confirmação chegou. Toda mensagem precisa de outra para confirmá-la, e nenhuma quantidade de
mensagens deixa os dois lados com certeza.

O relay do outbox é o general A. Ele publica uma mensagem e espera a confirmação do RabbitMQ. Se a confirmação nunca
vem, o relay não tem como saber se o RabbitMQ tem a mensagem. Ele pode enviar de novo, arriscando uma duplicata, ou
não enviar, arriscando uma perda. Um consumidor que cai entre o trabalho e a confirmação está na mesma situação. Então
todo sistema escolhe no máximo uma vez (at-most-once), que pode perder mensagens, ou pelo menos uma vez
(at-least-once), que pode repeti-las.

O que dá para ter é um **efeito exatamente uma vez**. Isso é entrega pelo menos uma vez mais um destinatário que trata uma
repetição como algo que não faz nada. É isso que o NCafe faz, e o resto desta página mostra como.

Alguns brokers anunciam exactly-once. A versão do Kafka, descrita na sua
[documentação de design](https://kafka.apache.org/42/design/design/), junta um produtor cujas novas tentativas não
duplicam mensagens com transações que gravam juntas a posição de um consumidor e as mensagens que ele produziu. Isso
vale enquanto o trabalho lê do Kafka e escreve de volta no Kafka. Uma cobrança num cartão, uma linha em outro banco de
dados ou um e-mail ficam fora dessa transação, e a própria documentação do Kafka diz que esses sistemas precisam
cooperar, por exemplo guardando a posição do consumidor junto com os próprios dados. As projeções do NCafe usam o
mesmo truque. Cada uma grava o seu checkpoint no mesmo passo do Redis que o item, como
[o script de commit](/pt-BR/concepts/projections#the-checkpoint-and-the-commit-script) mostra.

## O idempotent receiver {#the-idempotent-receiver}

O padrão [idempotent receiver](https://www.enterpriseintegrationpatterns.com/patterns/messaging/IdempotentReceiver.html)
(receptor idempotente) diz que é quem recebe, e não quem envia, que torna as duplicatas seguras. Um jeito comum é
guardar o id de cada mensagem tratada e descartar qualquer id já visto.

O NCafe não faz isso. Nenhum handler verifica o `MessageId`. O consumidor o coloca em cada linha de log e em cada span
do trace, para você ver que duas entregas eram a mesma mensagem, mas nada guarda uma lista de ids tratados.

Em vez disso, cada handler decide a partir do estado armazenado. Antes de escrever, ele pergunta "isso já aconteceu?".
Se a resposta for sim, ele não escreve nada. Isso também torna seguras as mensagens atrasadas, o que uma lista de ids
não faria.

| Handler | Mensagem | Por que uma repetição ou uma cópia atrasada não muda nada |
|---|---|---|
| `PlaceOrder` do Barista | `OrderPlacedMessage` | Um pedido novo só pode começar um stream que ainda não existe |
| `CancelOrder` do Barista | `OrderCanceledMessage` | Um pedido cancelado continua cancelado |
| `RemakeOrder` do Barista | `OrderRemakeRequestedMessage` | Só conta um número de remake maior que o atual |
| `RecordOrderPreparing`, `RecordOrderCompleted` do Cashier | As mensagens de progresso do Barista | O progresso só anda para a frente, dentro do remake atual |
| `RecordProductInCatalog`, `RemoveProductFromCatalog` do Cashier | As mensagens de produto do Admin | Só uma versão maior do produto é guardada |

## Como cada handler faz isso {#how-each-handler-does-it}

### O Barista registra um pedido uma vez só {#barista-places-an-order-once}

Os eventos de cada pedido ficam no seu próprio [stream](/pt-BR/concepts/event-sourcing) no KurrentDB. Um pedido novo
anexa o seu primeiro evento com a expectativa "este stream ainda não existe", chamada `NoStream`. O KurrentDB verifica
isso ao anexar. Uma segunda cópia do mesmo `OrderPlacedMessage` encontra um stream que já existe, e a escrita falha com
`AggregateConflictException`:

```csharp
catch (AggregateConflictException)
{
    // A new order appends with NoStream. A conflict means placement or cancel already started the stream.
    logger.LogInformation("Order {OrderId} was already stored before this delivery; announcing it again if still open.", command.Id);
    var stored = await _repository.GetLatest<BaristaOrder>(command.Id) ?? throw new OrderNotFoundException(command.Id);
    return stored.IsOpen
        ? new PlaceOrderResult.Placed(stored.ToTicket(stored.Version))
        : new PlaceOrderResult.Ignored();
}
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Commands/PlaceOrder.cs)

Nada novo é guardado. Se a comanda ainda estiver aberta, o Barista a anuncia de novo para os quadros. Isso conserta um
primeiro anúncio que falhou. O quadro guarda uma cópia por id de pedido, então um segundo anúncio substitui o primeiro
em vez de acrescentar uma comanda.

### O Barista cancela e refaz {#barista-cancels-and-remakes}

- **Cancelamento:** se o pedido já está cancelado, `Cancel` não gera nenhum evento. Se o Barista nunca ouviu falar do
  pedido, porque o cancelamento passou na frente do registro, ele começa o stream com `OrderCanceledBeforePlaced`. O
  `OrderPlacedMessage` atrasado então encontra um stream que já existe, vê que a comanda está fechada e é ignorado.
- **Remake:** cada pedido de remake leva um número, 1 para o primeiro remake e 2 para o segundo. O Barista só guarda um
  remake se o pedido não estiver cancelado e o número for maior que o que ele tem. Uma repetição leva o mesmo número,
  então não muda nada. Um remake e um cancelamento, em qualquer ordem e quantas vezes for, terminam com a comanda
  cancelada.

Um cancelamento repetido de uma comanda registrada ainda avisa os quadros de novo, porque a primeira cópia pode ter
guardado o cancelamento e depois falhado ao enviar. Um comentário no código diz "A retry must broadcast again if the
first send failed after saving the cancel." (uma nova tentativa precisa avisar de novo se o primeiro envio falhou depois
de salvar o cancelamento).
([código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Messaging/CashierMessagesSubscriber.cs))

### O Cashier só registra progresso para a frente {#cashier-records-progress-forward-only}

O Barista informa dois passos: preparo iniciado e bebida pronta. O `Order` do Cashier só anda para a frente, de Placed
para Preparing, Completed e HandedOver. Uma mensagem de um passo que o pedido já alcançou ou passou não muda nada:

```csharp
switch (Status)
{
    case OrderStatus.Placed:
        RaiseEvent(new OrderPreparationStarted(Id, startedAt));
        return;
    case OrderStatus.Preparing or OrderStatus.Completed or OrderStatus.HandedOver or OrderStatus.Canceled:
        return;
    default:
        // New and Abandoned: Barista never heard of a cart.
        throw new CannotPrepareOrderException(Id);
}
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Entities/Order.cs)

Então "pronta" chegando antes de "iniciado" conclui o pedido, e o "iniciado" atrasado o encontra em Completed e não faz
nada. Progresso em um pedido cancelado também não muda nada, porque aquela bebida foi dada como perda.

Cada mensagem de progresso também leva o número do remake a que pertence:

- Um número menor é de um preparo anterior, substituído pelo remake. O Cashier o ignora.
- Um número maior do que o Cashier conhece não pode acontecer, porque o Barista só fica sabendo dos números de remake
  pelo Cashier. O Cashier lança `ArgumentOutOfRangeException`, uma falha permanente, e a mensagem vai para dead letter.

Quando uma mensagem não muda nada, o Cashier registra "Order {OrderId} is already {Status} at remake {Remake}; the
message changes nothing." e o consumidor a confirma.

### O Cashier fica com o produto mais novo {#cashier-keeps-the-newest-product}

Toda mensagem de produto leva a `Version` do produto no Admin. O catálogo do Cashier só guarda uma entrada se a versão
dela for maior que a guardada, com `PutIfNewer`. Uma repetição tem a mesma versão, e uma mensagem atrasada tem uma
menor, então nenhuma das duas muda nada. Uma exclusão deixa uma lápide (tombstone), uma entrada marcada como apagada,
na versão da exclusão. O Admin recusa qualquer mudança depois de uma exclusão, então nada pode passar por cima da
lápide. [Projeções e modelos de leitura](/pt-BR/concepts/projections#cashier-s-catalog-a-read-model-with-no-checkpoint)
mostra os detalhes.

::: details Para ir mais fundo: como um handler sabe que nada mudou
Um [agregado](/pt-BR/concepts/event-sourcing) é o objeto que protege as regras de um stream. Um método do agregado que
decide "não há nada a fazer" simplesmente não gera evento. Os handlers comparam o número de eventos pendentes antes e
depois da chamada. Em linhas gerais:

```csharp
var pendingBefore = order.GetPendingEvents().Count;
progress(order);
if (order.GetPendingEvents().Count == pendingBefore)
{
    // log "the message changes nothing" and return without saving
}
```

Eles comparam com a contagem de antes da chamada, não com zero. Um agregado montado em memória, como nos testes, mantém
pendentes todos os eventos que gerou, e só a Infrastructure pode limpá-los.

Esses handlers carregam com `GetLatest`, porque uma mensagem não leva nenhuma versão que uma tela viu. Se outra escrita
acontecer entre a carga e o salvamento, o salvamento falha, e o handler carrega de novo e decide de novo, até três
vezes. Na maioria das vezes, a outra escrita é a outra mensagem de progresso do Barista para o mesmo pedido. Veja
[Versões e conflitos](/pt-BR/concepts/concurrency).
:::

## As telas e o gateway de pagamento {#screens-and-the-payment-gateway}

As telas protegem os seus comandos de outro jeito. Cada escrita em um pedido ou produto existente leva a versão que a
tela viu. Se uma tela enviar a mesma escrita duas vezes, a primeira avança a versão, e a segunda recebe um conflito de
versão `409` em vez de um segundo efeito. A web UI nunca envia uma escrita de novo depois de um conflito. Veja
[Versões e conflitos](/pt-BR/concepts/concurrency).

O gateway de pagamento fica fora do NCafe, então o Cashier envia cada cobrança e cada reembolso com uma chave de
idempotência, um rótulo que permite ao gateway perceber uma repetição. O Cashier monta a chave a partir do id do pedido
e do número da tentativa. Um gateway que respeita a chave responde a uma chave repetida com a sua primeira resposta e
não cobra mais nada. [Pagamento](/pt-BR/services/cashier/payment) explica isso.

<div class="deeper">

**Para ir mais fundo:** [Duas instâncias do Barista](/pt-BR/services/barista/replicas) mostra dois consumidores
dividindo uma fila, e [Mensagens em dead letter](/pt-BR/operations/dead-letters) mostra como reenviar mensagens com
segurança.

</div>

## Saiba mais {#learn-more}

- Wikipedia, [Idempotence](https://en.wikipedia.org/wiki/Idempotence)
- Enterprise Integration Patterns, [Idempotent Receiver](https://www.enterpriseintegrationpatterns.com/patterns/messaging/IdempotentReceiver.html)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
