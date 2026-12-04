# Testes de contrato

::: tip Em resumo
Quando um serviço do NCafe envia uma mensagem para outro, cada serviço declara a sua própria cópia do tipo da mensagem,
e o compilador nunca compara as duas. Um teste de contrato escreve o que quem recebe precisa e prova que quem envia
entrega isso. O NCafe faz isso com o Pact, em testes de unidade comuns, sem nenhum RabbitMQ rodando.
:::

## Duas cópias de uma mensagem {#two-copies-of-one-message}

Imagine o balcão de um café. O caixa escreve cada pedido em uma comanda de papel, e o barista lê a comanda para fazer a
bebida. Eles combinaram há muito tempo que o nome do cliente vai no alto. Se um caixa novo começar a escrever o nome no
pé da comanda, ninguém percebe no balcão. O barista só descobre depois, quando uma bebida vai para a pessoa errada.

Os serviços do NCafe também passam comandas. Quando o Admin cria um produto, ele publica um `ProductCreatedMessage` no
[RabbitMQ](/pt-BR/concepts/messaging), e o Cashier o lê para atualizar a sua própria cópia do cardápio. Cada serviço
declara o tipo da mensagem na sua própria pasta `Messages`:

```csharp
// Admin's copy: src/Admin/NCafe.Admin.Domain/Messages/ProductCreatedMessage.cs
public sealed record ProductCreatedMessage(Guid Id, string Name, string Description, decimal Price, long Version) : IBusMessage;

// Cashier's copy: src/Cashier/NCafe.Cashier.Domain/Messages/ProductCreatedMessage.cs
[Message("admin")]
public sealed record ProductCreatedMessage(
    Guid Id, string Name, string Description, decimal Price, [property: JsonRequired] long Version) : IBusMessage;
```

Nenhuma biblioteca compartilhada liga as duas. Isso é de propósito. Cada [microsserviço](/pt-BR/concepts/microservices)
é dono dos seus tipos e pode mudá-los sozinho. O preço disso é que nada verifica se as cópias ainda batem.

Imagine que alguém renomeie `Price` para `UnitPrice` no record do Admin. O Admin compila e os testes dele passam. O
Cashier compila e os testes dele passam. Em tempo de execução, o Cashier lê uma mensagem sem `Price`, recebe 0 e rejeita
o produto como inválido. Todo produto novo passa a ir para uma [fila de dead letters](/pt-BR/operations/dead-letters) em
vez do cardápio. Você descobre por um cliente, não por um teste.

## Contratos guiados pelo consumidor {#consumer-driven-contracts}

Um **contrato** é um acordo escrito sobre como uma mensagem é. Dois papéis participam:

- O **provedor** (provider) envia a mensagem. O Admin é o provedor das mensagens de produto.
- O **consumidor** (consumer) a recebe. O Cashier é o consumidor das mensagens de produto.

Em um [consumer-driven contract](https://martinfowler.com/articles/consumerDrivenContracts.html) (contrato guiado pelo
consumidor), o consumidor escreve o contrato a partir do seu próprio código. Ele lista só os campos que lê. O provedor
então roda um teste que prova que o seu código real envia mensagens que cumprem o contrato. O provedor pode mudar tudo o
que o contrato não menciona, e uma mudança que quebra um consumidor faz os testes do provedor falharem.

## Pact e message pacts {#pact-and-message-pacts}

