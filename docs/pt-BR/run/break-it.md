# Quebre você mesmo

::: tip Em resumo
Ler sobre falhas é uma coisa. Provocá-las é o que faz a ideia ficar. Esta página tem cinco exercícios: parar o
RabbitMQ, parar um worker, parar uma cópia do Barista, deixar o gateway de pagamento fora de alcance e derrubar um
programa no meio de uma mensagem. Cada um diz o que fazer, o que observar no painel do Aspire e como o NCafe se
recupera quando você coloca tudo de volta.
:::

## Antes de começar {#before-you-start}

Os exercícios usam o [Aspire](/pt-BR/run/aspire), porque o painel dele consegue parar e iniciar cada peça e mostra o
que acontece lá dentro. Suba o NCafe com `aspire run`, crie um item no cardápio e faça um pedido, como mostra
[Experimente](/pt-BR/run/try-it). Depois abra três janelas lado a lado: a página do Cashier na interface web, a página
do Barista e o painel.

Para parar um resource, use o botão de parar na linha dele, na lista de resources do painel, ou a CLI a partir da raiz
do repositório:

```sh
aspire resource rabbitmq stop
aspire resource rabbitmq start
```

As duas cópias do Barista têm nomes gerados, como `barista-api-dqhqcfjn`. Copie um da lista de resources. Parar um
contêiner mantém os dados dele, porque o AppHost dá volumes de dados ao KurrentDB, ao RabbitMQ e ao Redis.

Todo exercício segue a regra de [O que acontece quando uma parte falha](/pt-BR/operations/failures): o NCafe guarda
primeiro e envia depois, tenta de novo antes de desistir e trata uma segunda cópia de qualquer coisa como inofensiva.
Fique de olho nessas três ideias.

## 1. Pare o RabbitMQ e faça um pedido {#_1-stop-rabbitmq-and-place-an-order}

**Faça.** Pare o `rabbitmq`. No Cashier, faça um pedido para `Ola`.

**Observe.**

- O pedido aparece na lista Orders do Cashier como Placed. O Cashier guardou o `OrderPlaced` no KurrentDB, e o modelo
  de leitura dele não precisa do RabbitMQ.
- A página do Barista não mostra o pedido.
- Em **Structured logs**, escolha `cashier-worker`. O relay do outbox escreve um aviso a cada tentativa, e cada espera
  é o dobro da anterior:

  ```
  Publishing OrderPlaced c396a393-… failed on delivery 0; retrying in 00:00:01.
  Publishing OrderPlaced c396a393-… failed on delivery 1; retrying in 00:00:02.
  Publishing OrderPlaced c396a393-… failed on delivery 2; retrying in 00:00:04.
  ```

**Recupere.** Inicie o `rabbitmq`. O cliente do RabbitMQ em cada programa se reconecta sozinho, a próxima tentativa do
relay passa, e a comanda da Ola aparece na página do Barista. Quando testamos, isso levou uns 20 segundos.

