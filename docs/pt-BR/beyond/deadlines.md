# Processos que nunca terminam

::: tip Em resumo
Nada no NCafe expira. Um carrinho que ninguém registra, um pedido que ninguém paga, uma bebida que ninguém retira e um
reembolso que ninguém tenta de novo esperam para sempre. Esta página explica por que todo processo longo precisa de um
limite de tempo e as ferramentas de costume para isso: prazos guardados com o processo, mensagens agendadas, jobs de
varredura e reconciliação. No fim, mostra o que o NCafe tem hoje e o que acrescentaria primeiro.
:::

## Uma comanda que ninguém fecha {#a-ticket-nobody-closes}

Na hora de fechar, o gerente de um café dá uma volta pela loja. Um copo está no balcão de retirada desde as nove da
manhã. Um cliente pediu, o barista fez a bebida, e ninguém pagou. Um bilhete perto do caixa diz "reembolsar o Sam, a
maquininha estava fora do ar". Cada um desses é um trabalho que começou e nunca terminou. O gerente percebe porque olha
o relógio e o que ainda está aberto.

O software não tem um gerente dando a volta pela loja, a não ser que você construa um. O pedido do NCafe é uma
[saga](/pt-BR/concepts/sagas), um processo de negócio que só anda quando chega uma mensagem ou uma pessoa clica. Se
nenhuma das duas coisas acontece, ele espera. Por dentro, ele não consegue distinguir "lento" de "nunca".

## Por que isso importa {#why-it-matters}

Um processo que nunca termina custa mais que uma linha num banco de dados:

- **Promessas ficam sem cumprir.** Ninguém devolve o dinheiro devido ao cliente. Numa loja que reserva estoque ou segura
  uma mesa, a reserva nunca acaba.
- **As telas se enchem de trabalho velho.** Listas feitas para hoje mostram as sobras de ontem, e a equipe aprende a
  ignorá-las.
- **Ninguém percebe.** Um processo travado não gera erro nem escreve log. O primeiro sinal muitas vezes é um cliente
  que liga.

Então cada passo que espera algo de fora do serviço, uma pessoa, outro serviço ou um provedor de pagamento, precisa de
um **prazo** (deadline) e de um plano para quando ele passar. O plano é uma regra de negócio: tentar de novo,
compensar ou chamar uma pessoa.

## Prazos guardados com o processo {#deadlines-stored-with-the-process}

Um prazo pertence ao estado guardado do próprio processo, escrito quando a espera começa. "Pagar até 10h30" seria
guardado com o pedido, no mesmo evento que o registrou. Um timer que vive só na memória, como um `Task.Delay` numa
requisição, se perde quando o programa reinicia. Um prazo guardado sobrevive.

Quando o prazo passa, alguma coisa precisa perceber. As duas próximas seções mostram como. Seja quem for que perceba, a
decisão é do próprio processo, a partir do estado atual. Se o cliente pagou às 10h29 e a verificação roda às 10h30, nada
acontece. O processo guarda a decisão como um evento, então o histórico mostra por que um pedido terminou.

## Mensagens agendadas {#scheduled-messages}

