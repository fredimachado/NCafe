# Cancelamento e reembolso

::: tip Em resumo
Um carrinho cancelado simplesmente some. Um pedido feito que é cancelado continua registrado, o Barista é avisado para
descartá-lo e, se o cliente pagou, o Cashier devolve o dinheiro na mesma requisição. Esta página trata dos dois tipos de
cancelamento, dos reembolsos que falham e das promessas que o NCafe cumpre, seja qual for a ordem em que as coisas
acontecem.
:::

## Dois tipos de cancelamento {#two-kinds-of-cancel}

O Cashier trata um carrinho e um pedido feito de formas diferentes, porque só um pedido feito chegou a mais alguém.

| | Abandonar | Cancelar |
|---|---|---|
| Vale para | Um carrinho, status New | Um pedido feito, status Placed, Preparing ou Completed |
| Evento que o Cashier guarda | `OrderAbandoned` | `OrderCanceled` |
| Novo status | Abandoned | Canceled |
| O Barista fica sabendo | Não. O Barista nunca conheceu o carrinho. | Sim, por meio de `OrderCanceledMessage` |
| Aparece na lista Orders | Nunca | Sim, como **Canceled** |
| Botão na página Cashier | **Cancel order** no cartão **Current order** | **Cancel** na linha do pedido em **Orders** |

Os dois usam a mesma requisição, `POST /orders/cancel` com o id e a versão do pedido. Só o caixa cancela. O Barista
nunca cancela.

Um pedido entregue não pode ser cancelado. O cliente já foi embora com ele, então o Cashier responde com o
[código de status HTTP](/pt-BR/concepts/http-apis) `409 Conflict` e `Cannot cancel order '{id}' after it was handed over.`
Cancelar um pedido que já está cancelado ou abandonado não muda nada.

Antes de um pedido feito ser cancelado, o diálogo diz o que vai acontecer. Ele mostra `Barista will drop it.` para um
pedido Placed, `Barista will stop preparing it.` para um Preparing e `The drink is ready and will be discarded.` para um
Completed. Se o pedido estiver Paid, ele acrescenta que o total será reembolsado no cartão.

## Desfazendo o que já aconteceu {#undoing-what-already-happened}

Algumas coisas não podem ser desfeitas. O barista pode já ter preparado a bebida, e o cartão já foi cobrado. Por isso o
NCafe não tenta apagar essas coisas. Ele registra novos eventos que compensam por elas. Isso se chama
[ação compensatória](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction).

O [artigo da cafeteria](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html) de Gregor Hohpe dá
nome às opções do café quando algo dá errado. Um **write-off** (dar como perda) joga a bebida fora. Um **retry** (nova
tentativa) prepara de novo. Uma **compensation** (compensação) devolve o dinheiro. O NCafe usa as três. Um cancelamento
é o write-off, e o reembolso dele é a compensação. O [Remake](/pt-BR/services/cashier/remake) é o retry.

![Cancelar um pedido pago guarda OrderCanceled e OrderRefunded, e todas as abas do Barista descartam a comanda](/images/ncafe-cancel-and-refund.svg)

Juntos, esses passos no Cashier e no Barista formam uma [saga](/pt-BR/concepts/sagas), e o reembolso é a ação
compensatória dela.

## Um reembolso na mesma requisição {#a-refund-in-the-same-request}

Quando o caixa cancela um pedido pago, o Cashier guarda o cancelamento primeiro e depois reembolsa, tudo em uma única
requisição:

```mermaid
sequenceDiagram
  actor Screen as Página Cashier
  participant API as API do Cashier
  participant K as KurrentDB
  participant G as Gateway de pagamento
  Screen->>API: POST /orders/cancel, versão 5
  API->>K: carrega o pedido na versão 5
  API->>K: adiciona OrderCanceled
  API->>G: Refund do valor pago, chave ...-refund-1
  G-->>API: Refunded, referência
  API->>K: adiciona OrderRefunded
  API-->>Screen: 202, versão 7, pagamento Refunded
```

