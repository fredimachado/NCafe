# Admin

::: tip Em resumo
O Admin cuida do cardápio do café. Você cria, edita e apaga produtos na página Admin. O Admin guarda cada mudança como
um evento, um worker transforma esses eventos na lista de produtos que você vê, e o mesmo worker envia cada mudança ao
Cashier para que o balcão possa vender o produto.
:::

## O que pertence ao Admin {#what-admin-owns}

Pense no gerente que escreve o quadro do cardápio. O Admin é esse gerente. Ele é dono do nome, da descrição e do preço de
cada produto, e ninguém mais muda esses dados. O caixa trabalha com uma cópia do cardápio e nunca escreve no quadro.

Nos termos do NCafe:

- Cada produto é um **agregado**, um pequeno conjunto de dados que muda como uma unidade
  ([Martin Fowler](https://martinfowler.com/bliki/DDD_Aggregate.html)). A classe é `Product`.
- O Admin nunca sobrescreve um produto. Ele adiciona **eventos** como `ProductCreated` ao **stream** do produto, a lista
  de eventos que pertence àquele único produto. Os streams ficam no [KurrentDB](https://www.kurrent.io/), o event store.
  Isso é [event sourcing](/pt-BR/concepts/event-sourcing).
- O stream de um produto se chama `product-{id}`, onde o id é escrito como 32 dígitos hexadecimais sem hífens.

O Admin envia mensagens, mas nunca recebe nenhuma. A API do Admin nem se conecta ao RabbitMQ. Só o worker dele se
conecta, para publicar.

## Os projetos {#the-projects}

| Projeto | O que faz |
|---|---|
| [`NCafe.Admin.Domain`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain) | As regras. O agregado `Product`, seus três eventos, os comandos de criar, alterar e apagar, a consulta da lista de produtos, o modelo de leitura e o mapper do outbox. |
| [`NCafe.Admin.Api`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Api) | A API HTTP. Quatro endpoints sob `/products`, cada um entregando a requisição a um handler por meio do [MediatR](https://github.com/jbogard/MediatR), uma biblioteca que leva um objeto de requisição até a única classe que o trata. |
| [`NCafe.Admin.Worker`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Worker) | O programa em segundo plano, `admin-worker`. Ele monta a lista de produtos no Redis e publica mensagens de produto no RabbitMQ. |
| `NCafe.Admin.Domain.Tests`, `NCafe.Admin.Api.Tests`, `NCafe.Admin.Worker.Tests` | Os testes, descritos no fim desta página. |

<div class="deeper">

**Para ir mais fundo:** [Clean Architecture](/pt-BR/concepts/clean-architecture) explica por que as regras ficam em um
projeto próprio. [Workers](/pt-BR/services/workers) explica por que o worker é um programa separado.

</div>

## A página Admin {#the-admin-page}

A página Admin lista os produtos em uma tabela com **Name**, **Description** e **Price** (nome, descrição e preço).

- **New product** abre o diálogo **Create product**. O botão dele também se chama **Create product**.
- O ícone de lápis (**Edit**) abre **Edit product**. O botão **Save changes** fica desabilitado até você mudar um campo.
- O ícone de lixeira (**Delete**) pergunta "Delete Latte?" (com o nome do produto) e oferece **Cancel** e **Delete**.

## Criar um produto {#create-a-product}

A página envia `POST /admin/products` pelo [gateway](/pt-BR/services/gateway), que repassa a requisição para a API do
Admin como `POST /products`.

```json
{ "name": "Flat white", "description": "Velvet milk", "price": 4.2 }
```

1. A API entrega o corpo ao `CreateProductHandler`.
2. O handler cria um novo `Product` com um id novo. O construtor verifica as regras abaixo e gera `ProductCreated`.
3. O handler salva o produto. O KurrentDB cria o stream `product-{id}` com um evento dentro.
4. A API responde `201 Created`, o [código de status HTTP](/pt-BR/concepts/http-apis) para "algo novo foi criado". O
   corpo vem vazio, então a página não fica sabendo o novo id por essa resposta.

| Campo | Regra | Resposta quando a regra é violada |
|---|---|---|
| `name` | Não pode ser vazio nem só espaços | 400, "The product name must not be null or empty." |
| `name` | No máximo 100 caracteres, o mesmo limite do formulário do Admin | 400, "The product name must be at most 100 characters." |
| `price` | Precisa ser maior que zero | 400, "The price '0' must be greater than zero." (com o preço enviado) |
| `description` | Opcional. No máximo 200 caracteres. Uma descrição ausente é guardada como texto vazio. | 400, "The product description must be at most 200 characters." |

As mesmas regras valem para uma edição. O código é `Validate` em
[`Product.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Entities/Product.cs).

::: details Para ir mais fundo: por que o produto novo aparece um instante depois
A API responde assim que o evento é armazenado. A lista na página vem do Redis, que o `admin-worker` preenche um
instante depois. Por isso, depois de uma criação, a página recarrega a lista até cinco vezes, com 600 ms de intervalo,
até aparecer um produto com aquele nome e um id novo. Depois de uma edição, ela espera do mesmo jeito até a versão do
produto chegar à que a API devolveu. O código é `waitForProducts` em
[`products.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/admin/products.ts).
:::

O Admin não verifica se um nome é único: dois produtos podem se chamar `Latte`.
[Consistência eventual](/pt-BR/concepts/consistency) explica por que uma regra entre vários agregados é difícil e as
formas usuais de garanti-la.

## Versões: a prova de que você viu a mais recente {#versions-proof-that-you-saw-the-latest}

Duas pessoas podem abrir o mesmo produto ao mesmo tempo. Se as duas salvarem, o segundo salvamento desfaria o primeiro
sem aviso. O NCafe impede isso com uma **versão**.

A versão de um produto é o número do último evento no stream dele. O primeiro evento é o número 0, então um produto novo
tem versão 0, um produto editado tem versão 1, e assim por diante. `GET /admin/products` devolve a versão junto com cada
produto. A edição e a exclusão mandam a versão de volta para dizer "estou mudando o produto como ele estava nesta
versão".

O Admin carrega o produto e compara. Se o stream andou, outra pessoa mudou o produto nesse meio-tempo, e o Admin responde
`409 Conflict` com o tipo de problema `/problems/version-conflict`. O tipo de problema é um rótulo curto no corpo do erro
que diz que tipo de erro aconteceu. A página então mostra "Latte was changed elsewhere" com "Reloading the menu." e
carrega a lista de novo. Nada é salvo. Essa abordagem se chama
[concorrência otimista](https://en.wikipedia.org/wiki/Optimistic_concurrency_control).

<div class="deeper">

**Para ir mais fundo:** [Versões e conflitos](/pt-BR/concepts/concurrency) explica a verificação de versão em todos os
serviços.

</div>

## Editar um produto {#edit-a-product}

A página envia `PUT /admin/products/{id}` com o produto inteiro e a versão que ela mostrava:

```json
{ "name": "Flat white", "description": "Velvet milk", "price": 4.2, "version": 3 }
```

1. O `ChangeProductHandler` carrega o produto na versão 3. Uma versão diferente dá 409. Um id desconhecido dá 404.
2. `Product.Change` verifica se o produto não foi apagado, verifica as regras e gera `ProductChanged`.
3. O handler salva, e a API responde `200 OK` com a nova versão, `{"version":4}`.

`ProductChanged` sempre carrega o produto inteiro, não só os campos que você mudou. Assim um único evento descreve o
produto por completo, e o Cashier pode aplicá-lo sem saber o que veio antes.

Uma edição que não muda nada ainda armazena um `ProductChanged`. O comentário em `Product.cs` dá dois motivos. A página
desabilita **Save changes** até um campo mudar, e um estado idêntico não causa problema ao Cashier.

O campo `version` é obrigatório. Um corpo sem ele recebe `400 Bad Request` em vez de ser tratado como versão 0.

## Apagar um produto {#delete-a-product}

A página envia `DELETE /admin/products/{id}?version=4`. Aqui a versão vai no endereço, porque uma exclusão não tem
corpo. Sem ela, a API responde 400.

1. O `DeleteProductHandler` carrega o produto naquela versão.
2. `Product.Delete` gera `ProductDeleted`.
3. O handler salva, e a API responde `204 No Content`.

Uma exclusão é definitiva. Depois de `ProductDeleted`, o produto recusa qualquer outra mudança, e uma edição ou uma
segunda exclusão responde `404 Not Found` com "Product with id '...' was not found." Não existe restauração.

Isso importa para o Cashier. `ProductDeleted` é sempre o último evento do stream de um produto, então sempre tem a
versão mais alta. O Cashier guarda uma **tombstone** (lápide), um marcador que diz "este produto foi apagado na versão
N", e ignora qualquer criação ou edição mais antiga que chegue atrasada. Uma restauração quebraria essa regra.

::: details Para ir mais fundo: uma exclusão que a tela não viu
Digamos que sua tela ainda mostre um produto na versão 0, mas outra pessoa o apagou, e o stream dele agora está na
versão 1. Se você editar o produto, o Admin compara as versões primeiro e responde 409, não 404. A verificação de versão
roda antes de qualquer regra sobre o produto. Sua página recarrega o cardápio, e o produto some dele. `ChangeProductTests`
nos testes da API fixa esse caso.
:::

<div class="deeper">

**Para ir mais fundo:** [Catálogo de produtos](/pt-BR/services/cashier/catalog) mostra como o Cashier usa a versão de
cada mensagem e guarda as tombstones.

</div>

## A lista que você vê: `admin:product` {#the-list-you-see-admin-product}

O Admin não monta a lista de produtos a partir dos eventos a cada requisição. O `admin-worker` mantém uma cópia pronta
no [Redis](https://redis.io/), um banco de dados rápido em memória. Essa cópia se chama **modelo de leitura**, e o
código que a mantém atualizada é uma **projeção**. Separar o lado de escrita do lado de leitura dessa forma é
[CQRS](/pt-BR/concepts/cqrs).

O worker acompanha `$ce-product`, um stream que o KurrentDB preenche com todos os eventos de todos os streams
`product-...`. O `ProductProjectionService` diz o que cada evento faz com a lista:

| Evento | Mudança no modelo de leitura |
|---|---|
| `ProductCreated` | Adiciona o produto com nome, descrição e preço |
| `ProductChanged` | Sobrescreve nome, descrição e preço |
| `ProductDeleted` | Define `isDeleted` como true. A linha continua lá. |

A lista fica em um único [hash do Redis](https://redis.io/docs/latest/develop/data-types/hashes/), uma chave que guarda
muitos campos com nome. A chave é `admin:product`. Cada campo é um id de produto com o produto em JSON, e um campo
extra, `$checkpoint`, registra até onde o worker já leu. A projeção também guarda a `version` de cada produto, o número
do último evento que ela aplicou.

`GET /admin/products` lê esse hash e deixa de fora todo produto com `isDeleted` marcado. A API e o worker usam o mesmo
prefixo de chave, `admin`, definido por `ReadModels:KeyPrefix` nos arquivos `appsettings.json` de cada um.

<div class="deeper">

**Para ir mais fundo:** [Projeções e modelos de leitura](/pt-BR/concepts/projections) explica os checkpoints e o que
acontece quando o Redis perde dados. O código-fonte é
[`ProductProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/Projections/ProductProjectionService.cs).

</div>

## Avisando o Cashier: três mensagens {#telling-cashier-three-messages}

O Cashier precisa do cardápio para vender produtos, mas não pode ler os streams nem as chaves do Redis do Admin. Por
isso o Admin envia cada mudança como uma mensagem pelo [RabbitMQ](/pt-BR/concepts/messaging), o message broker.

A API do Admin nunca publica. O `admin-worker` roda um **relay do outbox** que lê os eventos armazenados e publica uma
mensagem para cada um. Se o RabbitMQ estiver fora do ar, os eventos esperam em segurança no KurrentDB e saem depois.
Esse é o [padrão outbox](/pt-BR/concepts/outbox).

```mermaid
flowchart TB
  P["Página Admin"] -- "POST, PUT, DELETE" --> A["API do Admin"]
  A -- "armazena eventos" --> K[("KurrentDB<br/>streams de produtos")]
  K --> W["admin-worker"]
  W -- "projeção" --> R[("Redis<br/>admin:product")]
  R -- "GET /admin/products" --> P
  W -- "relay do outbox" --> MQ[["RabbitMQ<br/>exchange admin"]]
  MQ --> C["Cashier"]
  C --> CP[("Redis<br/>cashier:product")]
```

O relay pergunta ao `AdminOutboxMapper` o que cada evento significa para o mundo de fora:

```csharp
// src/Admin/NCafe.Admin.Domain/Messages/AdminOutboxMapper.cs
public OutboxMapping Map(Event @event) => @event switch
{
    ProductCreated created => new OutboxMapping.Publish(
        new ProductCreatedMessage(created.Id, created.Name, created.Description, created.Price, created.Version)),
    ProductChanged changed => new OutboxMapping.Publish(
        new ProductChangedMessage(changed.Id, changed.Name, changed.Description, changed.Price, changed.Version)),
    ProductDeleted deleted => new OutboxMapping.Publish(new ProductDeletedMessage(deleted.Id, deleted.Version)),
    _ => new OutboxMapping.Ignore(),
};
```

| Mensagem | Campos | Routing key |
|---|---|---|
| `ProductCreatedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `product_created_message` |
| `ProductChangedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `product_changed_message` |
| `ProductDeletedMessage` | `Id`, `Version` | `product_deleted_message` |

As três vão para a **exchange** `admin`, o ponto de entrada com nome no RabbitMQ para onde os publicadores enviam. O
`appsettings.json` do worker define isso com `RabbitMq:ExchangeName`. A **routing key** (chave de roteamento) é um
rótulo em cada mensagem, e o RabbitMQ copia a mensagem para cada fila ligada à exchange com essa chave. O Cashier liga
uma fila por chave.

`Version` é o número do evento no stream do produto. O Cashier usa esse número para pôr as mensagens de um produto em
ordem, porque as três mensagens viajam em três filas separadas e podem chegar em qualquer ordem.

::: details Para ir mais fundo: por que o admin-worker espera o Cashier no Aspire
O relay publica com roteamento obrigatório (mandatory). O RabbitMQ devolve uma mensagem que não tem nenhuma fila ligada,
a publicação conta como falha, e o relay tenta de novo mais tarde. A API do Cashier declara e liga as filas de produto
quando inicia. Por isso o host do Aspire só inicia o `admin-worker` depois que o `cashier-api` está de pé, em
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs).
:::

<div class="deeper">

**Para ir mais fundo:** [Catálogo de produtos](/pt-BR/services/cashier/catalog) acompanha essas mensagens dentro do
Cashier. [Mensagens entre serviços](/pt-BR/reference/messages) lista todas as mensagens do NCafe.

</div>

## Testes {#tests}

| Projeto | O que verifica |
|---|---|
| [`NCafe.Admin.Domain.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain.Tests) | As regras de `Product`, inclusive que nada pode vir depois de uma exclusão. Os handlers carregam na versão que o comando traz. O mapper transforma cada evento na mensagem certa depois de uma ida e volta em JSON, na versão do evento. A consulta esconde os produtos apagados. |
| [`NCafe.Admin.Api.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Api.Tests) | Os códigos de status e os corpos de erro de cada endpoint, rodando em memória com um repositório falso. A API não envia cabeçalhos [CORS](https://developer.mozilla.org/en-US/docs/Web/HTTP/CORS), os cabeçalhos de permissão do navegador que só o gateway envia. Ela usa o mesmo prefixo de chave do seu worker e não tem conexão com o RabbitMQ. `Contracts/CashierContractTests.cs` confere a publicação real do Admin contra o que o Cashier espera em `contracts/pacts/Cashier-Admin.json`. |
| [`NCafe.Admin.Worker.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Worker.Tests) | O worker roda a projeção de produtos e o relay, em `$ce-product` e na exchange `admin`. Os handlers da projeção preenchem os campos certos. |

Nenhum desses testes precisa de KurrentDB, RabbitMQ ou Redis rodando.

<div class="deeper">

**Para ir mais fundo:** [Testes de contrato](/pt-BR/concepts/contract-testing) explica o arquivo de pact.
[API e eventos do Admin](/pt-BR/reference/admin) lista todos os endpoints, eventos, mensagens e configurações.

</div>

## Saiba mais {#learn-more}

- Martin Fowler, [DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html)
- Microsoft, [Event Sourcing pattern](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
- Wikipedia, [Tombstone (data store)](https://en.wikipedia.org/wiki/Tombstone_(data_store))
