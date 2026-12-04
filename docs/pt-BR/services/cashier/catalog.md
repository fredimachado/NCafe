# Catálogo de produtos

::: tip Em resumo
O Cashier mantém sua própria cópia do cardápio do Admin no Redis, montada só a partir das mensagens que o Admin envia.
Essas mensagens podem chegar atrasadas, duplicadas ou fora de ordem. Esta página explica as duas regras que mantêm a
cópia certa mesmo assim, e por que uma linha que já está em um pedido mantém o preço com que foi adicionada.
:::

## Por que o Cashier guarda uma cópia {#why-cashier-keeps-a-copy}

Em um café, o escritório decide o cardápio e o caixa imprime a própria lista de preços. Quando o escritório muda um
preço, ele manda uma atualização para o caixa. O caixa nunca entra no escritório para ler a lista oficial.

O NCafe funciona do mesmo jeito. O Admin é dono dos produtos. O Cashier precisa deles para montar carrinhos, mas a
[regra de integração](/pt-BR/concepts/microservices) do NCafe diz que um serviço nunca lê os dados de outro serviço.
Então o Admin publica uma mensagem para cada mudança, e o Cashier guarda no Redis o que precisa dessas mensagens, na
chave `cashier:product`.

`cashier:product` é um [hash](https://redis.io/docs/latest/develop/data-types/hashes/) do Redis, uma chave que guarda
muitos campos. O Cashier guarda um campo por id de produto. O valor é o produto em JSON, com a revisão dele no Admin:

```json
{
  "name": "Latte",
  "description": "Double shot",
  "price": 4,
  "isDeleted": false,
  "version": 1,
  "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301"
}
```

`GET /products` na API do Cashier devolve toda entrada que não está apagada. A página Cashier mostra essa lista como o
seu cardápio.

## Três mensagens, três filas {#three-messages-three-queues}

O worker do Admin publica três tipos de mensagem na **exchange** `admin`, o ponto de entrada com nome no
[RabbitMQ](/pt-BR/concepts/messaging) para onde os publicadores enviam:

| Mensagem | Enviada quando | Carrega |
|---|---|---|
| `ProductCreatedMessage` | Um produto é criado | `Id`, `Name`, `Description`, `Price`, `Version` |
| `ProductChangedMessage` | Um produto é editado | `Id`, `Name`, `Description`, `Price`, `Version` |
| `ProductDeletedMessage` | Um produto é apagado | `Id`, `Version` |

O Cashier escuta uma fila separada para cada tipo:

```mermaid
flowchart LR
  AW["admin-worker"] --> X{{"exchange admin"}}
  X --> Q1["cashier-service.admin.product_created_message"]
  X --> Q2["cashier-service.admin.product_changed_message"]
  X --> Q3["cashier-service.admin.product_deleted_message"]
  Q1 & Q2 & Q3 --> C["API do Cashier"]
  C --> R[("cashier:product")]
```

Três filas são três linhas de mensagens que não esperam umas pelas outras. Uma edição pode chegar ao Cashier antes da
criação que ela segue. O RabbitMQ também entrega cada mensagem pelo menos uma vez, então a mesma mensagem pode chegar
duas vezes. O Cashier precisa terminar com o cardápio certo, qualquer que seja a ordem e quantas cópias cheguem.

## A revisão mais alta vence {#highest-revision-wins}

Toda mensagem de produto carrega `Version`, a revisão daquele produto no Admin. A criação no Admin é a revisão 0, cada
edição soma um, e a exclusão é a última revisão. Uma criação ou uma edição sempre carrega o produto inteiro, todos os
campos, até os que a edição não mexeu.

Isso permite ao Cashier usar uma regra simples, chamada `PutIfNewer`. Guarde o produto da mensagem só se a `Version`
dela for maior que a já guardada. Caso contrário, mantenha a entrada guardada.

Aqui está um latte criado a 3.50 e editado para 4.00, com as mensagens chegando fora de ordem:

| Chega | Guardado antes | Resultado |
|---|---|---|
| `ProductChangedMessage`, versão 1, preço 4.00 | nada | Guarda a versão 1, preço 4.00 |
| `ProductCreatedMessage`, versão 0, preço 3.50 | versão 1 | Mantém a versão 1. A criação é mais antiga. |
| `ProductChangedMessage`, versão 1, preço 4.00, de novo | versão 1 | Mantém a versão 1. Mesma revisão. |

Qualquer ordem de chegada termina na revisão mais alta, então o cardápio sempre se acerta no produto mais recente do
Admin. Uma mensagem que não muda nada ainda é confirmada (ack), o que diz ao RabbitMQ que a mensagem foi tratada, e
assim o RabbitMQ não a envia de novo.

<div class="deeper">

**Para ir mais fundo:** [Duplicatas e idempotência](/pt-BR/concepts/idempotency) explica por que um handler que dá o
mesmo resultado duas vezes pode ser repetido com segurança.

</div>

## Exclusões deixam uma tombstone {#deletes-leave-a-tombstone}

Quando um produto é apagado, o Cashier não remove o campo dele. Ele grava uma **tombstone** (lápide), uma entrada que
diz "apagado" na revisão da exclusão:

```json
{
  "name": null,
  "description": null,
  "price": 0,
  "isDeleted": true,
  "version": 2,
  "id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301"
}
```

O Admin recusa qualquer mudança depois de uma exclusão, então a exclusão é sempre a última revisão de um produto. Uma
criação ou edição atrasada tem uma versão menor e não consegue trazer o produto de volta. `GET /products` esconde as
tombstones, e adicionar um produto apagado a um carrinho falha com 404 e `Product '{id}' was not found.`

## Gravado em disco antes de a mensagem ser confirmada {#written-to-disk-before-the-message-is-acknowledged}

O catálogo não tem outra fonte. Se o Redis perdesse uma gravação depois de o Cashier dizer ao RabbitMQ que a mensagem
foi tratada, nada a enviaria de novo. Por isso cada gravação precisa estar segura em disco primeiro.

O Redis pode registrar cada gravação em um
[arquivo append-only](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) em disco. O NCafe
roda o Redis com `appendonly yes` e `appendfsync everysec`, tanto no AppHost do Aspire quanto no Docker Compose, então
o Redis descarrega esse arquivo em disco uma vez por segundo. Depois de cada gravação no catálogo, o Cashier envia ao
Redis o comando [`WAITAOF`](https://redis.io/docs/latest/commands/waitaof/), que espera até a gravação ser descarregada
em disco. Só então o handler termina, e só então o consumidor confirma a mensagem.

O custo é velocidade. Cada mensagem de produto espera mais ou menos uma descarga, então cada fila trata mais ou menos
uma mensagem de produto por segundo. O Admin muda produtos raramente, então isso não é problema.

::: details Para ir mais fundo: como a gravação e a verificação funcionam
`IReadModelWriter<Product>.PutIfNewer` roda um [script Lua](https://redis.io/docs/latest/develop/programmability/eval-intro/)
no Redis, um pequeno programa que o Redis roda como um único passo sem interrupção. O script lê a entrada guardada,
compara a `version` dela com a da mensagem, e grava ou a entrada nova ou a guardada de volta, sem mudanças. Gravar de
volta a entrada mantida é importante. O `WAITAOF` só espera por gravações enviadas na mesma conexão. Se uma mensagem
velha não gravasse nada, o `WAITAOF` dela poderia retornar enquanto a gravação mais nova de outra instância ainda não
estava em disco.

Depois o writer envia `WAITAOF 1 0 2000`, que pede uma descarga local e nenhuma réplica, e espera até 2 segundos. Se o
Redis não confirmar a descarga a tempo, ou se a conexão mudou entre a gravação e a verificação, o writer lança uma
exceção. O consumidor trata isso como um problema passageiro e tenta a mensagem de novo. A API do Cashier também se
recusa a iniciar se a connection string do Redis não apontar exatamente um servidor.

Código-fonte: [`RedisReadModelWriter.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisReadModelWriter.cs),
[`RecordProductInCatalog.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RecordProductInCatalog.cs),
[`RemoveProductFromCatalog.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Commands/RemoveProductFromCatalog.cs).
:::

## Mensagens que o Cashier recusa {#messages-cashier-refuses}

O Cashier verifica cada criação e edição antes de guardá-la. Um id ou nome vazio, uma descrição ausente, um preço zero
ou menor, ou uma versão negativa significa que a mensagem está quebrada. Tentar de novo não resolveria, então o
consumidor manda a mensagem direto para a **fila de dead letters** da fila, uma fila lateral para mensagens que não
puderam ser tratadas, por exemplo `cashier-service.admin.product_created_message.dead-letter`.

Uma mensagem sem `Version` falha antes, quando o Cashier lê o JSON. Sem essa verificação, uma versão ausente seria lida
como 0 e tratada como a primeira revisão do Admin.

Um erro do Redis ou uma descarga que estoura o tempo é diferente. Isso é um problema passageiro, então o consumidor
tenta a mensagem de novo, até 4 tentativas no total, antes de mandá-la para dead letter.

<div class="deeper">

**Para ir mais fundo:** [Mensagens em dead letter](/pt-BR/operations/dead-letters) mostra como inspecionar e reenviar
essas mensagens.

</div>

## Uma linha no pedido mantém o primeiro preço {#a-line-on-an-order-keeps-its-first-price}

Quando o caixa toca em um produto, o Cashier copia o nome e o preço do produto do catálogo para o pedido, como parte do
evento `OrderItemAdded`. Daí em diante, o pedido usa a própria cópia.

Digamos que o carrinho do Sam tenha um latte a 3.50, e o Admin mude o latte para 4.00. Depois que o Cashier aplica essa
edição:

- Se o caixa adicionar outro latte ao carrinho do Sam, a linha passa a ter dois lattes a 3.50. Uma linha mantém o nome
  e o preço com que foi adicionada pela primeira vez.
- Um carrinho novo recebe lattes a 4.00.
- Se o Admin apagar o latte, a linha do Sam continua, mas nenhum carrinho consegue mais adicionar um latte.

Quando o pedido é feito, `OrderPlaced` guarda uma cópia de cada linha, e o Barista recebe exatamente essas linhas.

## Se o catálogo se perder {#if-the-catalog-is-lost}

O catálogo não tem checkpoint, então o Cashier não consegue reconstruí-lo sozinho. Se `cashier:product` se perder,
siga [Apague e reconstrua os dados](/pt-BR/operations/reset).

<div class="deeper">

**Para ir mais fundo:** [Cashier](/pt-BR/services/cashier/) mostra onde o catálogo se encaixa.
[Admin](/pt-BR/services/admin) explica como os produtos e suas revisões são feitos.

</div>

## Saiba mais {#learn-more}

- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
- Redis, [WAITAOF](https://redis.io/docs/latest/commands/waitaof/)
- Wikipedia, [Tombstone (data store)](https://en.wikipedia.org/wiki/Tombstone_(data_store))
- RabbitMQ, [Consumer acknowledgements and publisher confirms](https://www.rabbitmq.com/docs/confirms)
