# Projeções e modelos de leitura

::: tip Em resumo
Os comandos guardam eventos no KurrentDB, mas nenhuma tela lê eventos. O worker de cada serviço transforma os eventos
em dados no formato de uma tela e os guarda no Redis. Esta página explica como essa projeção roda, como ela lembra onde
parou, o que acontece quando ela falha e por que uma tela pode ficar um instante atrás de uma escrita.
:::

## O quadro e o marcador {#the-board-and-the-bookmark}

Imagine de novo o caderno de pedidos do café, com uma linha para tudo o que aconteceu. Ninguém lê o caderno inteiro
para descobrir quais bebidas estão prontas. Em vez disso, uma pessoa cuida do quadro de retirada. Cada vez que uma
linha nova entra no caderno, ela lê a linha e atualiza o quadro. Quando sai para um intervalo, ela deixa um marcador
no caderno, para saber de onde recomeçar.

O NCafe tem as mesmas três partes:

- Um **modelo de leitura** é um conjunto de dados mantido no formato de que uma tela precisa, como o quadro. A visão de
  pedidos do Cashier é um deles.
- Uma **projeção** é o código que lê os eventos em ordem e atualiza um modelo de leitura, como a pessoa no quadro.
- Um **checkpoint** é o marcador, a posição do último evento que a projeção aplicou.

Modelos de leitura são o lado de leitura do [CQRS](/pt-BR/concepts/cqrs). Eles são calculados a partir dos eventos,
então você pode jogar um fora e reconstruí-lo.

## Os modelos de leitura no NCafe {#the-read-models-in-ncafe}