O [Pact](https://docs.pact.io/) é uma ferramenta open source para contratos guiados pelo consumidor. Um contrato do
Pact é um arquivo JSON chamado **pact**. Cada entrada nele é uma **interação** (interaction), uma coisa que o
consumidor espera, com uma descrição, um exemplo e regras de comparação que dizem o quão rígida a comparação deve ser.

O Pact começou com chamadas HTTP. Um [message pact](https://docs.pact.io/getting_started/how_pact_works#non-http-testing-message-pact)
faz o mesmo para mensagens que viajam por um broker, onde ninguém espera resposta. O NCafe usa o
[PactNet](https://github.com/pact-foundation/pact-net) 5.0.1, a versão .NET, e escreve os pacts no formato Pact V4.
Esta é uma interação de `Cashier-Admin.json`, reduzida ao essencial:

```json
{
  "description": "a product deleted message",
  "contents": {
    "content": { "Id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Version": 2 }
  },
  "matchingRules": {
    "body": {
      "$": { "matchers": [{ "match": "type" }] },
      "$.Id": { "matchers": [{ "match": "regex", "regex": "^[0-9a-fA-F]{8}-...$" }] }
    }
  },
  "metadata": { "exchange": "admin", "routingKey": "product_deleted_message" }
}
```

`"match": "type"` quer dizer "mesmos nomes de propriedade e mesmos tipos JSON, qualquer valor". A regra `regex`, uma
[expressão regular](https://en.wikipedia.org/wiki/Regular_expression), diz que `Id` precisa ter cara de
[GUID](https://en.wikipedia.org/wiki/Universally_unique_identifier), o formato de ID que o NCafe usa para pedidos e
produtos.

O `metadata` indica a [exchange](https://www.rabbitmq.com/tutorials/amqp-concepts) do RabbitMQ e a routing key em que a
mensagem precisa viajar. Uma exchange é onde um serviço publica as suas mensagens. A routing key é o rótulo que o
RabbitMQ lê para decidir quais filas recebem uma cópia.

## Os três pacts do NCafe {#ncafe-s-three-pacts}

Os arquivos ficam em [`contracts/pacts`](https://github.com/fredimachado/NCafe/tree/main/contracts/pacts) e se chamam
`{Consumer}-{Provider}.json`.

| Arquivo pact | Consumidor | Provedor | Mensagens |
|---|---|---|---|
| `Barista-Cashier.json` | Barista | Cashier | `OrderPlacedMessage`, `OrderCanceledMessage`, `OrderRemakeRequestedMessage` |
| `Cashier-Admin.json` | Cashier | Admin | `ProductCreatedMessage`, `ProductChangedMessage`, `ProductDeletedMessage` |
| `Cashier-Barista.json` | Cashier | Barista | `OrderPreparationStartedMessage`, `OrderPreparedMessage` |

O Cashier e o Barista conversam nas duas direções, então cada um é o consumidor de um pact e o provedor do outro. Os
testes ficam na pasta `Contracts` do projeto de testes de cada API:

| Arquivo pact | Teste do consumidor | Teste do provedor |
|---|---|---|
| `Barista-Cashier.json` | [`Barista.Api.Tests/Contracts/CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api.Tests/Contracts/CashierContractTests.cs) | [`Cashier.Api.Tests/Contracts/BaristaContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/BaristaContractTests.cs) |
| `Cashier-Admin.json` | [`Cashier.Api.Tests/Contracts/AdminContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/AdminContractTests.cs) | [`Admin.Api.Tests/Contracts/CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api.Tests/Contracts/CashierContractTests.cs) |
| `Cashier-Barista.json` | [`Cashier.Api.Tests/Contracts/BaristaContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api.Tests/Contracts/BaristaContractTests.cs) | [`Barista.Api.Tests/Contracts/CashierContractTests.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api.Tests/Contracts/CashierContractTests.cs) |

Em cada classe, o teste do consumidor se chama `ExpectedMessages_AreHandled_AndMatchTheCommittedContract`, e o teste do
provedor começa com `PublishedMessages_Satisfy`.

## Como um pact é verificado {#how-one-pact-is-checked}

Este é o par Cashier e Admin. Os outros dois funcionam do mesmo jeito.

```mermaid
flowchart LR
  CT["Teste do consumidor<br/>em Cashier.Api.Tests"] -- "gera" --> G["Pact novo"]
  G -- "precisa ser igual a" --> P[("contracts/pacts/<br/>Cashier-Admin.json")]
  PT["Teste do provedor<br/>em Admin.Api.Tests"] -- "captura uma publicação real" --> V["Verificador do Pact"]
  P -- "lido pelo" --> V
```

### O teste do consumidor {#the-consumer-test}

1. Ele monta um exemplo a partir do próprio record do Cashier, como um `ProductCreatedMessage` para um Latte a 3.5.
2. Ele transforma o exemplo em expectativas. Cada propriedade mantém o seu nome e o seu tipo JSON, cada GUID precisa
   estar no formato com hífens, e cada array precisa de pelo menos um elemento. Ele acrescenta a exchange e a routing
   key que o Cashier assina.
3. O PactNet devolve um corpo de mensagem montado a partir dessas expectativas. O teste o lê com o mesmo código que o
   consumidor do RabbitMQ usa e depois chama o `ProductMessagesSubscriber` real, com um
   [MediatR](https://github.com/LuckyPennySoftware/MediatR) falso.
4. Ele verifica que o subscriber enviou o comando certo, por exemplo `RecordProductInCatalog`.
5. Ele compara o pact novo com o arquivo commitado. Qualquer diferença faz o teste falhar, com uma mensagem que diz
   como atualizar o arquivo.

### O teste do provedor {#the-provider-test}

1. Ele cria um agregado `Product` real, o altera e o apaga, e pega os eventos que o agregado gerou.
2. Ele transforma cada evento em uma mensagem com o `AdminOutboxMapper` real, o mesmo mapper que o
   [relay do outbox](/pt-BR/concepts/outbox) usa.
3. Ele publica cada mensagem com o `RabbitMqPublisher` real em uma conexão falsa com o RabbitMQ e registra a exchange,
   a routing key, as propriedades da mensagem e o corpo que o publisher enviou. O nome da exchange vem do
   `appsettings.json` do worker do Admin, como em produção.
4. Ele verifica o `MessageId` e o `CorrelationId` que o publisher definiu.
5. Ele entrega as mensagens registradas ao verificador do PactNet, que confere cada uma com a interação de mesma
   descrição no pact commitado.

Assim, o lado do provedor executa o código de domínio, o mapper, o serializador JSON e o publisher que rodam em
produção. Só a conexão de rede é falsa.

<div class="deeper">

**Para ir mais fundo:** [`contracts/PactFiles.cs`](https://github.com/fredimachado/NCafe/blob/main/contracts/PactFiles.cs)
guarda os helpers compartilhados que montam as expectativas, comparam com o arquivo commitado e capturam uma
publicação.

</div>

## O que o contrato verifica, e o que não verifica {#what-the-contract-checks-and-what-it-does-not}

O contrato verifica:

- Toda propriedade do record do consumidor, por nome e tipo JSON.
- Que as propriedades GUID guardam GUIDs com hífens, e que os arrays têm pelo menos um elemento.
- A exchange e a routing key, exatamente.
- Que o consumidor consegue ler uma mensagem assim e que o handler dele envia o comando certo.
- Que o agregado, o mapper e o publisher reais do provedor produzem uma mensagem assim.

O contrato não verifica:

- Valores exatos. O provedor pode enviar qualquer preço, qualquer nome e qualquer GUID, desde que os tipos batam.
- Propriedades extras. O provedor pode enviar campos que o consumidor não lê.
- Propriedades da mensagem. `MessageId` e `CorrelationId` ficam fora do pact. O teste do provedor os verifica à parte,
  e o RabbitMQ.Client acrescenta o header de tracing `traceparent`.
- O broker. Filas, bindings, novas tentativas e dead letters não fazem parte do pact. Os testes de RabbitMQ em
  `NCafe.Infrastructure.Tests` cobrem isso contra um RabbitMQ real.
- O que o comando faz em seguida. O teste do consumidor para no comando que envia. Os testes de domínio cobrem o resto.
- Quais versões rodam juntas. Um pact descreve o código de um commit. O NCafe não tem um Pact Broker, o servidor que
  registra quais versões estão publicadas, então nada verifica se um Cashier mais antigo e um Barista mais novo ainda
  batem.

## Por que não é preciso um broker {#why-no-broker-is-needed}

Um message pact nunca precisa do RabbitMQ:

- O teste do consumidor passa o corpo da mensagem direto para o handler.
- O teste do provedor roda o publisher real contra uma conexão falsa, então nada sai do processo de teste.
- O verificador do PactNet pede cada mensagem ao teste do provedor pela sua descrição, por um pequeno servidor HTTP que
  o PactNet roda dentro do teste.

O NCafe também não precisa de um Pact Broker. Os arquivos pact são commitados ao lado do código, e os dois lados os
leem do repositório.

::: details Para ir mais fundo: a porta que o PactNet escolhe, e o mutex
O pequeno servidor HTTP precisa de uma porta livre. O PactNet 5.0.1 procura uma porta livre a partir da 49152 e só
depois a ocupa. Quando os projetos de teste do Admin, do Barista e do Cashier rodavam em paralelo, dois deles podiam
escolher a mesma porta, e um não conseguia ocupá-la. O `PactFiles.VerifyExclusively` resolve isso com um
[mutex](https://learn.microsoft.com/dotnet/standard/threading/mutexes) com nome, `Global\NCafe.PactMessageVerifier`,
que os três testes de provedor pegam um de cada vez. Um teste de regressão, `PactMessageVerifierTests`, verifica que o
mutex está preso enquanto o PactNet escolhe a porta.

O PactNet 5.0.1 também exige `WithHttpEndpoint` antes de `WithMessages` para verificar mensagens
([pact-net issue 530](https://github.com/pact-foundation/pact-net/issues/530)), então cada teste de provedor passa
primeiro um endpoint `http://localhost` de mentira.
:::

<div class="deeper">

**Para ir mais fundo:** [Mude um contrato de mensagem](/pt-BR/contributing/contracts) mostra como mudar uma mensagem
com segurança, gerar um pact de novo e acrescentar um novo.

</div>

## Saiba mais {#learn-more}

- Ian Robinson, [Consumer-Driven Contracts: A Service Evolution Pattern](https://martinfowler.com/articles/consumerDrivenContracts.html)
- Pact, [How Pact works](https://docs.pact.io/getting_started/how_pact_works), incluindo os message pacts
- Pact, [Matching](https://docs.pact.io/getting_started/matching)
- [PactNet no GitHub](https://github.com/pact-foundation/pact-net)
