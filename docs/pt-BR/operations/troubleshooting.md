# Solução de problemas

::: tip Em resumo
Esta página lista os problemas mais comuns que as pessoas encontram ao rodar o NCafe ou seus testes. Cada um traz o
sintoma que você vê, a causa e a correção. As explicações mais longas ficam em outras páginas, e cada item tem links
para elas.
:::

## Primeiro, veja o que está rodando {#first-see-what-is-running}

A maioria dos problemas se resume a uma parte que não está rodando. Um café sem barista no turno continua anotando
pedidos, mas nenhuma bebida sai. Então confira primeiro quais partes estão de pé:

- No [Aspire](/pt-BR/run/aspire), abra a página **Resources** do painel, ou rode `aspire describe`. Cada recurso mostra
  seu estado, e o painel mostra o log de cada recurso.
- No [Docker Compose](/pt-BR/run/docker), liste os contêineres e leia o log de um deles:

  ```sh
  docker compose -f infrastructure-compose.yaml -f services-compose.yaml ps
  docker logs ncafe-cashier-worker
  ```

- Quando você [roda as partes por conta própria](/pt-BR/run/standalone), cada programa registra o log no seu próprio
  terminal.
- No [Berthy](/pt-BR/run/berthy), liste os apps e leia o log de um deles, ou procure nos logs de todos os serviços no
  [painel do Aspire](/pt-BR/run/berthy#the-aspire-dashboard):

  ```sh
  berthy ps -e dev
  berthy logs cashier-worker -e dev --since 10m
  ```

[O que acontece quando uma parte falha](/pt-BR/operations/failures) explica o que cada parte parada causa no café.

## Iniciando o NCafe {#starting-ncafe}

### Uma porta já está em uso {#a-port-is-already-in-use}

- **Sintoma.** Um programa .NET para na inicialização com um erro dizendo que não conseguiu se ligar ao seu endereço
  porque o endereço já está em uso. Ou o `docker compose up` falha porque uma porta já está alocada. Ou o Vite inicia a
  web UI em `http://localhost:5174` em vez de `http://localhost:5173`.
- **Causa.** Uma [porta](https://en.wikipedia.org/wiki/Port_(computer_networking)) é o número que escolhe um programa
  numa máquina, e só um programa pode escutar em cada uma. Outra coisa já está usando a porta. Muitas vezes é uma
  segunda cópia do NCafe, como o Compose ainda rodando enquanto você inicia o Aspire, ou um Redis ou RabbitMQ instalado
  na sua máquina. [Portas e URLs](/pt-BR/reference/ports) lista todas as portas que o NCafe usa.
- **Correção.** Encontre o programa que está usando a porta e pare-o, depois inicie o NCafe de novo. Para parar uma
  execução do Compose, use `docker compose -f services-compose.yaml -f infrastructure-compose.yaml down`, que mantém os
  dados.

Para ver qual programa está usando uma porta, aqui a `5050`:

::: code-group
```sh [Bash]
# macOS e Linux
lsof -i :5050
# Windows, no Git Bash: a última coluna é o id do processo
netstat -ano | grep :5050
tasklist | grep <process id>
```
```powershell [PowerShell]
Get-NetTCPConnection -LocalPort 5050 -State Listen | Select-Object OwningProcess
Get-Process -Id <OwningProcess>
```
:::

O Vite passa para a próxima porta livre quando a `5173` está ocupada e ninguém definiu `PORT`. A página então carrega,
mas o gateway recusa as requisições dela, porque o novo endereço não é uma das origens que ele permite. Libere a porta
`5173` e rode `npm run dev` de novo. Veja [As requisições falham com um erro de CORS](#requests-fail-with-a-cors-error).

::: details Para ir mais fundo: por que o gateway usa 5050 e não 5040
O gateway já escutou na porta 5040 da sua máquina. No Windows, o serviço Connected Devices Platform já escuta na 5040,
então o gateway podia entrar em conflito com ele. O gateway passou para a 5050 nos seus launch profiles, no mapeamento
de portas do Compose e no `config.json` da web UI. Dentro do contêiner, ele continua escutando na 8080.
:::

### O Docker não está rodando {#docker-is-not-running}

- **Sintoma.** No Aspire, `eventstore`, `rabbitmq` e `redis` não iniciam, e as APIs e os workers ficam esperando por
  eles. No Compose, todo comando `docker compose` falha porque não consegue falar com o Docker. Nos testes, os testes
  de `NCafe.Infrastructure.Tests` que precisam de um contêiner falham, e o Testcontainers informa que o Docker não está
  rodando ou não está configurado.
- **Causa.** Em todas as formas de rodar o NCafe, KurrentDB, RabbitMQ e Redis rodam em contêineres
  [Docker](https://docs.docker.com/desktop/). Eles são o event store, o message broker e o armazenamento de modelos de
  leitura do NCafe. O AppHost do Aspire, o projeto que diz ao Aspire o que iniciar, faz cada API e cada worker esperar
  pelos armazenamentos que usa. `NCafe.Infrastructure.Tests` inicia seus próprios contêineres com
  [Testcontainers](https://dotnet.testcontainers.org/). O KurrentDB se chamava EventStoreDB, por isso o recurso dele no
  Aspire se chama `eventstore`.
- **Correção.** Inicie o Docker Desktop, ou o Docker engine no Linux, e espere até `docker info` responder sem erro.
  Depois inicie o NCafe ou os testes de novo. Todos os outros projetos de teste rodam sem Docker. Veja
  [Rodar só parte dos testes](/pt-BR/contributing/checks#run-only-part-of-the-tests).

### A página diz "NCafe could not start" {#the-page-says-ncafe-could-not-start}

- **Sintoma.** A web UI mostra um cartão com o título **NCafe could not start** e uma linha embaixo, como:
  - `config.json: request failed (404)`, ou outro código de status
  - `config.json: missing or invalid "adminBaseAddress"`, ou `cashierBaseAddress` ou `baristaBaseAddress`
  - um erro do navegador dizendo que o texto não é [JSON](https://www.json.org/) válido
- **Causa.** Antes de mostrar qualquer página, a web UI carrega `/config.json` do seu próprio endereço. O arquivo precisa
  ter os endereços do gateway para Admin, Cashier e Barista, cada um uma string não vazia. Quem escreve o arquivo depende
  de como você roda a web UI:

  | Como a web UI roda | De onde vem o `/config.json` |
  |---|---|
  | `npm run dev` sozinho, ou `npm run preview` | [`public/config.json`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/public/config.json), que aponta para `http://localhost:5050` |
  | No Aspire | O plugin do Vite `ncafe-dev-config` o monta a partir do endereço do gateway que o Aspire repassa |
  | No Docker | `40-write-config.sh` o escreve quando o contêiner inicia, a partir de `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` e `BARISTA_BASE_ADDRESS` |

- **Correção.** Abra `/config.json` no endereço da web UI, por exemplo `http://localhost:5173/config.json`, e compare
  com o formato esperado abaixo. Corrija a origem do arquivo no seu cenário e recarregue. A web UI busca o arquivo com
  `cache: 'no-store'`, então uma recarga sempre pega o novo.

```json
{
  "adminBaseAddress": "http://localhost:5050/admin",
  "cashierBaseAddress": "http://localhost:5050/cashier",
  "baristaBaseAddress": "http://localhost:5050/barista"
}
```

No Docker, uma variável faltando faz o contêiner parar logo ao iniciar. O log dele diz, por exemplo,
`Set ADMIN_BASE_ADDRESS to the Admin API base address`. O cartão só cobre o `config.json`. Se o arquivo carrega mas o
gateway está fora do ar, cada tela mostra seu próprio erro de carregamento.
[De onde vem o config.json](/pt-BR/services/web-ui/#where-config-json-comes-from) tem os detalhes.

## No navegador {#in-the-browser}

### As requisições falham com um erro de CORS {#requests-fail-with-a-cors-error}

- **Sintoma.** As telas não conseguem carregar seus dados. O console de desenvolvedor do navegador mostra requisições ao
  gateway "blocked by CORS policy".
- **Causa.** [CORS](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS) é uma regra do navegador. Uma página de
  uma **origem**, o esquema, host e porta como `http://localhost:5173`, só pode ler respostas de outra origem se aquele
  servidor permitir. A web UI e o gateway têm origens diferentes. O gateway só permite as origens da sua configuração
  `Cors:AllowedOrigins`:

  | Cenário | Origens permitidas |
  |---|---|
  | Standalone | `http://localhost:5173` |
  | Docker Compose | `http://localhost:5000` e `http://localhost:5173` |
  | Aspire | O endpoint `web-ui`, definido pelo AppHost |
  | Berthy | O endereço público da web UI, definido pelo overlay do ambiente |

  Jeitos comuns de ficar fora da lista:
  - Você abriu a web UI como `http://127.0.0.1:5173`. Para o navegador, essa é uma origem diferente de
    `http://localhost:5173`.
  - O Vite iniciou em outra porta porque a `5173` estava ocupada. Veja
    [Uma porta já está em uso](#a-port-is-already-in-use).
  - O `config.json` aponta direto para uma API, como `http://localhost:5010`. As APIs não enviam nenhum cabeçalho de
    CORS. Só o gateway envia.
- **Correção.** Abra a web UI num endereço permitido e aponte o `config.json` para o gateway. No Aspire, abra a web UI
  pelo link do painel. Para permitir outra origem, adicione-a à lista. Para um gateway standalone, defina uma variável
  de ambiente extra, como `Cors__AllowedOrigins__1=http://localhost:5174`, antes do `dotnet run`. No Compose, adicione-a
  ao `environment` do gateway em `services-compose.yaml`.

Se a própria configuração estiver malformada, o gateway nem inicia. Ele para com:

```text
Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with no path or trailing slash, for example http://localhost:5173.
```

Um valor como `http://localhost:5173/`, com uma barra no final, já basta para causar isso.
A [página do gateway](/pt-BR/services/gateway#cors-which-pages-may-call-the-gateway) explica essa verificação.

### Requisições do Barista esperam 100 segundos e falham com 504 {#barista-requests-wait-100-seconds-then-fail-with-504}

- **Sintoma.** No Aspire, a página Barista fica carregando por muito tempo e depois mostra "Could not load orders". Uma
  requisição como `GET /barista/orders` termina com
  [504 Gateway Timeout](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/504) depois de cerca de 100
  segundos.
- **Causa.** Todas as cópias do Barista estão paradas. O Aspire coloca um proxy na frente da API do Barista, e esse proxy
  mantém aberta a conexão do gateway em vez de recusá-la. O gateway espera 100 segundos, o activity timeout padrão do
  YARP, a biblioteca sobre a qual o gateway é construído, e então responde 504.
- **Correção.** Inicie uma cópia de `barista-api` pelo painel e tente de novo. Os pedidos novos esperaram nas filas do
  Barista, então a cópia os pega quando inicia.
- **Por que 100 segundos.** Nada no NCafe define um limite menor.
  [Chamar outro serviço diretamente](/pt-BR/beyond/calling-services) explica por que cada camada de um sistema de
  verdade precisa de um timeout.

[Quando nenhuma cópia do Barista está rodando](/pt-BR/services/gateway#when-no-barista-copy-is-running) e
[As duas cópias param](/pt-BR/operations/failures#both-copies-stop) têm mais detalhes.

### O Cashier não mostra nenhum produto {#cashier-shows-no-products}

- **Sintoma.** A página Cashier mostra **No products yet** e "Add products to the menu in Admin, then come back to
  take orders.", com um botão **Go to Admin**, enquanto o Admin lista produtos. Ou um produto que você acabou de criar
  ou alterar no Admin não aparece no Cashier.
- **Causa.** O Cashier mantém sua própria cópia do cardápio, a chave `cashier:product` do Redis. Só as mensagens de
  produto do Admin a preenchem. O [relay do outbox](/pt-BR/concepts/outbox) do `admin-worker` as publica no RabbitMQ, e
  a API do Cashier as recebe. Se qualquer elo dessa corrente estiver parado ou tiver falhado, a cópia do Cashier fica
  para trás:
  - O `admin-worker` não está rodando.
  - A API do Cashier não está rodando. As mensagens esperam em filas como
    `cashier-service.admin.product_created_message`.
  - O RabbitMQ ficou fora do ar, ou as filas do Cashier ainda não existiam, por mais tempo do que o relay tenta de novo.
    O relay então [estaciona](/pt-BR/operations/parked-events) os eventos, ou seja, os põe de lado até alguém
    reprocessá-los.
  - A API do Cashier não conseguiu salvar um produto, por exemplo porque o Redis estava fora do ar, e moveu a mensagem
    para uma [fila de dead letters](/pt-BR/operations/dead-letters), uma fila à parte para mensagens que não puderam ser
    tratadas.
  - O Redis foi esvaziado, ou `cashier:product` foi apagada. Nada a reconstrói sozinho.
- **Correção.** Siga esta lista de cima para baixo:
  1. Recarregue a página Cashier. Ela carrega o cardápio quando você abre a página e quando você volta para a aba dela.
     Ela não fica consultando periodicamente.
  2. Confira se o `admin-worker`, a API do Cashier e o RabbitMQ estão rodando.
  3. Olhe em `cashier-service.admin.product_created_message.dead-letter` e nas filas `changed` e `deleted`
     correspondentes. Devolva as mensagens que houver, como mostra
     [Mensagens em dead letter](/pt-BR/operations/dead-letters#move-messages-back).
  4. Procure eventos estacionados em `$ce-product` e `admin-outbox-relay` e reprocesse-os, como mostra
     [Eventos estacionados](/pt-BR/operations/parked-events#replay-parked-events).
  5. Se o Redis foi esvaziado, siga [Recuperar o cardápio do Cashier](/pt-BR/operations/reset#recover-cashier-s-menu).

[Catálogo de produtos](/pt-BR/services/cashier/catalog) explica por que o Cashier mantém uma cópia.

### Um pedido continua como Placed {#an-order-stays-placed}

- **Sintoma.** A lista Orders da página Cashier mostra um pedido como **Placed** muito depois de o barista já dever tê-lo
  iniciado. A lista recarrega a cada 3 segundos, então um atraso curto é normal.
- **Causa.** O status do pedido no Cashier só muda quando o andamento do Barista volta.
  `OrderPreparationStartedMessage` move o pedido para Preparing, e `OrderPreparedMessage` o move para Completed. Isso é
  uma ida e volta por dois workers, duas passagens pelo RabbitMQ e as duas APIs, e qualquer parte parada a interrompe.
- **Correção.** Abra a página Barista e encontre a comanda do pedido. O que você vê ali diz onde a viagem parou.

```mermaid
flowchart TB
  subgraph there ["O pedido vai para o Barista"]
    direction LR
    CA["Cashier API"] --> CW["cashier-worker<br/>relay"]
    CW --> Q1[("fila<br/>order_placed")]
    Q1 --> BA["Barista API"]
  end
  subgraph back ["O andamento volta"]
    direction LR
    BW["barista-worker<br/>relay"] --> Q2[("filas de<br/>andamento")]
    Q2 --> CA2["Cashier API"]
    CA2 --> P["cashier-worker<br/>projeção"]
    P --> R[("cashier:order<br/>no Redis")]
  end
  there --> back
```

| Na página Barista | Onde parou | O que conferir |
|---|---|---|
| Nenhuma comanda para o pedido | Antes do Barista | O `cashier-worker` e pelo menos uma cópia do Barista estão rodando, e o RabbitMQ está de pé. Mensagens esperando em `barista-service.cashier.order_placed_message` significam que nenhuma cópia do Barista as lê. Confira a fila de dead letters dela, e os eventos estacionados em `$ce-order` e `cashier-outbox-relay`. |
| Uma comanda nova | Em lugar nenhum | Ninguém a iniciou ainda. Clique em **Start** e depois em **Complete**. |
| Iniciada, ou já sumiu porque foi concluída | No caminho de volta | O `barista-worker`, a API do Cashier e o `cashier-worker` estão rodando. Confira as filas de dead letters de `cashier-service.barista.order_preparation_started_message` e `cashier-service.barista.order_prepared_message`. |

Num RabbitMQ novinho no Aspire, o `cashier-worker` pode iniciar antes de qualquer cópia do Barista ter criado suas
filas. O relay dele tenta de novo até que uma tenha criado, então os primeiros pedidos chegam ao Barista com um pouco de
atraso.

Uma mensagem de andamento que entrou na fila antes de as mensagens do Barista ganharem o campo `Remake` vai para dead
letter na hora. Isso indica dados antigos, e a correção é um [reset completo](/pt-BR/operations/reset). As mesmas
verificações valem para um pedido que continua como **Preparing**.

### Uma tela diz "changed elsewhere" {#a-screen-says-changed-elsewhere}

- **Sintoma.** Uma mensagem aparece numa das telas:

  | Tela | Mensagem |
  |---|---|
  | Admin | "{product} was changed elsewhere", "Reloading the menu." |
  | Cashier, o carrinho | "This order was changed elsewhere", "Start the order again." |
  | Cashier, a lista Orders e Take payment | "{customer}'s order was changed elsewhere", "Reloading the orders." |
  | Pickup | "{customer}'s order was changed elsewhere", "Reloading the board." |
  | Barista | "{customer}'s order was changed elsewhere", "Reloading the orders." |

- **Causa.** Cada alteração que uma tela envia leva a versão do item que ela viu por último. Se o item armazenado tem
  uma versão mais nova, a API recusa a alteração com
  [409 Conflict](https://developer.mozilla.org/docs/Web/HTTP/Reference/Status/409), tipo de problema
  `/problems/version-conflict`, e um detalhe como "Order '...' was changed by someone else." Isso é
  [concorrência otimista](https://en.wikipedia.org/wiki/Optimistic_concurrency_control). Ou outra tela alterou o item
  primeiro, ou a lista desta tela está atrás dos eventos armazenados.
- **Correção.** De vez em quando é normal. A tela recarrega, e você tenta de novo com os dados atualizados. As telas
  nunca reenviam sozinhas uma alteração recusada. Se acontece toda vez com o mesmo item, a lista está atrasada. Confira
  se o worker que a preenche está rodando e não registra erros de [projeção](/pt-BR/concepts/projections). A lista do
  Admin vem do `admin-worker`, as do Cashier e da Pickup vêm do `cashier-worker`, e a do Barista vem do
  `barista-worker`. Se uma lista continuar errada,
  [reconstrua esse modelo de leitura](/pt-BR/operations/reset#rebuild-one-read-model).

Se a página Barista não consegue recarregar depois de um conflito, ela mostra **Orders may be out of date** e "An order
was changed elsewhere.", com um botão **Retry**. [Versões e conflitos](/pt-BR/concepts/concurrency) explica as versões
e os dois tipos de 409.

## Dados {#data}

### O Redis roda sem seu arquivo append-only {#redis-runs-without-its-append-only-file}

- **Sintoma.** Mensagens de produto vão parar nas filas de dead letters do Cashier, como
  `cashier-service.admin.product_created_message.dead-letter`, e a API do Cashier registra erros que mencionam
  `WAITAOF`. O cardápio do Cashier ainda pode parecer certo.
- **Causa.** Antes de confirmar uma mensagem de produto, o Cashier espera o Redis gravar a alteração em disco. Ele
  pergunta isso com o comando do Redis [`WAITAOF`](https://redis.io/docs/latest/commands/waitaof/), que precisa do
  arquivo append-only do Redis, o log em que o Redis grava cada alteração. Um Redis iniciado sem `--appendonly yes`,
  como um simples `docker run redis` ou um Redis instalado na sua máquina, recusa o comando. A gravação em si já foi
  aplicada, então o cardápio pode mostrar o produto, mas o Cashier trata a mensagem como falha. Ele tenta quatro vezes
  e depois a manda para dead letter.
- **Correção.** Rode o Redis com `--appendonly yes --appendfsync everysec`, como fazem o
  [`infrastructure-compose.yaml`](https://github.com/fredimachado/NCafe/blob/main/infrastructure-compose.yaml) e o
  AppHost. Confira com `redis-cli CONFIG GET appendonly`, que deve responder `yes`. Depois devolva as mensagens que
  foram para dead letter, como mostra [Mensagens em dead letter](/pt-BR/operations/dead-letters#move-messages-back).

[Redis persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) explica o arquivo
append-only.

### Dados antigos ou faltando depois de um reset parcial {#old-or-missing-data-after-a-partial-reset}

- **Sintoma.** Depois que você apagou os dados de um armazenamento, as listas mostram pedidos antigos, pulam os novos ou
  ficam vazias. O Barista mostra comandas de pedidos que o Cashier não tem. O cardápio do Cashier está vazio.
- **Causa.** KurrentDB, RabbitMQ e Redis fazem referência uns aos outros. O Redis guarda a posição de cada projeção no
  KurrentDB, e o RabbitMQ guarda mensagens sobre pedidos e produtos que estão no KurrentDB. Apague um e mantenha os
  outros, e eles vão apontar para coisas que não existem mais:

  | Você apagou | O que dá errado |
  |---|---|
  | Só o KurrentDB | As projeções pulam os eventos novos até passarem das posições antigas. |
  | Só o RabbitMQ | Os pedidos já enviados, mas ainda não recebidos, se perdem. |
  | KurrentDB e Redis | O Barista ainda recebe mensagens na fila de pedidos que o Cashier não tem mais. |
  | Só o Redis | As listas projetadas se reconstroem sozinhas, mas o cardápio do Cashier fica vazio. |

- **Correção.** Resete os três armazenamentos juntos. Com Docker Compose, na raiz do repositório:

  ```sh
  docker compose -f infrastructure-compose.yaml down -v
  docker compose -f infrastructure-compose.yaml up -d
  ```

  No Aspire, pare o AppHost e remova juntos os três volumes `ncafe.apphost-<hash>-eventstore-data`,
  `-rabbitmq-data` e `-redis-data`. Se você só esvaziou o Redis de propósito, siga
  [Recuperar o cardápio do Cashier](/pt-BR/operations/reset#recover-cashier-s-menu) em vez disso.

[Apague e reconstrua os dados](/pt-BR/operations/reset) explica por que os três armazenamentos andam juntos, com todos
os comandos.

## Testes {#tests}

### Testes Pact disputam uma porta {#pact-tests-fight-over-a-port}

- **Sintoma.** Um teste de contrato do provedor falha. É um teste [Pact](/pt-BR/concepts/contract-testing) que verifica
  as mensagens que um serviço envia, e o nome dele começa com `PublishedMessages_Satisfy`. O erro diz que o servidor de
  mensagens do Pact não conseguiu escutar no seu endereço. No Windows, ele diz "Failed to listen on prefix ...
  conflicts with an existing registration". Ou ele falha com:

  ```text
  Timed out after 00:02:00 waiting for the Pact message verifier mutex.
  ```

- **Causa.** Durante um teste de provedor, o PactNet 5.0.1 inicia um pequeno servidor HTTP. Ele escolhe uma porta livre
  procurando a partir de 49152 e se liga a ela um instante depois. Quando os projetos de teste do Admin, do Barista e do
  Cashier rodam ao mesmo tempo, dois deles podiam escolher a mesma porta. O NCafe evita isso com um
  [mutex](https://learn.microsoft.com/dotnet/standard/threading/mutexes) nomeado, `Global\NCafe.PactMessageVerifier`,
  uma trava que só um processo segura por vez. `PactFiles.VerifyExclusively` a pega em volta de cada verificação de
  provedor, então os três se revezam. Ele espera até dois minutos por ela.
- **Correção.**
  - Para o erro de porta, garanta que todo teste de provedor faça a verificação dentro de
    `PactFiles.VerifyExclusively`. Um teste novo que chama o verificador do PactNet diretamente pula a trava.
  - Para o timeout, outro processo de teste segurou a trava por mais de dois minutos, por exemplo um teste pausado num
    debugger ou um test host que travou. Pare-o e rode os testes de novo. Se um processo morreu enquanto segurava a
    trava, o próximo assume a trava sozinho.

[Alterar um contrato de mensagem](/pt-BR/contributing/contracts#the-verifier-mutex) explica o mutex, e
[testes de contrato](/pt-BR/concepts/contract-testing) explica os testes.

<div class="deeper">

**Para ir mais fundo:** [O que acontece quando uma parte falha](/pt-BR/operations/failures) percorre cada falha e o que
se resolve sozinho. [Mensagens em dead letter](/pt-BR/operations/dead-letters) e
[Eventos estacionados](/pt-BR/operations/parked-events) mostram como olhar dentro das filas e dos relays.

</div>

## Saiba mais {#learn-more}

- MDN, [Cross-Origin Resource Sharing (CORS)](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS)
- Aspire, [Dashboard overview](https://aspire.dev/dashboard/overview/)
- RabbitMQ, [Management plugin](https://www.rabbitmq.com/docs/management)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
