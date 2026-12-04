# O panorama geral

::: tip Em resumo
O NCafe tem cerca de uma dúzia de programas rodando ao mesmo tempo. O seu navegador fala com uma única porta de
entrada, o gateway. Atrás dele, três serviços cuidam das tarefas da cafeteria, três workers fazem trabalho em segundo
plano para eles, e três ferramentas de dados guardam eventos, transportam mensagens e mantêm dados prontos para leitura.
Esta página dá nome a cada peça e mostra como elas se conectam.
:::

## As peças {#the-pieces}

```mermaid
flowchart TB
  UI["Web UI<br/>no seu navegador"]
  GW["Gateway"]
  A["Admin API"]
  C["Cashier API"]
  B["Barista API<br/>2 cópias"]
  W["Workers<br/>um por serviço"]
  K[("KurrentDB<br/>eventos")]
  R[["RabbitMQ<br/>mensagens"]]
  D[("Redis<br/>modelos de leitura")]

  UI --> GW
  GW --> A & C & B
  A & C & B -- "guardam eventos" --> K
  K -- "leem eventos" --> W
  W -- "gravam modelos de leitura" --> D
  W -- "publicam mensagens" --> R
  R -- "entrega mensagens" --> C & B
  A & C & B -- "respondem consultas" --> D
  B -. "atualizações ao vivo" .-> UI
```

| Peça | O que é | O que faz no NCafe |
|---|---|---|
| [Web UI](/pt-BR/services/web-ui/) | Uma [single-page application](https://en.wikipedia.org/wiki/Single-page_application) (aplicação de página única) escrita em [React](https://react.dev/) | As telas em que você clica: Admin, Cashier, Barista e Pickup. |
| [Gateway](/pt-BR/services/gateway) | Um [proxy reverso](https://en.wikipedia.org/wiki/Reverse_proxy) feito com [YARP](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview) | O único endereço com que a interface web fala. Ele encaminha `/admin/...`, `/cashier/...` e `/barista/...` para o serviço certo. |
| [Admin API](/pt-BR/services/admin) | Um serviço web em .NET | Cuida do cardápio: cria, edita e apaga produtos. |
| [Cashier API](/pt-BR/services/cashier/) | Um serviço web em .NET | Cuida do balcão: pedidos, pagamento, cancelamento, reembolso, refazer e retirada. |
| [Barista API](/pt-BR/services/barista/) | Um serviço web em .NET, rodando em duas cópias | Mostra os pedidos abertos aos baristas e registra Start e Complete. Envia os pedidos novos para todas as telas Barista abertas. |
| [Workers](/pt-BR/services/workers) | Três programas .NET em segundo plano | Leem os eventos guardados de cada serviço, mantêm os modelos de leitura dele atualizados e publicam as mensagens dele. |
| [KurrentDB](https://www.kurrent.io/) | Um event store, um banco de dados feito para eventos | Guarda cada mudança como um evento, por exemplo `OrderPlaced` ou `OrderPaid`. Este é o registro da verdade. |
| [RabbitMQ](https://www.rabbitmq.com/) | Um [message broker](https://en.wikipedia.org/wiki/Message_broker) | Transporta mensagens entre os serviços, como "um pedido foi feito", do Cashier para o Barista. |
| [Redis](https://redis.io/) | Um banco de dados chave-valor rápido | Guarda os modelos de leitura, dados no formato que as telas precisam, como a lista de pedidos abertos. Ele também liga as duas cópias do Barista, para que as duas possam enviar atualizações ao vivo. |

Uma ferramenta chamada [.NET Aspire](/pt-BR/run/aspire) sobe tudo isso com um comando e oferece um painel para você
acompanhar.

## Três regras que moldam tudo {#three-rules-that-shape-everything}

Quase todo o design do NCafe vem de três regras. Cada uma tem a sua própria página de conceito.

### 1. Cada serviço é dono dos seus dados {#_1-each-service-owns-its-data}

Admin, Cashier e Barista guardam, cada um, os seus próprios eventos e os seus próprios modelos de leitura. Nenhum
serviço lê os dados de outro. Quando o Cashier precisa saber dos produtos, ele não olha no armazenamento do Admin. Ele
espera o Admin enviar uma mensagem. Isso mantém os serviços independentes. Você pode mudar o armazenamento de um serviço
sem quebrar outro.

<div class="deeper">

**Para ir mais fundo:** [Microsserviços](/pt-BR/concepts/microservices) explica por que os serviços são donos dos seus
dados.

</div>

### 2. As escritas guardam eventos, as leituras usam dados prontos {#_2-writes-store-events-reads-use-prepared-data}

Quando você faz um pedido, o Cashier não atualiza uma tabela "orders". Ele guarda um evento, `OrderPlaced`, no
KurrentDB. Cada mudança é um evento novo, acrescentado ao fim de uma lista, e nada é sobrescrito. Um worker lê esses
eventos e monta uma cópia separada dos dados no Redis, no formato que as telas precisam. As telas leem só essa cópia.

Separar as escritas das leituras desse jeito se chama [CQRS](/pt-BR/concepts/cqrs). Guardar eventos como fonte da
verdade se chama [event sourcing](/pt-BR/concepts/event-sourcing).

### 3. Os serviços conversam por mensagens, enviadas a partir de eventos guardados {#_3-services-talk-through-messages-sent-from-stored-events}

Quando o Cashier faz um pedido, a requisição não chama o Barista, e nem sequer envia uma mensagem ao RabbitMQ. Ela só
guarda o evento. Depois, um worker lê o evento guardado e publica uma mensagem no RabbitMQ, e o RabbitMQ a entrega ao
Barista. Se o RabbitMQ estiver fora do ar, o evento espera em segurança no KurrentDB e sai mais tarde.

Esse é o [padrão outbox](/pt-BR/concepts/outbox). Com ele, um pedido feito nunca se perde entre dois sistemas.

## Onde cada peça fica no código {#where-each-piece-lives-in-the-code}

O código é dividido por serviço, e cada serviço é dividido em camadas. O [mapa do projeto](/pt-BR/reference/project-map)
lista todas as pastas. Em resumo:

| Pasta | Conteúdo |
|---|---|
| `src/Admin`, `src/Cashier`, `src/Barista` | Uma pasta por serviço, cada uma com um projeto `Domain` (regras de negócio), um `Api` e um `Worker`, além dos testes |
| `src/Common` | Código que todos os serviços compartilham: tipos base, o código de KurrentDB, RabbitMQ e Redis, e os tipos das atualizações ao vivo |
| `src/Gateway` | O gateway |
| `src/UI/NCafe.Web` | A interface web em React |
| `src/Aspire` | O app Aspire que sobe tudo, e os padrões compartilhados dos serviços, como a [telemetria](/pt-BR/concepts/observability): os logs, métricas e traces que cada programa envia |
| `contracts/pacts` | O formato combinado de cada mensagem entre os serviços |

## Para onde ir agora {#where-to-go-next}

- [Acompanhe um pedido](/pt-BR/guide/order-flow) mostra essas peças trabalhando juntas, passo a passo.
- [As ideias em palavras simples](/pt-BR/guide/key-ideas) explica cada ideia desta página em um parágrafo.