O NCafe guarda todo modelo de leitura no [Redis](https://redis.io/docs/latest/), um banco de dados que mantém os dados
em memória. Cada modelo de leitura é um [hash](https://redis.io/docs/latest/develop/data-types/hashes/) do Redis, uma
chave que guarda uma pequena tabela de campos e valores. Cada campo é o id de um produto ou de um pedido, e o valor
dele é esse item em JSON.

| Chave no Redis | O que guarda | Montado a partir de | Mantido por |
|---|---|---|---|
| `admin:product` | O cardápio do Admin | `$ce-product` | Projeção do worker do Admin |
| `cashier:order` | Os pedidos feitos do Cashier | `$ce-order` | Projeção do worker do Cashier |
| `barista:baristaOrder` | As comandas do Barista | `$ce-baristaOrder` | Projeção do worker do Barista |
| `cashier:product` | A cópia do cardápio do Cashier | Mensagens de produto do Admin | Writer de modelo de leitura da API do Cashier |

Os três primeiros são projeções dos eventos do próprio serviço. Cada um lê o
[stream de categoria](/pt-BR/concepts/event-sourcing#category-streams-every-order-in-one-list) do seu serviço, que
liga todo evento de um tipo numa só lista. O último é diferente e tem
[uma seção só dele](#cashier-s-catalog-a-read-model-with-no-checkpoint) mais abaixo.

Uma chave tem duas partes. A primeira é a configuração `ReadModels:KeyPrefix` do serviço, que é `admin`, `cashier` ou
`barista`. A segunda é o nome da classe do modelo de leitura com a primeira letra minúscula. O mesmo nome escolhe o
stream de categoria, então a classe `Order` do Cashier lê `$ce-order` e escreve em `cashier:order`
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/ReadModelKeys.cs)).

O prefixo só pode ter letras minúsculas, dígitos e `-`, e o serviço se recusa a iniciar se não for assim. Sem `:` num
prefixo, a chave de um serviço nunca pode ser igual à de outro.

## Como uma projeção roda {#how-a-projection-runs}

Cada worker roda uma projeção como serviço em segundo plano. Esta é a do Cashier, depois de um pagamento:

```mermaid
sequenceDiagram
  participant W as Worker do Cashier
  participant K as KurrentDB
  participant R as Redis
  W->>R: lê o checkpoint de cashier:order
  R-->>W: 41
  W->>K: assina $ce-order após 41
  K-->>W: OrderPaid, posição 42
  W->>R: lê o pedido e o checkpoint
  W->>W: aplica OrderPaid ao pedido
  W->>R: grava o pedido e o checkpoint 42
```

1. O worker lê o checkpoint no Redis e assina o stream de categoria logo depois dele. Sem checkpoint, ele começa pelo
   primeiro evento.
2. O KurrentDB envia todo evento guardado depois dessa posição e, em seguida, cada evento novo assim que é anexado.
3. Para cada evento, o worker roda o handler correspondente e depois grava, juntos, o item alterado e o novo
   checkpoint.

Os handlers são curtos. Cada um diz qual evento cria um item e quais eventos o alteram:

```csharp
projection.OnCreate<OrderPlaced>(Placed);
// ...
projection.OnUpdate<OrderPaid>(@event => @event.Id, (@event, order) =>
{
    order.Payment = PaymentStatus.Paid;
    order.PaidAt = @event.PaidAt;
    order.PaymentDeclineReason = null;
});
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Projections/OrderProjection.cs)

Um evento sem handler é pulado, com uma linha de log como "Skipping event 'OrderCreated' because it is not mapped." A
visão de pedidos do Cashier começa em `OrderPlaced`, então os eventos de carrinho anteriores nunca chegam à visão.

### Todo evento mapeado avança a versão {#every-mapped-event-moves-the-version}

Cada item num modelo de leitura leva uma `Version`. A projeção a define como a posição do evento no stream do próprio
item, como `order-<id>`, então ela bate com a versão do agregado. As telas enviam essa versão no próximo comando. Veja
[Versões e conflitos](/pt-BR/concepts/concurrency).

Só um evento mapeado avança a versão. Por isso o Cashier mapeia `OrderChargeRequested`, mesmo ele não mudando nenhum
campo. O comentário no código diz por quê: uma visão uma revisão atrás do stream faria a próxima escrita da tela
virar um conflito de versão.

```csharp
// Changes no field, but must be mapped: only a mapped event moves the view's version, and a view one revision
// behind the stream makes the screen's next write a version conflict.
projection.OnUpdate<OrderChargeRequested>(@event => @event.Id, (_, _) => { });
```

## O checkpoint e o script de commit {#the-checkpoint-and-the-commit-script}

O checkpoint fica no mesmo hash que os itens, num campo chamado `$checkpoint`. Um id nunca contém `$`, então nenhum
item pode colidir com ele. Ele guarda uma posição no stream de categoria, como `$ce-order`, não no stream de um pedido.

Um commit precisa gravar o item e o checkpoint juntos. Se o worker salvasse o item e caísse antes de salvar o
checkpoint, ele aplicaria o mesmo evento duas vezes depois de reiniciar. Por isso o commit é um
[script Lua](https://redis.io/docs/latest/develop/interact/programmability/eval-intro/) que o Redis roda como um passo
único, sem nada rodando no meio:

```lua
local current = redis.call('HGET', KEYS[1], ARGV[1])
if (ARGV[2] == '' and current) or (ARGV[2] ~= '' and current ~= ARGV[2]) then
  return {0, current}
end
redis.call('HSET', KEYS[1], ARGV[3], ARGV[4], ARGV[1], ARGV[5])
return {1}
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisProjectionStore.cs)

O script primeiro verifica se o checkpoint guardado ainda é o que o worker espera. Só então ele escreve, e a única
escrita é um `HSET` do item e do checkpoint. Ou os dois mudam, ou nenhum muda.

Quando o worker reinicia, ele lê `$checkpoint` e continua dali. Ele registra no log "Subscribing to EventStore stream
'$ce-order' after checkpoint 41." e, depois de ler todos os eventos guardados, "Caught up with EventStore stream
'$ce-order'."

## Quando uma projeção falha {#when-a-projection-fails}

Muita coisa pode dar errado. O KurrentDB ou o Redis podem sumir, ou um handler pode lançar uma exceção. O worker então
registra um Error que começa com "Projection of EventStore stream '$ce-order' failed; resubscribing from the last
checkpoint", espera e assina de novo depois do checkpoint guardado. A espera começa em 1 segundo e dobra a cada nova
falha, até 30 segundos.

O checkpoint nunca passa de um evento cujo handler falha. Então um handler que sempre falha num evento **trava** a
projeção. Ela tenta esse evento de novo para sempre, com um Error a cada vez, e nunca chega aos eventos depois dele. O
modelo de leitura para de mudar, embora a API continue aceitando comandos.

Isso é de propósito. Uma projeção que pulasse o evento deixaria um modelo de leitura errado, e ninguém saberia. Uma
projeção travada faz barulho. Alguém corrige o handler ou os dados, reinicia o worker, e ele continua a partir do
checkpoint. [Quando algo dá errado](/pt-BR/operations/failures) lista os sintomas.

::: details Para ir mais fundo: as configurações de retry e uma falha permanente típica
As esperas vêm de `EventStore:Resubscribe:InitialDelay`, padrão de 1 segundo, e `EventStore:Resubscribe:MaxDelay`,
padrão de 30 segundos. O worker as verifica na inicialização. O atraso inicial precisa ser maior que zero, e o máximo
precisa ser pelo menos o atraso inicial e no máximo 5 minutos
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/ProjectionResubscribeSettings.cs)).

