# Rode com o Aspire

::: tip Em resumo
Um comando, `aspire run`, sobe o NCafe inteiro: três bancos de dados em contêineres, três APIs, três workers, o gateway
e a interface web. O Aspire sobe tudo numa ordem segura, liga os endereços entre si e abre um painel onde você acompanha
cada peça. Este é o jeito mais fácil de rodar o NCafe.
:::

## O que o Aspire faz {#what-aspire-does}

O NCafe tem cerca de uma dúzia de programas. Subir todos à mão significa abrir uma dúzia de terminais, lembrar das
portas e iniciar as coisas na ordem certa. O [Aspire](https://aspire.dev/) faz isso por você.

Pense na pessoa que abre a cafeteria de manhã. Ela liga a máquina de café e a caixa registradora antes de a equipe começar, e diz a
cada pessoa onde encontrar as outras. O **AppHost** do Aspire é essa pessoa. Ele é um pequeno programa C#,
[`NCafe.AppHost`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs), que lista cada
peça do NCafe e o que cada uma precisa. O Aspire chama cada peça de **resource** (recurso).

O Aspire CLI encontra o AppHost pelo
[`aspire.config.json`](https://github.com/fredimachado/NCafe/blob/main/aspire.config.json) na raiz do repositório.

Esta é a entrada da API do Cashier no AppHost:

```csharp
var cashierApi = builder.AddDotnetProject("cashier-api", "../../Cashier/NCafe.Cashier.Api/NCafe.Cashier.Api.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq)
    .WaitFor(redis)
    .WithHttpHealthCheck("/alive");
```

Cada linha é um fato sobre o resource. `WithReference` entrega à API do Cashier o endereço e a senha do KurrentDB, do
RabbitMQ e do Redis como uma connection string, então nenhum endereço fica escrito nas configurações da própria API.
`WaitFor` segura a API até esses três estarem saudáveis. `WithHttpHealthCheck` diz ao Aspire como verificar se a
própria API do Cashier está saudável. As próximas seções explicam a ordem que isso cria.

## Suba o sistema {#start-it}

Confira se o Docker está rodando e, na raiz do repositório, rode:

```sh
aspire run
```

O CLI compila o código, sobe cada resource e mostra um link para o painel. A primeira execução demora mais, porque o
Docker baixa as imagens do KurrentDB, do RabbitMQ e do Redis. O `aspire run` fica em primeiro plano. Aperte
**Ctrl+C** para parar tudo.

Você tem outros dois jeitos de subir:

- `aspire start` sobe o NCafe em segundo plano e devolve o terminal para você. Depois, `aspire stop` para tudo.
- Numa IDE, defina `NCafe.AppHost` como projeto de inicialização e rode.

## O que sobe, e em que ordem {#what-starts-and-in-what-order}

Algumas peças não podem subir antes de outras. Um serviço que envia mensagens precisa que a fila de destino já exista,
senão o RabbitMQ não tem onde colocar a mensagem. O AppHost diz isso com `WaitFor`. O Aspire segura um resource até que
os resources que ele espera estejam rodando e saudáveis.

```mermaid
flowchart LR
  I["KurrentDB, RabbitMQ, Redis"]
  CA["cashier-api"]
  AA["admin-api"]
  BA["barista-api<br/>2 cópias"]
  CW["cashier-worker"]
  AW["admin-worker"]
  BW["barista-worker"]
  G["gateway"]
  W["web-ui"]

  I --> AA & CA & BA & CW
  CA --> AW & BW
  I --> AW & BW
```

As setas apontam do que precisa estar pronto para o que espera por isso. Em palavras:

1. O Aspire sobe primeiro os três contêineres: `eventstore` (KurrentDB), `rabbitmq` e `redis`.
2. Quando eles estão saudáveis, ele sobe as três APIs e o `cashier-worker`. O `admin-api` espera só o KurrentDB e o
   Redis, porque a Admin API não usa o RabbitMQ.
3. O `admin-worker` e o `barista-worker` também esperam o `cashier-api`. O Admin e o Barista enviam mensagens que só o
   Cashier recebe, então as filas do Cashier precisam existir antes de eles publicarem.
4. O `gateway` e o `web-ui` não esperam nada. Eles sobem na hora.

Como o Aspire sabe que as filas do Cashier existem? Ele verifica o `cashier-api` com um health check, uma pequena
requisição para `/alive` que pergunta se o programa está no ar. O RabbitMQ guarda mensagens em filas, e fazer o binding
de uma fila diz ao RabbitMQ quais mensagens vão para ela. A Cashier API cria as filas e faz o binding delas durante a
inicialização, antes de responder qualquer requisição, então a primeira resposta boa de `/alive` significa que as filas
estão prontas.

::: details Para ir mais fundo: por que o cashier-worker não espera o Barista
O `cashier-worker` publica mensagens que o Barista recebe, então você poderia esperar que ele aguardasse o
`barista-api`. Ele não aguarda, porque o Barista roda em duas cópias, e esperar o `barista-api` seria esperar as duas.
Em vez disso, o relay do outbox do Cashier tenta enviar a mensagem de novo até que uma das cópias do Barista tenha feito
o binding da fila compartilhada. Uma mensagem enviada nos primeiros segundos de uma inicialização do zero pode precisar
de uma ou duas novas tentativas. [O outbox](/pt-BR/concepts/outbox) explica o relay e as novas tentativas dele.
:::

## O painel {#the-dashboard}

O painel é uma página web onde você acompanha o NCafe rodando. Abra pelo link que o `aspire run` mostra. O link leva um
token de login no parâmetro `t`, então ele já faz o seu login. O endereço vem das
[launch settings](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Properties/launchSettings.json)
do AppHost:

| Perfil do AppHost | Endereço do painel |
|---|---|
| `https`, o primeiro perfil | `https://localhost:17129` |
| `http` | `http://localhost:15064` |

A página **Resources** lista cada resource com o seu estado e os seus endpoints, os endereços em que ele escuta. Clique
num endpoint para abri-lo. Outras páginas mostram a saída do console, os logs estruturados, os traces e as métricas.
[Olhe por dentro](/pt-BR/run/look-inside) passa por cada uma.

## Por que o Aspire vale a pena {#why-aspire-is-worth-it}

Subir uma dúzia de programas é a menor parte do que o Aspire dá ao NCafe.

- **O sistema inteiro num arquivo que você consegue ler.** O AppHost é C#, então a lista de peças e do que cada uma
  precisa passa pelo compilador, é revisada em pull requests e é a mesma em toda máquina. Quem chega ao projeto roda
  um comando em vez de seguir uma página de passos.
- **Telemetria sem configurar nada.** O Aspire aponta cada programa .NET que ele sobe para o painel, pela configuração
  `OTEL_EXPORTER_OTLP_ENDPOINT`, e dá um nome a cada um. Os
  [service defaults](/pt-BR/concepts/observability#what-ncafe-s-service-defaults-add) do NCafe fazem o resto. Você
  tem logs, métricas e traces desde a primeira execução, sem instalar um servidor de telemetria.
- **Pacotes de cliente que já vêm instrumentados.** Os serviços do NCafe se conectam aos seus armazenamentos pelos
  pacotes de cliente do Aspire: `Aspire.RabbitMQ.Client`, `Aspire.StackExchange.Redis` e
  `CommunityToolkit.Aspire.KurrentDB`. Cada um lê a connection string que o AppHost entrega e acrescenta health checks
  e spans próprios.
- **Um painel que liga os sinais.** Logs, traces e métricas não são três ferramentas separadas. Uma linha de log
  escrita durante uma requisição leva o trace id dessa requisição, então você pula do log para o trace dele. A tela
  do trace marca cada linha de log no span em que ela foi escrita, e o span mostra as suas tags.

A tela de traces do painel é a parte que muda o seu jeito de trabalhar. Uma requisição no NCafe passa por até cinco
programas, um banco de dados e um broker de mensagens. No painel ela vira uma imagem só: cada passo, em qual programa,
em que ordem e por quanto tempo. [Olhe por dentro](/pt-BR/run/look-inside#follow-one-order-in-a-trace) percorre um
trace, passo a passo.

O Aspire também consegue publicar o mesmo modelo para um deploy de verdade, por exemplo como um arquivo do Docker
Compose, ou no Kubernetes ou no Azure. O NCafe não usa isso: o [Kedgr](/pt-BR/run/kedgr) faz o deploy num servidor
caseiro, com manifestos escritos à mão, e roda lá o mesmo painel, sozinho. Um pacote, o `Kedgr.Aspire.Hosting`,
consegue escrever esse manifesto a partir do AppHost:
[Gere o manifesto a partir do AppHost](/pt-BR/run/kedgr#generate-the-manifest-from-the-apphost) mostra o que mudaria.

## O Barista roda duas vezes {#barista-runs-twice}

O AppHost sobe a Barista API em duas cópias com `WithReplicas(2)`. O painel lista as duas cópias, cada uma com o seu
próprio nome. O Aspire coloca um pequeno proxy na frente delas, um programa que recebe cada conexão e a repassa. O proxy
escolhe uma cópia para cada conexão nova.

O gateway abre uma conexão nova para cada requisição que encaminha, então as requisições dele se espalham pelas duas
cópias. O AppHost define isso com a configuração do gateway `Upstream__PooledConnectionLifetime=00:00:00`.
[Gateway](/pt-BR/services/gateway) explica por quê, e [Duas instâncias do Barista](/pt-BR/services/barista/replicas)
explica como as duas cópias dividem uma fila e mantêm todas as telas ao vivo.

## Abra a interface web {#open-the-web-ui}

Encontre o resource `web-ui` no painel e clique no endpoint dele. O Aspire escolhe a porta, então ela pode mudar de uma
execução para outra. O Aspire roda a interface web com `npm run dev` em `src/UI/NCafe.Web` e diz a ela qual porta usar.

Duas configurações ligam a interface web ao gateway:

- O servidor de desenvolvimento da interface web responde `/config.json` com o endereço do gateway, que o Aspire passa
  para ele. Veja o [`vite.config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts).
- O AppHost passa o endereço da interface web para o gateway como `Cors__AllowedOrigins__0`, para que o gateway aceite
  chamadas daquela página.

Depois siga [Experimente](/pt-BR/run/try-it) para fazer o seu primeiro pedido.

## Dados e senhas {#data-and-passwords}

Os três contêineres guardam os dados em volumes do Docker, então os seus produtos e pedidos sobrevivem a um reinício.
Para começar de novo com os dados vazios, veja [Apague e reconstrua os dados](/pt-BR/operations/reset).

O Aspire cria as senhas do RabbitMQ e do Redis. Elas não estão no repositório.

| Banco | Usuário | Senha |
|---|---|---|
| RabbitMQ | `guest` | Aleatória, criada pelo Aspire |
| Redis | nenhum | Aleatória, criada pelo Aspire |

O Aspire salva as senhas que cria no [armazém de segredos](https://aspire.dev/reference/cli/commands/aspire-secret/) dele, um
arquivo na sua pasta de usuário, fora do repositório. Assim, elas continuam as mesmas de uma execução para outra. Para
lê-las, rode isto na raiz do repositório:

```sh
aspire secret list
```

Os detalhes do resource `rabbitmq` no painel também listam as variáveis de ambiente `RABBITMQ_DEFAULT_USER` e
`RABBITMQ_DEFAULT_PASS`. Você precisa delas para entrar na página de gerenciamento do RabbitMQ.

::: details Para ir mais fundo: como o AppHost configura os três contêineres
- O **KurrentDB** é o event store. Ele se chamava EventStoreDB, e por isso o resource dele se chama `eventstore`. O
  AppHost define `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true`, porque o navegador de streams do KurrentDB lê os streams por
  esse protocolo HTTP ([EventStore issue #2640](https://github.com/EventStore/EventStore/issues/2640)).
- O **RabbitMQ** roda com o plugin de gerenciamento, a página web onde você vê exchanges e filas.
- O **Redis** roda com um append-only file, um log de cada mudança que o Redis grava em disco a cada segundo
  (`--appendonly yes --appendfsync everysec`). Assim, uma queda perde cerca de um segundo de gravações nos modelos de
  leitura. O Aspire 17 não tem uma opção para isso, então o próprio AppHost acrescenta as flags à linha de comando do
  `redis-server`, em `AppendOnlyPersistence`. O catálogo de produtos do Cashier depende disso, como
  [Catálogo de produtos](/pt-BR/services/cashier/catalog) explica.

Cada serviço recebe do Aspire as suas connection strings, o endereço e o login de cada banco de dados, por variáveis
de ambiente como `ConnectionStrings__eventstore`. Elas substituem os endereços `localhost` do `appsettings.json` de
cada serviço.
:::

## Pare o sistema {#stop-it}

- Depois de `aspire run`, aperte **Ctrl+C**.
- Depois de `aspire start`, rode `aspire stop`.

O Aspire para os contêineres. Os volumes, e os seus dados, continuam lá.

<div class="deeper">

**Para ir mais fundo:** [Experimente](/pt-BR/run/try-it) guia você por um pedido, e [Olhe por dentro](/pt-BR/run/look-inside)
mostra como acompanhá-lo no painel. O código do AppHost está em
[`Program.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs).

</div>

## Saiba mais {#learn-more}

- Aspire, [What is Aspire?](https://aspire.dev/)
- Aspire, [Explore the dashboard](https://aspire.dev/dashboard/explore/)
- Aspire, [Install the CLI](https://aspire.dev/get-started/install-cli/)
