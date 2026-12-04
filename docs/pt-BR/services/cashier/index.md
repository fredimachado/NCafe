# Cashier

::: tip Em resumo
O Cashier cuida do balcão. Ele é dono de cada pedido desde o primeiro toque no cardápio até o cliente ir embora com o
copo: o carrinho, o pagamento, um cancelamento com reembolso, um remake gratuito e a entrega. Esta página mostra as
partes do Cashier, a vida de um pedido e como as peças se encaixam, com links para uma página sobre cada assunto.
:::

## O que o Cashier faz {#what-cashier-does}

Pense na pessoa do caixa em um café. Ela anota o pedido, recebe o dinheiro, passa o pedido para os baristas e entrega o
copo quando ele fica pronto. Ela nunca prepara a bebida.

O serviço Cashier do NCafe faz os mesmos trabalhos. Ele é dono de:

- **Pedidos.** Cada pedido é uma lista de eventos no [KurrentDB](https://www.kurrent.io/), o event store, em um stream
  chamado `order-{id}`. Um stream é a lista ordenada de eventos que pertence a uma coisa.
- **A visão dos pedidos.** Uma cópia pronta para leitura de cada pedido feito, no [Redis](https://redis.io/), na chave
  `cashier:order`. A lista Orders e o quadro Pickup leem essa cópia.
- **Sua própria cópia do cardápio.** Produtos copiados das mensagens do Admin, em `cashier:product`.
- **Pagamento.** Cobranças e reembolsos, por meio de um gateway de pagamento.

O Barista prepara as bebidas. O Cashier e o Barista nunca chamam um ao outro. Eles só trocam mensagens pelo
[RabbitMQ](/pt-BR/concepts/messaging).

## Três projetos {#three-projects}

O código do Cashier fica em [`src/Cashier`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier). Como todo
serviço do NCafe, ele é dividido em três projetos, seguindo a [Clean Architecture](/pt-BR/concepts/clean-architecture).

| Projeto | O que contém | Roda como |
|---|---|---|
| [`NCafe.Cashier.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain) | As regras de negócio. O agregado `Order`, seus eventos, os comandos e consultas, a visão dos pedidos, a interface do gateway de pagamento e o mapper do outbox. Nenhum código de banco de dados ou de rede. | Uma biblioteca |
| [`NCafe.Cashier.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api) | Os endpoints HTTP, os consumidores das mensagens do Admin e do Barista, e o gateway de pagamento falso. | `cashier-api`, porta 5020 quando roda sozinho |
| [`NCafe.Cashier.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker) | A projeção dos pedidos e o relay do outbox. | `cashier-worker`, porta 5025 quando roda sozinho |

Um **agregado** é um objeto de negócio que protege as próprias regras, aqui um único pedido. Toda mudança nele passa por
um dos seus métodos, e cada método ou recusa ou registra um evento.

<div class="deeper">

**Para ir mais fundo:** [Workers](/pt-BR/services/workers) explica por que a projeção e o relay rodam separados da API.
[API e eventos do Cashier](/pt-BR/reference/cashier) lista todos os endpoints, eventos e configurações.

</div>

## A vida de um pedido {#the-life-of-an-order}

Um pedido tem dois status separados. O **status do pedido** diz onde está a bebida. O **status do pagamento** diz onde
está o dinheiro. Um pedido fica pronto para retirada quando está Completed e Paid, não importa o que aconteceu
primeiro.

```mermaid
stateDiagram-v2
  [*] --> New: cria o carrinho
  New --> Placed: faz o pedido
  New --> Abandoned: cancela
  Placed --> Preparing: Barista inicia
  Placed --> Completed: Barista conclui
  Preparing --> Completed: Barista conclui
  Completed --> HandedOver: entrega, se Paid
  Placed --> Canceled: cancela
  Preparing --> Canceled: cancela
  Completed --> Canceled: cancela
  Completed --> Placed: remake
  HandedOver --> Placed: remake
  Abandoned --> [*]
  Canceled --> [*]
```

New é o carrinho. Abandoned e Canceled são finais. Um remake manda um pedido pronto de volta para Placed, para que o
Barista o prepare de novo.

```mermaid
stateDiagram-v2
  [*] --> Unpaid
  Unpaid --> Paid: cobrança aprovada
  Unpaid --> Declined: cobrança recusada
  Declined --> Paid: próxima cobrança aprovada
  Paid --> Refunded: pedido cancelado, reembolso funciona
  Paid --> RefundFailed: pedido cancelado, reembolso falha
  RefundFailed --> Refunded: nova tentativa funciona
```

Um pedido recusado pode ser cobrado de novo, e um reembolso que falhou pode ser tentado de novo. Reembolsos só acontecem
em um pedido cancelado.

<div class="deeper">

**Para ir mais fundo:** [Pagamento](/pt-BR/services/cashier/payment),
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund), [Remake](/pt-BR/services/cashier/remake) e
[Retirada](/pt-BR/services/cashier/pickup) seguem, cada um, um caminho por esses diagramas.

</div>

## O carrinho {#the-cart}

O carrinho é um pedido no status New. A página Cashier o monta com quatro requisições:

1. `POST /orders` cria o carrinho. O Cashier armazena `OrderCreated` e responde com o `id` e a `version` do novo
   pedido. A requisição precisa de um valor `createdBy`. A interface web envia `cashier-1`.
2. `POST /orders/add-item` adiciona um produto. O Cashier procura o produto na sua própria cópia do cardápio, então o
   produto precisa existir lá e não pode estar apagado. A quantidade precisa ser pelo menos 1. O Cashier armazena
   `OrderItemAdded` com o nome e o preço do produto, e responde com a nova versão e o nome e o preço unitário da linha.
3. `POST /orders/remove-item` tira unidades de uma linha. A quantidade precisa ser pelo menos 1, o produto precisa
   estar no pedido, e você não pode tirar mais unidades do que a linha tem. O Cashier armazena `OrderItemRemoved`.
4. `POST /orders/place` faz o pedido para um cliente. O Cashier tira os espaços das duas pontas do nome, que então
   precisa ter pelo menos 2 caracteres. O pedido precisa ter pelo menos um item. O Cashier armazena `OrderPlaced` com
   uma cópia de cada linha e o total.

Itens só podem ser adicionados ou removidos enquanto o pedido está New. Depois que ele é feito, as linhas ficam fixas.

Se um produto já está no pedido, adicionar mais dele mantém o nome e o preço com que a linha foi adicionada pela
primeira vez. Uma mudança de preço no Admin afeta só as linhas novas.
[Catálogo de produtos](/pt-BR/services/cashier/catalog) explica por quê.

O carrinho nunca aparece no Redis. A visão dos pedidos começa quando o pedido é feito, então a página Cashier guarda o
carrinho a partir das respostas a essas requisições.

## Como funciona cada gravação vinda da tela {#how-every-screen-write-works}

Dois caixas podem olhar o mesmo pedido em duas telas. Se os dois clicarem ao mesmo tempo, um deles agiu sobre dados
velhos. O NCafe impede isso com uma **versão**, o número do último evento no stream do pedido. O primeiro evento é o
número 0.

Toda requisição que muda um pedido existente envia a última versão que a tela viu. A API do Cashier então faz quatro
coisas:

1. **Carrega naquela versão.** Ela lê os eventos do pedido e reconstrói o pedido. Se o stream já passou da versão que a
   tela enviou, ela responde com o [código de status HTTP](/pt-BR/concepts/http-apis) `409 Conflict` e o tipo de
   problema `/problems/version-conflict`, um rótulo curto no corpo do erro que diz que tipo de erro aconteceu.
2. **Decide.** Ela chama um método do agregado `Order`, como `PlaceOrder`. O método verifica as regras e ou recusa ou
   registra um novo evento.
3. **Adiciona.** Ela adiciona o novo evento ao stream, dizendo ao KurrentDB em qual revisão espera que o stream esteja.
   Se outra gravação entrou no meio, o KurrentDB recusa, e a API responde 409 do mesmo jeito.
4. **Devolve a nova versão.** A tela envia essa versão na próxima gravação.

```mermaid
sequenceDiagram
  actor Screen as Página Cashier
  participant API as API do Cashier
  participant K as KurrentDB
  Screen->>API: POST /orders/place com version 1
  API->>K: lê os eventos deste pedido
  API->>API: reconstrói o pedido, confere se está na versão 1
  API->>API: PlaceOrder verifica as regras, registra OrderPlaced
  API->>K: adiciona OrderPlaced, esperando a revisão 1
  K-->>API: o stream agora está na revisão 2
  API-->>Screen: 202 com version 2 e o total
```

Uma requisição sem `version` é recusada com 400. Uma requisição para um pedido que não existe recebe 404.

::: details Para ir mais fundo: onde isso fica no código
Os handlers chamam `IRepository.GetById<Order>(id, version)`, que lança `AggregateConflictException` quando o stream
está em outra revisão. `IRepository.Save` adiciona na revisão em que o agregado foi carregado, e transforma o erro de
versão esperada errada do KurrentDB na mesma exceção. A camada HTTP mapeia isso para 409 com
`type: /problems/version-conflict`. As recusas do domínio, como fazer um pedido vazio, também são 409, com o tipo de
problema padrão e o próprio motivo. Os records de comando marcam `Version` com `[JsonRequired]`, então uma versão
ausente dá 400 em vez de uma gravação na revisão 0.

O código ainda diz `EventStore` em nomes de tipos e de configurações, porque o KurrentDB se chamava EventStoreDB.
:::

<div class="deeper">

**Para ir mais fundo:** [Versões e conflitos](/pt-BR/concepts/concurrency) explica essa verificação do zero.
[Event sourcing](/pt-BR/concepts/event-sourcing) explica como reconstruir um pedido a partir dos seus eventos.

</div>

## Andamento vindo do Barista {#progress-from-barista}

Quando um barista clica em **Start**, o Barista envia `OrderPreparationStartedMessage` ao Cashier. Quando o barista
clica em **Complete**, ele envia `OrderPreparedMessage`. O Cashier registra cada etapa como um evento no seu próprio
stream do pedido, `OrderPreparationStarted` ou `OrderCompleted`, com o horário do Barista.

Três regras tornam isso seguro quando as mensagens chegam atrasadas, duplicadas ou fora de ordem:

- **Só para a frente.** Dentro de um preparo, um pedido anda para a frente de Placed para Preparing, Completed e
  HandedOver. Uma mensagem sobre uma etapa que o pedido já alcançou ou passou não muda nada. As duas mensagens viajam
  em duas filas, então a conclusão pode chegar antes do início. O pedido então vai direto de Placed para Completed.
- **Números de remake.** Cada mensagem carrega `Remake`, o número do preparo que ela relata. Uma mensagem sobre um
  preparo anterior não muda nada. Um número maior do que qualquer um que o Cashier pediu significa que a mensagem está
  quebrada, então o consumidor a separa em uma [fila de dead letters](/pt-BR/operations/dead-letters), uma fila lateral
  para mensagens que não puderam ser tratadas.
- **Sem versão da tela.** Uma mensagem não foi decidida em uma tela, então não há versão para conferir. Em vez disso, o
  Cashier carrega o pedido na revisão mais recente. Se outra gravação chegar antes, ele recarrega e tenta de novo, até
  3 vezes. Depois disso, as novas tentativas do próprio consumidor assumem.

Andamento em um pedido cancelado não muda nada. A bebida é dada como perdida.

::: details Para ir mais fundo: as regras exatas
O `BaristaMessagesSubscriber` transforma as mensagens em `RecordOrderPreparing` e `RecordOrderCompleted`. Os dois rodam
`OrderProgress.Record`, que chama `IRepository.GetLatest<Order>` e depois `Order.StartPreparation` ou `Order.Complete`.

| Status do pedido | `StartPreparation` | `Complete` |
|---|---|---|
| Placed | registra `OrderPreparationStarted` | registra `OrderCompleted` |
| Preparing | nenhuma mudança | registra `OrderCompleted` |
| Completed, HandedOver, Canceled | nenhuma mudança | nenhuma mudança |
| New ou Abandoned | recusado, vai para dead letter | recusado, vai para dead letter |

Uma mensagem para um pedido desconhecido também vai para dead letter. Quando nada muda, o Cashier registra no log
`Order {OrderId} is already {Status} at remake {Remake}; the message changes nothing.` e o consumidor confirma (ack) a
mensagem.
:::

<div class="deeper">

**Para ir mais fundo:** [Remake](/pt-BR/services/cashier/remake) explica os números de remake.
[Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que um handler precisa lidar com a mesma mensagem
duas vezes.

</div>

## A visão dos pedidos e as duas consultas {#the-order-view-and-the-two-queries}

O `cashier-worker` lê todos os eventos dos streams de pedidos do Cashier e mantém a visão dos pedidos no Redis
atualizada. Isso é uma [projeção](/pt-BR/concepts/projections), uma cópia separada dos dados no formato que as telas
precisam.

- A visão começa em `OrderPlaced`. Carrinhos, inclusive os abandonados, nunca aparecem nela.
- Todo evento depois de o pedido ser feito atualiza a visão, até `OrderChargeRequested`, que não muda nenhum campo. A
  `version` da visão precisa ser igual à versão do stream, senão a próxima gravação da tela daria conflito.
- Cada pedido na visão guarda o nome do cliente, as linhas, o total, o status do pedido, o status do pagamento, os
  horários em que foi feito, pago, concluído e cancelado, o motivo de qualquer recusa ou falha de reembolso, e o número
  de remake.

Duas consultas leem a visão:

| Consulta | Endpoint | Devolve |
|---|---|---|
| `GetOrders` | `GET /orders` | Os 20 pedidos feitos mais recentemente, do mais novo para o mais antigo, mais todo pedido mais antigo que ainda deve um reembolso. |
| `GetReadyOrders` | `GET /orders/ready` | Todo pedido que está Completed e Paid, do que ficou pronto há mais tempo para o mais recente. |

Uma terceira consulta, `GetProducts` em `GET /products`, lê a cópia do cardápio.

<div class="deeper">

**Para ir mais fundo:** [CQRS](/pt-BR/concepts/cqrs) explica por que leituras e gravações usam dados diferentes.
[Retirada](/pt-BR/services/cashier/pickup) explica a lista de prontos.
Código-fonte: [`OrderProjection.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Projections/OrderProjection.cs).

</div>

## O que o Cashier conta ao Barista {#what-cashier-tells-barista}

A API do Cashier nunca envia mensagens por conta própria. Ela só armazena eventos. O relay do outbox no
`cashier-worker` lê os eventos armazenados e pergunta ao `CashierOutboxMapper` quais deles o Barista precisa saber:

| Evento armazenado | Mensagem para o Barista |
|---|---|
| `OrderPlaced` | `OrderPlacedMessage` com o id do pedido, as linhas e o nome do cliente |
| `OrderCanceled` | `OrderCanceledMessage` com o id do pedido e o horário do cancelamento |
| `OrderRemakeRequested` | `OrderRemakeRequestedMessage` com o id do pedido, o número de remake e o horário do pedido de remake |
| Qualquer outro evento | Nada. Carrinhos, pagamentos e reembolsos ficam dentro do Cashier. |

O relay publica na **exchange** `cashier`, o ponto de entrada com nome no RabbitMQ para onde os publicadores enviam. Ele
só marca o evento como enviado depois que o RabbitMQ confirma.
Como a API nunca fala com o RabbitMQ para publicar, você pode fazer e pagar um pedido enquanto o RabbitMQ está fora do
ar.

::: details Para ir mais fundo: um `OrderPlaced` antigo sem itens
As primeiras versões do NCafe armazenavam `OrderPlaced` sem as linhas. O mapper pula um evento assim com uma linha de
log em vez de publicar um pedido vazio. `Order.PlaceOrder` recusa um pedido vazio, então só um evento antigo pode estar
sem itens.
:::

<div class="deeper">

**Para ir mais fundo:** [O outbox](/pt-BR/concepts/outbox) explica como um evento armazenado vira uma mensagem.
[Mensagens entre serviços](/pt-BR/reference/messages) lista todas as mensagens.

</div>

## Testes {#tests}

O Cashier tem três projetos de testes. Nenhum deles precisa de Docker. Eles trocam o KurrentDB, o Redis e o RabbitMQ
por fakes feitos com o [FakeItEasy](https://fakeiteasy.github.io/).

| Projeto | O que verifica |
|---|---|
| [`NCafe.Cashier.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Domain.Tests) | Testes de unidade de cada regra. `OrderTests` faz o andamento chegar em qualquer ordem e com repetição, verifica que um cancelamento e uma entrega nunca acontecem os dois, que um remake nunca cobra de novo e que um reembolso é pago no máximo uma vez. Outros testes cobrem cada handler, o mapper do outbox, a projeção e as consultas. |
| [`NCafe.Cashier.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Api.Tests) | Roda a API real em memória com [`WebApplicationFactory`](https://learn.microsoft.com/aspnet/core/test/integration-tests). Verifica códigos de status, tipos de problema e formatos de JSON, e que a API nunca chama o RabbitMQ durante uma requisição. A pasta `Contracts` guarda os [testes de contrato](/pt-BR/concepts/contract-testing) com o Admin e o Barista. |
| [`NCafe.Cashier.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Cashier/NCafe.Cashier.Worker.Tests) | Verifica que o worker roda a projeção dos pedidos e o relay do outbox, lê `$ce-order` e publica em `cashier`. |

<div class="deeper">

**Para ir mais fundo:** [Rode as verificações](/pt-BR/contributing/checks) mostra como rodar esses testes.
[Contratos de mensagens](/pt-BR/contributing/contracts) explica como mudar um contrato.

</div>

## Páginas desta seção {#pages-in-this-section}

- [Catálogo de produtos](/pt-BR/services/cashier/catalog) trata da cópia do cardápio do Cashier, mantida a partir das
  mensagens do Admin.
- [Pagamento](/pt-BR/services/cashier/payment) trata de cobrar um cartão sem nunca cobrar duas vezes.
- [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) trata de abandonar um carrinho, cancelar um
  pedido e reembolsá-lo.
- [Remake](/pt-BR/services/cashier/remake) trata de preparar uma bebida de novo sem cobrar.
- [Retirada](/pt-BR/services/cashier/pickup) trata da lista de prontos e da entrega.

## Saiba mais {#learn-more}

- Martin Fowler, [DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html)
- Microsoft, [Event sourcing pattern](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing)
- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