O reembolso devolve exatamente o valor que o cliente pagou, contra a referência da cobrança aprovada. A
**chave de idempotência** dele, um rótulo que permite ao gateway perceber uma requisição repetida, é
`{orderId}-refund-{attempt}`, então uma resposta perdida nunca reembolsa duas vezes. A resposta para a tela é
`{ version, payment, refundFailureReason }`.

Um pedido que nunca foi pago, ou cujo pagamento foi recusado, não precisa de reembolso. O status do pagamento continua
Unpaid ou Declined.

Depois da requisição, o `cashier-worker` publica `OrderCanceledMessage` para o Barista. O reembolso fica dentro do
Cashier. O Barista só prepara bebidas e não precisa saber de dinheiro.

<div class="deeper">

**Para ir mais fundo:** [Pagamento](/pt-BR/services/cashier/payment) explica as chaves de idempotência e o gateway
falso. Código-fonte: [`CancelOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/CancelOrder.cs)
e [`RefundOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RefundOrder.cs).

</div>

## Quando o reembolso falha {#when-the-refund-fails}

O gateway pode recusar um reembolso. O Cashier então guarda `OrderRefundFailed` com o motivo, e o status do pagamento
vira RefundFailed. O pedido continua cancelado.

Na página Cashier, a linha mostra **Refund failed** com o motivo, e um botão **Retry refund**. **Retry refund** envia
`POST /orders/refund` com o id e a versão do pedido. Essa é a próxima tentativa, então ela usa a próxima chave,
`{orderId}-refund-2`. A resposta tem o mesmo formato da do cancelamento.

Você pode testar isso com o gateway falso. Pague com **Use refund-failing test card** e depois cancele. O primeiro
reembolso falha com `Refund failed (test card).` e **Retry refund** funciona.

## Reembolso pendente {#refund-due}

Às vezes um pedido cancelado ainda está Paid, sem nenhuma resposta de reembolso guardada. Isso acontece em dois casos:

- O processo parou depois de salvar o cancelamento e antes de guardar a resposta do reembolso.
- O gateway não pôde ser alcançado para o reembolso. O cancelamento já está salvo, mas a requisição termina com
  HTTP 500.

A linha então mostra **Refund due** e **Retry refund**. Nada tenta de novo sozinho. O caixa clica em **Retry refund**
quando o gateway voltar. Como nenhuma resposta foi guardada, o número da tentativa não avançou, então a nova tentativa
usa a mesma chave. Um gateway que já reembolsou responde com o primeiro resultado e não paga mais nada.

Um segundo `POST /orders/cancel` em um pedido cancelado também resolve um reembolso devido, porque todo cancelamento
termina verificando se há um. A página Cashier não oferece **Cancel** em um pedido cancelado. Enquanto um reembolso
estiver devido, ela mostra **Retry refund** no lugar.

A lista Orders sempre inclui um pedido que ainda deve um reembolso, não importa quão antigo seja, para que o
**Retry refund** dele continue na tela.

::: details Para ir mais fundo: as regras de reembolso no código
`Order.OwesRefund` é verdadeiro quando o pedido está Canceled e o pagamento está Paid ou RefundFailed.
`Order.RefundFor()` recusa um pedido que não está Canceled com `CannotRefundOrderException`, que é um 409 com
`Cannot refund order '{id}' unless it is canceled.` Para um pedido cancelado que não deve nada, ele não devolve nada, e
o endpoint responde na mesma versão sem chamar o gateway.

A tentativa de reembolso é `RefundAttempts + 1`. O valor é o valor do `OrderPaid` guardado, e a referência da cobrança
é a referência dele. Quando o salvamento da resposta dá conflito, o Cashier não recarrega. Depois de um cancelamento, só
outro reembolso pode adicionar um evento, então um conflito significa que alguma outra requisição está reembolsando. A
resposta fica sem registro, e a próxima tentativa envia a mesma chave e recebe a mesma resposta.

A página Cashier usa a mesma regra de `OwesRefund`, em uma função chamada `refundDue`, para decidir quando mostrar
**Retry refund**.
:::

