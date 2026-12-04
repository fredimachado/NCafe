# API e eventos do Admin

::: tip Em resumo
Esta página lista tudo o que o Admin expõe e armazena: os endpoints HTTP com exemplos de requisições e respostas, os
textos de erro, os eventos, as mensagens que ele envia, as configurações, a chave no Redis e os estados de um produto.
Use-a para consultar. A página do [Admin](/pt-BR/services/admin) explica por que cada regra existe.
:::

## Endereços {#addresses}

O Admin tem dois programas. A **API do Admin** responde requisições HTTP com JSON. O **worker do Admin** não tem
endpoints próprios além das verificações de saúde. Ele preenche a lista de produtos no [Redis](https://redis.io/), um
banco de dados rápido em memória, e publica as mensagens do Admin.

| Programa | Rodando sozinho | Docker Compose |
|---|---|---|
| API do Admin | `http://localhost:5010` | `http://localhost:5010` |
| Worker do Admin | `http://localhost:5015` | nenhuma porta publicada |

A web UI não chama a API diretamente. Ela passa pelo [gateway](/pt-BR/services/gateway), o ponto de entrada único em
`http://localhost:5050`, que encaminha todo caminho que começa com `/admin` e remove esse prefixo. Então
`GET /admin/products` no gateway chega como `GET /products` na API do Admin. Sob o [Aspire](/pt-BR/run/aspire), o
painel mostra o endereço de cada programa.

No ambiente Development, a API também serve o Swagger, uma página que lista os endpoints e deixa você testá-los, em
`/swagger`.

## Endpoints {#endpoints}

Toda escrita que muda um produto existente precisa da `version` que a tela viu por último. Os nomes das propriedades
JSON são camelCase, ou seja, começam com letra minúscula, como em `isDeleted`.

| Endpoint | Pelo gateway | Corpo | Sucesso |
|---|---|---|---|
| `GET /products` | `GET /admin/products` | nenhum | 200, os produtos que não foram apagados |
| `POST /products` | `POST /admin/products` | `name`, `description`, `price` | 201, `Location: /products`, corpo vazio |
| `PUT /products/{id}` | `PUT /admin/products/{id}` | `name`, `description`, `price`, `version` | 200, `{ version }` |
| `DELETE /products/{id}?version={version}` | `DELETE /admin/products/{id}?version={version}` | nenhum | 204, corpo vazio |
| `GET /healthz` | `GET /admin/healthz` | nenhum | 200, o texto `OK` |

`GET /health` e `GET /alive` são verificações de saúde (health checks), pequenos endpoints que dizem se o processo
está funcionando. Eles só existem no ambiente Development. O worker também os tem, e o Aspire usa o `/alive` do worker
para saber quando ele está de pé.
O worker também responde a `GET /healthz` com `OK` em qualquer ambiente, para as verificações de saúde dos contêineres.

`POST /products` não devolve o id do produto novo. A página Admin recarrega a lista para vê-lo.

Código-fonte: [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Api/Program.cs).

## Erros {#errors}

Todo erro é um corpo [problem details](https://www.rfc-editor.org/rfc/rfc9457), o formato JSON padrão para erros HTTP,
com o content type `application/problem+json`. Ele tem `type`, `title`, `status`, `detail` e um `traceId`. O `traceId`
identifica a requisição, para você encontrar os logs e o [trace](/pt-BR/concepts/observability) dela.

| Status | Quando |
|---|---|
| 400 | Um valor é inválido, `version` está faltando ou o JSON não pode ser lido |
| 404 | O produto não existe, ou foi apagado |
| 409 com `type: /problems/version-conflict` | O produto já passou da `version` que você enviou. Recarregue e decida de novo. |
| 500 | Qualquer outra coisa, como o event store ou o Redis fora do ar. Nenhum detalhe é dado. |

Um conflito de versão fica assim:

```json
{
  "type": "/problems/version-conflict",
  "title": "Conflict",
  "status": 409,
  "detail": "Product '3f2504e0-4f89-11d3-9a0c-0305e82c3301' was changed by someone else.",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

Os textos de `detail` que o próprio Admin escreve:

| Status | `detail` | Gerado por |
|---|---|---|
| 400 | `The product name must not be null or empty.` | criar, editar. Também para um nome só de espaços. |
| 400 | `The product name must be at most 100 characters.` | criar, editar |
| 400 | `The price '{price}' must be greater than zero.` | criar, editar |
| 400 | `The product description must be at most 200 characters.` | criar, editar |
| 404 | `Product with id '{id}' was not found.` | editar, apagar |
| 409 | `Product '{id}' was changed by someone else.` | editar, apagar |

Uma descrição ausente é permitida e armazenada como texto vazio. A API confere a versão antes de qualquer outra regra,
então uma edição com uma versão antiga responde 409 mesmo quando o produto foi apagado nesse meio-tempo.

Código-fonte: [`Exceptions`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain/Exceptions),
[`Product.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Entities/Product.cs),
[`ProblemDetailsExceptionHandler.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/Http/ProblemDetailsExceptionHandler.cs).

## Exemplos de requisição e resposta {#request-and-response-examples}

Estes exemplos acompanham um produto da criação até a exclusão, então cada `version` é a que o passo anterior gerou. O
id do produto é `3f2504e0-4f89-11d3-9a0c-0305e82c3301`.

### Criar um produto {#create-a-product}

```http
POST /products
Content-Type: application/json

{ "name": "Latte", "description": "Espresso and steamed milk", "price": 3.5 }
```

```http
HTTP/1.1 201 Created
Location: /products
```

O Admin armazenou `ProductCreated` como o primeiro evento do produto, então o produto está na versão 0.

### Listar os produtos {#list-the-products}

```http
GET /products
```

```http
HTTP/1.1 200 OK

[
  {
    "name": "Latte",
    "description": "Espresso and steamed milk",
    "price": 3.5,
    "isDeleted": false,
    "version": 0,
    "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301"
  }
]
```

`version` é a versão do stream do produto, pronta para ser enviada de volta na próxima escrita. `isDeleted` é sempre
`false` aqui, porque a lista deixa de fora os produtos apagados. A ordem dos produtos não é fixa.

### Editar um produto {#edit-a-product}

Uma edição envia o produto inteiro, não só o campo que mudou.

```http
PUT /products/3f2504e0-4f89-11d3-9a0c-0305e82c3301
Content-Type: application/json

{ "name": "Latte", "description": "Double shot", "price": 4, "version": 0 }
```

```http
HTTP/1.1 200 OK

{ "version": 1 }
```

Uma edição que não muda nada ainda armazena um `ProductChanged` e responde com a próxima versão.

### Apagar um produto {#delete-a-product}

```http
DELETE /products/3f2504e0-4f89-11d3-9a0c-0305e82c3301?version=1
```

```http
HTTP/1.1 204 No Content
```

Apagar é definitivo. Uma edição ou exclusão posterior desse produto responde 404, ou 409 se enviar uma versão mais
antiga.

## Eventos {#events}

Um evento é o registro de algo que aconteceu com um produto. O Admin armazena esses eventos no
[KurrentDB](https://www.kurrent.io/), o event store que antes se chamava EventStoreDB. Cada produto tem o seu próprio
**stream**, uma lista ordenada de eventos, chamado `product-{id}`, onde o id é escrito com 32 dígitos hexadecimais sem
hifens. O worker lê todos os produtos de uma vez pelo **category stream** `$ce-product`, que o KurrentDB monta a partir
de todo stream cujo nome começa com `product-`. Todo evento também leva o `Id` do produto.

| Evento | Campos | Armazenado quando |
|---|---|---|
| `ProductCreated` | `Name`, `Description`, `Price` | Um produto é criado. Sempre o primeiro evento do stream, versão 0. |
| `ProductChanged` | `Name`, `Description`, `Price`, o produto inteiro depois da edição | Um produto é editado |
| `ProductDeleted` | nenhum | Um produto é apagado. Sempre o último evento do stream. |

Código-fonte: [`Events`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain/Events).

## Mensagens {#messages}

O Admin não consome mensagens. A API do Admin não se conecta ao [RabbitMQ](https://www.rabbitmq.com/), o message
broker que leva as mensagens entre os serviços do NCafe. O [relay do outbox](/pt-BR/concepts/outbox) do worker, a parte
que transforma eventos armazenados em mensagens, lê cada evento armazenado e publica uma mensagem para ele na
**exchange** `admin`, o ponto de entrada nomeado no RabbitMQ para onde os publicadores enviam. A **routing key**, o
rótulo que decide quais filas recebem uma cópia, é o nome da mensagem em snake_case, palavras em minúsculas unidas por
sublinhados.

| Mensagem | Campos | Do evento | Routing key | Fila do Cashier |
|---|---|---|---|---|
| `ProductCreatedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `ProductCreated` | `product_created_message` | `cashier-service.admin.product_created_message` |
| `ProductChangedMessage` | `Id`, `Name`, `Description`, `Price`, `Version` | `ProductChanged` | `product_changed_message` | `cashier-service.admin.product_changed_message` |
| `ProductDeletedMessage` | `Id`, `Version` | `ProductDeleted` | `product_deleted_message` | `cashier-service.admin.product_deleted_message` |

`Version` é a versão do evento no stream do produto. O Cashier a usa para ignorar uma mensagem mais antiga do que a que
já aplicou. Os corpos das mensagens usam nomes de propriedade em PascalCase, que começam com letra maiúscula, como no
record C#:

```json
{ "Id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Name": "Latte", "Description": "Double shot", "Price": 4, "Version": 1 }
```

Cada mensagem também leva o id do evento armazenado como message id e o id do produto como
[correlation id](/pt-BR/reference/glossary#correlation-id), um rótulo que liga mensagens relacionadas. O relay publica
com roteamento mandatory, então uma mensagem sem nenhuma fila ligada conta como uma publicação que falhou e é tentada
de novo. [Mensagens entre serviços](/pt-BR/reference/messages) tem todas as mensagens do NCafe.

Código-fonte: [`Messages`](https://github.com/fredimachado/NCafe/tree/main/src/Admin/NCafe.Admin.Domain/Messages),
[`Cashier-Admin.json`](https://github.com/fredimachado/NCafe/blob/main/contracts/pacts/Cashier-Admin.json).

## Configurações {#settings}

Estes são os valores no `appsettings.json` de cada projeto, ou o padrão embutido quando o arquivo não define nenhum. Sob
o Aspire, as connection strings vêm do AppHost.

| Configuração | Projeto | Valor | O que faz |
|---|---|---|---|
| `ConnectionStrings:EventStore` | API, worker | `esdb://localhost:2113?tls=false` | Onde está o KurrentDB. O nome diz EventStore porque o KurrentDB antes se chamava EventStoreDB. |
| `ConnectionStrings:Redis` | API, worker | `localhost:6379` | Onde está o Redis |
| `ConnectionStrings:RabbitMq` | worker | `amqp://myuser:mypassword@localhost:5672` | Onde está o RabbitMQ. A API não tem essa configuração. |
| `ReadModels:KeyPrefix` | API, worker | `admin` | O começo de toda chave no Redis. Só letras minúsculas, dígitos e `-`. A API e o worker têm que usar o mesmo valor. |
| `RabbitMq:ExchangeName` | worker | `admin` | A exchange onde o relay do outbox publica |
| `EventStore:OutboxRelay:Stream` | worker | `$ce-product` | O stream que o relay do outbox lê |
| `EventStore:OutboxRelay:GroupName` | worker | `admin-outbox-relay` | O grupo de assinatura do relay, o nome com que o KurrentDB lembra até onde o relay chegou |
| `EventStore:OutboxRelay:InitialRetryDelay` | worker | 1 segundo | Espera depois de uma publicação que falhou, dobrada a cada vez |
| `EventStore:OutboxRelay:MaxRetryDelay` | worker | 30 segundos | A maior espera entre tentativas de publicação, no máximo 30 segundos |
| `EventStore:OutboxRelay:MaxRetryCount` | worker | 60 | Novas tentativas de um evento antes de o relay estacioná-lo (park), entre 1 e 100. Com 60, um evento recebe 61 entregas. Aplicado só quando o relay cria o grupo dele. |
| `EventStore:Resubscribe:InitialDelay` | worker | 1 segundo | Espera antes de a projeção assinar de novo depois de uma falha, dobrada a cada vez |
| `EventStore:Resubscribe:MaxDelay` | worker | 30 segundos | A maior espera antes de assinar de novo. No mínimo `InitialDelay`, no máximo 5 minutos. |

Um programa para na inicialização se uma configuração que ele valida estiver faltando ou fora do intervalo. Um evento
estacionado (parked) espera no KurrentDB até alguém reprocessá-lo, como explica
[Eventos estacionados](/pt-BR/operations/parked-events). [Configuração](/pt-BR/reference/configuration) cobre as
configurações de todos os serviços.

## Chave no Redis {#redis-key}

O Admin guarda a lista de produtos em um **hash** do Redis, uma única chave que contém muitos campos nomeados.

| Chave | Gravada por | Campos |
|---|---|---|
| `admin:product` | `admin-worker`, a [projeção](/pt-BR/concepts/projections) de produtos | Um campo por id de produto, com o produto em JSON, mais `$checkpoint`, a posição do último evento aplicado |

Um produto apagado continua no hash com `isDeleted` igual a `true`. `GET /products` o deixa de fora. Só o worker
grava essa chave. A API só a lê.

Código-fonte: [`ProductProjectionService.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/Projections/ProductProjectionService.cs).

## Estados de um produto {#product-states}

| De | Ação | Evento | Para |
|---|---|---|---|
| | Criar | `ProductCreated` | Ativo |
| Ativo | Editar | `ProductChanged` | Ativo |
| Ativo | Apagar | `ProductDeleted` | Apagado, definitivo |
| Apagado | Editar ou apagar | nenhum, 404 | Apagado |

Não há restauração. Apagar é sempre o último evento do produto, o que deixa o Cashier manter um produto apagado como um
marcador que nenhuma criação ou edição mais antiga consegue sobrescrever.

## Saiba mais {#learn-more}

- IETF, [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457)
- MDN, [HTTP response status codes](https://developer.mozilla.org/docs/Web/HTTP/Status)
- Microsoft, [Minimal APIs overview](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis)
- RabbitMQ, [Topics tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet)
