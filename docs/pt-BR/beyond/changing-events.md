# Mudar eventos e mensagens

::: tip Em resumo
O código muda o tempo todo, mas um evento guardado fica como foi escrito, e uma mensagem pode esperar numa fila enquanto
o código em volta dela muda. Esta página explica as formas usuais de mudar o formato de eventos e mensagens sem quebrar
o código que os lê: mudanças aditivas, leitores tolerantes, upcasting, novos tipos de evento e, em último caso, copiar
um stream. Ela também mostra por que guardar o nome da classe .NET junto com cada evento amarra os dados ao código. O
NCafe não usa quase nada disso. Quando o formato muda, ele apaga os dados.
:::

## Comandas antigas na gaveta {#old-tickets-in-the-drawer}

Imagine que o café passa a imprimir uma comanda nova, com uma linha para o tipo de leite. Os baristas aprendem o novo
formato. Aí alguém acha as comandas do mês passado numa gaveta e quer conferir um pedido antigo. Essas comandas não têm
a linha do leite. O barista que lê uma delas precisa saber que "sem linha do leite" quer dizer "leite comum", e não pode
recusar a comanda.

O café também tem dois tipos de papel. O caderno de pedidos é guardado por anos. As comandas que vão do balcão para o
bar vivem poucos minutos. Um formato novo para o caderno precisa ser legível ao lado de cada página antiga, para sempre.
Um formato novo de comanda só precisa funcionar enquanto ainda houver comandas do formato antigo no bar.

## Duas promessas {#two-promises}

O software tem os mesmos dois tipos de papel, e cada um faz uma promessa diferente.

| | Eventos guardados | Mensagens |
|---|---|---|
| Quem os lê | O agregado a cada carga, as projeções, o relay do outbox | O serviço que recebe |
| Quando | A qualquer momento, anos depois, a cada replay | Enquanto as duas versões de dois serviços rodam, e enquanto uma mensagem espera numa fila |
| Dá para corrigir os antigos? | Não. Um evento é um fato sobre o passado | Elas somem depois de tratadas, então as antigas desaparecem sozinhas |

Então um evento é uma promessa para sempre. Toda versão do código precisa ler todo evento já guardado. Uma mensagem é
uma promessa entre as versões que rodam no mesmo momento, o que pesa mais durante um deploy. Veja
[Deploy sem parar o sistema](/pt-BR/beyond/deploying).

## Acrescente, não mude {#add-don-t-change}

A mudança mais segura é uma **mudança aditiva**: um campo novo e opcional. Os leitores antigos o ignoram, e os novos
precisam lidar com a falta dele. Remover um campo, renomeá-lo ou mudar o tipo ou o significado dele não é aditivo, e
pede uma das técnicas mais abaixo.

A outra metade é o **[leitor tolerante](https://martinfowler.com/bliki/TolerantReader.html)** (tolerant reader). Um
leitor tolerante pega só os campos de que precisa, ignora os campos que não conhece e tem um significado razoável para um
campo que falta. Com leitores tolerantes dos dois lados, quem escreve pode acrescentar campos sem pedir licença a
ninguém.

Greg Young chama esse estilo de **esquema fraco** (weak schema). O leitor casa os campos pelo nome, preenche um campo
que falta com um valor padrão e descarta um desconhecido. Não há arquivo de esquema nem verificação de versão. Funciona
bem para acréscimos. Não consegue dizer que um campo foi renomeado, nem que `Price` agora quer dizer outra coisa.

### O que o serializador do NCafe faz {#what-ncafe-s-serializer-does}

O NCafe lê eventos e mensagens com o
[System.Text.Json](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/overview), o serializador
JSON que vem com o .NET, nas opções padrão. Isso faz de cada leitor um leitor de esquema fraco:

- Um campo no JSON que a classe não tem é
  [ignorado](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/missing-members).
- Um campo que a classe tem e o JSON não tem recebe o valor padrão: `null`, `0` ou `false`.
- Um campo marcado com `[JsonRequired]` precisa estar lá, senão a leitura falha com uma `JsonException`.

O NCafe usa os dois lados dessa escolha. O evento `OrderPlaced` do Cashier um dia não tinha `Items`. Eventos mais antigos
voltam com `Items` igual a `null`, e o mapper de outbox do Cashier os pula com o motivo "OrderPlaced was stored before it
carried its items; skipped." Isso é um leitor tolerante. Do lado das mensagens, a cópia do Cashier de
`OrderPreparationStartedMessage` marca `Remake` com `[JsonRequired]`. Um `Remake` ausente seria lido como `0`, que quer
dizer "o primeiro preparo", e isso poderia estar errado. Então o Cashier recusa essa mensagem e a move para a
[fila de dead letters](/pt-BR/operations/dead-letters). Tolere um campo ausente quando o valor padrão for uma resposta
verdadeira. Recuse a mensagem quando o padrão puder ser uma resposta errada.

::: details Para ir mais fundo: os padrões em detalhe
Os eventos do NCafe são records com construtor. O System.Text.Json passa o valor padrão para qualquer parâmetro do
construtor que falte no JSON, a não ser que a opção `RespectRequiredConstructorParameters` esteja ligada, e o NCafe a
deixa desligada. Eventos e mensagens usam as opções padrão, então os nomes das propriedades mantêm a grafia do C# e
precisam bater exatamente. Os modelos de leitura no Redis usam os padrões web, com nomes em camelCase comparados sem
diferenciar maiúsculas de minúsculas
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/ReadModelJson.cs)).
:::

