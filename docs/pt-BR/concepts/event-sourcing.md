# Event sourcing

::: tip Em resumo
O NCafe não guarda uma linha com o estado mais recente de cada pedido. Ele guarda a lista de tudo o que aconteceu com
o pedido, na forma de eventos, e calcula o estado atual repetindo essa lista. Isso se chama event sourcing. Esta página
explica eventos, streams e agregados, mostra exatamente como o NCafe guarda um evento no KurrentDB e explica por que
um evento guardado nunca é alterado.
:::

## O caderno de pedidos {#the-order-book}

Imagine um café que anota cada pedido num caderno, uma linha para cada coisa que aconteceu:

1. Pedido 17 aberto pelo caixa.
2. Um latte adicionado.
3. Um croissant adicionado.
4. Pedido 17 feito para Sam.
5. Pedido 17 pago.

Ninguém apaga uma linha. Se o caixa erra, ele escreve uma linha nova que corrige o erro. Para saber em que pé está o
pedido 17, você lê as linhas dele de cima para baixo. Um extrato bancário funciona do mesmo jeito. O seu saldo é a
soma das linhas.

O [event sourcing](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing) constrói software desse
jeito. As linhas do caderno são **eventos**, e a lista de linhas de um pedido é um **stream**. Os eventos guardados
são o registro da verdade. Todo o resto, como uma lista de pedidos abertos para uma tela, é calculado a partir deles.

## Eventos {#events}

Um evento é um fato sobre algo que já aconteceu, com nome no passado: `OrderPlaced`, `OrderPaid`, `ProductChanged`. No
NCafe cada evento é um record C# que deriva de `Event`, no Core:

```csharp
public sealed record ProductChanged : Event
{
    public ProductChanged(Guid id, string name, string description, decimal price)
    {
        Id = id;
        Name = name;
        Description = description;
        Price = price;
    }

    public string Name { get; }
    public string Description { get; }
    public decimal Price { get; }
}
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Events/ProductChanged.cs)

`Id` é o id do produto ou pedido ao qual o evento pertence. Todo evento também tem uma `Version`, a posição dele no
seu stream. As propriedades não têm setters públicos, então nenhum outro código consegue mudar um evento depois que ele
existe.

## Streams {#streams}

Um stream é a lista ordenada de eventos de uma coisa. O NCafe dá a cada stream o nome da classe dona dele e o id da
coisa, escrito como 32 dígitos hexadecimais sem hífens:

| Serviço | Nome do stream | Eventos de exemplo |
|---|---|---|
| Admin | `product-<id>` | `ProductCreated`, `ProductChanged`, `ProductDeleted` |
| Cashier | `order-<id>` | `OrderCreated`, `OrderItemAdded`, `OrderPlaced`, `OrderPaid`, `OrderHandedOver` |
| Barista | `baristaOrder-<id>` | `OrderPlaced`, `OrderPreparationStarted`, `OrderPrepared` |

Cashier e Barista têm um `OrderPlaced` cada, mas são classes diferentes em serviços diferentes, guardadas em streams
diferentes. Cada serviço é dono dos próprios streams e nunca lê os de outro. Veja
[Microsserviços](/pt-BR/concepts/microservices).

## Agregados: o objeto que protege um stream {#aggregates-the-object-that-guards-one-stream}

Um **agregado** é o objeto no código que é dono de um stream e impõe as regras dele. O termo vem do
[domain-driven design](https://martinfowler.com/bliki/DDD_Aggregate.html). O agregado do Admin é `Product`, o do
Cashier é `Order` e o do Barista é `BaristaOrder`. Cada um deriva de `AggregateRoot`, no Core.

Você pede a um agregado para fazer algo. Ele verifica as regras e, se elas permitirem, gera um evento. Veja como um
produto é alterado:

```csharp
public void Change(string name, string description, decimal price)
{
    EnsureNotDeleted();
    RaiseEvent(new ProductChanged(Id, name, Validate(name, description, price), price));
}

private void Apply(ProductChanged @event)
{
    Name = @event.Name;
    Description = @event.Description;
    Price = @event.Price;
}
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Entities/Product.cs)

