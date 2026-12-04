# Versões e conflitos

::: tip Em resumo
Duas pessoas podem mudar o mesmo pedido ou produto no mesmo instante, em duas telas. Sem cuidado, uma delas desfaz a
mudança da outra sem ninguém perceber. O NCafe impede isso com um número de versão. Toda escrita diz em qual versão se
baseou, e uma escrita baseada em uma versão antiga é recusada. Esta página mostra o problema, as duas verificações e o
que cada tela faz quando é recusada.
:::

## Duas telas, um latte {#two-screens-one-latte}

Alex e Jo usam a página Admin do café. Os dois abrem o latte, que está na versão 3 e custa 4.00.

1. Alex muda o preço para 4.50 e salva. O latte agora está na versão 4.
2. Jo, ainda vendo a versão 3, corrige um erro de digitação na descrição e salva.

A edição de Jo envia o produto inteiro como Jo o viu, com o nome, a descrição e o preço antigo, 4.00. Se o NCafe
simplesmente guardasse isso, o latte voltaria a custar 4.00. A mudança de Alex sumiria, e nenhum dos dois saberia. Isso
se chama **atualização perdida** (lost update).

## Concorrência otimista {#optimistic-concurrency}

Uma solução é travar o latte enquanto Alex o edita, para Jo ter que esperar. Isso se chama trava pessimista
(pessimistic locking), e faz todo mundo esperar pela pessoa mais lenta.