Uma falha permanente típica é uma atualização para um item que o modelo de leitura não tem. O handler de `OrderPaid`
precisa da visão de pedido que o `OrderPlaced` criou. Se ela não existir, o worker lança "Order {id} does not exist,
so OrderPaid cannot update it." e trava ali.

Se o KurrentDB encerrar a assinatura sem erro, o worker espera o atraso inicial e assina de novo, do mesmo jeito.
:::

## Duas cópias de um worker {#two-copies-of-one-worker}

O NCafe roda um worker por serviço. Enquanto um worker reinicia ou é publicado de novo, a cópia antiga e a nova podem
rodar lado a lado por um instante, as duas lendo os mesmos eventos e escrevendo no mesmo hash.

O script de commit deixa isso seguro, porque cada cópia só grava em cima do checkpoint que espera. Suponha que a cópia
A grave o evento 42. A cópia B então tenta gravar o evento 42 em cima do checkpoint 41, e o script recusa, porque o
checkpoint guardado agora é 42.

A cópia B vê que o 42 já inclui o evento dela, adota 42 como o próprio checkpoint e pula o evento. Cada evento muda o
modelo de leitura uma vez, e o checkpoint nunca anda para trás.

Um teste, `TwoInstances_ApplyEachEventOnce`, roda duas projeções contra um mesmo armazenamento para verificar isso
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure.Tests/EventStore/EventStoreProjectionServiceTests.cs)).

## Quando o Redis volta no tempo {#when-redis-goes-back-in-time}

O Redis mantém os dados em memória. Com `appendonly yes`, ele também escreve cada mudança num
[arquivo append-only](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) em disco e o repete
ao iniciar. O NCafe roda o Redis com `appendfsync everysec`, que descarrega esse arquivo no disco mais ou menos uma vez
por segundo. Uma queda pode perder o último segundo de escritas.

Então o Redis pode voltar mais antigo do que o worker o viu por último. O mesmo acontece se alguém apagar uma chave ou
restaurar um backup antigo. Os itens e o checkpoint ficam num só hash e foram gravados juntos, então voltam juntos. O
modelo de leitura continua consistente, só mais antigo.

O worker percebe no próximo evento mapeado. O checkpoint que ele encontra não é o que ele espera, então ele lança uma
exceção cuja mensagem termina com "The read side changed under it; resubscribing from the stored checkpoint." O worker
registra isso com o mesmo Error "Projection of EventStore stream … failed" de qualquer outra falha. Depois ele assina
de novo a partir do checkpoint guardado e aplica de novo os eventos perdidos. Se a chave inteira sumiu, ele começa pelo
primeiro evento e reconstrói o modelo de leitura.

Um worker parado não percebe nada até o próximo evento chegar, então até lá a API serve os dados mais antigos. Para
reconstruir um modelo de leitura de propósito, apague a chave dele e reinicie o worker.
[Apague e reconstrua os dados](/pt-BR/operations/reset) mostra como.

[Backups e alta disponibilidade](/pt-BR/beyond/backup) explica de quais armazenamentos um sistema de verdade faz
backup e o que uma restauração para um ponto antigo quebra.

## O catálogo do Cashier: um modelo de leitura sem checkpoint {#cashier-s-catalog-a-read-model-with-no-checkpoint}

O Cashier precisa de nomes e preços de produtos para preencher um carrinho. Os produtos pertencem ao Admin, e um
serviço nunca lê os streams de outro serviço. Veja [Microsserviços](/pt-BR/concepts/microservices).

Então o Admin publica uma mensagem para cada mudança: `ProductCreatedMessage`, `ProductChangedMessage` ou
`ProductDeletedMessage`. Cada uma leva a `Version` do produto no Admin. A API do Cashier as recebe e mantém a própria
cópia em `cashier:product`.

Esse modelo de leitura não tem checkpoint. O Cashier não tem nenhum stream que possa ler de novo, e uma
[mensagem](/pt-BR/concepts/messaging) some da fila assim que o Cashier a confirma (ack). Por isso o catálogo segue duas
outras regras, por meio de `IReadModelWriter<Product>`:

1. **Ficar com a mais nova.** `PutIfNewer` só guarda uma entrada se a `Version` dela for maior que a guardada. As três
   mensagens chegam por três filas, então podem vir em qualquer ordem e mais de uma vez. Qualquer ordem termina no mesmo
   catálogo. Um delete deixa uma **tombstone** (lápide), uma entrada marcada como `IsDeleted` na versão do delete. O
   Admin recusa qualquer mudança depois de um delete, então nenhuma mensagem posterior consegue trazer o produto de
   volta.