**O que isso mostra.** O clique nunca dependeu do broker. O fato foi guardado primeiro, e a mensagem saiu quando foi
possível. [O outbox](/pt-BR/concepts/outbox) explica o relay, e
[O RabbitMQ caiu](/pt-BR/operations/failures#rabbitmq-is-down) dá o calendário de novas tentativas e o que acontece
depois de meia hora.

## 2. Pare um worker {#_2-stop-a-worker}

**Faça.** Pare o `cashier-worker`. Faça um pedido para `Pia` e depois recarregue a página do Cashier.

**Observe.** O pedido da Pia não está na lista Orders do Cashier, e a página do Barista também não o mostra. Um só
programa preenche o modelo de leitura do Cashier e envia as mensagens dele, e esse programa está parado. A API do
Cashier respondeu ao clique mesmo assim, porque ela só guarda o evento.

**Recupere.** Inicie o `cashier-worker`. Em poucos segundos o pedido da Pia está nas duas páginas. A projeção do worker
continuou depois do seu checkpoint no Redis, e o relay continuou de onde o seu grupo de assinatura no KurrentDB tinha
parado. Nada se perdeu, e nada foi enviado duas vezes.

**O que isso mostra.** Os workers podem ficar parados quanto tempo quiserem. Os eventos esperam no KurrentDB.
[Workers](/pt-BR/services/workers) explica as duas tarefas de cada worker.

## 3. Pare uma cópia do Barista, depois as duas {#_3-stop-a-barista-copy-then-both}

**Faça.** Pare uma das duas linhas `barista-api`. Faça um pedido para `Quin`.

**Observe.** A comanda do Quin aparece na página do Barista. O RabbitMQ entregou a mensagem à cópia que continua
rodando. Abra o trace do pedido, como mostra [Olhe por dentro](/pt-BR/run/look-inside#follow-one-order-in-a-trace): os
spans do `barista-api` mostram o nome da cópia que está rodando. Uma página do Barista cuja conexão ao vivo passava pela
cópia parada mostra **Reconnecting…** por um instante.

**Depois.** Pare a segunda cópia também e faça mais um pedido. O Cashier continua funcionando, mas a página do Barista
não consegue carregar os pedidos. Abra a página de gerenciamento do RabbitMQ pela linha `rabbitmq`: a fila
`barista-service.cashier.order_placed_message` tem uma mensagem pronta e nenhum consumidor.

**Recupere.** Inicie qualquer uma das cópias. Ela pega a mensagem que esperava, e a comanda aparece em todas as páginas
do Barista abertas.

**O que isso mostra.** As cópias de um serviço dividem uma fila, então uma pode parar sem ninguém perceber, e a fila
guarda o trabalho enquanto nenhuma está rodando. [Duas instâncias do Barista](/pt-BR/services/barista/replicas) explica
a montagem.

## 4. Deixe o gateway de pagamento fora de alcance {#_4-make-the-payment-gateway-unreachable}

O gateway de pagamento falso tem um cartão de teste para isso: a primeira cobrança com ele falha como se o gateway
estivesse fora de alcance. [Pagamento](/pt-BR/services/cashier/payment#the-fake-gateway-and-its-test-cards) lista os
cartões de teste.

**Faça.** Faça um pedido, abra **Take payment** e clique em **Use unreachable test card**.

**Observe.**

- O Cashier mostra "Couldn't take payment from {name}", fecha o diálogo e recarrega os pedidos. A linha continua
  **Unpaid**.
- Em **Traces**, o trace mais recente aparece marcado como erro. O gateway do próprio NCafe, o programa na frente
  das APIs, respondeu 500 porque a API do Cashier falhou, e o círculo vermelho em `POST /orders/pay` é a exceção, que
  você pode selecionar para ler.
- A gravação no KurrentDB dentro dessa requisição não falhou. O Cashier guardou `OrderChargeRequested` antes de chamar o
  gateway de pagamento, então ele sabe que tentou uma cobrança e não tem resposta para ela.

![Um pagamento que falhou no painel do Aspire: o span do gateway, a chamada que ele encaminhou e a requisição POST /orders/pay da API do Cashier aparecem como erro, e a gravação no KurrentDB dentro da requisição deu certo](/images/aspire-trace-error.png)

**Recupere.** Abra **Take payment** de novo e clique em qualquer botão. O Cashier ignora o cartão novo e reenvia a
requisição guardada, com a mesma chave de idempotência e o token do cartão inalcançável. Desta vez o falso responde, e
o pedido fica Paid.

**O que isso mostra.** Quando uma chamada falha, você não tem como saber se o outro lado fez o trabalho. O Cashier
registra a tentativa primeiro e a repete com a mesma chave, então o cliente é cobrado uma vez só.
[Cobranças sem resposta](/pt-BR/services/cashier/payment#unresolved-charges) conta a história passo a passo, e
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services) mostra o que um sistema de verdade acrescenta em volta
dessas chamadas.

## 5. Derrube um programa no meio de uma mensagem {#_5-crash-a-program-in-the-middle-of-a-message}

Um programa que morre enquanto trata uma mensagem é o caso que mais preocupa. Também é o mais difícil de provocar à
mão, porque o Barista trata uma mensagem em poucos milissegundos. Um depurador dá o tempo de que você precisa.

**Faça.**

1. Suba o NCafe pela sua IDE em vez de `aspire run`: defina `NCafe.AppHost` como projeto de inicialização e depure.
2. Ponha um breakpoint na linha `if (result is PlaceOrderResult.Placed placed)` em
   [`CashierMessagesSubscriber.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Messaging/CashierMessagesSubscriber.cs).
   Nesse ponto o Barista já guardou a nova comanda no KurrentDB, mas ainda não confirmou a mensagem ao RabbitMQ.
3. Faça um pedido. Uma das cópias do Barista para no breakpoint.
4. No painel, abra os detalhes dessa cópia e anote o id do processo, que aparece como `executable.pid` entre as
   propriedades. Encerre esse processo pelo sistema operacional, por exemplo no Gerenciador de Tarefas ou com `kill`. A
   maioria das IDEs pausa todos os processos que está depurando quando um deles para num breakpoint, então um botão de
   parar no painel pode não responder até você continuar.
5. Continue o depurador se ele pausou os outros processos.

**Observe.** O RabbitMQ vê a conexão fechar com a mensagem sem confirmação e a entrega à outra cópia. Essa cópia tenta
guardar a comanda, descobre que o stream já existe e escreve no log:

```
Order {OrderId} was already stored before this delivery; announcing it again if still open.
```

A comanda aparece uma vez na página do Barista, não duas.

**O que isso mostra.** Uma mensagem só é confirmada depois que o trabalho dela termina, então uma queda significa
"faça de novo", e todo handler é escrito para que fazer de novo seja seguro.
[Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que o NCafe precisa esperar a mesma mensagem duas
vezes, e
[Um programa cai no meio de uma mensagem](/pt-BR/operations/failures#a-program-crashes-in-the-middle-of-a-message)
cobre os outros pontos onde uma queda pode acontecer.

<div class="deeper">

**Para ir mais fundo:** [O que acontece quando uma parte falha](/pt-BR/operations/failures) também cobre quedas do
KurrentDB e do Redis, que esta página deixa de fora porque elas param a maioria das telas.
[Mensagens em dead letter](/pt-BR/operations/dead-letters) e [Eventos estacionados](/pt-BR/operations/parked-events)
mostram os reparos para falhas que não se resolvem sozinhas.

</div>

## Saiba mais {#learn-more}

- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
- Principles of Chaos Engineering, [Principles of chaos engineering](https://principlesofchaos.org/)