Uma **mensagem agendada** (scheduled message), ou mensagem atrasada, é uma que o broker segura e entrega num horário
marcado: "às 10h30, verifique o pedido 42". O handler carrega o pedido e só age se ele ainda estiver esperando. Uma
mensagem agendada em geral não pode ser cancelada, então ela não pode causar dano quando o processo já seguiu adiante.
O NServiceBus, um framework de mensageria para .NET, constrói os seus
[timeouts de saga](https://docs.particular.net/nservicebus/sagas/timeouts) assim.

O RabbitMQ passou a maior parte da vida sem atraso embutido, então as pessoas usavam um de dois contornos:

- **O plugin delayed message exchange.** Ele acrescenta um tipo de exchange, `x-delayed-message`, que segura cada
  mensagem pelos milissegundos do seu header `x-delay`. Ele guarda as mensagens em espera em um nó só, sem cópias, e o
  seu [repositório](https://github.com/rabbitmq/rabbitmq-delayed-message-exchange) agora diz que não é mais mantido.
- **TTL e dead-lettering.** Uma mensagem espera numa fila sem consumidores, com um
  [tempo de vida](https://www.rabbitmq.com/docs/ttl) (TTL, time to live). Quando ela expira, o RabbitMQ manda a
  mensagem como dead letter para a fila de verdade, onde um consumidor a pega. O problema é que o RabbitMQ só remove uma
  mensagem expirada quando ela chega ao começo da fila, então uma mensagem com TTL longo segura as mais curtas atrás
  dela. As equipes costumam criar uma fila de espera para cada atraso.

O RabbitMQ 4.4 acrescentou [mensagens atrasadas às quorum queues](https://www.rabbitmq.com/docs/quorum-queues). Quem
publica põe no header `x-opt-delivery-time` um horário Unix em milissegundos, e a fila segura a mensagem até lá. O NCafe
roda o RabbitMQ 4.4 com quorum queues, então poderia usar isso. Ele não usa.

No NCafe, uma mensagem agendada ainda teria de vir de um evento guardado, publicada pelo
[relay do outbox](/pt-BR/concepts/outbox), ou traria de volta o problema da escrita dupla.

## Jobs de varredura {#sweeper-jobs}

Um **job de varredura** (sweeper) é um job em segundo plano que acorda num timer, pergunta "o que está atrasado?" e
envia um comando para cada resposta. Por exemplo: a cada minuto, achar os pedidos Placed, Unpaid e com mais de 30
minutos. O [padrão Scheduler Agent Supervisor](https://learn.microsoft.com/azure/architecture/patterns/scheduler-agent-supervisor)
da Microsoft chama essa parte de supervisor: ela varre o estado guardado atrás de passos cujo horário "concluir até" já
passou.

Um job de varredura muitas vezes é o melhor primeiro passo:

- Ele não precisa de nenhum recurso do broker.
- Ele também acha trabalho que começou antes de a regra existir. Uma mensagem agendada só existe para os processos que
  agendaram uma.
- Você vê o que ele vai fazer rodando a consulta dele.

Ele também tem custos. Ele age até um intervalo atrasado. A consulta fica mais lenta à medida que os dados crescem. Duas
cópias podem rodar ao mesmo tempo, então cada comando precisa ser [idempotente](/pt-BR/concepts/idempotency) e levar a
versão que espera, como [Versões e conflitos](/pt-BR/concepts/concurrency) explica. E um job de varredura em geral lê um
[modelo de leitura](/pt-BR/concepts/projections), que fica um instante atrasado. Ele pode ver um pedido como não pago
logo depois de ele ser pago, então o comando precisa conferir o agregado, não confiar na lista.

## Reconciliação {#reconciliation}

Alguns problemas só aparecem quando você compara os seus registros com os de outra pessoa. Um **job de reconciliação**
busca de tempos em tempos o relatório de um sistema de fora, como a lista de cobranças e reembolsos do dia de um
provedor de pagamento, e compara linha por linha com os seus próprios registros. O
[relatório de reconciliação de repasses](https://docs.stripe.com/reports/payout-reconciliation) do Stripe é um desses
relatórios.

Cada diferença é corrigida automaticamente ou vai para uma lista que uma pessoa confere:

- O provedor cobrou um cartão, mas o seu registro não tem resposta, porque a requisição deu timeout. Registre a
  resposta.
- O seu registro diz que um reembolso é devido, mas o provedor já reembolsou. Registre o reembolso.
- Os valores são diferentes. Uma pessoa olha, porque algo está errado no código ou no provedor.

Os timeouts pegam processos que pararam. A reconciliação pega registros que estão errados, o que nenhum timeout vê.

## Onde o NCafe está hoje {#where-ncafe-stands-today}

Nada na lógica de negócio do NCafe tem limite de tempo. Não há prazo, mensagem agendada, job de varredura nem
reconciliação. Os timers que o NCafe tem são da infraestrutura: o
[backoff de novas tentativas](/pt-BR/concepts/outbox#when-publishing-fails) do relay do outbox, a espera de 10 segundos
pela confirmação do RabbitMQ numa publicação e as novas tentativas dos consumidores. Eles mantêm as mensagens andando.
Nenhum deles encerra um pedido.

| Esperando por | O que acontece hoje |
|---|---|
| Um carrinho ser registrado | O carrinho é um pedido no status New, no seu próprio stream `order-{id}`. Ele nunca chega ao Redis, e a página do Cashier o guarda só na memória do navegador. Recarregue a página e a tela o esquece, mas o stream continua sendo um carrinho para sempre. Só **Cancel order** o abandona. |
| Pagamento | O Barista nunca fica sabendo do dinheiro, então faz a bebida mesmo assim. O quadro Pickup lista só pedidos Completed e Paid, e a API se recusa a entregar um pedido não pago. A lista Orders mostra os 20 pedidos mais novos, então um pedido antigo não pago some da tela. Nada o cancela. |
| Retirada | Um pedido Completed e Paid fica no quadro Pickup até alguém clicar em **Hand over**, não importa a idade. |
| Um reembolso | **Refund due** e **Refund failed** ficam na lista Orders qualquer que seja a idade, com **Retry refund**. Nada tenta de novo em segundo plano, como diz [O que acontece quando uma parte falha](/pt-BR/operations/failures#the-payment-gateway-cannot-be-reached). |
| A resposta de uma cobrança | Uma [cobrança sem resposta](/pt-BR/services/cashier/payment#unresolved-charges) continua sem resposta até o próximo **Take payment** ou **Cancel** naquele pedido. |

Para uma demonstração, é uma escolha razoável. A pessoa no balcão vê a maioria desses casos na tela, e os dados do NCafe
podem ser apagados a qualquer momento. [O que é o NCafe?](/pt-BR/guide/what-is-ncafe) explica o escopo dele.

## O que o NCafe acrescentaria primeiro {#what-ncafe-would-add-first}

::: warning Não existe
Nada nesta seção existe no NCafe. Ela esboça o que um café de verdade acrescentaria, em ordem.
:::

1. **Tentar de novo os reembolsos pendentes.** Um job em segundo plano no Cashier rodaria a cada minuto, mais ou menos,
   e leria a visão de pedidos no Redis atrás de pedidos Canceled e ainda Paid, o caso do
   [reembolso pendente](/pt-BR/services/cashier/cancel-and-refund#refund-due). Para cada um, rodaria o mesmo código de
   `POST /orders/refund`, na versão atual do pedido. Nenhuma resposta foi guardada, então o número da tentativa não
   avançou e o job envia a mesma chave de idempotência. Um gateway que já reembolsou responde com o primeiro resultado
   e não paga mais nada. Depois de algumas tentativas sem sucesso, o job avisaria uma pessoa. **Refund failed** ficaria
   com uma pessoa, porque o gateway recusou aquele reembolso e uma nova tentativa é uma requisição nova, com a próxima
   chave. Hoje o gateway falso vive dentro da API do Cashier, então o job rodaria ali.
2. **Expirar pedidos não pagos.** Um prazo, como 30 minutos depois do registro, seria guardado com o pedido ou
   calculado a partir de `PlacedAt`, que a visão de pedidos já guarda. Um job de varredura enviaria o cancelamento que
   já existe para cada pedido atrasado que ainda estivesse Unpaid. Esse comando já faz a parte difícil. Ele resolve
   antes uma cobrança sem resposta, reembolsa se a resposta foi Approved e avisa o Barista para descartar a comanda. O
   café ainda precisa decidir o que fazer com uma bebida que já está pronta.
3. **Abandonar carrinhos antigos.** Os carrinhos não estão no Redis, então isso precisa antes de uma pequena visão dos
   carrinhos abertos, preenchida a partir do stream `$ce-order`. Depois um job de varredura envia o mesmo cancelamento,
   que guarda `OrderAbandoned`.
4. **Reconciliar com o gateway.** Com um provedor de pagamento de verdade, um job diário compararia o relatório dele
   com os eventos `OrderPaid`, `OrderRefunded` e `OrderRefundFailed` do Cashier. O gateway falso não guarda relatório,
   então hoje não há com o que comparar.

Bebidas não retiradas precisam mais de uma regra de negócio que de código. Um café poderia listá-las na hora de fechar
para a equipe decidir.

::: details Para ir mais fundo: como deixar um timeout seguro
Um timeout chega na hora que quiser, então ele disputa com todo o resto:

- **Confira o estado, não o timer.** O handler carrega o agregado e não faz nada se o processo já seguiu adiante.
- **Espere uma versão.** O comando leva a versão que leu. Se um pagamento chega no mesmo instante, uma das duas
  escritas recebe um conflito e tenta de novo com o estado novo.
- **Torne-o repetível.** Um job de varredura pode rodar duas vezes e uma mensagem agendada pode chegar duas vezes. A
  segunda execução não pode mudar nada.
- **Controle o relógio nos testes.** Os handlers de comando do Cashier já recebem um
  [`TimeProvider`](https://learn.microsoft.com/dotnet/standard/datetime/timeprovider-overview), e os testes deles usam
  `FakeTimeProvider`. Uma regra de prazo escrita do mesmo jeito pode ser testada adiantando o relógio, em vez de
  esperar.
:::

<div class="deeper">

**Para ir mais fundo:** [Sagas](/pt-BR/concepts/sagas) explica o processo que esses prazos fechariam, e
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) mostra o código que um job de reembolso
reaproveitaria.

</div>

## Saiba mais {#learn-more}

- Microsoft, [Scheduler Agent Supervisor pattern](https://learn.microsoft.com/azure/architecture/patterns/scheduler-agent-supervisor)
- Particular Software, [Saga timeouts](https://docs.particular.net/nservicebus/sagas/timeouts)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues), a seção sobre mensagens atrasadas
- Stripe, [Payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation)
