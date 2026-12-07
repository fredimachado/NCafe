# Gateway

::: tip Em resumo
O gateway é o único endereço com que a Web UI conversa. Ele olha o começo do caminho de cada requisição e a
repassa para a API do Admin, do Cashier ou do Barista. Ele também decide quais páginas web podem chamar o NCafe e
distribui as requisições do Barista entre as duas cópias do Barista. Esta página explica o que é um gateway e depois
cada uma dessas tarefas.
:::

## O que é um gateway {#what-a-gateway-is}

Pense no balcão do café. Os clientes entregam tudo para a pessoa no balcão, que passa cada papel para a pessoa certa lá
nos fundos. Os clientes nunca precisam saber quem trabalha onde, nem que dois baristas dividem as bebidas.

Um [proxy reverso](https://en.wikipedia.org/wiki/Reverse_proxy) faz isso com requisições web. Ele é um servidor que
recebe requisições, repassa cada uma para outro servidor atrás dele e depois devolve a resposta. Quando um proxy reverso
é a única porta de entrada para um conjunto de serviços, ele costuma ser chamado de **API gateway**.

O gateway do NCafe é um pequeno app [ASP.NET Core](https://learn.microsoft.com/aspnet/core/introduction-to-aspnet-core),
o mesmo tipo de servidor web .NET das APIs. Ele é feito com o
[YARP](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview), a biblioteca de proxy reverso
da Microsoft. O código dele está em
[`src/Gateway/NCafe.Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway).

Com um gateway na frente:

- A Web UI precisa de um único endereço, o do gateway, em vez de um por serviço.
- As regras sobre quais páginas web podem chamar o NCafe ficam em um só lugar.
- A Web UI não precisa saber que o Barista roda como duas cópias.

## As rotas {#the-routes}

```mermaid
flowchart LR
  UI["Web UI<br/>no navegador"] --> GW["Gateway"]
  GW -- "/admin/..." --> A["API do Admin"]
  GW -- "/cashier/..." --> C["API do Cashier"]
  GW -- "/barista/..." --> B["API do Barista<br/>2 cópias"]
```

O gateway lê as rotas da seção `ReverseProxy` do seu
[`appsettings.json`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/appsettings.json):

| Caminho da requisição | Repassado para | Caminho que a API vê |
|---|---|---|
| `/admin/{**catch-all}` | API do Admin | O mesmo caminho sem `/admin` |
| `/cashier/{**catch-all}` | API do Cashier | O mesmo caminho sem `/cashier` |
| `/barista/{**catch-all}` | API do Barista | O mesmo caminho sem `/barista` |

Por exemplo, a Web UI envia `POST /cashier/orders/place` para o gateway, e a API do Cashier recebe
`POST /orders/place`. Cada rota faz isso com uma transformação `PathRemovePrefix`. A query string passa sem mudança. Um
caminho que não começa com nenhum dos três prefixos recebe `404 Not Found`.

A conexão ao vivo do quadro do Barista também passa pelo gateway. A Web UI abre um
[WebSocket](https://en.wikipedia.org/wiki/WebSocket), uma conexão que fica aberta nas duas direções, para
`/barista/orderHub`, e o gateway o repassa para o hub [SignalR](/pt-BR/concepts/real-time) da API do Barista em
`/orderHub`.

## Como o gateway encontra os serviços {#how-the-gateway-finds-the-services}

As rotas não têm endereços reais. Elas mandam as requisições para os nomes `http://admin-api:8080`,
`http://cashier-api:8080` e `http://barista-api:8080`. A
[descoberta de serviços](https://learn.microsoft.com/dotnet/core/extensions/service-discovery) (service discovery)
transforma cada nome em um endereço quando o gateway repassa uma requisição. Ela lê o endereço de uma configuração com
o nome do serviço, como `services:cashier-api:http:0`. Quando essa configuração falta, ela pergunta o próprio nome ao
[DNS](https://en.wikipedia.org/wiki/Domain_Name_System), a busca de nomes da rede, e mantém a porta da rota: `8080`, a
porta em que cada API escuta dentro do seu contêiner.

Cada forma de rodar o NCafe preenche essas configurações de um jeito:

| Forma de rodar | De onde vêm os endereços | Exemplo |
|---|---|---|
| [Aspire](/pt-BR/run/aspire) | O AppHost, o projeto que diz ao Aspire o que subir, referencia as três APIs, e o Aspire passa os endereços delas | Escolhido pelo Aspire |
| [Docker Compose](/pt-BR/run/docker) | O bloco `environment` do serviço `gateway` em `services-compose.yaml` | `http://cashier:8080` |
| [Standalone](/pt-BR/run/standalone) | O perfil `NCafe.Gateway` no `launchSettings.json` do gateway | `http://localhost:5020` |
| [Kedgr](/pt-BR/run/kedgr) | Nenhuma configuração. O DNS responde, porque o Kedgr chama a API do Cashier de `cashier-api` na rede dele | `http://cashier-api:8080` |

Variáveis de ambiente escrevem a configuração com `__` no lugar de `:`, como `services__cashier-api__http__0`, porque
`:` não pode aparecer em nomes de variáveis de ambiente em todas as plataformas. O manifesto do Kedgr não define
nenhuma variável dessas, porque o DNS não precisa de nenhuma.

## CORS: quais páginas podem chamar o gateway {#cors-which-pages-may-call-the-gateway}

**A regra do navegador.** A **origem** de uma página web é o seu esquema, host e porta, por exemplo
`http://localhost:5173`. Por padrão, um navegador não deixa uma página ler respostas de uma origem diferente. Isso
protege você de uma página de um site usar, sem você perceber, a sua sessão em outro site.
O [CORS](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS), sigla de cross-origin resource sharing
(compartilhamento de recursos entre origens), é como um servidor diz ao navegador "esta outra origem pode me chamar".

O NCafe precisa disso porque a Web UI e o gateway nunca têm a mesma origem. A Web UI roda na porta 5173,
na 5000 ou em uma porta que o Aspire escolhe, e o gateway roda na porta 5050. Antes de algumas requisições, como um
`DELETE` ou um `POST` com corpo JSON, o navegador primeiro envia uma requisição de **preflight**, uma requisição
`OPTIONS` que pergunta se a requisição de verdade é permitida.

**As regras do NCafe.** O gateway cuida do CORS de todo o NCafe. Ele tem uma única política:

- Permitir só as origens listadas na configuração `Cors:AllowedOrigins`.
- Permitir qualquer método HTTP e qualquer cabeçalho de requisição vindos dessas origens.
- Não enviar nenhum cabeçalho CORS para nenhuma outra origem, para que o navegador impeça essa página de ler a resposta.

| Forma de rodar | Origens permitidas | Definido em |
|---|---|---|
| Aspire | O endpoint `web-ui`, qualquer que seja a porta escolhida pelo Aspire | O AppHost passa `Cors__AllowedOrigins__0` |
| Docker Compose | `http://localhost:5000` e `http://localhost:5173` | `services-compose.yaml` |
| Standalone | `http://localhost:5173` | O `launchSettings.json` do gateway |
| Kedgr | O endereço público da web UI, como `https://ncafe-dev.skynet.homes` | O overlay do ambiente, como `.kedgr/kedgr.dev.yml` |

O gateway também remove qualquer cabeçalho `Access-Control-*` que uma API devolva, para que só a política do gateway
chegue ao navegador. Um comentário no código diz que imagens antigas das APIs ainda podiam enviar cabeçalhos CORS com
curinga durante uma atualização.

::: details Para ir mais fundo: o gateway confere as origens ao iniciar
O gateway se recusa a iniciar se `Cors:AllowedOrigins` estiver errado, então um erro de digitação aparece na hora, e
não depois como uma chamada bloqueada. As regras estão em
[`GatewayCorsOptions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/GatewayCorsOptions.cs).
A lista precisa ter pelo menos uma entrada, e cada entrada precisa ser uma origem exata:

- um endereço absoluto `http` ou `https`,
- sem caminho e sem barra no final,
- em ASCII simples, sem `@`,
- escrito exatamente como o navegador envia, ou seja, com o host em minúsculas.

Os testes rejeitam, entre outros, `*`, `http://localhost:5173/`, `http://localhost:5173/app`, `localhost:5173`,
`ftp://localhost:5173`, `http://LOCALHOST:5173` e `http://user@localhost:5173`. Um valor errado para o gateway com esta
mensagem:

```text
Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with no path or trailing slash, for example http://localhost:5173.
```
:::

## Conexões e as duas cópias do Barista {#connections-and-barista-s-two-copies}

Abrir uma conexão de rede leva tempo, então um cliente HTTP mantém um **pool de conexões** (connection pool), as
conexões que ele já abriu e pode reutilizar na próxima requisição. Por padrão, o gateway faz o mesmo com as APIs. Ele
reutiliza uma conexão pelo tempo que o padrão do .NET permite.

No Aspire, isso anularia a segunda cópia do Barista. O Aspire coloca um proxy na frente das duas cópias do Barista, e
esse proxy escolhe uma cópia uma vez por conexão. Se o gateway continuasse reutilizando uma conexão, toda requisição
cairia na mesma cópia.

Por isso o AppHost define `Upstream__PooledConnectionLifetime=00:00:00` no gateway. Com tempo de vida zero, o gateway
abre uma conexão nova para cada requisição que repassa, e o proxy do Aspire distribui essas conexões entre as duas
cópias. O WebSocket de cada quadro do Barista é uma única conexão longa, então uma aba fica sempre com a mesma cópia, e
[Duas instâncias do Barista](/pt-BR/services/barista/replicas) explica como as duas cópias ainda chegam a todas as
abas.

```mermaid
sequenceDiagram
  participant GW as Gateway
  participant P as Proxy do Aspire
  participant B1 as Barista cópia 1
  participant B2 as Barista cópia 2
  GW->>P: nova conexão, GET /orders
  P->>B1: repassa
  GW->>P: nova conexão, GET /orders
  P->>B2: repassa
```

::: details Para ir mais fundo: como a configuração é aplicada
`Upstream:PooledConnectionLifetime` é um intervalo de tempo em
[`UpstreamConnectionOptions`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/UpstreamConnectionOptions.cs).
Se você não definir, o gateway mantém o padrão do .NET. O YARP monta o cliente HTTP que o gateway usa para repassar,
então o NCafe troca a fábrica de clientes do YARP por
[`UpstreamForwarderHttpClientFactory`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/UpstreamForwarderHttpClientFactory.cs),
que copia a configuração para
[`SocketsHttpHandler.PooledConnectionLifetime`](https://learn.microsoft.com/dotnet/api/system.net.http.socketshttphandler.pooledconnectionlifetime).

Um valor negativo para o gateway na inicialização com `Upstream:PooledConnectionLifetime must be zero or positive, for
example 00:00:00.` O Docker Compose não define esse valor.
:::

## Quando nenhuma cópia do Barista está rodando {#when-no-barista-copy-is-running}

Se você parar as duas cópias do Barista no Aspire, o proxy do Aspire ainda aceita a conexão do gateway e a mantém
aberta. Uma requisição como `GET /barista/orders` fica então esperando. O gateway não define um timeout próprio, então
vale o padrão do YARP. Uma requisição pode ficar parada por 100 segundos antes de o YARP cancelá-la. O gateway então
responde `504 Gateway Timeout`.

Suba uma cópia do Barista pelo painel e tente de novo.

## Endpoints de saúde {#health-endpoints}

| Caminho | Resposta | Quando |
|---|---|---|
| `/healthz` | `OK` | Sempre |
| `/health` | O resultado de cada health check | Só em `Development` |
| `/alive` | Se o gateway responde | Só em `Development` |

`/health` e `/alive` vêm dos service defaults compartilhados do NCafe, que a página
[Observabilidade](/pt-BR/concepts/observability) descreve. O Aspire, o Docker Compose e o perfil de inicialização rodam o
gateway em `Development`. O manifesto do [Kedgr](/pt-BR/run/kedgr) o roda em `Production`, então lá só o `/healthz`
responde.

## Testes {#tests}

[`NCafe.Gateway.Tests`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway.Tests) roda o gateway
de verdade em memória contra três APIs falsas bem pequenas, então não precisa de Docker. `FakeUpstreams` sobe as APIs
falsas em portas livres, e `GatewayWebApplicationFactory` aponta as configurações de descoberta de serviços e de CORS
do gateway para elas.

| Classe de teste | O que verifica |
|---|---|
| `RoutingTests` | Cada prefixo chega à sua API sem o prefixo e com a query string. Outros caminhos recebem 404. Um WebSocket para `/barista/orderHub` chega ao Barista. |
| `CorsTests` | Uma origem permitida recebe os seus cabeçalhos CORS, outra origem não recebe nenhum, os preflights passam, o corpo de erro de uma API chega intacto à página e os cabeçalhos CORS das APIs são removidos. |
| `AllowedOriginsTests` | Origens erradas ou ausentes param o gateway na inicialização. |
| `UpstreamConnectionTests` | Um tempo de vida zero abre uma conexão nova por requisição, o padrão reutiliza uma, e um valor negativo para o gateway. |

Rode os testes a partir da raiz do repositório:

```sh
dotnet test src/Gateway/NCafe.Gateway.Tests
```

::: details Para ir mais fundo: a inicialização do gateway, em ordem
O [`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/Program.cs) faz isto:

1. Adiciona os service defaults compartilhados para telemetria, health checks e descoberta de serviços.
2. Vincula e confere `Cors` e `Upstream`.
3. Registra o YARP a partir da seção `ReverseProxy`, com a descoberta de serviços e a transformação que remove os
   cabeçalhos CORS das APIs, e coloca no lugar o `UpstreamForwarderHttpClientFactory`.
4. Mapeia os endpoints de saúde, liga o CORS, mapeia as rotas do proxy e depois mapeia `/healthz`.
:::

<div class="deeper">

**Para ir mais fundo:** [Duas instâncias do Barista](/pt-BR/services/barista/replicas) mostra o que acontece por trás
do gateway quando duas cópias dividem o trabalho. O código está em
[`src/Gateway/NCafe.Gateway`](https://github.com/fredimachado/NCafe/tree/main/src/Gateway/NCafe.Gateway).

</div>

## Saiba mais {#learn-more}

- Microsoft, [YARP overview](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview)
- MDN, [Cross-Origin Resource Sharing (CORS)](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS)
- Microsoft, [Enable CORS in ASP.NET Core](https://learn.microsoft.com/aspnet/core/security/cors)
- Microsoft, [Service discovery in .NET](https://learn.microsoft.com/dotnet/core/extensions/service-discovery)