O NCafe usa [concorrência otimista](https://en.wikipedia.org/wiki/Optimistic_concurrency_control) em vez disso.
Ninguém trava nada. Cada escrita leva a versão que a pessoa viu, e o NCafe a verifica quando a escrita chega. Se a coisa
mudou desde então, o NCafe recusa a escrita, e a pessoa olha de novo.

```mermaid
sequenceDiagram
  participant A as Tela de Alex
  participant J as Tela de Jo
  participant API as Admin API
  A->>API: PUT latte, preço 4.50, versão 3
  API-->>A: 200, versão 4
  J->>API: PUT latte, nova descrição, versão 3
  API-->>J: 409 conflito de versão
  J->>API: GET /products
  API-->>J: latte na versão 4, preço 4.50
```

Jo vê o preço novo e edita a descrição de novo em cima dele.

## De onde vêm as versões {#where-versions-come-from}

Todo produto e todo pedido é um [stream de eventos](/pt-BR/concepts/event-sourcing). A sua **versão** é a posição do
seu último evento. Ela é `0` depois do primeiro evento e aumenta um a cada evento seguinte.

- **Os modelos de leitura a carregam.** Cada item que um `GET` devolve tem uma `version`. A
  [projeção](/pt-BR/concepts/projections) a define como a posição do último evento que aplicou.
- **A maioria das escritas a devolve.** Um comando bem-sucedido em geral responde com a nova versão, como
  `{ "version": 4 }`. A tela usa esse valor na próxima escrita sem esperar recarregar. Algumas escritas respondem sem
  corpo. São elas o create e o delete do Admin, o Complete do Barista e a entrega (hand-over) do Cashier.
- **Toda escrita a envia.** Comandos que mudam um pedido ou produto existente levam `Version`. Os records a marcam como
  obrigatória, por exemplo `[property: JsonRequired] long Version` em `PlaceOrder`, então um corpo sem ela dá `400`. O
  delete do Admin a recebe como `?version=` na query string.

O carrinho mostra bem essa corrente. Criar o pedido devolve a versão 0. Adicionar um latte devolve a versão 1, e o
carrinho envia 1 com o próximo item. Cada resposta alimenta a próxima requisição.

## Duas verificações {#two-checks}

`EventStoreRepository` é a classe que carrega e salva agregados. Um [agregado](/pt-BR/concepts/event-sourcing) é o
objeto que protege um stream, como um pedido. O repositório verifica a versão duas vezes:

| Verificação | Quando | O que ela pega |
|---|---|---|
| Na carga | `GetById` carrega o agregado e compara a versão dele com a que a tela enviou | Uma tela desatualizada. Ela é recusada antes de qualquer regra de negócio rodar |
| Na escrita | `Save` diz ao KurrentDB "anexe só se o stream ainda estiver na revisão N" | Outra escrita que aconteceu entre esta carga e este salvamento |

```csharp
public async Task<TAggregate> GetById<TAggregate>(Guid id, long expectedVersion) where TAggregate : AggregateRoot
{
    var aggregate = await Load<TAggregate>(id);
    if (aggregate is not null && aggregate.Version != expectedVersion)
    {
        // ...
        throw new AggregateConflictException(typeof(TAggregate), id);
    }

    return aggregate;
}
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreRepository.cs)

A verificação na escrita é do KurrentDB, o banco de dados que guarda os eventos. O `Save` calcula a revisão que o
stream tinha antes dos eventos novos, ou "ainda não há stream" para um agregado novinho, e a passa junto com a escrita.
Se o stream andou, o KurrentDB lança `WrongExpectedVersionException`, e o `Save` a transforma na mesma
`AggregateConflictException`.

A verificação na carga, sozinha, deixaria uma brecha. Duas requisições poderiam carregar a versão 3, passar as duas e
anexar as duas. A verificação na escrita fecha essa brecha. Só a primeira escrita dá certo.

## Dois tipos de 409 {#two-kinds-of-409}

As APIs do NCafe respondem todo erro como [problem details](https://www.rfc-editor.org/rfc/rfc9457), um formato JSON
padrão para erros HTTP. O campo `type` dá nome ao tipo de problema. Uma `AggregateConflictException` vira
`409 Conflict` com um tipo de problema especial:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Product '0f8fad5b-d9cb-469f-a165-70867728950e' was changed by someone else."
}
```

Uma regra de negócio também pode responder `409`, por exemplo "Cannot place order '...' when item list is empty.". Essa
tem o tipo de problema padrão. As duas querem dizer coisas diferentes, e a web UI as distingue pelo `type`:

| | Conflito de versão | Conflito de regra |
|---|---|---|
| `type` | `/problems/version-conflict` | O padrão para `409` |
| Significa | O que a tela mostrava está desatualizado | O estado atual não permite isso |
| A tela | Recarrega ou recomeça, e nunca envia a escrita de novo | Mostra o `detail` em uma mensagem de erro |

A verificação da web UI é uma função:

```ts
/** What the screen shows is out of date. Screens reload or abandon; they never re-send the write. */
export function isVersionConflict(error: unknown): error is ApiError {
  return error instanceof ApiError && error.status === 409 && error.problemType === versionConflictType
}
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/api.ts)

A tela nunca tenta de novo sozinha, porque a pessoa decidiu com base em dados antigos. Depois de recarregar, ela pode
decidir outra coisa. [APIs HTTP](/pt-BR/concepts/http-apis) lista todos os códigos de status.

## O que cada tela faz depois de um conflito de versão {#what-each-screen-does-after-a-version-conflict}

| Tela | Escrita | Mensagem mostrada | Depois |
|---|---|---|---|
| Admin | Editar ou apagar um produto | "Latte was changed elsewhere", "Reloading the menu." | Recarrega o cardápio. O diálogo de edição fecha |
| Cashier, novo pedido | Adicionar ou remover um item, registrar, cancelar o carrinho | "This order was changed elsewhere", "Start the order again." | O carrinho esvazia, e o próximo item começa um pedido novo |
| Cashier, lista de pedidos | Pagar, cancelar, refazer, reembolsar | "Sam's order was changed elsewhere", "Reloading the orders." | Recarrega a lista. Um diálogo aberto fecha |
| Pickup | Entregar | "Sam's order was changed elsewhere", "Reloading the board." | Recarrega o quadro |
| Barista | Começar ou concluir uma bebida | "Sam's order was changed elsewhere", "Reloading the orders." | Recarrega o quadro |

"Latte" e "Sam" representam o nome do produto e o nome do cliente.

## Conflitos dentro dos handlers de mensagem {#conflicts-inside-message-handlers}

Uma mensagem de outro serviço não leva versão de tela. Quando o Barista informa que uma bebida está pronta, o Cashier
precisa registrar isso no pedido como ele está agora. Por isso os handlers de mensagem carregam com `GetLatest`, que
pula a verificação na carga. Veja [CQRS](/pt-BR/concepts/cqrs#getbyid-or-getlatest).

A verificação na escrita continua valendo. As duas mensagens de progresso do Barista para um pedido podem chegar juntas
ao Cashier, em duas filas. Os dois handlers carregam a versão 5, os dois decidem, e só o primeiro salvamento dá certo. O
segundo handler então carrega o pedido de novo e decide de novo na versão 6:

```csharp
catch (AggregateConflictException) when (attempt < MaxAttempts)
{
    logger.LogInformation(
        "Order {OrderId} changed while recording Barista's progress; reloading (attempt {Attempt} of {MaxAttempts}).",
        orderId, attempt, MaxAttempts);
}
```

[Código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RecordOrderProgress.cs)

Os handlers de progresso do Cashier e os handlers de cancelamento e remake do Barista tentam até três vezes desse jeito.
Depois do terceiro conflito, a exceção chega ao consumidor do RabbitMQ, o código na API que tira as mensagens de uma
fila. Um conflito não é uma falha de regra de negócio, então o consumidor o trata como transitório e tenta a entrega de
novo. Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging#when-a-handler-fails).

::: details Para ir mais fundo: o pagamento mistura os dois tipos de carga
`PayForOrder` carrega com `GetById` e a versão da tela, então uma tela desatualizada não consegue cobrar ninguém. Um
conflito ao guardar o pedido de cobrança quer dizer que nada foi cobrado, e a tela recebe o seu `409`.

Depois que o gateway de pagamento respondeu, pode ter havido movimentação de dinheiro, então a resposta precisa ser
guardada. Se esse salvamento encontrar um conflito, em geral porque o progresso do Barista chegou nesse meio-tempo, o
handler recarrega com `GetLatest` e registra a resposta na versão mais nova. Ele tenta até três salvamentos. Ele lança a
exceção de novo depois do terceiro conflito, ou antes, se o pedido não estiver mais esperando esta cobrança, porque
outra requisição ou um cancelamento já a registrou.
([código-fonte](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/PayForOrder.cs))
:::

::: details Para ir mais fundo: por que todo evento precisa chegar ao modelo de leitura
Uma tela pega a versão do modelo de leitura. Se a projeção pulasse um evento, a versão do modelo de leitura ficaria uma
atrás do stream, e a próxima escrita da tela sempre falharia com um conflito de versão.

Por isso as projeções mapeiam todo evento que vem depois da criação do item, até eventos que não mudam nenhum campo. O
comentário na projeção do Barista para `OrderPreparationStarted` diz isso: "Required for the version too: an event
without a handler does not advance the read model's version, so every reload after a start would carry a stale version
and Complete would answer 409." (necessário também para a versão: um evento sem handler não avança a versão do modelo
de leitura, então toda recarga depois de um início levaria uma versão desatualizada e o Complete responderia 409). O
Cashier mapeia `OrderChargeRequested` com uma atualização vazia pelo mesmo motivo.
:::

<div class="deeper">

**Para ir mais fundo:** [Duplicatas e idempotência](/pt-BR/concepts/idempotency) mostra como os handlers de mensagem
lidam com repetições, e [Duas instâncias do Barista](/pt-BR/services/barista/replicas) mostra a verificação de versão
entre duas cópias de uma API.

</div>

## Saiba mais {#learn-more}

- Wikipedia, [Optimistic concurrency control](https://en.wikipedia.org/wiki/Optimistic_concurrency_control)
- Martin Fowler, [Optimistic Offline Lock](https://martinfowler.com/eaaCatalog/optimisticOfflineLock.html)
- KurrentDB, [documentação](https://docs.kurrent.io/), a seção sobre anexar eventos e revisões esperadas
- RFC 9457, [Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
