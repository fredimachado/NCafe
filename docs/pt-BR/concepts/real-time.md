# Atualizações ao vivo

::: tip Em resumo
Uma página web normalmente só fica sabendo de uma mudança quando pergunta ao servidor. O quadro do Barista deveria
mostrar um pedido novo no momento em que ele chega, sem ninguém clicar em nada. Esta página explica como o NCafe envia
as mudanças para o quadro do Barista com SignalR, por que as duas cópias do Barista precisam do Redis entre elas e por
que o quadro ainda pede a lista completa a cada 10 segundos.
:::

## Perguntar ou ser avisado {#asking-versus-being-told}

Imagine o barista indo até o balcão a cada poucos segundos para perguntar "tem pedido novo?". Isso é **polling**. A
página envia a mesma requisição em intervalos fixos, tenha algo mudado ou não. É simples, mas gasta requisições quando
nada acontece, e a novidade pode esperar um intervalo inteiro. O [polling](https://en.wikipedia.org/wiki/Polling_(computer_science))
é o jeito mais antigo de manter uma tela atualizada.

Agora imagine o caixa tocando uma campainha cada vez que sai um pedido. Isso é **push**. O servidor avisa a página no
momento em que algo acontece. O push precisa de uma conexão que fica aberta, para o servidor ter como chegar até a
página. A Wikipedia chama isso de [push technology](https://en.wikipedia.org/wiki/Push_technology).

O NCafe usa os dois, página por página:

| Página | Como ela fica sabendo das mudanças |
|---|---|
| Quadro do Barista | Push pelo SignalR, mais uma recarga completa de `GET /barista/orders` a cada 10 s enquanto a aba está visível |
| Lista Orders do Cashier | Faz polling de `GET /cashier/orders` a cada 3 s |
| Quadro Pickup | Faz polling de `GET /cashier/orders/ready` a cada 3 s |

O Cashier e o Pickup fazem polling porque nada envia push para eles. O progresso do Barista chega ao Cashier como uma
mensagem pelo [RabbitMQ](/pt-BR/concepts/messaging), o message broker, e depois vai para o
[modelo de leitura](/pt-BR/concepts/projections) do Cashier, a cópia preparada dos dados que as telas leem. A API do
Cashier não tem nenhuma conexão ao vivo de onde enviar push. O intervalo de 3 s é `ordersRefreshInterval` em
[`features/cashier/orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/orders.ts),
e o quadro Pickup reaproveita esse valor.

## WebSockets: uma linha que fica aberta {#websockets-a-line-that-stays-open}

O [HTTP](/pt-BR/concepts/http-apis) comum é pergunta e resposta. O navegador pergunta, o servidor responde, e a troca
acaba. O servidor não pode falar primeiro.

Um [WebSocket](https://developer.mozilla.org/docs/Web/API/WebSockets_API) começa como uma requisição HTTP e depois vira
uma conexão de mão dupla que fica aberta. Qualquer um dos lados pode enviar uma mensagem a qualquer momento. É essa
linha aberta que permite ao servidor fazer push.

## SignalR {#signalr}

O [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) é uma biblioteca de push no
[ASP.NET Core](https://learn.microsoft.com/aspnet/core/introduction-to-aspnet-core), o framework da Microsoft para
servidores web. Ele abre a conexão, reconecta quando ela cai e transforma uma chamada de método no servidor em uma
mensagem no navegador. O NCafe o usa só na API do Barista.

Três termos do SignalR aparecem no código:

- Um **hub** é o endpoint do lado do servidor ao qual os navegadores se conectam. O hub do NCafe é o `OrderHub`,
  mapeado em `/orderHub` na API do Barista, que vira `/barista/orderHub` pelo [gateway](/pt-BR/services/gateway). A
  classe é vazia, porque os navegadores só escutam. Eles nunca chamam o servidor por ela.
- Um **client method** (método do cliente) é um nome que o navegador escuta, como `ReceiveOrder`. Quando o servidor o
  "chama", o SignalR envia uma mensagem com esse nome e um payload JSON para os navegadores conectados.
- Um **typed client** (cliente tipado) é uma interface que lista os métodos do cliente, para o compilador verificar
  cada nome e cada tipo de payload. O do NCafe é o `IOrderHubClient`, descrito na página da Microsoft sobre
  [strongly typed hubs](https://learn.microsoft.com/aspnet/core/signalr/hubs#strongly-typed-hubs).

```csharp
// src/Barista/NCafe.Barista.Api/Hubs/IOrderHubClient.cs
public interface IOrderHubClient
{
    Task ReceiveOrder(Order order);
    Task OrderCanceled(CanceledOrder order);
    Task OrderStarted(Order order);
    Task OrderCompleted(CompletedOrder order);
}
```

O código que envia não fica dentro do hub. `CashierMessagesSubscriber` e `BoardAnnouncer` recebem um
[`IHubContext<OrderHub, IOrderHubClient>`](https://learn.microsoft.com/aspnet/core/signalr/hubcontext) e chamam
`Clients.All`, que chega a todas as abas do Barista conectadas. No navegador,
[`use-order-hub.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/use-order-hub.ts)
registra um listener para cada um dos quatro nomes com `connection.on(...)`.

## O que o NCafe envia por push {#what-ncafe-pushes}

| Método do cliente | Payload | Enviado quando |
|---|---|---|
| `ReceiveOrder` | A comanda: `id`, `orderItems` (cada um com `name` e `quantity`), `customer`, `orderPlacedAt`, `version`, `remake`, `preparationStartedAt` | O Barista guardou um pedido novo, reabriu um para remake, ou recebeu uma entrega repetida de um dos dois enquanto o pedido ainda está aberto |
| `OrderStarted` | O mesmo formato de comanda, depois do início | Um barista clicou em **Start** e o Barista guardou o início |
| `OrderCompleted` | `id` e `version` | Um barista clicou em **Complete** e o Barista guardou a conclusão |
| `OrderCanceled` | `id` | O Barista registrou um cancelamento de um pedido feito, ou recebeu um cancelamento repetido de um |

Os tipos de payload são records C# em
[`NCafe.Shared/Hubs`](https://github.com/fredimachado/NCafe/tree/main/src/Common/NCafe.Shared/Hubs). A web UI não é um
projeto .NET, então repete os mesmos formatos em TypeScript em
[`features/barista/orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/barista/orders.ts).
O `OrderHubWireTests` fixa os nomes das propriedades JSON, então renomear algo no servidor quebra um teste antes de
quebrar a página.

## Duas cópias do Barista precisam de um backplane {#two-barista-copies-need-a-backplane}

O Barista roda como duas cópias da mesma API. Cada cópia só conhece os navegadores conectados a ela. Imagine que a
cópia 1 tira o pedido do Sam da fila, mas a sua aba está conectada à cópia 2. Se a cópia 1 enviasse `ReceiveOrder` só
para os seus próprios navegadores, a sua aba nunca ficaria sabendo do Sam.

Um **backplane** resolve isso. É um canal compartilhado que todas as cópias escutam. O NCafe usa o
[Redis](https://redis.io/), um banco de dados rápido em memória que ele já roda para os modelos de leitura. O Redis tem
um recurso de [publish e subscribe](https://redis.io/docs/latest/develop/interact/pubsub/) que envia uma mensagem para
todos os ouvintes. Quando uma cópia chama `Clients.All.ReceiveOrder(...)`, o SignalR publica a mensagem no Redis. Cada
cópia a recebe do Redis e a repassa para os seus próprios navegadores.

```mermaid
flowchart LR
  MQ[["RabbitMQ"]] -- "OrderPlacedMessage" --> B1["Barista cópia 1"]
  B1 -- "publica" --> R[("Redis")]
  R -- "entrega" --> B1
  R -- "entrega" --> B2["Barista cópia 2"]
  B1 -- "ReceiveOrder" --> T1["Aba A"]
  B2 -- "ReceiveOrder" --> T2["Aba B"]
```

A API do Barista liga isso no
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Api/Program.cs):

```csharp
builder.Services.AddSignalR()
                .AddRedisBackplane(builder.Configuration, "redis", channelPrefix: "barista");
```

O `AddRedisBackplane` em
[`DependencyRegistration.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/DependencyRegistration.cs)
lê a connection string do Redis e dá a todo canal o prefixo `barista`, para que essas mensagens nunca se misturem com
outras coisas que usam o mesmo Redis. A Microsoft explica a configuração em
[Redis backplane for SignalR](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane).

<div class="deeper">

**Para ir mais fundo:** [Duas instâncias do Barista](/pt-BR/services/barista/replicas) mostra o backplane ao lado da
fila compartilhada e do modelo de leitura compartilhado.

</div>

## Por que o navegador pula a negociação {#why-the-browser-skips-negotiation}

Um cliente SignalR no navegador normalmente faz duas requisições. Primeiro, envia uma requisição **negotiate** por HTTP
comum para saber quais transportes o servidor aceita e para obter um id de conexão. Depois, abre o WebSocket com esse
id.

Com duas cópias do Barista, essas duas requisições podem cair em cópias diferentes. A requisição negotiate pode chegar
à cópia 1 e o WebSocket à cópia 2, que nunca viu aquele id de conexão. A solução de costume são as
[sticky sessions](https://learn.microsoft.com/aspnet/core/signalr/scale), em que um load balancer, o programa que
distribui as requisições entre as cópias, manda um navegador sempre para a mesma cópia. O NCafe não configura sticky
sessions.

Em vez disso, o navegador pula a negociação e abre o WebSocket direto, em uma requisição só:

```ts
// src/UI/NCafe.Web/src/features/barista/use-order-hub.ts
.withUrl(`${baseAddress}/orderHub`, {
  // With AddRedisBackplane and no affinity, negotiate and the WebSocket could reach different instances.
  skipNegotiation: true,
  transport: HttpTransportType.WebSockets,
  withCredentials: false,
})
```

O SignalR só permite `skipNegotiation` quando WebSockets é o único transporte, e é por isso que o código também define
`transport`. A opção aparece na página de
[configuração do SignalR](https://learn.microsoft.com/aspnet/core/signalr/configuration#configure-additional-options) da
Microsoft.

## O indicador de conexão {#the-connection-badge}

O cabeçalho da página Barista mostra o estado da conexão com o hub. Ele exibe **Connecting…**, **Live**,
**Reconnecting…** ou **Offline**. Ao passar o mouse, ele diz "New orders arrive in real time while connected." (pedidos
novos chegam em tempo real enquanto há conexão).

A reconexão automática do SignalR tenta algumas vezes quando a conexão cai. Se ela desistir, a página inicia a conexão
de novo a cada 5 segundos até você sair da página. Toda vez que a conexão volta, a página recarrega a lista de pedidos,
porque pode ter perdido mensagens enquanto estava fora.

## Por que o quadro ainda recarrega a lista {#why-the-board-still-reloads-the-list}

O push é rápido, mas uma mensagem enviada por push pode se perder:

- A aba estava dormindo ou offline quando a mensagem saiu.
- O envio pelo Redis falhou. Depois de um Start ou de um Complete, o `BoardAnnouncer` registra um Warning e ainda assim
  responde a requisição HTTP com sucesso, porque a escrita já está guardada. O comentário dele diz "Screens that miss
  its broadcast catch up on their next GET." (as telas que perdem o aviso se atualizam no próximo GET).
- Uma cópia do Barista caiu depois de guardar um pedido e antes de anunciá-lo.

Existe também o problema oposto. Uma recarga lê o modelo de leitura do Barista no Redis, que o `barista-worker`
preenche a partir dos eventos armazenados do Barista. A recarga pode rodar antes de o worker aplicar o evento mais
novo, então a lista pode ficar um instante atrás do que o hub já disse.

Por isso o quadro do Barista usa push pela velocidade e uma recarga completa pela correção. Enquanto a aba está
visível, ele envia `GET /barista/orders` a cada 10 segundos. Ele também recarrega quando você volta para uma aba
escondida e depois de toda reconexão. O controle interno do quadro impede que uma recarga que leu dados antigos desfaça
o que o hub já disse.

<div class="deeper">

**Para ir mais fundo:** [Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board) explica o
timer de recarga e o controle interno da página.

</div>

::: details Para ir mais fundo: quando um push falha dentro de um handler de mensagem
Os dois lugares que enviam se comportam de forma diferente de propósito.

O `BoardAnnouncer` envia depois de um Start ou Complete por HTTP. Ele captura toda exceção do envio, registra um
Warning e deixa a requisição dar certo. A escrita está guardada, então falhar a requisição só faria o barista clicar de
novo.

O `CashierMessagesSubscriber` envia enquanto trata uma mensagem do RabbitMQ. Ali, um envio que falha faz a tentativa
inteira falhar. O consumidor, o código que tira as mensagens da fila, executa o handler de novo. O handler é
[idempotente](/pt-BR/concepts/idempotency), o que quer dizer que uma segunda execução tem o mesmo efeito da primeira.
Então ele não guarda nada novo e anuncia a mudança de novo. Se todas as tentativas falharem, por exemplo porque o Redis
continua fora do ar, a mensagem vai para a sua [fila de dead letters](/pt-BR/operations/dead-letters). A mudança no
pedido já está guardada, então os quadros ainda se atualizam na próxima recarga.
:::

## Saiba mais {#learn-more}

- Microsoft, [Overview of ASP.NET Core SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction)
- Microsoft, [Redis backplane for ASP.NET Core SignalR scale-out](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane)
- MDN, [The WebSocket API](https://developer.mozilla.org/docs/Web/API/WebSockets_API)
- Redis, [Pub/Sub](https://redis.io/docs/latest/develop/interact/pubsub/)
