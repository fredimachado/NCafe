# Sagas

::: tip Em resumo
Um pedido no NCafe passa por dois serviços, Cashier e Barista, e cada um guarda os próprios dados. Nenhuma transação
sozinha cobre os dois. Esta página explica o two-phase commit, o jeito clássico de fazer vários bancos de dados
confirmarem juntos, e por que os serviços o evitam. Depois mostra a alternativa que o NCafe usa sem dar nome: uma saga,
uma cadeia de passos locais com ações compensatórias quando algo dá errado.
:::

## Um pedido, dois serviços {#one-order-two-services}

O Sam pede um latte. O caixa anota o pedido, recebe o dinheiro, escreve "Sam" num copo e passa para o próximo cliente.
O barista faz a bebida quando chega a vez do Sam. Ninguém tranca a caixa registradora até o latte ficar pronto, e o
caixa não fica parado esperando o barista dizer "pronto".

O NCafe funciona do mesmo jeito. O Cashier guarda o pedido no seu próprio stream no KurrentDB. O Barista guarda a sua
comanda em outro stream. Cada gravação é uma **transação local**: um append em um stream, que o KurrentDB mantém por
inteiro ou não mantém nada. Nada junta o append do Cashier e o append do Barista num só. Isso é de propósito, porque um
serviço nunca mexe nos dados de outro. [Microsserviços](/pt-BR/concepts/microservices#the-integration-rule) explica essa
regra.

Então a história inteira de um pedido, do primeiro item até a entrega, é um processo de negócio que atravessa serviços
sem uma transação compartilhada. Esta página trata de como um processo assim continua correto.

## Two-phase commit {#two-phase-commit}

A resposta clássica para "fazer vários bancos de dados concordarem" é o
[two-phase commit](https://en.wikipedia.org/wiki/Two-phase_commit_protocol) (commit em duas fases), muitas vezes
abreviado como 2PC. Um programa, o **coordenador**, faz a mudança em duas rodadas:

1. **Preparar.** O coordenador pergunta a cada banco de dados envolvido, cada um chamado de **participante**, se ele
   consegue confirmar. Cada um faz o trabalho, grava em disco, bloqueia as linhas que tocou e responde sim ou não.
2. **Confirmar.** Se todos os participantes disseram sim, o coordenador manda todos confirmarem. Se algum disse não,
   manda todos desfazerem.

Em termos de café, o caixa receberia o dinheiro do Sam mas o deixaria numa gaveta trancada, e o Sam esperaria no
balcão. Só quando o barista confirmasse "consigo fazer" o caixa diria "confirmar", e os dois terminariam juntos.

O artigo de Gregor Hohpe
[Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html),
que inspirou o NCafe, observa que nenhuma cafeteria movimentada funciona assim. A fila pararia. O software tem os mesmos
problemas:

- **Todo mundo espera.** Entre as duas rodadas, cada participante segura os seus bloqueios. Outros trabalhos que
  precisam dessas linhas também esperam.
- **Uma falha trava o resto.** Se o coordenador cai depois da rodada de preparar, os participantes não sabem se devem
  confirmar ou desfazer. Eles seguram os bloqueios até ele voltar. A Wikipedia chama o 2PC de protocolo bloqueante por
  esse motivo.
- **Todas as partes precisam estar no ar.** Uma mudança com 2PC precisa da resposta de cada participante. No NCafe, o
  Cashier continua recebendo pedidos com o Barista parado. Com 2PC, um Barista parado pararia o caixa.
- **Muitos sistemas não podem participar.** Um gateway de pagamento, um serviço web de outra empresa ou um message
  broker em geral não oferecem jeito de entrar num two-phase commit. E alguns passos não dá para segurar: depois que a
  bebida está feita, nenhum rollback a desfaz.

Por esses motivos, serviços donos dos próprios dados quase nunca usam 2PC entre si. Eles usam sagas.

## Como uma saga funciona {#how-a-saga-works}

Uma **saga** é um processo de negócio feito de transações locais. Cada passo confirma em um serviço, sozinho, e depois
dispara o próximo passo, normalmente com uma mensagem. O nome vem de um artigo de 1987 de Hector Garcia-Molina e
Kenneth Salem sobre transações longas em bancos de dados. O [microservices.io](https://microservices.io/patterns/data/saga.html)
descreve o padrão para serviços.

Uma saga abre mão de uma coisa que uma transação promete: os passos não acontecem todos de uma vez. Outros leitores
podem ver o processo pela metade, por exemplo um pedido feito mas ainda não pago. Em troca, nenhum passo espera
outro serviço, e cada serviço pode parar sem parar os outros.

Quando um passo posterior falha ou o cliente muda de ideia, a saga não pode desfazer os passos anteriores, porque eles
já foram confirmados. Ela executa uma **ação compensatória**: um passo novo que compensa um anterior. Um reembolso não
apaga a cobrança. As duas ficam registradas, e juntas deixam o cliente com o dinheiro dele.
O [padrão Compensating Transaction da Microsoft](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction)
descreve isso.

O [padrão Saga](https://learn.microsoft.com/azure/architecture/patterns/saga) da Microsoft divide os passos de uma saga
em três tipos. O pedido do NCafe tem o primeiro, e a entrega dele chega perto do segundo:

| Tipo | Significado | No NCafe |
|---|---|---|
| Compensável | Pode ser compensado depois | Fazer o pedido e pagar. Um cancelamento e um reembolso compensam esses passos. |
| Pivô | O ponto sem volta: depois dele, a saga só anda para a frente | A entrega é o que chega mais perto. O Cashier recusa cancelar um pedido entregue com `409 Conflict`. |
| Repetível | Vem depois do pivô e é seguro repetir até dar certo | Nenhum. Nada no NCafe precisa acontecer depois da entrega. |

A entrega não é um pivô de verdade. Se o cliente traz a bebida de volta, um [remake](/pt-BR/services/cashier/remake)
devolve o pedido para Placed, e um cancelamento então devolve o dinheiro.
[Cancelar depois de um remake](/pt-BR/services/cashier/remake#cancel-after-a-remake) mostra esse caminho.

O artigo de Hohpe usa palavras de café para as mesmas ideias: um **write-off** (dar como perda) joga a bebida fora, um
**retry** (nova tentativa) faz de novo e uma **compensation** (compensação) devolve o dinheiro.
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund#undoing-what-already-happened) mostra como o NCafe
usa as três.

## A saga do pedido no NCafe {#ncafe-s-order-saga}

Aqui está o caminho do pedido como uma saga. Cada caixa é uma transação local em um serviço, com o evento que ela
guarda. As setas cheias são o caminho normal. As setas pontilhadas são o caminho de compensação quando o caixa cancela.

```mermaid
flowchart TB
  subgraph Cashier
    P["Fazer o pedido<br/>OrderPlaced"]
    Pay["Receber pagamento<br/>OrderPaid"]
    C["Pronto<br/>OrderCompleted"]
    H["Entregar<br/>OrderHandedOver"]
    X["Cancelar<br/>OrderCanceled"]
    R["Reembolsar, se pago<br/>OrderRefunded"]
  end
  subgraph Barista
    T["Comanda<br/>OrderPlaced"]
    M["Start, Complete<br/>OrderPrepared"]
    D["Descartar a comanda<br/>OrderCanceled"]
  end
  P --> Pay
  P -- "OrderPlacedMessage" --> T
  T --> M
  M -- "OrderPreparedMessage" --> C
  Pay --> H
  C --> H
  P -. "o caixa cancela" .-> X
  X -.-> R
  X -. "OrderCanceledMessage" .-> D
```

Os passos em palavras:

1. O Cashier guarda `OrderPlaced`. O relay do outbox no `cashier-worker` publica `OrderPlacedMessage`.
2. O Barista guarda o seu próprio `OrderPlaced` e mostra a comanda. Um barista inicia e conclui a comanda, e o Barista
   guarda `OrderPreparationStarted` e `OrderPrepared`. O `barista-worker` envia os dois de volta como mensagens.
3. O Cashier guarda `OrderPreparationStarted` e `OrderCompleted`.
4. O pagamento pode acontecer a qualquer momento antes da entrega. O Cashier guarda `OrderChargeRequested`, depois
   `OrderPaid` ou `OrderPaymentDeclined`.
5. Quando o pedido está Completed e Paid, o caixa o entrega, e o Cashier guarda `OrderHandedOver`.

O caminho de compensação pode começar a qualquer momento antes da entrega. O Cashier guarda `OrderCanceled` e, se o
pedido estava pago, reembolsa o cartão na mesma requisição e guarda `OrderRefunded` ou `OrderRefundFailed`. O relay
publica `OrderCanceledMessage`, e o Barista guarda o seu próprio `OrderCanceled` e descarta a comanda. Se o barista já
fez a bebida, o café a dá como perda.

Nenhum passo desta saga espera outro serviço. Toda mensagem vem de um evento que foi guardado antes, pelo
[outbox](/pt-BR/concepts/outbox), e todo receptor é [idempotente](/pt-BR/concepts/idempotency), então uma mensagem
repetida não muda nada.

<div class="deeper">

**Para ir mais fundo:** [Acompanhe um pedido](/pt-BR/guide/order-flow) conta a mesma história do lado do café, e
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) detalha a compensação.

</div>

## Coreografia e orquestração {#choreography-and-orchestration}

Há dois jeitos de decidir quem leva uma saga para o próximo passo.

**Coreografia** (choreography). Cada serviço escuta mensagens e conhece a sua parte, como dançarinos que sabem a
coreografia. Ninguém está no comando. Quando um serviço termina um passo, ele anuncia o que aconteceu, e quem se
importa reage.

**Orquestração** (orchestration). Um componente, o **orquestrador**, conhece o fluxo inteiro. Ele manda um comando a
cada serviço, "faça esta bebida", espera a resposta e decide o que vem depois. Em termos de café, um gerente de salão
diz ao caixa e ao barista o que fazer e em que ordem.

O NCafe usa coreografia. O Cashier publica `OrderPlacedMessage` e não sabe quem a lê. O Barista reage abrindo uma
comanda e depois anuncia `OrderPreparedMessage`. O Cashier reage marcando o pedido como Completed. Não existe um
serviço "coordenador de pedidos" em nenhum lugar do código.

Um orquestrador costuma ser construído como um **process manager** (gerenciador de processo), um padrão do livro
[Enterprise Integration Patterns](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html).
Um process manager guarda o estado de cada processo em andamento, recebe todas as mensagens sobre ele e decide o
próximo passo a partir desse estado. Alguns frameworks chamam uma classe assim de saga. No NServiceBus, por exemplo,
uma saga é uma classe com estado que trata as mensagens de um processo.

Cada estilo tem custos:

| | Coreografia | Orquestração |
|---|---|---|
| Quem conhece o fluxo inteiro | Ninguém. Ele fica espalhado pelos handlers dos serviços. | O orquestrador. O fluxo fica num lugar só. |
| Acoplamento | Cada serviço conhece só as mensagens que lê e envia. | Todo serviço fica acoplado aos comandos do orquestrador. |
| Ver onde um processo está | Mais difícil. Você monta o quadro a partir dos dados de cada serviço ou dos traces. | Mais fácil. O orquestrador guarda o estado de cada processo. |
| Acrescentar um passo | Acrescente um ouvinte. Fácil no começo, mas o fluxo fica mais difícil de seguir à medida que cresce. | Mude o orquestrador. Um lugar para mudar, e um lugar que precisa estar certo. |
| O que pode falhar | Nenhuma parte sozinha segura o fluxo. | O orquestrador é mais um serviço para rodar e manter no ar. |

A coreografia combina com um fluxo curto e poucos serviços, que é o caso do NCafe. A orquestração compensa quando o
fluxo tem muitos passos, desvios ou prazos, porque a alternativa é um fluxo que ninguém consegue ler num lugar só.

## Onde fica o estado da saga {#where-the-saga-s-state-lives}

Uma saga precisa lembrar onde cada processo está, para decidir o que uma mensagem atrasada ou repetida significa. O
NCafe não tem um objeto de saga separado. O estado fica no agregado `Order` do Cashier, no stream `order-{id}` do
KurrentDB:

- `Status` diz onde está a bebida: New, Placed, Preparing, Completed, HandedOver, Canceled ou Abandoned.
- `Payment` diz onde está o dinheiro: Unpaid, Declined, Paid, RefundFailed ou Refunded.
- `Remake` diz qual preparo da bebida é o atual.

O Cashier começou o processo e cuida do dinheiro do cliente, então é o dono natural da história do pedido. O Barista
guarda só o que precisa para fazer bebidas: se uma comanda está aberta, concluída ou cancelada, e o número do remake.

As regras do agregado é que tornam a coreografia segura quando as mensagens chegam atrasadas ou fora de ordem:

- Uma mensagem de Start ou Complete para um pedido cancelado não muda nada. O pedido continua Canceled e o reembolso
  vale.
- Uma mensagem de andamento com um número de remake antigo é ignorada.
  [Números de remake](/pt-BR/services/cashier/remake#remake-numbers) mostra por quê.
- O Barista registra um cancelamento que chega antes do pedido, então o pedido atrasado é ignorado.
  [Quando o cancelamento chega antes do pedido](/pt-BR/services/cashier/cancel-and-refund#when-the-cancel-overtakes-the-order)
  explica isso.

Para ver onde cada saga está, você lê a visão de pedidos do Cashier no Redis. A lista Orders da página do Cashier é
essa visão na tela.

::: details Para ir mais fundo: o que esta saga não tem
Uma saga completa precisa de algumas coisas que o NCafe tem só em parte:

- **Compensações que podem falhar.** Um reembolso também pode falhar. O NCafe registra `OrderRefundFailed` e mantém um
  botão **Retry refund** na linha do pedido, para que a compensação possa ser repetida até dar certo.
- **Um jeito de parar de esperar.** Nada na saga do pedido tem limite de tempo. Um pedido não pago ou uma bebida não
  retirada fica aberto para sempre. [Processos que nunca terminam](/pt-BR/beyond/deadlines) trata de prazos e
  timeouts.
- **Isolamento.** Outros leitores veem a saga pela metade. O NCafe lida com isso mostrando só o que é seguro: o quadro
  Pickup lista um pedido só quando ele está Completed e Paid.
:::

<div class="deeper">

**Para ir mais fundo:** [Processos que nunca terminam](/pt-BR/beyond/deadlines) trata do que um sistema real acrescenta
quando um passo nunca acontece, e [Consistência eventual](/pt-BR/concepts/consistency) explica por que os serviços veem
as mudanças uns dos outros um instante depois.

</div>

## Saiba mais {#learn-more}

- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
- Microsoft, [Saga design pattern](https://learn.microsoft.com/azure/architecture/patterns/saga)
- microservices.io, [Pattern: Saga](https://microservices.io/patterns/data/saga.html)
- Enterprise Integration Patterns, [Process Manager](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html)
