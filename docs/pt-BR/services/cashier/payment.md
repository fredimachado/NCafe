# Pagamento

::: tip Em resumo
O Cashier cobra um cartão por meio de um gateway de pagamento, e foi feito para que um cliente nunca seja cobrado duas
vezes, mesmo que a resposta do gateway se perca. O truque é anotar cada cobrança antes de pedi-la e dar a cada cobrança
uma chave que o gateway reconhece. Esta página mostra uma chamada de pagamento e depois o que acontece quando algo dá
errado.
:::

## Recebendo dinheiro, a versão simples {#taking-money-the-simple-version}

Em um caixa de verdade, a maquininha transforma o cartão do cliente em um **token de pagamento**, um código opaco que
representa esse único pagamento. O caixa envia o token e o valor para uma empresa de pagamentos, e a empresa responde
sim ou não.

A parte difícil é a rede. Suponha que a empresa de pagamentos fique com o dinheiro, mas o caixa trave antes de ouvir a
resposta. O cliente pagou? Se o caixa simplesmente tentar de novo, pode cobrar duas vezes. Se desistir, o café pode
perder o dinheiro.

O NCafe resolve isso com dois hábitos:

1. **Anotar primeiro.** Antes de pedir uma cobrança, o Cashier guarda o que está prestes a pedir. Depois de uma falha,
   ele consegue ver que havia uma cobrança em andamento.
2. **Usar a mesma chave ao pedir de novo.** Cada cobrança tem uma **chave de idempotência** (idempotency key). Um
   gateway que respeita chaves responde a uma requisição repetida com a primeira resposta e não cobra mais nada.

## A porta do gateway {#the-gateway-port}

O Cashier fala com "seja lá o que for que recebe o dinheiro" por meio de uma única interface,
[`IPaymentGateway`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Payments/IPaymentGateway.cs).
Ela tem dois métodos:

- `Charge(PaymentRequest)` envia uma chave de idempotência, um valor e o token de pagamento, e devolve `Approved` com
  uma referência ou `Declined` com um motivo.
- `Refund(RefundRequest)` envia uma chave, o número da tentativa, a referência da cobrança e o valor, e devolve
  `Refunded` com uma referência ou `Failed` com um motivo.

A interface promete três coisas. A mesma chave com o mesmo token dá a primeira resposta de novo e não cobra mais nada.
A resposta é definitiva. Um gateway que não pode ser alcançado lança uma exceção, e o Cashier não registra nada.

Esse estilo se chama [ports and adapters](https://en.wikipedia.org/wiki/Hexagonal_architecture_(software)) (portas e
adaptadores). O domínio define a porta, a interface. O projeto da API escolhe o adaptador, a classe que faz o
trabalho. Um provedor de cartão de verdade seria só mais um adaptador, sem nenhuma mudança nas regras.

## O gateway falso e seus cartões de teste {#the-fake-gateway-and-its-test-cards}

O NCafe não movimenta dinheiro de verdade. A API registra o
[`FakePaymentGateway`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Payments/FakePaymentGateway.cs),
e a resposta dele depende só do token que você envia:

| Token | Botão no diálogo **Take payment** | Resposta da cobrança | Resposta do reembolso |
|---|---|---|---|
| `tok_approve`, ou qualquer outro token | **Charge**, que mostra o total | Approved | Refunded |
| `tok_decline` | **Use declining test card** | Declined, `Card declined (test card).` | Não chega a acontecer, nada foi pago |
| `tok_refund_fail` | **Use refund-failing test card** | Approved | O primeiro reembolso falha com `Refund failed (test card).`, os seguintes funcionam |
| `tok_unreachable` | **Use unreachable test card** | A primeira chamada falha como se o gateway estivesse fora de alcance. Enviada de novo, Approved | Refunded |

