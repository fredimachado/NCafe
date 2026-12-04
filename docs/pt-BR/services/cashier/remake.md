# Remake

::: tip Em resumo
Quando uma bebida sai errada, ou o cliente a devolve, o caixa pede para refazê-la sem cobrar nada. Cada nova tentativa
ganha um número, e toda mensagem sobre a bebida carrega esse número. Esta página mostra como os números impedem que
uma mensagem atrasada sobre a primeira bebida dê a nova como pronta, e por que o cliente nunca é cobrado duas vezes.
:::

## Fazendo de novo {#making-it-again}

Um cliente toma um gole e diz que o latte está frio. Ninguém cancela o pedido nem cobra de novo. O barista simplesmente
faz outro. O [artigo da cafeteria](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html) de
Gregor Hohpe chama isso de **retry** (nova tentativa). Você faz o trabalho de novo até dar certo.

O NCafe chama isso de **remake**. O caixa pede o remake na linha do pedido na página Cashier. O Barista então mostra a
comanda de novo, e o pedido passa mais uma vez por Start e Complete.

![Um remake reabre a comanda no Barista com remake 1, e o Cashier ignora o andamento atrasado da primeira bebida](/images/ncafe-remake.svg)

## Pedindo um remake {#requesting-a-remake}

Um remake só é possível para um pedido que está Completed ou HandedOver. Completed quer dizer que a bebida saiu errada
antes da retirada. HandedOver quer dizer que o cliente a devolveu.

1. O caixa clica em **Remake** na linha do pedido. Um diálogo pergunta `Remake {name}'s order?` e explica
   `Barista makes it again at no charge. It leaves the pickup board until it is ready again.`
2. O caixa clica em **Remake order**. A página envia `POST /orders/remake` com o id e a versão do pedido.
3. O Cashier guarda `OrderRemakeRequested` com o próximo número de remake e coloca o pedido de volta em Placed.
4. O Cashier responde `{ version, remake }`. A linha mostra Placed com um selo **Remake**, ou **Remake 2** para um
   segundo remake, e mantém o selo de pagamento.
5. O `cashier-worker` publica `OrderRemakeRequestedMessage` para o Barista.

Qualquer outro status é recusado com o [código de status HTTP](/pt-BR/concepts/http-apis) `409 Conflict` e
`Cannot remake order '{id}' before it is prepared or after it is canceled.`
Isso cobre um carrinho, um pedido que está Placed ou Preparing, e um pedido Canceled.

Na visão dos pedidos, o remake limpa o horário de conclusão. O pedido sai do quadro Pickup e volta quando a nova bebida
for concluída.

## Números de remake {#remake-numbers}

Todo preparo de um pedido tem um número:

- 0 é o preparo original.
- 1 é o primeiro remake, 2 o segundo, e assim por diante.

O Cashier atribui o número quando guarda `OrderRemakeRequested`. O Barista só fica sabendo dele pela
`OrderRemakeRequestedMessage`, e o envia de volta como `Remake` em toda `OrderPreparationStartedMessage` e
`OrderPreparedMessage`. Isso permite ao Cashier saber de qual bebida uma mensagem está falando.

Isso importa porque as mensagens podem chegar atrasadas. O barista pode ter concluído a primeira bebida logo antes do
remake, e essa mensagem de conclusão ainda pode estar a caminho:

```mermaid
sequenceDiagram
  participant C as Cashier
  participant B as Barista
  C->>B: OrderRemakeRequestedMessage, remake 1
  B-->>C: OrderPreparedMessage, remake 0, atrasada
  Note over C: remake 0 é mais antigo que 1, nada muda
  B-->>C: OrderPreparationStartedMessage, remake 1
  Note over C: de Placed para Preparing
  B-->>C: OrderPreparedMessage, remake 1
  Note over C: de Preparing para Completed
```

Sem o número, a mensagem atrasada do latte frio marcaria o latte novo como pronto antes de alguém prepará-lo.

## Números antigos, atuais e impossíveis {#old-current-and-impossible-numbers}