2. **Garantir a durabilidade antes de dizer sim.** Uma escrita perdida nunca poderia ser reconstruída. Então, depois
   de cada escrita, o writer pede ao Redis que confirme que a escrita está em disco antes de o Cashier confirmar a
   mensagem.

```csharp
public Task PutIfNewer(T model) =>
    WriteDurably(database => database.ScriptEvaluateAsync(
        PutIfNewerScript, [_key], [model.Id.ToString(), ReadModelJson.Serialize(model), model.Version],
        CommandFlags.DemandMaster));
```

[Código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisReadModelWriter.cs)

::: details Para ir mais fundo: como o writer prova que uma escrita está em disco
Depois da escrita, o writer envia [`WAITAOF`](https://redis.io/docs/latest/commands/waitaof/) `1 0 2000`. O Redis
responde quando o arquivo append-only com as escritas dessa conexão foi descarregado no disco, ou depois de 2
segundos. Com `appendfsync everysec` isso leva até cerca de um segundo, então cada mensagem de produto espera mais ou
menos isso.

- Se o descarregamento não for confirmado a tempo, o writer lança `TimeoutException`. O consumidor trata isso como uma
  falha transitória, que pode passar sozinha, e tenta a mensagem de novo.
- O `WAITAOF` só cobre escritas enviadas na mesma conexão. O writer anota o id da conexão e a contagem de sockets antes
  da escrita e depois do `WAITAOF`. Se algum dos dois mudou, ele lança uma exceção e a mensagem é tentada de novo.
- Uma mensagem mais antiga que a entrada guardada ainda reescreve a entrada guardada sem mudanças. Assim o
  descarregamento cobre a entrada que vence, mesmo que outra cópia do Cashier a tenha escrito.
- O `WAITAOF` bloqueia a conexão que o envia. Por isso o writer tem a própria conexão com o Redis, chamada
  `ncafe-read-model-writer`, e as leituras nunca ficam na fila atrás dela.
- A prova só vale para um servidor Redis avulso. Uma connection string com mais de um endpoint impede o serviço de
  iniciar.
- Um tipo de modelo de leitura tem um único writer, ou uma projeção ou um `IReadModelWriter`, nunca os dois. Registrar
  os dois impede o serviço de iniciar.
:::

Como o catálogo não consegue se reconstruir sozinho, perder `cashier:product` exige repetir manualmente os eventos do
Admin. [Catálogo de produtos](/pt-BR/services/cashier/catalog) explica como.

## O que o atraso significa para as telas {#what-lag-means-for-screens}

Quando um comando dá certo, a API responde na hora com a nova versão. O modelo de leitura alcança a mudança um instante
depois, quando o worker já leu o evento e o gravou. Um `GET` enviado nesse intervalo ainda devolve os dados antigos.
Isso é [consistência eventual](https://en.wikipedia.org/wiki/Eventual_consistency). Todo modelo de leitura chega ao
estado mais recente, só que não no mesmo instante da escrita.

Cada tela lida com isso do seu jeito:

- **Admin:** depois que você cria ou edita um produto, a página pede o cardápio de novo, até 5 vezes, com 600 ms de
  intervalo, até a lista mostrar o produto novo ou a versão salva.
- **Pedidos do Cashier:** a lista recarrega a cada 3 segundos. Até uma linha chegar à versão que uma escrita devolveu,
  a tela mostra os campos que essa escrita mudou, como o novo status de pagamento, por cima da linha mais antiga.
- **Pickup:** o quadro recarrega a cada 3 segundos.
- **Quadro do Barista:** a API envia cada mudança para todos os quadros abertos logo depois da escrita, e a página
  recarrega a lista completa a cada 10 segundos. Veja [Atualizações ao vivo](/pt-BR/concepts/real-time).

<div class="deeper">

**Para ir mais fundo:** [A web UI](/pt-BR/services/web-ui/) mostra como cada tela busca e guarda dados, e
[Workers](/pt-BR/services/workers) mostra o que mais roda ao lado de cada projeção.

</div>

[Consistência eventual](/pt-BR/concepts/consistency) explica quais dados estão sempre em dia e como cada tela mostra as
suas próprias mudanças.

## Para saber mais {#learn-more}

- Microsoft, [Materialized View pattern](https://learn.microsoft.com/azure/architecture/patterns/materialized-view)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
- Redis, [Hashes](https://redis.io/docs/latest/develop/data-types/hashes/)
- Martin Fowler, [CQRS](https://martinfowler.com/bliki/CQRS.html)