## Quando acrescentar não basta {#when-adding-is-not-enough}

### Upcasting {#upcasting}

**Upcasting** transforma um evento antigo no formato atual enquanto ele é lido, antes que qualquer outro código o veja. O
JSON guardado fica como está. A conversão acontece num lugar só, entre o event store e a classe do evento:

```mermaid
flowchart LR
  K[("Evento guardado<br/>formato antigo")] --> U["Upcaster"]
  U --> C["Classe atual"]
  C --> A["Apply, projeções, relay"]
```

Digamos que o preço de um produto tivesse sido guardado como um número de centavos, e o código agora queira um decimal em
euros. Um upcaster lê `"PriceInCents": 450` e entrega `"Price": 4.50`. O agregado, a projeção e o mapper de outbox só
conhecem o formato novo. Upcasters podem se encadear, da versão 1 para a 2 e da 2 para a 3, e assim cada um fica
pequeno.

No NCafe, um upcaster ficaria em dois lugares. O repositório e o relay leem eventos por meio de `AsAggregateEvent`, em
[EventExtensions.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventExtensions.cs),
e cada projeção transforma o JSON num evento por conta própria, em `EventStoreProjectionService`.

### Um novo tipo de evento, ou uma versão no nome {#a-new-event-type-or-a-version-in-the-name}

Quando o significado de um fato muda, dê a ele um novo tipo de evento, com um nome novo. Se o Admin passasse a
registrar mudanças de preço separadamente, um novo `ProductPriceChanged` diria isso, enquanto cada `ProductChanged`
antigo continua querendo dizer o que sempre quis. O agregado ganha mais um método `Apply`, e as projeções mais um
handler.

Algumas equipes põem uma versão no nome, como `OrderPlacedV2`. Isso funciona quando o fato é o mesmo e só o formato mudou
de um jeito que um upcaster não consegue esconder. O custo é que todo leitor trata os dois nomes para sempre. Um meio
termo comum é converter `OrderPlacedV1` em `OrderPlacedV2` na leitura, para que o resto do código veja um tipo só.

### Copiar e transformar, o último recurso {#copy-and-transform-the-last-resort}

Às vezes os eventos antigos simplesmente não servem para o modelo novo. Aí a equipe copia cada stream afetado para um
novo, convertendo os eventos no caminho, aponta o código para os streams novos e arquiva os antigos. Essa é uma migração
de **copiar e transformar** (copy and transform). É o único jeito de "mudar" eventos guardados, e sai caro. Os eventos
copiados ganham ids novos e posições novas. Cada projeção e cada relay do outbox os vê como eventos novos, então os
modelos de leitura precisam ser reconstruídos e o relay não pode publicá-los uma segunda vez. As equipes guardam isso
para casos raros, como dividir um agregado em dois.

## O nome da classe nos metadados {#the-class-name-in-the-metadata}

