# Apague e reconstrua os dados

::: tip Em resumo
O NCafe guarda seus dados em três armazenamentos que fazem referência uns aos outros: KurrentDB, RabbitMQ e Redis. Para
começar do zero, você reseta os três juntos. Esta página explica por quê, mostra o reset completo para Docker Compose e
para Aspire, e cobre três reparos menores: esvaziar o Redis, reconstruir uma lista e preencher de novo o cardápio do
Cashier.
:::

::: warning O NCafe não migra dados
O NCafe é uma demo, então ele nunca converte dados antigos para um formato novo. Quando uma mudança altera o formato de
um evento, de uma mensagem ou de um modelo de leitura, os dados armazenados antes da mudança podem não se encaixar. Por
exemplo, as mensagens de andamento do Barista ganharam um campo `Remake`, e o Cashier manda para dead letter uma
mensagem de andamento na fila que não tenha esse campo. Quando o formato dos dados mudar, faça um
[reset completo](#full-reset-with-docker-compose).
:::

## Qual reparo você precisa? {#which-repair-do-you-need}

```mermaid
flowchart LR
  Q{"O que você quer?"} -- "começar do zero, ou o formato dos dados mudou" --> F["Reset completo dos três armazenamentos"]
  Q -- "uma lista está errada ou vazia" --> R["Reconstruir esse modelo de leitura"]
  Q -- "faltam produtos no cardápio do Cashier" --> M["Recuperar o cardápio do Cashier"]
  Q -- "todas as listas estão erradas" --> E["Esvaziar o Redis, depois recuperar o cardápio"]
```

## Por que os três armazenamentos andam juntos {#why-the-three-stores-go-together}

Pense na papelada do café. Há o livro de pedidos, onde cada pedido fica anotado para sempre. Há um quadro branco copiado
do livro, com uma nota no canto que diz "copiado até a linha 41". Há um mensageiro com um marcador de página que diz
"entregue até a linha 41", e algumas comandas ainda a caminho do bar.

O NCafe tem as mesmas quatro coisas:

- **O KurrentDB guarda os eventos**, o livro de pedidos. Ele é a fonte da verdade. Ele se chamava EventStoreDB, por
  isso o código e as configurações dizem `EventStore`.
- **O Redis guarda os modelos de leitura**, o quadro branco. São as listas prontas que as telas mostram. Ao lado de cada
  modelo de leitura, a **projeção**, o código num worker que copia eventos para ele, grava um **checkpoint**. Essa é a
  posição no KurrentDB do último evento que ela copiou. [Projeções e modelos de leitura](/pt-BR/concepts/projections)
  explica isso.
- **O KurrentDB também guarda a posição de cada relay**, o marcador de página. O grupo de assinatura de cada relay do
  outbox lembra quais eventos ele já enviou ao RabbitMQ. [O outbox](/pt-BR/concepts/outbox) explica isso.
- **O RabbitMQ guarda as mensagens em trânsito**, as comandas a caminho. Cada uma trata de um pedido ou de um produto que
  vive no KurrentDB.

Mais uma peça é especial. A cópia do cardápio do Cashier, `cashier:product` no Redis, é montada a partir das mensagens
do Admin, não de eventos. Ela não tem checkpoint, então nada consegue reconstruí-la sozinho.

Essas posições só fazem sentido juntas. Resete um armazenamento e mantenha os outros, e eles vão apontar para coisas que
não existem mais:

| Você apaga | O que dá errado |
|---|---|
| Só o KurrentDB | Os checkpoints no Redis ainda dizem "até a posição 41". As projeções pulam os eventos novos até passarem dessa posição, e as listas mostram dados antigos. |
| Só o RabbitMQ | As mensagens que os relays tinham enviado, mas que ninguém tinha tratado, somem. Os relays não vão enviá-las de novo, porque suas posições já passaram delas. O Barista nunca vê esses pedidos. |
| KurrentDB e Redis, mas não o RabbitMQ | O Barista ainda recebe as mensagens na fila e cria comandas para pedidos que o Cashier não tem mais. |
| Só o Redis | As listas projetadas se reconstroem sozinhas. O cardápio do Cashier fica vazio, porque o relay do Admin já enviou todos os produtos e não vai enviá-los de novo. Veja [Esvaziar só o Redis](#empty-redis-alone). |

## Reset completo com Docker Compose {#full-reset-with-docker-compose}

O Compose guarda os dados de cada armazenamento num [volume](https://docs.docker.com/engine/storage/volumes/) nomeado,
uma pasta que o Docker gerencia e que sobrevive ao contêiner. `down -v` remove os contêineres junto com os volumes deste
projeto. Estes comandos rodam na pasta raiz do repositório e são os mesmos no Bash e no PowerShell:

```sh
docker compose -f infrastructure-compose.yaml down -v
docker compose -f infrastructure-compose.yaml up -d
```

Se as APIs, os workers e a web UI também rodam no Compose, informe os dois arquivos para que tudo pare e inicie junto:

```sh
docker compose -f infrastructure-compose.yaml -f services-compose.yaml down -v
docker compose -f infrastructure-compose.yaml -f services-compose.yaml up -d --build
```

Se você roda as APIs e os workers por conta própria com `dotnet run`, pare-os antes do reset e inicie-os de novo depois,
para que eles comecem com os armazenamentos vazios.

Se você iniciou o Compose com `-p` para escolher um nome de projeto, passe a mesma opção em todos os comandos daqui. O
Compose encontra os volumes do projeto por esse nome.

## Reset completo com Aspire {#full-reset-with-aspire}

O [Aspire](/pt-BR/run/aspire) também guarda os dados de cada armazenamento num volume. O AppHost, o projeto que diz ao
Aspire o que iniciar, pede um por armazenamento, então são três. Os nomes deles são parecidos com
`ncafe.apphost-<hash>-eventstore-data`, `ncafe.apphost-<hash>-rabbitmq-data` e
`ncafe.apphost-<hash>-redis-data`, onde `<hash>` é um código curto que o Aspire adiciona.

1. Pare o AppHost. Se você o iniciou com `aspire run`, aperte Ctrl+C no terminal dele. Se o iniciou com
   `aspire start`, rode `aspire stop`. Numa IDE, pare a execução.
2. Liste os volumes para pegar os nomes exatos:

   ```sh
   docker volume ls --filter name=ncafe.apphost
   ```

   Se a lista mostrar mais de um `<hash>`, cada conjunto vem de uma pasta diferente de onde você rodou o NCafe, como um
   segundo clone. Para ver qual conjunto esta pasta usa, rode `aspire describe eventstore --format Json` antes do passo
   1, enquanto o NCafe ainda está rodando, e olhe em `volumes`.
3. Remova os três num único comando, com os nomes da lista:

   ```sh
   docker volume rm ncafe.apphost-<hash>-eventstore-data ncafe.apphost-<hash>-rabbitmq-data ncafe.apphost-<hash>-redis-data
   ```
4. Inicie o AppHost de novo. O Aspire cria volumes novos e vazios.

[Persist data with volumes](https://aspire.dev/fundamentals/persist-data-volumes/) explica como o Aspire usa volumes.

## Esvaziar só o Redis {#empty-redis-alone}

O Redis guarda só cópias, então você pode esvaziá-lo sem perder um único pedido. O comando é `FLUSHALL`, que apaga todas
as chaves. Com Docker Compose:

```sh
docker compose -f infrastructure-compose.yaml exec redis redis-cli FLUSHALL
```

No Aspire, encontre o contêiner do Redis com `docker ps --filter name=redis` e rode
`docker exec <container> redis-cli FLUSHALL`. Se o Redis responder `NOAUTH Authentication required.`, adicione
`-a <password>` depois de `redis-cli`. A senha faz parte de `ConnectionStrings__redis`, que o painel lista junto com as
variáveis de ambiente de qualquer API.

Depois reinicie os três workers. Cada projeção não encontra checkpoint, lê seu stream a partir do primeiro evento e
preenche seu modelo de leitura de novo. Uma projeção que você não reinicia também percebe, mas só no próximo evento do
seu serviço.

O cardápio do Cashier continua vazio. Siga [Recuperar o cardápio do Cashier](#recover-cashier-s-menu) em seguida.

## Reconstruir um modelo de leitura {#rebuild-one-read-model}

Às vezes uma lista está errada e você quer montá-la de novo a partir dos eventos. Cada modelo de leitura projetado é uma
chave do Redis, e um worker o preenche:

| Chave do Redis | Mostrada em | Preenchida por |
|---|---|---|
| `admin:product` | A página Admin | `admin-worker` |
| `cashier:order` | A lista Orders do Cashier e o quadro Pickup | `cashier-worker` |
| `barista:baristaOrder` | A página Barista | `barista-worker` |

Apague a chave e depois reinicie o worker dela. Para `cashier:order`:

::: code-group
```sh [Docker Compose]
docker compose -f infrastructure-compose.yaml exec redis redis-cli DEL cashier:order
docker restart ncafe-cashier-worker
```
```sh [Aspire]
docker exec <redis container> redis-cli DEL cashier:order
aspire resource cashier-worker restart
```
:::

Se o worker roda no seu próprio terminal, pare-o e rode-o de novo. Em vez de reiniciar, você também pode provocar um
evento novo, como fazer um pedido. A projeção então vê que seu checkpoint sumiu, registra um erro dizendo que o lado de
leitura mudou e recomeça a partir do primeiro evento.

A lista fica vazia ou incompleta por um momento enquanto a projeção se atualiza. Isso funciona porque uma projeção só
copia do KurrentDB, e os eventos continuam todos lá.

`cashier:product` não está na tabela. Apagá-la esvazia o cardápio do Cashier, e só a recuperação abaixo a preenche de
novo.

## Recuperar o cardápio do Cashier {#recover-cashier-s-menu}

O cardápio do Cashier é montado a partir das mensagens de produto do Admin. O relay do Admin envia cada evento de
produto uma vez e depois avança sua posição. Então, se o cardápio se perder, nada envia os produtos de novo sozinho.

É difícil perder o cardápio por acidente. O Cashier espera o Redis gravar cada alteração do cardápio em disco antes de
confirmar a mensagem, então uma queda do Redis mantém toda alteração confirmada. Você o perde quando esvazia o Redis,
apaga a chave, remove o volume do Redis sem os outros, ou restaura o Redis de um backup antigo.

Para recuperá-lo, faça o relay do Admin enviar de novo todos os eventos de produto num novo grupo de assinatura:

1. Confira se os eventos do Admin ainda existem, ou seja, se o KurrentDB não foi resetado. Se foi, não há nada para
   reenviar, e você precisa de um [reset completo](#full-reset-with-docker-compose).
2. Garanta que a API do Cashier está rodando, para que as filas de produto dela existam. No Aspire, o `admin-worker` já
   espera por ela.
3. Dê ao `admin-worker` um nome de grupo que ele nunca usou, como `admin-outbox-relay-2`. Defina
   `EventStore:OutboxRelay:GroupName` em
   [src/Admin/NCafe.Admin.Worker/appsettings.json](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Worker/appsettings.json),
   ou defina a variável de ambiente `EventStore__OutboxRelay__GroupName`. As imagens do Compose copiam os arquivos
   publicados, então, depois de editar o `appsettings.json` ali, rode o script de build de novo e inicie com `--build`,
   como mostra [Rode com o Docker Compose](/pt-BR/run/docker).
4. Reinicie o `admin-worker`. O relay cria o novo grupo a partir do primeiro evento de `$ce-product` e envia de novo cada
   criação, edição e exclusão.

O Cashier guarda a revisão mais alta de cada produto, exclusões incluídas, então o cardápio termina exatamente como o
Admin o tem. Mensagens repetidas não mudam nada.

Não apague o grupo antigo. Os eventos estacionados dele ficam onde você pode lê-los, como explica
[Eventos estacionados](/pt-BR/operations/parked-events). Você pode manter o novo nome de grupo daqui em diante. Se você
voltar ao antigo mais tarde, o grupo antigo reenvia os eventos que ainda não confirmou, o que não faz mal.

<div class="deeper">

**Para ir mais fundo:** [Projeções e modelos de leitura](/pt-BR/concepts/projections) explica os checkpoints e por que
uma projeção sempre consegue se reconstruir. [Catálogo de produtos](/pt-BR/services/cashier/catalog) explica por que o
cardápio do Cashier não tem checkpoint. O código da projeção é o
[EventStoreProjectionService.cs](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreProjectionService.cs).

</div>

Um broker que guarda as mensagens depois de lidas deixaria o Cashier repetir o cardápio em vez disso.
[Filas e logs](/pt-BR/beyond/log-brokers) compara os dois tipos de broker.

## Saiba mais {#learn-more}

- Docker, [docker compose down](https://docs.docker.com/reference/cli/docker/compose/down/)
- Docker, [Volumes](https://docs.docker.com/engine/storage/volumes/)
- Redis, [FLUSHALL](https://redis.io/docs/latest/commands/flushall/) e [DEL](https://redis.io/docs/latest/commands/del/)
- Redis, [Persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/)
