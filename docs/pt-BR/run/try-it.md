# Experimente

::: tip Em resumo
Este é um passeio guiado para quando o NCafe já estiver rodando. Você monta um cardápio, recebe um pedido e o pagamento,
prepara a bebida e a entrega. Depois testa um cartão recusado, um cancelamento com reembolso, um reembolso que falha,
um carrinho abandonado e um pedido refeito. No fim, você faz o mesmo pedido à mão pelo Swagger.
:::

## Antes de começar {#before-you-start}

Suba o NCafe de um dos quatro jeitos e abra a interface web:

| Como você subiu | Abra a interface web em |
|---|---|
| [Aspire](/pt-BR/run/aspire) | O endpoint `web-ui` no painel do Aspire |
| [Docker Compose](/pt-BR/run/docker) | `http://localhost:5000` |
| [Cada peça por conta própria](/pt-BR/run/standalone), ou Docker Compose com Vite | `http://localhost:5173` |
| [Kedgr](/pt-BR/run/kedgr), num servidor | O endereço público do ambiente, como `https://ncafe-dev.skynet.homes` |

O passeio parte de dados vazios. Se você já brincou antes, [Apague e reconstrua os dados](/pt-BR/operations/reset)
mostra como começar do zero. A barra lateral à esquerda lista as quatro estações: **Admin**, **Cashier**, **Barista** e
**Pickup**.

Esta gravação mostra o caminho principal do passeio:

![O NCafe em ação: criar e editar um produto, fazer e pagar o pedido do Sam, começar e concluir o pedido no Barista, entregar no Pickup](/images/ncafe-in-action.gif)

## 1. Monte um cardápio no Admin {#_1-make-a-menu-in-admin}

1. Clique em **Admin** na barra lateral. A página se chama **Products** e, sem dados, diz **No products yet**.
2. Clique em **New product** ou em **Create your first product**.
3. Na janela **Create product**, preencha **Name** com `Latte`, **Description** com `Espresso and steamed milk` e
   **Price** com `4.50`. Clique em **Create product**. Um toast, uma mensagem curta que aparece num canto da página, diz
   "Latte created". A linha aparece em **Menu items**.
4. Crie um segundo produto, por exemplo `Flat white` por `4.00`.
5. Teste uma edição. Clique no lápis da linha do Latte, mude o preço e clique em **Save changes**. O toast diz
   "Latte saved". O **Save changes** fica cinza até você mudar algum campo.

O formulário confere o que você digitou antes de enviar qualquer coisa. Deixe o nome vazio, ou digite o preço `0`, e
ele diz o que corrigir.

## 2. Monte e faça um pedido no Cashier {#_2-build-and-place-an-order-in-cashier}

1. Clique em **Cashier**. O cardápio mostra os seus produtos. Se aparecer **No products yet**, espere um pouco e
   recarregue a página. O Cashier mantém a sua própria cópia do cardápio, e essa cópia chega por mensagem do Admin.
2. Clique duas vezes em **Latte** e uma vez em **Flat white**. O painel **Current order** mostra duas linhas, um selo
   com "3 items" e o total. Cada clique já fica salvo no servidor.
3. Use os botões de menos e de mais numa linha para mudar a quantidade. O botão da lixeira pergunta antes "Remove
   Latte?".
4. Clique em **Place order**. A janela **Place order** pergunta "Who is this order for?" (para quem é este pedido?).
5. Digite `Sam` em **Customer name** e clique em **Place order**. Use pelo menos dois caracteres, porque o Cashier
   recusa um nome mais curto. Um toast diz "Order placed for Sam", o carrinho se esvazia e a janela **Take payment** abre.

## 3. Receba o pagamento {#_3-take-payment}

1. A janela mostra o total do Sam e quatro botões. Clique em **Charge $X**, em que $X é o total. Um toast diz "Sam paid
   $X".
2. Olhe a lista **Orders** embaixo do cardápio. A linha do Sam mostra os itens, o total, **Paid** e **Placed**.

Agora teste um cartão recusado.

1. Monte outro pedido e faça-o para `Ana`.
2. Em **Take payment**, clique em **Use declining test card**. A janela continua aberta e diz "Declined: Card declined
   (test card).".
3. Clique em **Pay later**. A linha da Ana em **Orders** mostra **Payment declined**, o motivo em vermelho e um botão
   **Take payment**.
4. Clique em **Take payment** na linha da Ana. A janela abre de novo, mostrando a recusa. Clique em **Charge $X**. O
   toast diz "Ana paid $X".

Nenhum dinheiro de verdade se move. Os cartões de teste falam com um gateway de pagamento falso dentro do Cashier.

## 4. Prepare as bebidas no Barista {#_4-make-the-drinks-in-barista}

Abra a página Barista em **duas** abas ou janelas do navegador, lado a lado. As duas veem as mesmas comandas ao vivo.