## Um cancelamento que encontra uma cobrança sem resposta {#a-cancel-that-finds-an-unresolved-charge}

Uma cobrança pode estar **sem resposta** (unresolved). O Cashier guardou a requisição, mas nunca guardou a resposta do
gateway, então ainda não sabe se o dinheiro se moveu. [Pagamento](/pt-BR/services/cashier/payment) explica como isso
acontece.

Um cancelamento nunca tenta adivinhar. Antes de cancelar, o Cashier envia de novo ao gateway a requisição de cobrança
guardada, com a chave e o token guardados, e recebe a resposta real. Depois guarda essa resposta e o cancelamento
juntos, em uma única gravação. Se a resposta foi Approved, o reembolso vem em seguida, como sempre. Se foi Declined,
não há nada para reembolsar.

Essa repetição pode até ser a primeira vez que o gateway vê a cobrança, se a primeira chamada nunca chegou a ele. O
reembolso que vem em seguida devolve o dinheiro na hora.

Se o gateway não puder ser alcançado durante essa repetição, o cancelamento falha com HTTP 500 e o Cashier não salva
nada. Ainda não se sabe se o dinheiro se moveu, então o caixa tenta de novo mais tarde.

## Quando o Barista termina depois de um cancelamento {#when-barista-finishes-after-a-cancel}

Um barista pode começar ou terminar uma bebida antes de o Barista saber do cancelamento. O Cashier ignora esse
andamento. Uma mensagem de Start ou Complete para um pedido cancelado não muda nada, então o pedido continua Canceled e
o reembolso continua valendo. A bebida é dada como perda.

Do lado do Barista, a comanda sai de todas as telas quando o cancelamento chega, e daí em diante o Barista recusa Start
e Complete nela.

## Quando o cancelamento chega antes do pedido {#when-the-cancel-overtakes-the-order}

`OrderPlacedMessage` e `OrderCanceledMessage` viajam em duas filas diferentes, então o Barista pode receber o
cancelamento primeiro. Aí o Barista não tem comanda para cancelar. Ele registra o cancelamento mesmo assim, como o
primeiro evento daquele pedido, `OrderCanceledBeforePlaced`, e não mostra nada em nenhuma tela.

Quando o `OrderPlacedMessage` atrasado chega, o Barista encontra o pedido já cancelado e o ignora. Nenhum barista chega
a ver a comanda, e nada é preparado.

<div class="deeper">

**Para ir mais fundo:** [Barista](/pt-BR/services/barista/) explica como o Barista registra cancelamentos e anuncia
comandas.

</div>

## O que sempre vale {#what-always-holds}

Seja qual for a ordem em que acontecem o cancelamento, o pagamento, o Start e o Complete do Barista e as mensagens
deles, e quantas vezes cada mensagem seja entregue, o NCafe termina no mesmo lugar:

- O pedido do Cashier está Canceled, ou Abandoned no caso de um carrinho.
- O Barista registrou o cancelamento, e a comanda não está aberta.
- No máximo um reembolso fica registrado, pelo valor pago.
- Um pedido nunca é cancelado depois de entregue, e nunca é entregue depois de cancelado.
- Um pedido cancelado nunca fica com uma cobrança sem resposta.
- Um carrinho abandonado, uma requisição de cobrança e um reembolso nunca saem do Cashier.

Os testes de domínio em
[`OrderTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain.Tests/Entities/OrderTests.cs)
verificam isso repetindo os eventos em muitas ordens diferentes.

<div class="deeper">

**Para ir mais fundo:** [Siga um pedido](/pt-BR/guide/order-flow) conta a história do cancelamento do ponto de vista
do café. [API e eventos do Cashier](/pt-BR/reference/cashier) lista as requisições e respostas exatas.

</div>

## Saiba mais {#learn-more}

- Microsoft, [Compensating Transaction pattern](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction)
- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- Stripe, [Idempotent requests](https://docs.stripe.com/api/idempotent_requests)