O falso não guarda memória, com uma exceção. Enviada duas vezes, a mesma requisição recebe a mesma resposta, em qualquer
cópia da API e depois de um reinício. Isso faz ele se comportar como um gateway que respeita chaves de idempotência. O
cartão inalcançável é a exceção: o falso lembra, até parar, de cada chave de cobrança que já fez falhar uma vez, então a
próxima chamada com essa chave passa. Assim você vê uma [cobrança sem resposta](#unresolved-charges) ser resolvida. **Pay later**
fecha o diálogo, e **Take payment** na linha do pedido o abre de novo.

## Uma chamada de pagamento {#one-pay-call}

O caixa clica em **Charge**. A página Cashier envia `POST /orders/pay` com o id do pedido, o token e a última versão
que a tela viu. Cada resposta traz um [código de status HTTP](/pt-BR/concepts/http-apis), como `202 Accepted` quando a
requisição foi tratada ou `409 Conflict` quando foi recusada.

```mermaid
sequenceDiagram
  actor Screen as Página Cashier
  participant API as API do Cashier
  participant K as KurrentDB
  participant G as Gateway de pagamento
  Screen->>API: POST /orders/pay, token, versão 2
  API->>K: carrega o pedido na versão 2
  API->>K: adiciona OrderChargeRequested, tentativa 1
  API->>G: Charge com a chave ...-1, valor, token
  G-->>API: Approved, referência
  API->>K: adiciona OrderPaid
  API-->>Screen: 202, versão 4, pagamento Paid
```

Passo a passo:

1. O Cashier verifica o token. Ele não pode estar em branco e precisa ter no máximo 100 caracteres, senão a resposta é
   400.
2. O Cashier carrega o pedido na versão da tela. Uma versão diferente é um conflito 409.
3. `Order.RequestCharge` decide. Para uma nova tentativa, ele registra `OrderChargeRequested` com o número da
   tentativa, o total do pedido e o token.
4. O Cashier salva esse evento **antes** de chamar o gateway.
5. O Cashier chama `Charge` com a chave `{orderId}-{attempt}`.
6. O Cashier registra a resposta, `OrderPaid` com a referência do gateway ou `OrderPaymentDeclined` com o motivo, e
   salva.
7. A resposta para a tela é `{ version, payment, declineReason }`.

Um pedido feito pode ser pago enquanto está Placed, Preparing ou Completed. Pagamento e preparo são independentes, então
o barista pode começar antes de o cliente pagar. O pedido só é entregue depois de estar Paid.

<div class="deeper">

**Para ir mais fundo:** [Versões e conflitos](/pt-BR/concepts/concurrency) explica a verificação de versão do passo 2.
Código-fonte: [`PayForOrder.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PayForOrder.cs).

</div>

## Chaves de idempotência {#idempotency-keys}

Toda requisição ao gateway carrega uma chave montada a partir do id do pedido, sem traços, e de um número de tentativa:

| Requisição | Chave |
|---|---|
| Cobrança, tentativa 1 | `{orderId}-1` |
| Cobrança, tentativa 2 | `{orderId}-2` |
| Reembolso, tentativa 1 | `{orderId}-refund-1` |

O número da tentativa só avança quando o Cashier guarda uma resposta. Se o Cashier perde uma resposta, a próxima
tentativa ainda tem o mesmo número, então envia a mesma chave, e um gateway que respeita chaves não cobra de novo.

<div class="deeper">

**Para ir mais fundo:** [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica chaves de idempotência do
zero.

</div>

## Uma recusa {#a-decline}

Com `tok_decline`, o gateway falso responde Declined. O Cashier guarda `OrderPaymentDeclined` com o motivo, e o status
do pagamento do pedido vira Declined. A linha mostra **Payment declined**, e o diálogo mostra
`Declined: Card declined (test card).`

Um pedido recusado pode ser pago de novo. O próximo pagamento é a tentativa 2, com a chave `{orderId}-2` e um token
novo. Se for aprovado, o status do pagamento vira Paid e o motivo da recusa some da visão.

## Cobranças sem resposta {#unresolved-charges}

Uma cobrança cuja requisição está guardada, mas cuja resposta não está, é chamada de **não resolvida** (unresolved). O
gateway pode ou não ter ficado com o dinheiro. O Cashier não tenta adivinhar. O próximo **Take payment** ou **Cancel**
nesse pedido envia de novo a requisição guardada, com a chave guardada e o token guardado, e guarda a resposta que
receber.

Enquanto uma cobrança está sem resposta, um token novo enviado com **Take payment** é ignorado. O Cashier repete a
requisição exatamente como foi guardada, porque o gateway só promete a primeira resposta para a mesma chave e o mesmo
token.

Você pode criar uma com **Use unreachable test card**. O caixa vê "Couldn't take payment from {name}", o diálogo fecha e
a linha continua **Unpaid**. Clique em **Take payment** de novo e aperte qualquer botão: o Cashier reenvia a requisição
guardada, com o token do cartão inalcançável, e desta vez o falso aprova.

::: details Para ir mais fundo: a história da resposta perdida, passo a passo
1. O caixa clica em **Charge** para o latte do Sam. O Cashier guarda `OrderChargeRequested`, tentativa 1, com o token
   do Sam.
2. O Cashier chama o gateway com a chave `{orderId}-1`. O gateway fica com o dinheiro e envia Approved.
3. A API do Cashier trava antes de guardar a resposta. A tela mostra um erro. A linha do Sam ainda diz **Unpaid**,
   porque a visão só muda quando uma resposta é guardada.
4. O caixa clica em **Take payment** na linha do Sam e cobra de novo. O Cashier carrega o pedido e encontra a
   tentativa 1 sem resposta.
5. O Cashier envia de novo a requisição guardada, com a chave `{orderId}-1` e o token guardado. O token deste clique
   não é usado.
6. O gateway reconhece a chave e responde Approved de novo, sem cobrar uma segunda vez.
7. O Cashier guarda `OrderPaid` para a tentativa 1. O Sam pagou uma vez.

Existe um segundo caso. Se a primeira chamada nunca chegou ao gateway, porque o processo parou logo depois de salvar a
requisição, a repetição do passo 5 é a primeira cobrança que o gateway vê. De um jeito ou de outro, o Sam paga uma vez.

Um cancelamento segue o mesmo caminho. [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) explica
por que ele resolve a cobrança antes de cancelar.
:::

## Quando o andamento do Barista chega ao mesmo tempo {#when-barista-s-progress-lands-at-the-same-time}

Entre o passo 2 e o passo 6 de uma chamada de pagamento, a mensagem de início ou de conclusão do Barista pode adicionar
um evento ao mesmo pedido. Aí salvar a resposta falha com um conflito, mesmo que o gateway já tenha respondido.

O Cashier não joga essa resposta fora. Ele recarrega o pedido na revisão mais recente. Se o pedido ainda estiver
esperando a resposta desta tentativa, o Cashier registra a resposta na revisão mais recente e salva de novo. Ele tenta
até 3 salvamentos no total. Se outra requisição ou um cancelamento já registrou esta tentativa, ou se os 3 salvamentos
derem conflito, a tela recebe um 409.

::: details Para ir mais fundo: por que recarregar é seguro aqui
Normalmente o Cashier nunca recarrega pelas costas da tela, porque a versão da tela é o que prova que o caixa viu o
pedido atual. Aqui a decisão já foi tomada na versão da tela, porque a requisição de cobrança foi salva naquela versão.
A resposta do gateway é um fato sobre aquela requisição, não uma nova decisão. `Order.AwaitsPayment` verifica se o
pedido recarregado ainda espera exatamente esta tentativa antes de o Cashier registrar a resposta. O limite é a
constante `MaxSaves = 3` em `PayForOrderHandler`, o mesmo limite que o andamento do Barista usa.
:::

## Quando o gateway lança uma exceção {#when-the-gateway-throws}

Se o gateway não pode ser alcançado, `Charge` lança uma exceção. A requisição termina com HTTP 500, e o único evento
novo é o `OrderChargeRequested` guardado. A linha mantém o status de pagamento antigo. O próximo **Take payment** ou
**Cancel** repete a requisição guardada, como descrito acima.

## Regras em resumo {#rules-at-a-glance}

| Situação | Resultado |
|---|---|
| Token em branco ou com mais de 100 caracteres | 400, antes de o pedido ser carregado |
| Pedido ainda é um carrinho, ou está Canceled, ou Abandoned | 409, `Cannot take payment for order '{id}' when it is not placed.` |
| Pedido já está Paid | 202 com `Paid` na mesma versão. Nada é cobrado. |
| Cobrança aprovada ou recusada | 202 com a nova versão, `Paid` ou `Declined`, e o motivo da recusa |
| Gateway não pode ser alcançado | 500. A requisição de cobrança fica guardada e sem resposta. |
| Remake | Nunca cobra de novo. [Remake](/pt-BR/services/cashier/remake) explica por quê. |

<div class="deeper">

**Para ir mais fundo:** [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) mostra como um pedido
pago recebe o dinheiro de volta. [API e eventos do Cashier](/pt-BR/reference/cashier) tem exemplos de requisição e
resposta.

</div>

## Saiba mais {#learn-more}

- Stripe, [Idempotent requests](https://docs.stripe.com/api/idempotent_requests)
- Wikipedia, [Tokenization (data security)](https://en.wikipedia.org/wiki/Tokenization_(data_security))
- Wikipedia, [Hexagonal architecture](https://en.wikipedia.org/wiki/Hexagonal_architecture_(software))
- Wikipedia, [Idempotence](https://en.wikipedia.org/wiki/Idempotence)
