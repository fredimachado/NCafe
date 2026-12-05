# Configuração

::: tip Em resumo
Todas as configurações que o NCafe lê, num só lugar. Para cada uma você tem a chave, o padrão, os valores aceitos,
quais programas a usam e o que ela muda. A página começa explicando como o .NET lê configurações, para você saber onde
mudar cada uma.
:::

## Como o .NET lê configurações {#how-net-reads-settings}

A [configuração](https://learn.microsoft.com/aspnet/core/fundamentals/configuration/) do ASP.NET Core trata as
configurações como pares de chave e valor. Uma chave pode ter partes, unidas por dois-pontos, como
`ReadModels:KeyPrefix`. Num arquivo JSON, cada parte é um nível de aninhamento:

```json
{
  "ReadModels": {
    "KeyPrefix": "cashier"
  }
}
```

Um programa lê suas configurações de várias **fontes**. Quando duas fontes definem a mesma chave, vale a que vem
depois:

1. `appsettings.json` na pasta do projeto.
2. `appsettings.{Environment}.json`, por exemplo `appsettings.Development.json`. O ambiente vem da variável
   `ASPNETCORE_ENVIRONMENT`. [Environments](https://learn.microsoft.com/aspnet/core/fundamentals/environments)
   explica isso.
3. Variáveis de ambiente. Nem todo sistema aceita dois-pontos no nome de uma variável, então você escreve dois
   sublinhados no lugar: `ReadModels__KeyPrefix=cashier`. Um item de lista usa sua posição como última parte, como em
   `Cors__AllowedOrigins__0`.
4. Argumentos de linha de comando, como `--ReadModels:KeyPrefix=cashier`.

As chaves não diferenciam maiúsculas de minúsculas. Por isso o `appsettings.json` do Barista pode escrever
`queuePrefix` com `q` minúsculo e ainda assim definir `RabbitMq:QueuePrefix`.

### Onde cada forma de rodar o NCafe as define {#where-each-way-of-running-ncafe-sets-them}

- **Rodando um projeto você mesmo.** O programa lê seu `appsettings.json`. O perfil de inicialização em
  `Properties/launchSettings.json` define `ASPNETCORE_ENVIRONMENT=Development` e a porta. O perfil do gateway também
  define a origem CORS e os endereços das APIs.
- **Docker Compose.** O [`.env-local`](https://github.com/fredimachado/NCafe/blob/main/.env-local) define variáveis de
  ambiente para todo contêiner em
  [services-compose.yaml](https://github.com/fredimachado/NCafe/blob/main/services-compose.yaml), exceto o gateway.
  Elas guardam o ambiente, as três connection strings e os endereços do gateway usados pelo web UI. O gateway não lê
  nenhuma delas. Ele tem seu próprio bloco `environment:` no mesmo arquivo.
- **Aspire.** O [AppHost](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs)
  inicia os armazenamentos por conta própria e passa a cada programa os endereços de que ele precisa. Cada chamada
  `WithReference(...)` adiciona uma variável de ambiente como `ConnectionStrings__redis`, que sobrescreve o valor
  `localhost` do `appsettings.json`. O Aspire também adiciona variáveis `services__{name}__http__0` com os endereços
  dos programas que ele referencia. A página do Aspire sobre
  [variáveis de ambiente](https://aspire.dev/fundamentals/environment-variables/) lista as regras de nomes.

A maioria das configurações do NCafe é verificada quando o programa inicia, com
[validação de options](https://learn.microsoft.com/dotnet/core/extensions/options#options-validation). Um valor errado
para o programa na hora, com uma mensagem que diz o nome da configuração. As mensagens aparecem em cada seção abaixo.

Durações usam o formato `TimeSpan` do .NET, `hh:mm:ss`. Por exemplo, `00:00:30` é 30 segundos e `00:00:00.2` é 200
milissegundos. [TimeSpan format strings](https://learn.microsoft.com/dotnet/standard/base-types/standard-timespan-format-strings)
traz o formato completo.

## Connection strings {#connection-strings}

Uma connection string é o endereço e o login que um programa usa para chegar a um armazenamento. O código pede os nomes
`eventstore`, `rabbitmq` e `redis`. Os arquivos `appsettings.json` os escrevem como `EventStore`, `RabbitMq` e
`Redis`, que é a mesma chave.

| Chave | Valor no `appsettings.json` | Usada por |
|---|---|---|
| `ConnectionStrings:EventStore` | `esdb://localhost:2113?tls=false` | As três APIs e os três workers |
| `ConnectionStrings:RabbitMq` | `amqp://myuser:mypassword@localhost:5672` | As APIs do Cashier e do Barista, e os três workers. A API do Admin não usa o RabbitMQ. |
| `ConnectionStrings:Redis` | `localhost:6379` | As três APIs e os três workers |

- O KurrentDB é o event store. Ele se chamava EventStoreDB, e é por isso que a chave diz `EventStore`.
  O `tls=false` está ali porque o KurrentDB do Compose roda em modo inseguro, sem TLS.
- O RabbitMQ é o message broker. `myuser` e `mypassword` batem com o login em `infrastructure-compose.yaml`.
- O Redis guarda os modelos de leitura. A API do Barista também o usa para compartilhar as atualizações ao vivo entre
  suas duas cópias. A API do Cashier escreve o cardápio por uma segunda conexão, que precisa apontar para exatamente um
  servidor Redis.

Com o Docker Compose, o `.env-local` as troca por `esdb://eventstore:2113?tls=false`,
`amqp://myuser:mypassword@rabbitmq:5672` e `redis:6379`. Esses valores usam os nomes dos contêineres na rede do
Compose. No Aspire, o AppHost fornece as três, com as portas que ele escolhe para os próprios contêineres.

Uma connection string faltando para o programa com uma mensagem como
"Invalid Redis configuration: ConnectionStrings:redis is required." O relay do worker diz
"Invalid EventStore configuration: ConnectionStrings:eventstore is required." ou "Invalid RabbitMq configuration." A
API do Cashier para com "Invalid Redis configuration: the read-model writer needs exactly one endpoint in
ConnectionStrings:redis." se a string do Redis listar vários servidores.

## ReadModels {#readmodels}

| Chave | Padrão | Valores aceitos | Definida por |
|---|---|---|---|
| `ReadModels:KeyPrefix` | Nenhum, é obrigatória | Letras minúsculas, dígitos e `-` | Cada API e cada worker: `admin`, `cashier` ou `barista` |

O prefixo é a primeira parte de toda chave do Redis que pertence ao serviço. Um **modelo de leitura** (read model) são
dados guardados no formato que uma tela lê, como a lista de comandas abertas do Barista. A chave de um modelo de
leitura é `{prefix}:{model}`, por exemplo `cashier:order` ou `barista:baristaOrder`. O prefixo mantém os dados de cada
serviço separados num Redis compartilhado.

A API e o worker do mesmo serviço precisam usar o mesmo prefixo, porque o worker escreve as chaves que a API lê. Se
forem diferentes, as listas da API ficam vazias sem nenhum erro. Um teste em cada projeto de API compara os dois
arquivos. Um valor inválido para o programa com "ReadModels:KeyPrefix is required and may contain only lowercase
letters, digits and '-'."

[Workers](/pt-BR/services/workers) fala mais sobre as configurações que um worker divide com sua API.

## EventStore:Resubscribe {#eventstore-resubscribe}

A **projeção** de um worker é a parte que lê os eventos do serviço e mantém seus modelos de leitura no Redis
atualizados. Estas configurações controlam como ela tenta de novo depois de uma falha, por exemplo quando o KurrentDB
ou o Redis está fora do ar. A projeção espera e então assina de novo a partir do último checkpoint. A espera dobra a
cada nova falha, até o máximo. Nenhum `appsettings.json` as define, então valem os padrões.

| Chave | Padrão | Valores aceitos | Usada por |
|---|---|---|---|
| `EventStore:Resubscribe:InitialDelay` | `00:00:01` | Maior que zero | Os três workers |
| `EventStore:Resubscribe:MaxDelay` | `00:00:30` | No mínimo `InitialDelay`, no máximo 5 minutos | Os três workers |

Com os padrões, as esperas são de 1, 2, 4, 8 e 16 segundos, e depois 30 segundos a cada vez. As mensagens de validação
são "EventStore:Resubscribe:InitialDelay must be greater than zero.", "EventStore:Resubscribe:MaxDelay must not be less
than InitialDelay." e "EventStore:Resubscribe:MaxDelay must not exceed 5 minutes."

[Projeções e modelos de leitura](/pt-BR/concepts/projections) explica checkpoints e como a projeção assina de novo.

## EventStore:OutboxRelay {#eventstore-outboxrelay}

Estas configurações controlam o relay do outbox de cada worker, que lê os eventos armazenados e publica mensagens no
RabbitMQ. Só os workers as usam.

| Chave | Padrão | Valores aceitos | Efeito |
|---|---|---|---|
| `EventStore:OutboxRelay:Stream` | Nenhum, é obrigatória | Qualquer nome de stream | O stream que o relay lê. |
| `EventStore:OutboxRelay:GroupName` | Nenhum, é obrigatória | Qualquer nome de grupo | O grupo de assinatura do KurrentDB que lembra a posição do relay. |
| `EventStore:OutboxRelay:InitialRetryDelay` | `00:00:01` | Maior que zero, no máximo `MaxRetryDelay` | A espera depois da primeira publicação que falhou. Ela dobra a cada nova falha. |
| `EventStore:OutboxRelay:MaxRetryDelay` | `00:00:30` | No máximo 30 segundos | A maior espera entre tentativas de publicação. |
| `EventStore:OutboxRelay:MaxRetryCount` | `60` | De 1 a 100 | Quantas novas tentativas um evento recebe antes que o relay o estacione, ou seja, o ponha de lado no KurrentDB para uma pessoa olhar. Só é usada quando o relay cria o grupo. |

O `appsettings.json` de cada worker define o stream e o grupo:

| Worker | `Stream` | `GroupName` |
|---|---|---|
| `admin-worker` | `$ce-product` | `admin-outbox-relay` |
| `cashier-worker` | `$ce-order` | `cashier-outbox-relay` |
| `barista-worker` | `$ce-baristaOrder` | `barista-outbox-relay` |

Duas delas pedem cuidado:

- `GroupName`. Um nome que o relay nunca usou cria um grupo novo que começa no primeiro evento, então o relay publica
  tudo de novo. [Apague e reconstrua os dados](/pt-BR/operations/reset) usa isso de propósito para preencher de novo o
  cardápio do Cashier.
- `MaxRetryCount`. O KurrentDB a guarda junto com o grupo quando o grupo é criado. Mudar a configuração depois não faz
  nada além de registrar um aviso no log. Para mudá-la, atualize o próprio grupo, como mostra
  [Eventos estacionados](/pt-BR/operations/parked-events).

As mensagens de validação são "EventStore:OutboxRelay:Stream is required.", "EventStore:OutboxRelay:GroupName is
required.", "EventStore:OutboxRelay:InitialRetryDelay must be greater than zero and at most MaxRetryDelay.",
"EventStore:OutboxRelay:MaxRetryDelay must be at most 30 seconds." e "EventStore:OutboxRelay:MaxRetryCount must be
between 1 and 100."

::: details Para ir mais fundo: por que a espera para em 30 segundos
O relay segura um evento por vez. Em cada entrega, ele dá 10 segundos para publicar, depois espera no máximo
`MaxRetryDelay` e então responde ao KurrentDB. O timeout de mensagem do grupo é de 60 segundos, que é 10 mais 30 mais
uma margem de 20 segundos. Se o relay segurasse um evento por mais tempo que o timeout, o KurrentDB acharia que ele se
perdeu e o entregaria de novo. Por isso `MaxRetryDelay` não pode passar de 30 segundos, e o relay se recusa a ler de um
grupo cujo timeout armazenado seja curto demais para a espera configurada. Com os padrões, um evento recebe 61
entregas e cerca de 28 minutos de espera antes de ser estacionado.
:::

## RabbitMq {#rabbitmq}

| Chave | Padrão | Valores aceitos | Usada por |
|---|---|---|---|
| `RabbitMq:ExchangeName` | O nome do próprio programa, como `NCafe.Cashier.Worker` | Qualquer nome | Os workers, definida como `admin`, `cashier` e `barista` |
| `RabbitMq:QueuePrefix` | Nenhum, é obrigatória para um programa que recebe mensagens | Qualquer nome | A API do Cashier, `cashier-service`, e a API do Barista, `barista-service` |
| `RabbitMq:Retry:MaxAttempts` | `4` | De 1 a 10 | As APIs do Cashier e do Barista |
| `RabbitMq:Retry:InitialDelay` | `00:00:00.2`, que é 200 milissegundos | De 0 a 1 segundo | As APIs do Cashier e do Barista |

- `ExchangeName` é a exchange do RabbitMQ em que o relay publica. Uma exchange é o ponto de entrada que encaminha cada
  mensagem para as filas certas. O serviço que recebe escolhe a exchange pelo atributo `[Message("...")]` na sua cópia
  da mensagem, como `[Message("cashier")]` no `OrderPlacedMessage` do Barista. Os dois precisam bater, senão o
  RabbitMQ não tem fila para a mensagem e o relay acaba estacionando o evento.
- `QueuePrefix` é a primeira parte de todo nome de fila que a API cria. Uma fila se chama
  `{QueuePrefix}.{exchange}.{routing key}`, e a routing key é o tipo da mensagem em snake case.
  [Mensagens em dead letter](/pt-BR/operations/dead-letters#queue-names) lista os nomes.
- `Retry:MaxAttempts` é quantas vezes, no total, a API tenta uma mensagem antes de movê-la para a fila de dead letters
  (dead-letter queue), uma fila à parte onde a mensagem espera por uma pessoa.
- `Retry:InitialDelay` é a espera antes da segunda tentativa. Cada espera seguinte dobra. Com os padrões, as esperas
  são de 200, 400 e 800 milissegundos. Mesmo nos maiores valores, as esperas somam 511 segundos, o que fica abaixo do
  timeout padrão de confirmação (acknowledgement) do RabbitMQ.

Um programa que recebe mensagens verifica essas configurações na inicialização. As mensagens são "RabbitMq:QueuePrefix
is required for RabbitMQ consumers.", "RabbitMq:Retry:MaxAttempts must be between 1 and 10." e
"RabbitMq:Retry:InitialDelay must be between 0 and 1 second."

## Gateway {#gateway}

O gateway é o único endereço com que o navegador fala. Ele encaminha cada requisição para a API certa.
[Gateway](/pt-BR/services/gateway) explica como.

### Cors:AllowedOrigins {#cors-allowedorigins}

[CORS](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS) é a regra do navegador que impede uma página de chamar
um servidor em outra origem, a menos que esse servidor permita. Uma
[origem](https://developer.mozilla.org/docs/Glossary/Origin) é o esquema, o host e a porta de uma página, como
`http://localhost:5173`. O web UI e o gateway têm origens diferentes, então o gateway precisa listar a origem do web UI.

| Chave | Padrão | Valores aceitos |
|---|---|---|
| `Cors:AllowedOrigins` | Vazia, o que falha na inicialização | Uma lista com uma ou mais origens exatas |

Cada origem precisa ser escrita do jeito que o navegador a escreve:

- Ela começa com `http://` ou `https://`.
- Ela não tem caminho nem barra no final, então `http://localhost:5173/` é recusada.
- O esquema e o host estão em minúsculas, e só caracteres ASCII simples são aceitos.
- Ela omite a porta quando a porta é a padrão do esquema, 80 para `http` e 443 para `https`.
- Ela nomeia uma única origem. Um `*` sozinho, que liberaria qualquer site, é recusado.

O gateway verifica isso pedindo ao .NET para reconstruir a origem a partir do valor. Se o resultado não for exatamente
o valor que você escreveu, o gateway o recusa, porque o navegador nunca enviaria essa grafia e nenhuma requisição
bateria.

| Forma de rodar | Origens permitidas | Definidas em |
|---|---|---|
| Rodando o gateway você mesmo | `http://localhost:5173` | O perfil de inicialização do gateway |
| Docker Compose | `http://localhost:5000` e `http://localhost:5173` | `services-compose.yaml` |
| Aspire | O endpoint `web-ui` | O AppHost, como `Cors__AllowedOrigins__0` |
| Berthy | O endereço público do web UI, como `https://ncafe-dev.skynet.homes` | O overlay do ambiente, como `.berthy/berthy.dev.yml` |

Um valor errado para o gateway com "Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with
no path or trailing slash, for example http://localhost:5173."

### Upstream:PooledConnectionLifetime {#upstream-pooledconnectionlifetime}

| Chave | Padrão | Valores aceitos |
|---|---|---|
| `Upstream:PooledConnectionLifetime` | Não definida, o que mantém o padrão do .NET e reutiliza conexões | Uma duração de zero ou mais |

O gateway mantém abertas suas conexões com as APIs e as reutiliza, o que se chama
[connection pool](https://en.wikipedia.org/wiki/Connection_pool) (pool de conexões). Esta configuração limita por
quanto tempo uma conexão pode ser reutilizada. O Aspire a define como `00:00:00`, então o gateway abre uma conexão nova
para cada requisição. O proxy do próprio Aspire na frente das duas cópias do Barista escolhe uma cópia por conexão,
então conexões novas espalham as requisições pelas duas cópias. O manifesto do Berthy também a define, porque o Docker
Swarm também escolhe uma cópia por conexão. O Compose e o perfil de inicialização a deixam sem valor.

Um valor negativo para o gateway com "Upstream:PooledConnectionLifetime must be zero or positive, for example
00:00:00." Veja
[PooledConnectionLifetime](https://learn.microsoft.com/dotnet/api/system.net.http.socketshttphandler.pooledconnectionlifetime)
para saber o que o .NET faz com ela.

### Os endereços das APIs {#the-api-addresses}

As rotas do gateway ficam na seção `ReverseProxy` do seu
[appsettings.json](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/appsettings.json). Elas
mandam `/admin/...`, `/cashier/...` e `/barista/...` para `http://admin-api:8080`, `http://cashier-api:8080` e
`http://barista-api:8080`. Esses nomes são resolvidos em tempo de execução a partir de três configurações:

| Chave | Rodando você mesmo | Docker Compose | Aspire |
|---|---|---|---|
| `services:admin-api:http:0` | `http://localhost:5010` | `http://admin:8080` | Definida por `WithReference` |
| `services:cashier-api:http:0` | `http://localhost:5020` | `http://cashier:8080` | Definida por `WithReference` |
| `services:barista-api:http:0` | `http://localhost:5030` | `http://barista:8080` | Definida por `WithReference` |

Como variáveis de ambiente, elas se escrevem `services__admin-api__http__0` e assim por diante. Quando uma configuração
falta, o gateway pergunta o nome ao DNS e usa a porta da rota, `8080`. O manifesto do Berthy não define nenhuma das três
e conta com isso, porque a rede do Berthy já conhece as APIs como `admin-api`, `cashier-api` e `barista-api`.

## O config.json do web UI {#the-web-ui-s-config-json}

O web UI é uma single-page app que roda no navegador, então ele não consegue ler variáveis de ambiente. Em vez disso,
ele carrega o `/config.json` quando inicia, antes de mostrar qualquer coisa.

| Chave | Valor quando você o roda você mesmo |
|---|---|
| `adminBaseAddress` | `http://localhost:5050/admin` |
| `cashierBaseAddress` | `http://localhost:5050/cashier` |
| `baristaBaseAddress` | `http://localhost:5050/barista` |

As três são obrigatórias e apontam para o gateway, uma por serviço. O app remove barras no final. Se o arquivo não
existir ou uma chave estiver vazia, a página mostra "NCafe could not start" com `config.json: request failed ({status})`
ou `config.json: missing or invalid "{key}"`.

De onde vem o arquivo depende de como você roda o web UI:

- **`npm run dev` sozinho.** O Vite serve o
  [public/config.json](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json), que
  aponta para o gateway na porta 5050.
- **Aspire.** O servidor de desenvolvimento do Vite responde ao `/config.json` ele mesmo, a partir do endereço do
  gateway que o Aspire passa em `services__gateway__https__0` ou `services__gateway__http__0`. Veja o
  [vite.config.ts](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts).
- **A imagem Docker.** Um script escreve o arquivo toda vez que o contêiner inicia, a partir das variáveis
  `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` e `BARISTA_BASE_ADDRESS`. O Compose as define no `.env-local`, e o
  Berthy no overlay do ambiente. Se uma delas faltar, o contêiner para com uma mensagem como "Set ADMIN_BASE_ADDRESS to
  the Admin API base address". O script é o
  [40-write-config.sh](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/docker-entrypoint.d/40-write-config.sh).

## Outras configurações que você pode encontrar {#other-settings-you-may-meet}

| Chave | Onde é definida | Efeito |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` em todo perfil de inicialização e no `.env-local`, `Production` no manifesto do Berthy | Em `Development`, as APIs mostram o Swagger, todo programa mapeia `/health` e `/alive`, e o `appsettings.Development.json` é lido. |
| `Logging:LogLevel:NCafe.Infrastructure` | `Trace` em todo `appsettings.Development.json` | A infraestrutura compartilhada registra cada passo no log, o que ajuda quando você segue uma mensagem. |
| `AllowedHosts` | `*` em todo `appsettings.json`. Os overlays do Berthy definem o do gateway como seu hostname público (nenhum no `private`), seu nome na rede e `localhost`. | O [host filtering](https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel/host-filtering) do ASP.NET Core. `*` aceita uma requisição para qualquer nome de host. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | O Aspire a define. O manifesto do Berthy a define como `http://aspire-dashboard-web:18889`, com a chave do painel em `OTEL_EXPORTER_OTLP_HEADERS`. | Quando ela está definida, cada programa envia para lá seus logs, traces e métricas. Sem ela, nada é enviado. [Observabilidade](/pt-BR/concepts/observability) explica isso. |
| `PORT` | O Aspire a define para o web UI | A porta em que o servidor de desenvolvimento do Vite escuta. Sem ela, o Vite usa a 5173. |

::: details Para ir mais fundo: valores fixos que você não pode configurar
Alguns números são constantes no código, porque outros números dependem deles:

- O relay dá 10 segundos para uma publicação, cria seu grupo com um timeout de mensagem de 60 segundos e mantém uma
  margem de 20 segundos. Ele segura um evento por vez.
  ([OutboxRelaySettings.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/OutboxRelaySettings.cs))
- Cada API recebe uma mensagem por vez em cada fila. O RabbitMQ chama isso de prefetch de 1.
- O gravador do cardápio do Cashier espera no máximo 2 segundos para o Redis gravar uma mudança em disco.
  ([RedisReadModelWriter.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/ReadModels/RedisReadModelWriter.cs))
- A API do Barista compartilha as atualizações ao vivo por canais do Redis que começam com `barista`.
:::

## As configurações dos próprios armazenamentos {#the-stores-own-settings}

KurrentDB, RabbitMQ e Redis rodam em contêineres, e os contêineres têm configurações próprias. O código do NCafe não
as lê, mas depende delas. O Compose as define em
[`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml).

| Armazenamento | Configuração no Compose | Efeito |
|---|---|---|
| KurrentDB | `KURRENTDB_INSECURE=true` | Desliga o TLS e os logins, e é por isso que as connection strings terminam em `tls=false` |
| KurrentDB | `KURRENTDB_RUN_PROJECTIONS=All`, `KURRENTDB_START_STANDARD_PROJECTIONS=true` | Roda as projeções embutidas do KurrentDB, que montam os streams de categoria `$ce-` que os workers leem |
| KurrentDB | `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true` | Liga o protocolo HTTP que o navegador de streams do KurrentDB usa para ler os streams |
| KurrentDB | `KURRENTDB_CLUSTER_SIZE=1`, `KURRENTDB_NODE_PORT=2113` | Um nó, escutando na porta 2113 |
| RabbitMQ | `RABBITMQ_DEFAULT_USER=myuser`, `RABBITMQ_DEFAULT_PASS=mypassword` | O login em todo `ConnectionStrings:RabbitMq` |
| Redis | `--appendonly yes --appendfsync everysec` | Escreve cada mudança num arquivo append-only e o grava em disco a cada segundo |
| Redis | `--save 60 1` | Também salva um snapshot a cada 60 segundos quando pelo menos uma chave mudou |

No Aspire, o AppHost define `KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP=true` no `eventstore` e passa
`--appendonly yes --appendfsync everysec` para o `redis`. [Rode com o Docker Compose](/pt-BR/run/docker) e
[Rode com o Aspire](/pt-BR/run/aspire) falam mais sobre cada contêiner.

<div class="deeper">

**Para ir mais fundo:** os programas registram cada configuração com suas verificações em
[DependencyRegistration.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/DependencyRegistration.cs)
e no
[Program.cs](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/Program.cs) do gateway.
[Portas e URLs](/pt-BR/reference/ports) lista todos os endereços.

</div>

## Saiba mais {#learn-more}

- Microsoft, [Configuration in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/configuration/)
- Microsoft, [Options pattern in .NET](https://learn.microsoft.com/dotnet/core/extensions/options)
- Aspire, [Environment variables](https://aspire.dev/fundamentals/environment-variables/)
- Docker, [Set environment variables in Compose](https://docs.docker.com/compose/how-tos/environment-variables/)