1. Nas duas abas, a pílula ao lado do título diz **Live**, e um selo diz "2 open".
2. Cada comanda mostra o cliente, há quanto tempo o pedido chegou e os itens. A comanda do Sam vem primeiro porque é a
   mais antiga.
3. Na primeira aba, clique em **Start** na comanda do Sam. As duas abas mostram um selo **Preparing**, e o **Start**
   some.
4. Vá para o **Cashier**. Em poucos segundos, a linha do Sam muda de **Placed** para **Preparing**.
5. Na segunda aba, clique em **Complete** na comanda do Sam. Essa aba mostra "Sam's order is ready", e a comanda sai
   das duas abas. A linha do Sam no Cashier passa para **Completed**.
6. Clique em **Complete** na comanda da Ana também. O **Start** é opcional.

Para ver uma comanda chegar ao vivo, deixe uma aba Barista aberta e faça um pedido novo no Cashier. A comanda aparece
sem recarregar a página, com um toast "New order · {name}".

## 5. Entregue no Pickup {#_5-hand-over-in-pickup}

1. Clique em **Pickup**. Em **Ready for pickup**, você vê Sam e Ana em letras grandes, porque os dois pedidos estão
   concluídos e pagos.
2. Clique em **Hand over** no cartão do Sam. Um toast diz "Handed over to Sam", e o cartão sai do quadro.
3. No **Cashier**, a linha do Sam agora diz **Handed over**.

Deixe a Ana no quadro por enquanto. Você vai refazer a bebida dela mais abaixo.

## Teste um cancelamento e um reembolso {#try-a-cancel-and-a-refund}

1. Faça um pedido para `Ben` e clique em **Charge $X**.
2. Na linha do Ben em **Orders**, clique em **Cancel**. A janela pergunta "Cancel Ben's order?" e diz "Barista will drop
   it. $X is refunded to the card.".
3. Clique em **Cancel order**. O **Keep order** fecharia a janela sem mudar nada.
4. O toast diz "Ben's order is canceled" com "Refunded $X.". A linha do Ben mostra **Refunded** e **Canceled**.
5. Numa aba Barista aberta, a comanda do Ben sai. Um aviso diz "Ben's order was canceled" com "Stop preparing it.".

Agora faça o reembolso falhar.

1. Faça um pedido para `Cleo`. Em **Take payment**, clique em **Use refund-failing test card**. A cobrança funciona, e
   o toast diz "Cleo paid $X".
2. Clique em **Cancel** na linha da Cleo e depois em **Cancel order**. O toast diz "Cleo's order is canceled, but the
   refund failed" com "Refund failed (test card). Retry the refund from the Orders list.".
3. A linha da Cleo mostra **Refund failed**, **Canceled**, o motivo em vermelho e um botão **Retry refund**.
4. Clique em **Retry refund**. Desta vez funciona. O toast diz "Refunded $X to Cleo", e a linha mostra **Refunded**.

O gateway falso só falha o primeiro reembolso de uma cobrança feita com esse cartão. Assim você vê os dois resultados.

## Teste cancelar um carrinho antes de fazer o pedido {#try-canceling-a-cart-before-it-is-placed}

1. No **Cashier**, clique em um ou dois produtos. Não faça o pedido.
2. Em **Current order**, clique em **Cancel order**. A janela pergunta "Cancel this order?" e diz quantos itens serão
   descartados.
3. Clique em **Cancel order**. Um toast diz "Order canceled" e o carrinho se esvazia.

O pedido nunca aparece em **Orders**, no Barista nem no Pickup. O Cashier o registra como abandonado.

## Teste refazer um pedido {#try-a-remake}

Um Remake pede ao Barista para fazer a bebida de novo, sem custo. Ele funciona num pedido que está **Completed** ou
**Handed over**.

1. Na linha da Ana, que está **Completed**, clique em **Remake**. A janela pergunta "Remake Ana's order?" e diz "Barista
   makes it again at no charge. It leaves the pickup board until it is ready again.".
2. Clique em **Remake order**. O toast diz "Ana's order is being remade".
3. A linha da Ana volta para **Placed**, ganha um selo **Remake** e continua **Paid**. A Ana sai do quadro do Pickup.
4. No Barista, a comanda da Ana volta com um selo **Remake** e um toast "Remake · Ana".
5. Clique em **Start** e depois em **Complete**. A Ana volta para o Pickup. Clique em **Hand over**.

Refaça o mesmo pedido de novo e o selo diz **Remake 2**. O pedido do Sam, já entregue, pode ser refeito do mesmo jeito.

<div class="deeper">

**Para ir mais fundo:** [A interface web](/pt-BR/services/web-ui/) explica o que cada botão envia.
[Acompanhe um pedido](/pt-BR/guide/order-flow) mostra o que acontece por trás de cada passo.

