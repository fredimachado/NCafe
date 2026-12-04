# Retirada

::: tip Em resumo
Um pedido fica pronto para retirada quando a bebida está feita e o cliente já pagou. O quadro Pickup lista cada pedido
pronto pelo nome do cliente, do mais antigo para o mais novo, e o caixa entrega cada um com um clique. Esta página
explica o que "pronto" quer dizer, como a lista é ordenada e as regras que impedem uma bebida de ser entregue quando não
deveria.
:::

## Pronto quer dizer feito e pago {#ready-means-made-and-paid}

No balcão de um café, o copo espera no balcão de retirada até duas coisas serem verdade. O barista terminou a bebida, e
o cliente pagou. Aí alguém chama o nome e entrega.

No NCafe, esses dois fatos são dois status separados no pedido do Cashier:

- O status do pedido é **Completed**. O Barista informou que a bebida foi preparada.
- O status do pagamento é **Paid**. O gateway aprovou uma cobrança.

Eles podem acontecer em qualquer ordem. Um cliente pode pagar ao fazer o pedido e esperar a bebida, ou a bebida pode
ficar pronta antes de o cliente pagar. O pedido fica pronto no momento em que acontece o segundo dos dois.

## A lista de prontos {#the-ready-list}

`GET /orders/ready` na API do Cashier devolve todo pedido que está Completed e Paid. Ele lê esses pedidos da **visão dos
pedidos**, uma cópia pronta para leitura de cada pedido feito que o `cashier-worker` mantém no Redis. Pelo
[gateway](/pt-BR/services/gateway), o caminho é `/cashier/orders/ready`.

A lista é ordenada pelo que ficou pronto há mais tempo primeiro. O horário em que um pedido ficou pronto é o mais tardio
entre o horário de conclusão e o horário de pagamento. Quando dois pedidos ficaram prontos no mesmo momento, o que foi
feito primeiro vem primeiro.

| Cliente | Concluído | Pago | Pronto às | Posição |
|---|---|---|---|---|
| Ana | 10:02 | 10:00 | 10:02 | 1º |
| Ben | 10:01 | 10:04 | 10:04 | 2º |
| Cy | 10:05 | 10:03 | 10:05 | 3º |

A bebida do Ben foi feita antes da bebida da Ana, mas o Ben pagou depois, então o pedido da Ana está esperando no balcão
há mais tempo.

Um pedido sai da lista de três jeitos:

- Ele é entregue.
- Ele é cancelado. A visão muda assim que o `cashier-worker` aplica `OrderCanceled`.
- Ele passa por remake. O remake coloca o pedido de volta em Placed e limpa o horário de conclusão, então ele só volta
  quando a nova bebida for concluída.

::: details Para ir mais fundo: a consulta e a projeção
O `GetReadyOrdersHandler` lê todos os pedidos em `cashier:order`, mantém os que têm status `Completed` e pagamento
`Paid`, e ordena pelo mais tardio entre `paidAt` e `completedAt`, depois por `placedAt`. A projeção define
`completedAt` em `OrderCompleted` e `paidAt` em `OrderPaid`. Em `OrderRemakeRequested`, ela muda o status para Placed e
limpa `completedAt`, para que o `OrderCompleted` do próprio remake defina um novo.

Código-fonte: [`GetReadyOrders.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Queries/GetReadyOrders.cs),
[`OrderProjection.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Projections/OrderProjection.cs).
:::

## Entregando um pedido {#handing-an-order-over}

O quadro Pickup envia `POST /orders/hand-over` com o id do pedido e a versão que recebeu da lista de prontos. O Cashier
carrega o pedido nessa versão e aplica as regras abaixo. Os números são
[códigos de status HTTP](/pt-BR/concepts/http-apis). 202 quer dizer que a requisição foi tratada, e 409 quer dizer que
foi recusada.

| Pedido | Resultado |
|---|---|
| Completed e Paid | Guarda `OrderHandedOver`. O status vira HandedOver. Responde 202 com o corpo vazio. |
| Completed mas não Paid | 409, `Cannot hand over order '{id}' before it is paid.` |
| Já HandedOver | 202. Nada novo é guardado. |
| Qualquer outro status | 409, `Cannot hand over order '{id}' before it is ready.` |

Uma versão que não é mais a atual dá 409 com o tipo de problema `/problems/version-conflict`, como em toda gravação do
Cashier. O tipo de problema é um rótulo curto no corpo do erro que diz que tipo de erro aconteceu. A resposta da entrega
não traz nova versão, porque nenhuma etapa seguinte precisa de uma.

O Cashier não envia nenhuma mensagem ao Barista em uma entrega. O Barista terminou com a bebida quando informou que ela
foi preparada.

<div class="deeper">

**Para ir mais fundo:** [Versões e conflitos](/pt-BR/concepts/concurrency) explica a verificação de versão.
Código-fonte: [`HandOverOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/HandOverOrder.cs).

</div>

## Entrega e cancelamento se excluem {#hand-over-and-cancel-refuse-each-other}

Uma bebida não pode ser entregue ao cliente e dada como perda ao mesmo tempo. Então:

- Um pedido nunca é cancelado depois de entregue. Um cancelamento responde 409 com
  `Cannot cancel order '{id}' after it was handed over.`
- Um pedido nunca é entregue depois de cancelado. Canceled não é Completed, então a entrega responde 409.

Existe um caminho de volta depois de uma entrega. Se o cliente devolver a bebida, o caixa pode pedir um
[remake](/pt-BR/services/cashier/remake). O pedido volta para Placed e, a partir daí, pode ser feito e entregue de novo,
ou cancelado com reembolso.

## O quadro Pickup {#the-pickup-board}

O quadro Pickup é a página `/pickup` da interface web, com o título **Pickup** e a linha
`Call out ready orders by name and hand them over.` Ele lê `GET /orders/ready` a cada 3 segundos e mostra:

- Um selo com quantos pedidos estão prontos, como **2 ready**.
- Um cartão para cada pedido pronto, com o nome do cliente em letras grandes e os itens, como `2 × Latte`.
- Um botão **Hand over** (entregar) em cada cartão.

Depois de uma entrega, a página mostra `Handed over to {name}`. Se outra pessoa mudou o pedido antes, ela mostra
`{name}'s order was changed elsewhere` e recarrega o quadro. Sem nada pronto, ela mostra **No orders ready**.

A visão dos pedidos fica um instante atrás dos eventos, então um recarregamento ainda pode listar um pedido que acabou
de ser entregue. O quadro lembra o que entregou, para que o nome não volte.

<div class="deeper">

**Para ir mais fundo:** [Web UI](/pt-BR/services/web-ui/) explica como o quadro lida com leituras desatualizadas.
[Siga um pedido](/pt-BR/guide/order-flow) mostra a entrega no fim do pedido do Sam.

</div>

## Saiba mais {#learn-more}

- Wikipedia, [Eventual consistency](https://en.wikipedia.org/wiki/Eventual_consistency)
- Microsoft, [CQRS pattern](https://learn.microsoft.com/azure/architecture/patterns/cqrs)