Quando o NCafe guarda um evento, ele escreve dois nomes junto
([como o NCafe guarda um evento](/pt-BR/concepts/event-sourcing#how-ncafe-stores-one-event)):

- O **tipo do evento**, que é o nome curto da classe, como `OrderPlaced`.
- O campo de metadados `EventClrTypeName`, que é o
  [nome qualificado pelo assembly](https://learn.microsoft.com/dotnet/api/system.type.assemblyqualifiedname) da classe:
  o namespace, o nome da classe e o nome do assembly .NET em que ela está, como
  `NCafe.Cashier.Domain.Events.OrderPlaced, NCafe.Cashier.Domain, …`.

Leitores diferentes usam nomes diferentes. O repositório, que carrega agregados, e o relay do outbox chamam
`Type.GetType` sobre `EventClrTypeName`. As projeções ignoram os metadados e procuram um handler pelo tipo do evento.
Então uma mudança na classe tem efeitos diferentes em cada lugar. Cada leitor encontra eventos antigos no seu próprio
momento: o repositório a cada carga, o relay quando envia um evento pela primeira vez ou de novo, e uma projeção quando
é reconstruída.

| Você muda a classe | Carregar um agregado | Relay do outbox | Projeção |
|---|---|---|---|
| Move para outro namespace ou projeto | Falha. `Type.GetType` não acha nada, então ler o evento lança uma exceção | Estaciona o evento: "Parking OrderPlaced … it cannot be mapped to an integration message." | Continua funcionando, porque o nome curto é o mesmo |
| Renomeia | Falha do mesmo jeito | Estaciona o evento | Registra "Skipping event 'OrderPlaced' because it is not mapped." e segue, então o modelo de leitura fica sem ele, sem aviso |

Isso é um **acoplamento**: os dados guardados dependem de como o código está organizado. Mover uma pasta é uma
refatoração comum, e aqui ela torna o histórico ilegível. O nome também é do .NET, então um serviço em outra linguagem
não conseguiria usá-lo.

A correção usual é um **nome estável de tipo de evento**. Cada evento ganha um nome escolhido uma vez e nunca mudado,
como `OrderPlaced` ou `cashier.order-placed`. O código mantém um mapa desse nome para a classe que o lê hoje, montado
quando o serviço sobe. Um teste verifica que duas classes nunca reivindicam o mesmo nome. A classe pode então ser movida
ou renomeada, e só o mapa muda. O NCafe já escreve um nome com cara de estável, o tipo do evento. Um sistema real leria
os eventos por esse nome, por meio de um mapa assim, e deixaria de escrever `EventClrTypeName`.

## Mensagens: as mesmas regras, com as duas versões no ar {#messages-the-same-rules-both-versions-in-flight}

As mensagens seguem as mesmas regras, com um problema a mais: durante um deploy, as duas versões estão no ar ao mesmo
tempo. Um Cashier antigo pode mandar para um Barista novo, um Cashier novo para um Barista antigo, e uma fila ainda pode
guardar mensagens que um Cashier antigo enviou antes de parar. Uma mudança numa mensagem precisa funcionar nos três
casos.

O NCafe lê mensagens com os mesmos padrões do System.Text.Json, então um campo acrescentado é seguro, desde que quem
recebe não o marque com `[JsonRequired]` antes de todo remetente preenchê-lo.
[Mude um contrato de mensagem](/pt-BR/contributing/contracts#who-changes-first) dá a ordem: o provedor primeiro quando o
consumidor passa a ler um campo novo, o consumidor primeiro quando um campo some, e os dois nomes lado a lado numa
renomeação. Os [pacts](/pt-BR/concepts/contract-testing) verificam cada passo.

O nome da classe também pesa nas mensagens. O NCafe monta a routing key de uma mensagem a partir do nome da classe,
então `OrderPlacedMessage` viaja como `order_placed_message`, e o nome da fila que a recebe termina com ela. Renomear a
classe de uma mensagem cria, portanto, um novo tipo de mensagem com uma fila nova. Trate isso como qualquer mensagem
nova: o consumidor assina primeiro, para que a fila exista antes de qualquer envio. Senão o relay do outbox não acha
fila, tenta de novo e por fim estaciona os eventos, como
[O que acontece quando uma parte falha](/pt-BR/operations/failures) descreve para um Barista que nunca subiu.

## O que o NCafe faz hoje {#what-ncafe-does-today}

O NCafe apaga os dados. [Apague e reconstrua os dados](/pt-BR/operations/reset) diz isso com todas as letras: o NCafe
nunca converte dados antigos para um formato novo, e quando o formato de um evento, de uma mensagem ou de um modelo de
leitura muda, você zera KurrentDB, RabbitMQ e Redis juntos. O aviso em
[Event sourcing](/pt-BR/concepts/event-sourcing#why-events-are-never-changed) diz o mesmo para uma classe de evento
renomeada.

É uma escolha justa para uma demo. Os dados são pedidos de teste de que ninguém precisa, e nenhum cliente perde nada. Sem
upcasters e mapas de tipos, o código fica menor e mais fácil de acompanhar. O NCafe ainda mostra os primeiros passos: a
leitura tolerante de `OrderPlaced` sem itens, `[JsonRequired]` onde um valor padrão mentiria, e pacts que verificam
cada mensagem.

Se o NCafe guardasse dados reais, ele acrescentaria primeiro:

1. Um nome estável de tipo de evento com um mapa para as classes, no lugar de `EventClrTypeName`, para que uma
   refatoração não quebre o histórico.
2. Um passo de upcasting no caminho de leitura, compartilhado pelo repositório, pelo relay e pelas projeções.
3. Testes que leem uma amostra de JSON guardado de cada versão antiga de evento, para que uma mudança incompatível
   falhe no CI e não em produção.

<div class="deeper">

**Para ir mais fundo:** [Deploy sem parar o sistema](/pt-BR/beyond/deploying) trata de rodar duas versões lado a lado,
e [Testes de contrato](/pt-BR/concepts/contract-testing) mostra como o NCafe verifica as mensagens.

</div>

## Saiba mais {#learn-more}

- Greg Young, [Versioning in an Event Sourced System](https://leanpub.com/esversioning)
- Martin Fowler, [Tolerant Reader](https://martinfowler.com/bliki/TolerantReader.html)
- Microsoft, [Handle unmapped members during deserialization](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/missing-members)
- Microsoft, [Require properties for deserialization](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/required-properties)