Quando chega uma mensagem de andamento, o Cashier compara o `Remake` dela com o número de remake atual do pedido. Uma
mensagem que ele não pode usar vai para a **fila de dead letters** (dead-letter queue), uma fila lateral onde o
RabbitMQ guarda as mensagens que não puderam ser tratadas.

| `Remake` da mensagem | Significado | O que o Cashier faz |
|---|---|---|
| Menor que o do pedido | Mensagem atrasada ou repetida de um preparo antigo. Aquela bebida foi substituída. | Confirma (ack) e não muda nada |
| Igual ao do pedido | Sobre a bebida que está sendo feita agora | Avança o pedido, se aquela etapa ainda não foi alcançada |
| Maior que o do pedido | O Cashier nunca pediu esse remake, então a mensagem está quebrada | Recusa. O consumidor a manda para a fila de dead letters. |
| Ausente | A mensagem não é confiável | Falha quando o Cashier lê o JSON. O consumidor a manda para a fila de dead letters. |

Um `Remake` ausente é recusado de propósito. Lido como 0, ele contaria como uma mensagem sobre a bebida original e
poderia concluir um pedido que um remake reabriu.

::: details Para ir mais fundo: onde a verificação fica
`Order.IsCurrentRemake` roda antes de `StartPreparation` e `Complete`. Um número negativo lança `ArgumentException`. Um
número acima do do pedido lança `ArgumentOutOfRangeException`. O consumidor trata os dois como falhas permanentes e
manda a mensagem para dead letter na hora. Um número menor devolve false, então o método retorna sem registrar nada, e
o consumidor confirma a mensagem.

Os records de mensagem do Cashier marcam `Remake` com `[JsonRequired]`. Um corpo sem ele falha na desserialização, e o
consumidor o manda para dead letter sem chamar o handler.

Código-fonte: [`Order.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Entities/Order.cs),
[`OrderPreparedMessage.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/OrderPreparedMessage.cs).
:::

<div class="deeper">

**Para ir mais fundo:** [Mensagens em dead letter](/pt-BR/operations/dead-letters) mostra o que fazer com uma mensagem
recusada.

</div>

## O pagamento não muda {#payment-does-not-change}

Um remake nunca mexe no pagamento. O Cashier não guarda nenhuma requisição de cobrança para ele, então o cliente nunca é
cobrado de novo.

- Um pedido Paid continua Paid depois de qualquer número de remakes.
- Um pedido que estava Completed mas ainda não foi pago pode passar por remake. Ele ainda precisa ser pago antes da
  entrega.

## Cancelar depois de um remake {#cancel-after-a-remake}

Um pedido refeito volta a ser Placed, então o caixa pode cancelá-lo como qualquer pedido feito. Se ele foi pago, o
Cashier reembolsa o valor pago, uma vez, não importa quantos remakes vieram antes.

Isso também cobre uma bebida que deu errado duas vezes. Um pedido entregue não pode ser cancelado. Mas se o cliente o
devolver, um remake o coloca de volta em Placed, e então um cancelamento devolve o dinheiro. Essa é a compensação
depois de um retry que falhou.

<div class="deeper">

**Para ir mais fundo:** [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) explica o reembolso.

</div>

## O lado do Barista, em resumo {#barista-s-side-in-brief}

O Barista registra o pedido de remake com o mesmo nome de evento, `OrderRemakeRequested`, e reabre a comanda. A comanda
fica não iniciada e não concluída, e toda tela aberta do Barista a mostra de novo com uma marca **Remake**. Quando o
barista clica em **Start** e **Complete**, o Barista envia o número de remake de volta em cada mensagem.

O Barista ignora um pedido de remake se a comanda já estiver cancelada, porque a bebida foi dada como perda e o
cancelamento continua valendo. Ele também ignora um pedido cujo número não é maior que o atual da comanda, que é como
uma mensagem reentregue se parece.

<div class="deeper">

**Para ir mais fundo:** [Barista](/pt-BR/services/barista/) explica como o Barista reabre e anuncia uma comanda.
[Siga um pedido](/pt-BR/guide/order-flow) conta a história do remake do ponto de vista do café.

</div>

## Saiba mais {#learn-more}

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- RabbitMQ, [Dead letter exchanges](https://www.rabbitmq.com/docs/dlx)
