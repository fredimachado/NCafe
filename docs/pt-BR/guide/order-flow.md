# Acompanhe um pedido

::: tip Em resumo
O Sam pede um latte. Esta página acompanha esse pedido por todas as partes do NCafe, do clique do caixa até o momento
em que o Sam pega o copo. Depois ela mostra outras três histórias: um cancelamento com reembolso, um pedido refeito e o
que acontece quando uma parte do sistema quebra.
:::

## O caminho feliz {#the-happy-path}

A animação abaixo mostra a jornada inteira. Os passos numerados embaixo dela dizem o que acontece em cada etapa.

![Um pedido vai da página Cashier, passando pela Cashier API, pelo KurrentDB, pelo relay do outbox e pelo RabbitMQ, até o Barista, e depois volta para o Cashier e para a página Pickup](/images/ncafe-order-to-pickup.svg)

### No balcão {#at-the-counter}

1. **Fazer o pedido.** O caixa coloca um latte no carrinho do Sam e clica em **Place order**. A Cashier API guarda um
   **evento** `OrderPlaced`, o registro de algo que aconteceu. Ela o guarda no KurrentDB, o banco de dados que mantém
   todos os eventos, numa lista de eventos que pertence só a esse pedido. Em software, essa lista se chama **stream**.
2. **Receber o pagamento.** Abre uma janela para o pagamento. O gateway de pagamento falso aprova o cartão, e o Cashier
   guarda mais dois eventos: `OrderChargeRequested` (o Cashier vai cobrar) e `OrderPaid` (a cobrança deu certo).
3. **A lista do Cashier é atualizada.** Um programa em segundo plano, o `cashier-worker`, lê os eventos novos e atualiza
   a linha do Sam no Redis, um banco de dados rápido que guarda os dados prontos para as telas. A lista Orders da página
   Cashier lê dali. Essa cópia preparada dos dados se chama **modelo de leitura** (read model).

### Levando o pedido até o barista {#getting-the-order-to-the-barista}

4. **O relay do outbox publica.** O mesmo worker tem uma segunda tarefa. Ele vê o `OrderPlaced` guardado e envia uma
   mensagem, `OrderPlacedMessage`, para o RabbitMQ, o message broker que transporta mensagens entre os serviços. O
   RabbitMQ a coloca numa fila do Barista, onde ela espera até o Barista pegá-la.
5. **O Barista pega o pedido.** Uma das duas cópias do Barista tira a mensagem da fila e guarda o seu próprio evento
   `OrderPlaced` no stream do próprio Barista. Se o RabbitMQ entregasse a mesma mensagem duas vezes, a segunda cópia não
   mudaria nada.
6. **Todas as telas Barista mostram o pedido.** Essa cópia do Barista envia a nova comanda para todas as páginas Barista
   abertas, através do Redis, então as telas conectadas a qualquer uma das cópias mostram o latte do Sam na hora.
7. **A lista do Barista é atualizada.** O `barista-worker` grava a comanda no modelo de leitura do Barista no Redis, para
   que uma página recarregada ainda a veja.

### Preparando a bebida {#making-the-drink}

8. **Começar.** Um barista clica em **Start** na comanda do Sam. O Barista guarda `OrderPreparationStarted`, e todas as
   telas Barista mostram a comanda como em preparo.
9. **O Cashier fica sabendo.** O `barista-worker` envia uma mensagem de volta ao Cashier. O Cashier a registra no pedido
   do Sam, e a linha do Sam na página Cashier passa para **Preparing**.
10. **Concluir.** O barista clica em **Complete**. O Barista guarda `OrderPrepared`, e a comanda sai de todas as telas
    Barista.
11. **Pronto para retirada.** O worker do Barista envia `OrderPreparedMessage`. O Cashier registra `OrderCompleted`, e
    o pedido do Sam agora está Completed e Paid, ou seja, pronto.

### Entregando o pedido {#handing-it-over}

12. **Entregar.** A página Pickup lista os pedidos prontos pelo nome do cliente. O caixa clica em **Hand over** ao lado
    do nome do Sam. O Cashier guarda `OrderHandedOver`, e o Sam vai embora com o latte.

### A mesma história como sequência {#the-same-story-as-a-sequence}

O diagrama abaixo mostra quem fala com quem. As setas contínuas são requisições que esperam uma resposta. As setas
tracejadas são mensagens que ninguém espera.

```mermaid
sequenceDiagram
  actor Cashier as página Cashier
  participant CA as Cashier API
  participant CW as cashier-worker
  participant MQ as RabbitMQ
  participant BA as Barista API
  participant BW as barista-worker
  actor Barista as página Barista

  Cashier->>CA: Place order,<br/>depois paga
  CA->>CA: guarda OrderPlaced,<br/>OrderPaid
  CW-->>MQ: OrderPlacedMessage
  MQ-->>BA: entrega a uma<br/>cópia do Barista
  BA-->>Barista: envia a<br/>nova comanda
  Barista->>BA: Start, depois<br/>Complete
  BW-->>MQ: OrderPreparationStartedMessage,<br/>OrderPreparedMessage
  MQ-->>CA: entrega
  CA->>CA: guarda OrderPreparationStarted,<br/>OrderCompleted
  Cashier->>CA: Hand over<br/>na página Pickup
```

