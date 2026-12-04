# Rode cada parte por conta própria

::: tip Em resumo
Você pode rodar cada programa do NCafe por conta própria, com `dotnet run` ou pela sua IDE, enquanto o KurrentDB, o
RabbitMQ e o Redis rodam no Docker. Isso pede mais terminais do que o Aspire, mas você pode parar, alterar e depurar um
serviço enquanto o resto continua rodando. Esta página lista o que subir, onde cada peça escuta e por que você não vê
traces nesta forma de rodar.
:::

## Quando usar {#when-to-use-this}

Use esta forma quando quiser colocar um [breakpoint](https://learn.microsoft.com/visualstudio/debugger/using-breakpoints)
num serviço, ou reiniciar um serviço muitas vezes enquanto o altera. Se você só quer ver o NCafe funcionando,
[Rode com o Aspire](/pt-BR/run/aspire) é mais rápido.

Você vai subir oito programas: três APIs, três workers, o gateway e a interface web. Cada um roda no seu próprio
terminal ou janela da IDE.

## Passo 1: suba os bancos de dados {#step-1-start-the-data-stores}

Os serviços esperam o KurrentDB, o RabbitMQ e o Redis na sua máquina, nas portas de costume. Suba-os com o Docker
Compose a partir da raiz do repositório:

```sh
docker compose -f infrastructure-compose.yaml up -d
```

O `appsettings.json` de cada serviço já aponta para esses contêineres:

| Configuração | Valor |
|---|---|
| `ConnectionStrings:EventStore` | `esdb://localhost:2113?tls=false` |
| `ConnectionStrings:RabbitMq` | `amqp://myuser:mypassword@localhost:5672` |
| `ConnectionStrings:Redis` | `localhost:6379` |

O KurrentDB se chamava EventStoreDB, e por isso a configuração ainda se chama `EventStore`. A Admin API não tem
configuração de RabbitMQ, porque ela mesma não envia mensagens. Quem envia é o worker dela.

[Rode com o Docker Compose](/pt-BR/run/docker#step-1-start-the-data-stores) descreve os três contêineres.

## Passo 2: suba as APIs, depois os workers {#step-2-start-the-apis-then-the-workers}

Rode cada comando na raiz do repositório, cada um no seu próprio terminal. O
[launch profile](https://learn.microsoft.com/aspnet/core/fundamentals/environments#development-and-launchsettingsjson)
de cada projeto, em `Properties/launchSettings.json`, define a porta dele e o ambiente `Development`.

| Programa | Comando | Endereço |
|---|---|---|
| Admin API | `dotnet run --project src/Admin/NCafe.Admin.Api` | `http://localhost:5010` |
| Cashier API | `dotnet run --project src/Cashier/NCafe.Cashier.Api` | `http://localhost:5020` |
| Barista API | `dotnet run --project src/Barista/NCafe.Barista.Api` | `http://localhost:5030` |
| Worker do Admin | `dotnet run --project src/Admin/NCafe.Admin.Worker` | `http://localhost:5015` |
| Worker do Cashier | `dotnet run --project src/Cashier/NCafe.Cashier.Worker` | `http://localhost:5025` |
| Worker do Barista | `dotnet run --project src/Barista/NCafe.Barista.Worker` | `http://localhost:5035` |

Suba as APIs primeiro. As APIs do Cashier e do Barista criam as filas delas no RabbitMQ quando sobem. Os workers
publicam mensagens nessas filas, então, com as APIs já no ar, as primeiras mensagens dos workers encontram as filas. Se
você subir um worker primeiro, nada quebra. O relay do outbox dele tenta enviar cada mensagem de novo até a fila existir.
O Aspire usa a mesma ordem, como mostra [Rode com o Aspire](/pt-BR/run/aspire#what-starts-and-in-what-order).

Os workers não têm páginas próprias. O endereço deles só responde aos endpoints de saúde `/health` e `/alive`, pequenas
páginas que dizem se o programa está funcionando.

No Visual Studio você pode subir vários projetos de uma vez. Abra as propriedades da solution e escolha vários projetos
de inicialização. Outras IDEs conseguem rodar o launch profile de cada projeto do mesmo jeito.

## Passo 3: suba o gateway {#step-3-start-the-gateway}

```sh
dotnet run --project src/Gateway/NCafe.Gateway
```

O gateway escuta em `http://localhost:5050`. O `dotnet run` usa o primeiro perfil do
[`launchSettings.json`](https://github.com/fredimachado/NCafe/blob/main/src/Gateway/NCafe.Gateway/Properties/launchSettings.json)
do gateway, chamado `NCafe.Gateway`. Esse perfil diz ao gateway onde estão as APIs e qual página pode chamá-lo:

| Configuração | Valor |
|---|---|
| `services__admin-api__http__0` | `http://localhost:5010` |
| `services__cashier-api__http__0` | `http://localhost:5020` |
| `services__barista-api__http__0` | `http://localhost:5030` |
| `Cors__AllowedOrigins__0` | `http://localhost:5173` |

Cada `__` marca um nível na [configuração](https://learn.microsoft.com/aspnet/core/fundamentals/configuration/) do .NET.
`Cors__AllowedOrigins__0` é o primeiro item da lista `Cors:AllowedOrigins`. [Gateway](/pt-BR/services/gateway) explica
as duas configurações.

## Passo 4: suba a interface web {#step-4-start-the-web-ui}

Você precisa do Node.js 24. Na raiz do repositório:

```sh
cd src/UI/NCafe.Web
npm install
npm run dev
```

Abra `http://localhost:5173`. A página lê o endereço do gateway no
[`public/config.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json), que aponta
para `http://localhost:5050`. Depois siga [Experimente](/pt-BR/run/try-it).

::: warning A porta 5173 precisa estar livre
Se outra coisa já usa a porta 5173, o Vite sobe na próxima porta livre, por exemplo 5174. O gateway só aceita chamadas
de `http://localhost:5173`, então todas as chamadas dessa página falham. O servidor de desenvolvimento deste site de
documentação também usa a 5173 por padrão, então pare-o antes ou suba-o depois da interface web.
:::

Esta forma de rodar sobe uma única Barista API. Para ver duas cópias dividindo o trabalho, use o
[Aspire](/pt-BR/run/aspire) ou o [Docker Compose](/pt-BR/run/docker).

## Swagger {#swagger}

Cada API serve o [Swagger](https://swagger.io/tools/swagger-ui/), uma página que lista os endpoints dela e deixa você
chamá-los. Ele só fica ligado no ambiente `Development`, que os launch profiles definem.

- Admin: `http://localhost:5010/swagger`
- Cashier: `http://localhost:5020/swagger`
- Barista: `http://localhost:5030/swagger`

## Por que não há telemetria aqui {#why-there-is-no-telemetry-here}

Telemetria são os logs, métricas e traces que um programa envia para você ver o que ele faz.
[Observabilidade](/pt-BR/concepts/observability) explica isso do zero. A configuração compartilhada do NCafe,
[`NCafe.ServiceDefaults`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs),
só envia telemetria quando a variável de ambiente `OTEL_EXPORTER_OTLP_ENDPOINT` indica para onde enviar.

O Aspire define essa variável em cada serviço e a aponta para o painel dele. O `dotnet run` e o Docker Compose não a
definem, então os serviços não enviam nada. Você ainda vê as linhas de log de cada serviço no terminal dele.

::: tip Veja traces sem o Aspire
O painel do Aspire também roda sozinho. Suba-o como mostra o
[guia do painel standalone](https://aspire.dev/dashboard/standalone/) e depois defina
`OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` em cada serviço antes de subi-lo.
:::

<div class="deeper">

**Para ir mais fundo:** [Olhe por dentro](/pt-BR/run/look-inside) mostra as páginas do KurrentDB, do RabbitMQ e do Redis,
que também funcionam nesta forma de rodar. [Portas e URLs](/pt-BR/reference/ports) lista todos os endereços.

</div>

## Saiba mais {#learn-more}

- Microsoft, [`dotnet run`](https://learn.microsoft.com/dotnet/core/tools/dotnet-run)
- Microsoft, [Use multiple environments in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/environments)
- Vite, [Getting started](https://vite.dev/guide/)