O trabalho é dividido em dois:

- `Change` decide. Ele se recusa a alterar um produto apagado e valida os valores. Se algo estiver errado, ele lança uma
  exceção, e nenhum evento passa a existir.
- `Apply` só registra. Ele copia os valores do evento para o objeto e nunca recusa nada. Um método `Apply` roda tanto
  quando o evento é gerado pela primeira vez quanto toda vez que o stream é repetido depois, então ele nunca pode
  falhar num evento antigo.

`RaiseEvent` chama `Apply` e guarda o evento numa lista de eventos pendentes. Nada foi gravado ainda. O handler de
comando então chama `IRepository.Save`, que anexa os eventos pendentes ao stream.

```mermaid
flowchart LR
  C["Handler de comando"] -- "product.Change(...)" --> A["Agregado Product"]
  A -- "RaiseEvent" --> P["Eventos pendentes"]
  C -- "repository.Save" --> K[("KurrentDB<br/>stream do produto")]
  P --> K
```

## Reconstruindo o estado atual {#rebuilding-the-current-state}

Para carregar um produto, o repositório lê o stream dele a partir do primeiro evento e repete cada evento num objeto
novo:

1. Lê `product-<id>` desde o começo. Se o stream não existir, não devolve nada.
2. Cria um `Product` vazio com o construtor privado e sem parâmetros dele.
3. Para cada evento guardado, transforma o JSON de volta num objeto de evento e chama o método `Apply` correspondente.

Depois do último evento, o objeto tem o estado atual. Nenhuma linha de banco de dados guarda "o preço é 4,50". O preço
é o que o último `ProductCreated` ou `ProductChanged` disse.

