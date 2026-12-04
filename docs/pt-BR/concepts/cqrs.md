# CQRS

::: tip Em resumo
O NCafe divide cada serviço em duas metades. O lado de escrita recebe comandos, verifica as regras e guarda eventos no
KurrentDB. O lado de leitura responde consultas com dados preparados no Redis, um banco de dados rápido em memória.
Essa divisão se chama CQRS. Esta página mostra como um comando e uma consulta percorrem o código, e quando um comando
carrega um pedido com `GetById` ou com `GetLatest`.
:::

## Dois tipos de solicitação {#two-kinds-of-request}

Um café recebe dois tipos de solicitação. "Um latte para Sam, por favor" muda algo, porque uma bebida precisa ser feita e
paga. "Meu latte está pronto?" não muda nada. Alguém só olha o quadro de retirada.

Software tem a mesma divisão. Um **comando** pede ao sistema para mudar algo, como "faça este pedido". Uma
**consulta** faz uma pergunta e não muda nada, como "quais pedidos estão abertos?".

O [CQRS](https://learn.microsoft.com/azure/architecture/patterns/cqrs), Command Query Responsibility Segregation
(separação de responsabilidades entre comandos e consultas), diz que os dois devem usar modelos diferentes. O código
que decide se o pedido de Sam pode ser feito precisa das regras do pedido e do histórico completo dele. O quadro de
retirada só precisa de uma lista curta de nomes. Forçar os dois a passar por um só modelo piora os dois, então o CQRS
dá a cada um o seu.

## Os dois lados no NCafe {#the-two-sides-in-ncafe}

![CQRS e event sourcing no NCafe: comandos carregam um agregado do KurrentDB e anexam eventos, uma projeção no worker preenche o Redis, e consultas só leem o Redis](/images/ncafe-cqrs-event-sourcing.svg)

| | Lado de escrita | Lado de leitura |
|---|---|---|
| Recebe | Comandos, como `PlaceOrder` | Consultas, como `GetOrders` |
| Trabalha com | Um [agregado](/pt-BR/concepts/event-sourcing#aggregates-the-object-that-guards-one-stream), o objeto que guarda as regras de um pedido, como o `Order` do Cashier, reconstruído a partir dos eventos | Um modelo de leitura, como a visão de pedidos do Cashier, guardado em JSON |
| Guarda em | [KurrentDB](/pt-BR/concepts/event-sourcing), como eventos | Redis, num hash por modelo de leitura |
| Código | Um handler de comando no projeto Domain do serviço | Um handler de consulta no mesmo projeto |
| Responde | A nova `version`, ou um erro | Os dados, cada item com a sua `version` |

Entre os dois lados roda uma [projeção](/pt-BR/concepts/projections) no worker do serviço. Ela lê cada evento novo e
atualiza o modelo de leitura no Redis.

## Como um comando percorre o código {#how-a-command-travels}

Todo comando segue os mesmos três passos: carregar, decidir, anexar.

```mermaid
sequenceDiagram
  participant API as API do Cashier
  participant H as PlaceOrderHandler
  participant R as IRepository
  participant O as Agregado Order
  participant K as KurrentDB
  API->>H: PlaceOrder(orderId, customer, version)
  H->>R: GetById(orderId, version)
  R->>K: lê o stream order-id
  R-->>H: Order, reconstruído a partir dos eventos
  H->>O: PlaceOrder(customer, now)
  O-->>O: verifica as regras, gera OrderPlaced
  H->>R: Save(order)
  R->>K: anexa OrderPlaced na revisão esperada
  R-->>H: nova versão
```

Este é o próprio handler:

```csharp
public async Task<PlacedOrder> Handle(PlaceOrder command, CancellationToken cancellationToken)
{
    var order = await _repository.GetById<Order>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

    order.PlaceOrder(command.Customer, _timeProvider.GetUtcNow());

    return new PlacedOrder(await _repository.Save(order), order.Total);
}
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PlaceOrder.cs)

1. **Carregar.** `GetById` lê o stream `order-<id>` e o repete num `Order`. Se o pedido já passou da versão que a tela
   enviou, ele lança uma exceção, e a API responde `409`.
2. **Decidir.** `order.PlaceOrder` verifica as regras. Um carrinho vazio lança `CannotPlaceEmptyOrderException`. Se as
   regras passarem, ele gera `OrderPlaced`.
3. **Anexar.** `Save` anexa os eventos novos ao stream e devolve a nova versão do stream. A API manda essa versão de
   volta para a tela, que a usa no próximo comando.

O handler não mexe na visão de pedidos do Redis e não envia nenhuma mensagem. Outra tela de pedidos fica sabendo da
mudança quando a projeção atualiza a visão. O Barista fica sabendo quando o [relay do outbox](/pt-BR/concepts/outbox)
publica `OrderPlacedMessage`.

Um comando também lê o lado de leitura, mas só para dados de referência. Adicionar um item a um carrinho busca o nome e
o preço do produto no catálogo do Cashier no Redis, e depois os guarda no evento `OrderItemAdded`
([código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/AddItemToOrder.cs)).
A partir daí o pedido mantém esse nome e esse preço, aconteça o que acontecer com o catálogo.

## Como uma consulta percorre o código {#how-a-query-travels}

Uma consulta é bem mais simples. Ela nunca toca no KurrentDB e nunca carrega um agregado.

```mermaid
sequenceDiagram
  participant API as API do Cashier
  participant H as GetOrdersHandler
  participant R as IReadModelRepository
  participant D as Redis
  API->>H: GetOrders
  H->>R: GetAll()
  R->>D: HGETALL cashier:order
  R-->>H: todas as visões de pedido
  H-->>API: os 20 mais novos, mais os pedidos com reembolso pendente
```

```csharp
public async Task<Order[]> Handle(GetOrders query, CancellationToken cancellationToken)
{
    var newestFirst = (await orders.GetAll()).OrderByDescending(order => order.PlacedAt).ToArray();
    return [.. newestFirst.Where((order, index) => index < GetOrders.Limit || order.OwesRefund())];
}
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Queries/GetOrders.cs)

`IReadModelRepository<T>` tem dois métodos, `GetById` e `GetAll`, e nenhuma forma de escrever. O modelo de leitura já
está no formato de que a tela precisa, então o handler só filtra e ordena. O `GetProducts` do Admin descarta produtos
apagados, e o `GetReadyOrders` do Cashier mantém os pedidos que estão Completed e Paid ao mesmo tempo.

## `GetById` ou `GetLatest` {#getbyid-or-getlatest}

O `IRepository` tem duas formas de carregar um agregado. A diferença é se a tela de uma pessoa tomou a decisão.

| | `GetById(id, expectedVersion)` | `GetLatest(id)` |
|---|---|---|
| Carrega | O agregado, se ele ainda estiver na versão que quem chamou viu | O agregado na versão que ele tiver agora |
| Numa versão mais nova | Lança `AggregateConflictException`, e a API responde `409` | Carrega mesmo assim |
| Usado para | Comandos vindos de uma tela, como adicionar um item, fazer o pedido, pagar, cancelar, entregar, iniciar, concluir, editar ou apagar um produto | Mensagens de integração, e registrar a resposta de um gateway de pagamento |
| Verificação ao anexar | Sim | Sim |

O comando de uma tela leva a versão que a pessoa viu, porque ela decidiu com base no que estava na tela. Se o pedido
mudou desde então, a decisão pode não fazer mais sentido, então o NCafe a recusa.

Uma mensagem de outro serviço não tem versão de tela. Quando o Barista avisa que uma bebida está pronta, o Cashier
precisa registrar isso no pedido como ele está agora, então o `RecordOrderCompletedHandler` usa `GetLatest`. O anexo
continua verificado. Se outra escrita entrar entre a carga e o save, o save falha e o handler carrega de novo.
[Versões e conflitos](/pt-BR/concepts/concurrency) mostra os dois casos passo a passo.

::: details Para ir mais fundo: o caso do pagamento
`PayForOrder` começa com `GetById` na versão da tela, então uma tela desatualizada não consegue cobrar. Ele guarda a
solicitação de cobrança e depois consulta o gateway de pagamento. Se salvar a resposta do gateway der conflito, porque o
progresso do Barista chegou ao pedido nesse meio-tempo, o handler recarrega com `GetLatest` e registra a resposta na
versão mais nova, em até três saves. A versão da tela decidiu a cobrança, e o dinheiro já se moveu, então a resposta
não pode se perder por causa de uma mudança sem relação com ela.
([código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PayForOrder.cs))
:::

## O que a divisão traz, e quanto custa {#what-the-split-buys-and-what-it-costs}

- **Cada lado tem o formato certo.** O agregado `Order` guarda contagens de tentativas de pagamento e de reembolso, a
  referência de pagamento do gateway e qualquer cobrança ainda esperando resposta. Nenhuma tela mostra isso. A visão de
  pedido guarda um nome de cliente, linhas, um total, um status, um status de pagamento e alguns horários, pronta para
  exibir.
- **Leituras nunca esperam escritas.** Um quadro movimentado lendo o Redis não deixa mais lento um comando que anexa no
  KurrentDB.
- **O lado de leitura pode ser jogado fora e reconstruído.** Ele é calculado a partir dos eventos, então uma projeção
  pode reconstruí-lo desde o começo. A cópia do cardápio do Cashier é a única exceção. Ela vem das mensagens do Admin,
  não de eventos, então nada a reconstrói sozinho. Veja [Projeções e modelos de leitura](/pt-BR/concepts/projections).
- **O custo é o atraso.** Depois que um comando dá certo, o modelo de leitura alcança a mudança um instante depois. Um
  `GET` enviado logo depois de uma escrita ainda pode mostrar os dados antigos. Isso se chama
  [consistência eventual](https://en.wikipedia.org/wiki/Eventual_consistency), e as telas são escritas para lidar com
  isso.

<div class="deeper">

**Para ir mais fundo:** [Projeções e modelos de leitura](/pt-BR/concepts/projections) explica como o lado de leitura
se mantém atualizado, e [Cashier](/pt-BR/services/cashier/) mostra todos os comandos e consultas de um serviço.

</div>

## Para saber mais {#learn-more}

- Microsoft, [CQRS pattern](https://learn.microsoft.com/azure/architecture/patterns/cqrs)
- Martin Fowler, [CQRS](https://martinfowler.com/bliki/CQRS.html)
- Greg Young, [CQRS Documents](https://cqrs.files.wordpress.com/2010/11/cqrs_documents.pdf)