</div>

## Teste pelo Swagger {#try-it-with-swagger}

O [Swagger](https://swagger.io/tools/swagger-ui/) é uma página web que cada API serve em desenvolvimento. Ele lista os
endpoints e deixa você enviar requisições pelo navegador. Aqui você repete o passeio sem a interface web.

| Como você subiu | Admin | Cashier | Barista |
|---|---|---|---|
| Docker Compose | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` ou `5031` |
| As APIs com `dotnet run` | `http://localhost:5010/swagger` | `http://localhost:5020/swagger` | `http://localhost:5030/swagger` |
| Aspire | O endpoint da API no painel, mais `/swagger` | igual | igual |

Toda escrita num pedido que já existe envia a `version` que a última resposta deu. Cada resposta devolve a próxima. Se
você enviar uma versão antiga, a API responde 409. É a mesma regra que as telas seguem.

1. **Crie um produto no Admin.** `POST /products` responde `201` sem corpo.

   ```json
   { "name": "Latte", "description": "Espresso and steamed milk", "price": 4.5 }
   ```

2. **Encontre o produto no Cashier.** `GET /products` no Cashier lista o produto assim que a cópia do cardápio do
   Cashier o tiver. Copie o `id` dele.
3. **Crie um pedido no Cashier.** `POST /orders` responde `201` com o `id` e a `version` do pedido.

   ```json
   { "createdBy": "swagger" }
   ```

4. **Adicione itens.** `POST /orders/add-item` responde `202` com `{version, name, unitPrice}`. Envie a `version` mais
   nova a cada vez.

   ```json
   { "orderId": "<order id>", "productId": "<product id>", "quantity": 1, "version": 0 }
   ```

5. **Faça o pedido.** `POST /orders/place` responde `202` com `{version, total}`. O nome precisa ter pelo menos dois
   caracteres.

   ```json
   { "orderId": "<order id>", "customer": { "name": "Sam" }, "version": 1 }
   ```

6. **Receba o pagamento.** `POST /orders/pay` responde `202` com `{version, payment, declineReason}`. Qualquer token é
   aprovado, menos `tok_decline`. Para testar uma recusa, envie `tok_decline` primeiro e depois pague de novo com a
   `version` devolvida e outro token. Para testar um reembolso que falha mais tarde, pague com `tok_refund_fail`.

   ```json
   { "orderId": "<order id>", "paymentToken": "tok_approve", "version": 2 }
   ```

7. **Comece o pedido no Barista (opcional).** Chame `GET /orders` no Barista e encontre a comanda com o mesmo `id`. O
   Barista tem as suas próprias versões, então use a `version` que o Barista mostra. `POST /orders/started` responde
   `202` com `{version}`, a versão a enviar com o Complete.

   ```json
   { "orderId": "<order id>", "version": 0 }
   ```

8. **Conclua o pedido no Barista.** `POST /orders/prepared` com o mesmo formato de corpo e a `version` mais nova do
   Barista. Ele responde `201` sem corpo.
9. **Termine no Cashier.** Escolha uma opção:
   - **Entregue o pedido.** Chame `GET /orders/ready`, que lista o pedido assim que ele estiver concluído e pago. Envie
     a `version` dele para `POST /orders/hand-over` com `{orderId, version}`. A resposta é `202` sem corpo.
   - **Cancele o pedido.** Chame `GET /orders` e encontre a linha. Envie o `id` dela como `orderId` e a `version` dela
     para `POST /orders/cancel`. A resposta é `202` com `{version, payment, refundFailureReason}`. Se `payment` for
     `RefundFailed`, envie o mesmo `orderId` e a `version` dessa resposta para `POST /orders/refund`.
   - **Deixe o pedido Completed**, para refazê-lo no próximo passo.
10. **Refaça o pedido.** Encontre a linha no `GET /orders` do Cashier. Envie o `id` dela como `orderId` e a `version`
    dela para `POST /orders/remake`. A resposta é `202` com `{version, remake}`. O pedido volta a ser Placed, e o
    `GET /orders` do Barista o lista com o número de `remake` dele. Comece e conclua o pedido como nos passos 7 e 8, com
    a versão que o Barista mostra.

Os números de versão nos exemplos são só ilustrativos. Sempre copie os das suas próprias respostas.

<div class="deeper">

**Para ir mais fundo:** a [referência da Cashier API](/pt-BR/reference/cashier), a
[referência da Admin API](/pt-BR/reference/admin) e a [referência da Barista API](/pt-BR/reference/barista) listam
todos os endpoints e erros.

</div>

<div class="deeper">

**Para ir mais fundo:** [Quebre você mesmo](/pt-BR/run/break-it) interrompe partes do NCafe enquanto você usa e mostra como
cada falha se resolve.

</div>