Cada stream do NCafe cobre um produto ou um pedido, então ele continua curto. O repositório repete o stream inteiro a
cada carga, e o NCafe não guarda snapshots. [Streams longos e snapshots](#long-streams-and-snapshots) explica quando
isso mudaria.

::: details Para ir mais fundo: como o `Apply` é encontrado, e a verificação de versão
`AggregateRoot` chama `this.AsDynamic().Apply(@event)`, usando a biblioteca
[ReflectionMagic](https://github.com/davidebbo/ReflectionMagic). Em tempo de execução, o .NET escolhe a sobrecarga de
`Apply` cujo tipo de parâmetro corresponde ao evento, mesmo os métodos sendo privados. Então cada agregado precisa de
um método `Apply` por tipo de evento que pode gerar.

Todo evento leva a sua posição no stream. `AggregateRoot.Version` começa em `-1` para um stream vazio. `RaiseEvent`
marca o novo evento com `Version + 1`. Quando um evento é aplicado, o agregado verifica se a versão dele é exatamente
uma a mais que a sua, e lança `InvalidVersionException` se não for. Depois soma um à própria versão. Assim, a versão de
um agregado é sempre a versão do seu último evento, e o primeiro evento de um stream tem a versão `0`.

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Core/Domain/AggregateRoot.cs) e
[repositório](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreRepository.cs)
:::

## Streams longos e snapshots {#long-streams-and-snapshots}

Repetir os eventos é barato enquanto o stream é curto. Um pedido típico do Cashier tem uns dez eventos: `OrderCreated`,
um `OrderItemAdded` para cada toque num produto, `OrderPlaced`, `OrderChargeRequested`, `OrderPaid`,
`OrderPreparationStarted`, `OrderCompleted` e `OrderHandedOver`. Um remake ou um cancelamento acrescenta mais alguns.
Um produto tem a sua criação, as suas edições e talvez uma exclusão. Ler essa quantidade de eventos pequenos é rápido.

Agora imagine um stream que nunca acaba, como uma conta bancária aberta há vinte anos, ou uma caixa registradora que
grava cada venda. Cada carga repetiria dezenas de milhares de eventos, e carregar ficaria mais lento a cada dia.

A solução de costume é um [snapshot](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). De tempos
em tempos, digamos a cada 500 eventos, o código salva o estado do agregado como ele está depois de uma versão
conhecida. Uma carga então lê o snapshot mais novo e repete só os eventos depois dele. Os eventos continuam sendo o
registro da verdade, e o snapshot é só um atalho.

O atalho tem custos:

- **Snapshots têm um formato.** Um snapshot guarda os campos do agregado. Quando a classe ganha, perde ou renomeia um
  campo, os snapshots antigos deixam de servir. Cada snapshot precisa de uma versão própria, e o código precisa ignorar
  ou reconstruir os antigos.
- **É uma segunda coisa para manter certa.** Um bug no código do snapshot, ou uma mudança num método `Apply`, pode
  fazer o snapshot discordar do que a repetição dos eventos daria. As cargas continuam funcionando, então ninguém
  percebe.

Por isso o NCafe não tem nenhum. Os streams dele são curtos por causa de como ele os desenha, um por pedido e um por
produto, e não um por cliente ou por caixa registradora.

Essa também é a alternativa de costume: manter os streams curtos por desenho. Contadores **fecham os livros**
(closing the books) no fim de cada período. Eles levam o saldo de fechamento para o período novo e param de escrever no
antigo. Uma caixa registradora teria um stream por turno, terminando com um evento como "turno fechado" que leva o
total em dinheiro com que o próximo turno começa. O NCafe não tem caixa registradora, então isso é só um exemplo. O
artigo
[Keep your streams short!](https://kurrentdb.kurrent.io/blog/keep-your-streams-short-temporal-modelling-for-fast-reads-and-optimal-data-retention)
da Kurrent descreve o padrão, e o artigo dela sobre [snapshots](https://kurrentdb.kurrent.io/blog/snapshots-in-event-sourcing)
os chama de último recurso.

## KurrentDB, o event store {#kurrentdb-the-event-store}

Um **event store** é um banco de dados feito para streams de eventos. Você pode anexar eventos ao fim de um stream, ler
um stream e assinar para ser avisado de eventos novos. Você não pode atualizar nem apagar um único evento no meio.

O NCafe usa o [KurrentDB](https://www.kurrent.io/). Ele se chamava EventStoreDB, e o código ainda diz `EventStore` em
nomes de classe como `EventStoreRepository`, em configurações como `EventStore:OutboxRelay:Stream` e no nome do recurso
do Aspire, `eventstore`.

![O navegador de streams do KurrentDB listando streams como baristaOrder-361c78268fc94427b99f0b9d62ce18cf e order-361c78268fc94427b99f0b9d62ce18cf](/images/eventstore.png)

Esta captura de tela é de uma versão antiga, de quando o produto ainda se chamava Event Store. Ela mostra o mesmo
pedido em dois streams, o `order-…` do Cashier e o `baristaOrder-…` do Barista, com o mesmo id.
[Olhe por dentro](/pt-BR/run/look-inside) mostra como abrir a interface atual.

## Como o NCafe guarda um evento {#how-ncafe-stores-one-event}

Quando `Save` anexa um evento, o KurrentDB guarda quatro coisas com ele:

| Parte | O que o NCafe coloca ali | Exemplo |
|---|---|---|
| Id do evento | Um UUID aleatório novo | `b1c3…` |
| Tipo do evento | O nome curto da classe do evento | `ProductChanged` |
| Dados | O evento em JSON, com os nomes de propriedade escritos como no C# | `Name`, `Description`, `Price`, `Id` e a versão do evento |
| Metadados | Um objeto JSON pequeno com o nome da classe .NET | `{"EventClrTypeName":"NCafe.Admin.Domain.Events.ProductChanged, NCafe.Admin.Domain, …"}` |

Os metadados são como o NCafe lê o evento de volta. `EventClrTypeName` guarda o nome completo do tipo .NET, e o
repositório o usa para transformar o JSON na classe certa. O cliente .NET do KurrentDB também pode adicionar
`$traceId` e `$spanId` aos metadados quando o tracing está ligado, para que o trabalho feito depois sobre esse evento
entre no mesmo trace. Veja [O outbox](/pt-BR/concepts/outbox) e [Observabilidade](/pt-BR/concepts/observability).

O id do evento importa mais tarde. Quando o [relay do outbox](/pt-BR/concepts/outbox) publica esse evento como
mensagem, ele usa esse id como id da mensagem, então toda cópia dessa mensagem tem o mesmo id.

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventExtensions.cs)

## Streams de categoria: todos os pedidos numa lista {#category-streams-every-order-in-one-list}

Os workers precisam de todos os eventos de um tipo, não de um pedido por vez. O KurrentDB monta isso para eles com um
**stream de categoria**. A projeção embutida `$by_category` pega a parte do nome do stream antes do primeiro `-` e
liga todo evento de todo stream correspondente num só stream chamado `$ce-<category>`:

- `$ce-product` liga todo evento de todo stream `product-…`.
- `$ce-order` liga todo evento de todo stream `order-…`.
- `$ce-baristaOrder` liga todo evento de todo stream `baristaOrder-…`.

O stream de categoria guarda links, não cópias, então cada evento continua guardado uma vez só. Essas projeções de
sistema precisam estar rodando. O Docker Compose as liga com `KURRENTDB_RUN_PROJECTIONS=All` e
`KURRENTDB_START_STANDARD_PROJECTIONS=true`
([código](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml)). No Aspire, a integração de
hospedagem do KurrentDB define as mesmas duas configurações.

Cada worker lê o stream de categoria do seu serviço duas vezes: uma para montar modelos de leitura, que é uma
[projeção](/pt-BR/concepts/projections), e outra para publicar mensagens, que é o
[relay do outbox](/pt-BR/concepts/outbox).

## Por que eventos nunca são alterados {#why-events-are-never-changed}

Um evento guardado é um fato sobre o passado, e outras partes do sistema já agiram com base nele:

- Toda carga futura do agregado o repete. Alterá-lo mudaria o estado passado de todo pedido que o contém.
- Uma projeção já o aplicou a um modelo de leitura, e a posição dela está salva num checkpoint.
- O relay do outbox pode já tê-lo publicado como mensagem, e outro serviço já guardou o que essa mensagem dizia.

Por isso o NCafe nunca edita um evento guardado. Quando um evento precisa de mais informação, os eventos novos ganham
uma propriedade nova e os antigos simplesmente não a têm. O código que os lê precisa lidar com os dois casos.

O NCafe tem um caso real. O `OrderPlaced` do Cashier nem sempre levou os itens do pedido. Eventos guardados antes
dessa mudança não têm `Items`, e desserializá-los dá `null`. O mapper de outbox do Cashier verifica isso e os pula com
o motivo "OrderPlaced was stored before it carried its items; skipped."
([código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Messages/CashierOutboxMapper.cs)).

::: warning Renomear uma classe de evento
Os metadados guardados citam a classe do evento, e as projeções reconhecem eventos pelo nome do tipo. Se você renomear
ou mover uma classe de evento, os eventos guardados com o nome antigo deixam de carregar. Mantenha estáveis os nomes
das classes de evento, ou zere os dados da demo. [Apague e reconstrua os dados](/pt-BR/operations/reset) mostra como.
:::

<div class="deeper">

**Para ir mais fundo:** [CQRS](/pt-BR/concepts/cqrs) mostra como um comando carrega um agregado, decide e anexa, e
[Versões e conflitos](/pt-BR/concepts/concurrency) explica como a versão do stream impede que duas telas sobrescrevam
uma à outra.

</div>

[Mudar eventos e mensagens](/pt-BR/beyond/changing-events) mostra como um sistema de verdade muda o formato de um
evento sem apagar os dados, e [Dados pessoais num log de eventos](/pt-BR/beyond/personal-data) trata do que fazer
quando a lei manda apagar algo.

## Para saber mais {#learn-more}

- Microsoft, [Event Sourcing pattern](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing)
- Martin Fowler, [Event Sourcing](https://martinfowler.com/eaaDev/EventSourcing.html)
- Martin Fowler, [DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html)
- [Documentação do KurrentDB](https://docs.kurrent.io/)