Repare no que **não** acontece. A Cashier API nunca chama a Barista API, e a Barista API nunca chama a Cashier API. Elas
só trocam mensagens, e as mensagens sempre vêm de eventos que foram guardados antes.

<div class="deeper">

**Para ir mais fundo:** [Cashier](/pt-BR/services/cashier/) e [Barista](/pt-BR/services/barista/) descrevem cada passo
no código. [O outbox](/pt-BR/concepts/outbox) explica os passos 4 e 9.

</div>

## Cancelamento e reembolso {#cancel-and-refund}

O Sam já pagou, e o barista já começou a bebida, quando o Sam muda de ideia.

![Cancelar um pedido pago guarda OrderCanceled e OrderRefunded, e todas as abas Barista tiram a comanda](/images/ncafe-cancel-and-refund.svg)

1. O caixa clica em **Cancel** na linha do Sam. Só o caixa pode cancelar. O Barista nunca cancela.
2. O Cashier guarda `OrderCanceled`. Como o Sam tinha pago, a mesma requisição reembolsa o cartão pelo gateway falso e
   guarda `OrderRefunded`.
3. O worker marca o Sam como Canceled e Refunded na página Cashier e envia `OrderCanceledMessage` ao Barista. O
   reembolso fica dentro do Cashier, porque o Barista não precisa saber de dinheiro.
4. O Barista registra o cancelamento, e todas as telas Barista tiram a comanda e avisam o barista para parar de
   prepará-la.
5. Uma tela Barista que perdeu a atualização e ainda clica em **Complete** recebe um erro de volta (HTTP 409,
   "conflict", conflito), então a bebida não é registrada como feita.

<div class="deeper">

**Para ir mais fundo:** [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) trata dos reembolsos que
falham e de um cancelamento que chega ao Barista antes do próprio pedido.

</div>

## Refazer sem custo {#remake-at-no-charge}

A bebida do Sam saiu errada. Em vez de cancelar, o caixa pede para ela ser feita de novo.

![Um Remake reabre a comanda no Barista com remake 1, e o Cashier ignora o progresso antigo da primeira bebida](/images/ncafe-remake.svg)

1. O caixa clica em **Remake** na linha do Sam. O Cashier guarda `OrderRemakeRequested` com **remake 1** e volta o
   pedido para Placed. O pagamento continua Paid, então o Sam não é cobrado duas vezes.
2. O Barista recebe `OrderRemakeRequestedMessage`, reabre a comanda e a mostra em todas as telas com um selo **Remake**.
3. O barista começa e conclui a bebida de novo. Toda mensagem de volta ao Cashier leva o número do remake, 1.
4. Se agora chegar uma mensagem atrasada sobre a primeira bebida (remake 0), o Cashier vê que ela fala de uma tentativa
   antiga e a ignora.
5. O pedido fica Completed de novo, e o caixa o entrega mais uma vez.

<div class="deeper">

**Para ir mais fundo:** [Remake](/pt-BR/services/cashier/remake) explica os números de remake e como eles impedem que
mensagens antigas concluam uma bebida nova.

</div>

## Quando algo quebra {#when-something-breaks}

Duas falhas, e por que nenhuma delas perde o pedido do Sam.

![Com o RabbitMQ fora do ar, as APIs continuam funcionando, o relay do outbox tenta de novo até o broker voltar, e uma mensagem entregue de novo não muda nada](/images/ncafe-when-things-fail.svg)

**O RabbitMQ para.** O caixa ainda consegue fazer e cobrar o pedido do Sam, porque fazer o pedido e pagar só guardam
eventos no KurrentDB. Nenhuma requisição espera o RabbitMQ. O worker tenta publicar `OrderPlacedMessage`, falha e tenta
de novo depois de 1, 2, 4, 8 e 16 segundos, e então a cada 30 segundos. Quando o RabbitMQ volta, a próxima tentativa
funciona, e só então o worker marca o evento como enviado. Se o RabbitMQ ficar fora do ar por cerca de meia hora, o
worker esgota as tentativas e estaciona (parks) o evento, ou seja, deixa o evento de lado até você reprocessá-lo.

**Uma cópia do Barista cai no meio do caminho.** A cópia 1 guarda a comanda do Sam e cai antes de avisar o RabbitMQ que
terminou de tratar a mensagem. O RabbitMQ entrega a mensagem à cópia 2. A cópia 2 vê que a comanda já existe, não guarda
nada novo, anuncia a comanda para todas as telas e avisa o RabbitMQ que terminou.

<div class="deeper">

**Para ir mais fundo:** [O que acontece quando uma parte falha](/pt-BR/operations/failures) também trata do Redis, do
KurrentDB e dos workers. [Eventos estacionados](/pt-BR/operations/parked-events) mostra como reprocessar um evento que o
worker deixou de lado. [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que a cópia 2 pode receber a
mensagem de novo sem problema.

</div>
