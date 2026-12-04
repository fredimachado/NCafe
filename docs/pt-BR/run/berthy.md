# Publique com o Berthy

::: tip Em resumo
O [Berthy](https://berthy.pages.dev/) publica o NCafe no seu próprio servidor Linux e o deixa acessível pela internet.
Os bancos de dados rodam como apps do Docker Compose, os serviços como serviços do Docker Swarm, e um Cloudflare Tunnel
traz o tráfego público para dentro. Os manifestos ficam na pasta `.berthy/` do repositório. Esta página mostra o que
eles descrevem e depois como preparar um servidor, publicar, lançar uma nova versão e olhar por dentro.
:::

## O que é o Berthy {#what-berthy-is}

As outras páginas rodam o NCafe na sua própria máquina. Para outras pessoas usarem, ele precisa rodar num servidor que
fica sempre ligado, com um endereço público. Alguém precisa subir cada programa lá, na ordem certa, com as configurações
certas, e trocá-lo quando sai uma nova versão.

O [Berthy](https://github.com/fredimachado/berthy) faz esse trabalho. É um programa só, com duas metades. No servidor ele
roda como o **agente**, ao lado do Docker. Na sua máquina, ou num job de CI, ele é a **CLI**, que conversa com o agente
por uma rede privada. Você descreve o que deve rodar num **manifesto**, um arquivo YAML no repositório, e o Berthy deixa
o servidor igual a ele.

O Berthy não compila nada. Os workflows do GitHub Actions do NCafe já constroem uma imagem de cada serviço e a enviam
para o
[GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry),
e o Berthy publica essas imagens. Três palavras aparecem em todo comando:

- O **projeto** é o NCafe, `project: ncafe` no manifesto.
- Um **ambiente** é um lugar onde o projeto roda. O NCafe tem dois, `dev` e `prod`, e todo comando escolhe um com
  `-e dev` ou `-e prod`. Cada ambiente tem a sua própria rede Docker, `ncafe-dev` ou `ncafe-prod`, e os seus próprios
  segredos.
- Um **app** é uma coisa que o Berthy roda. Um **app de imagem** roda uma imagem como um
  [serviço do Docker Swarm](https://docs.docker.com/engine/swarm/how-swarm-mode-works/services/), que consegue trocar os
  contêineres um por um sem ficar fora do ar. Um **app Compose** roda um arquivo do Docker Compose, o que combina com os
  bancos de dados.

## Os arquivos em `.berthy/` {#the-files-in-berthy}

| Arquivo | O que ele guarda |
|---|---|
| [`berthy.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.yml) | O manifesto base: os onze apps, as configurações deles, as verificações de saúde e a ordem |
| [`berthy.dev.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.dev.yml) | O ambiente `dev`: os endereços públicos dele |
| [`berthy.prod.yml`](https://github.com/fredimachado/NCafe/blob/main/.berthy/berthy.prod.yml) | O ambiente `prod`: os endereços públicos dele e `protected: true` |
| [`compose/`](https://github.com/fredimachado/NCafe/tree/main/.berthy/compose) | Um arquivo Compose para cada banco de dados: `eventstore.yml`, `rabbitmq.yml` e `redis.yml` |

Um arquivo como o `berthy.dev.yml` é um **overlay**. O Berthy lê o `berthy.yml` e põe por cima dele o overlay do
ambiente escolhido. O Berthy procura o `berthy.yml` na pasta atual e depois em `.berthy/`, então rode os comandos dele a
partir da raiz do repositório.

Os onze apps são os mesmos programas do [Docker Compose](/pt-BR/run/docker):

| App | Tipo | O que ele roda | O nome dele na rede |
|---|---|---|---|
| `eventstore`, `rabbitmq`, `redis` | Compose | KurrentDB, RabbitMQ e Redis | `eventstore`, `rabbitmq`, `redis` |
| `admin`, `cashier`, `barista` | Imagem | As três APIs, no papel `api`. O Barista roda duas vezes. | `admin-api`, `cashier-api`, `barista-api` |
| `admin-worker`, `cashier-worker`, `barista-worker` | Imagem | Os três workers, no papel `worker` | Ninguém chama |
| `gateway` | Imagem | O gateway, no papel `web`. Público. | `gateway-web` |
| `web-ui` | Imagem | A interface web, no papel `web`. Pública. | `web-ui-web` |

Um **papel** (role) é um jeito de rodar a imagem de um app, com as suas próprias réplicas e verificação de saúde. Na
rede do ambiente, o Berthy chama cada papel de `<app>-<papel>`, então a API do Admin é `admin-api`. Um serviço Compose
recebe o nome que o arquivo Compose dele dá.

```mermaid
flowchart LR
  B["Navegador"] --> CF["Cloudflare"]
  CF -- "túnel" --> C["cloudflared<br/>no servidor"]
  C --> UI["web-ui"]
  C --> GW["gateway"]
  GW --> API["admin-api<br/>cashier-api<br/>barista-api ×2"]
  API --> S[("eventstore<br/>rabbitmq<br/>redis")]
  W["três workers"] --> S
```

Nada no servidor escuta numa porta pública. O Berthy roda o `cloudflared`, o conector de um
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), que abre
a conexão de dentro para fora até a Cloudflare e traz as requisições dos visitantes de volta para a interface web e o
gateway.

::: details Para ir mais fundo: no que o manifesto difere do Docker Compose
- **Configurações de produção.** Todo serviço .NET roda com `ASPNETCORE_ENVIRONMENT=Production`. Assim as APIs não
  mostram o Swagger, `/health` e `/alive` não são mapeados e o `appsettings.Development.json` não é lido.
- **Verificações de saúde.** A verificação de saúde de cada app de imagem chama `/healthz` com o `wget`, que as imagens
  têm. Todo serviço .NET e o nginx da interface web respondem a ele em qualquer ambiente. Uma nova versão só recebe
  tráfego depois que fica saudável. Os arquivos Compose também dão uma verificação de saúde a cada banco de dados.
- **Senhas.** O Redis pede uma senha, e o usuário do RabbitMQ é `ncafe`, com uma senha própria. O Berthy guarda as duas
  no agente, criptografadas. O manifesto dá o nome dos segredos e monta as strings de conexão com eles por meio do
  `env.template`: `amqp://ncafe:${RABBITMQ_PASSWORD}@rabbitmq:5672` e `redis:6379,password=${REDIS_PASSWORD}`. O
  KurrentDB roda sem TLS e sem usuários, como nas outras formas de rodar. Só a rede do ambiente e o loopback do servidor
  chegam até ele.
- **Dados que ficam.** Os três bancos de dados são `stateful: true`. O Berthy nunca recria os contêineres deles, a não
  ser que um comando cite o app e passe `--allow-recreate`.
- **Ordem.** O `depends_on` decide a ordem de uma publicação completa: os bancos de dados, depois as APIs, depois os
  workers, depois o gateway, depois a interface web. Os workers do Admin e do Barista vêm depois da API do Cashier, e o
  worker do Cashier depois da API do Barista, porque o relay de cada worker publica em filas que essas APIs criam.
- **Como as APIs são encontradas.** Aqui o gateway não tem configurações de descoberta de serviços. A descoberta de
  serviços então pergunta à rede pelos nomes que estão na configuração do gateway, como `http://admin-api:8080`, e os
  nomes dos papéis no Berthy batem com eles. [A página do gateway](/pt-BR/services/gateway#how-the-gateway-finds-the-services)
  explica por quê.
- **Duas cópias do Barista.** `replicas: 2` roda duas cópias da API do Barista. O Swarm divide as conexões entre elas, e
  o gateway abre uma conexão nova para cada requisição (`Upstream__PooledConnectionLifetime: "00:00:00"`), então cada
  requisição pode chegar a qualquer uma das cópias, como no Aspire.
- **Limites de memória.** Cada serviço .NET pode usar 512 MB e a interface web 128 MB, para que um serviço não deixe os
  outros sem memória.
- **As páginas web dos bancos de dados.** A interface do KurrentDB e a interface de gerenciamento do RabbitMQ escutam só
  no loopback do servidor, nas portas 2113 e 15672.
:::

## Os endereços públicos {#the-public-addresses}

| Ambiente | Interface web | Gateway |
|---|---|---|
| `dev` | `https://ncafe-dev.skynet.homes` | `https://ncafe-api-dev.skynet.homes` |
| `prod` | `https://ncafe.skynet.homes` | `https://ncafe-api.skynet.homes` |

A interface web e o gateway têm um hostname cada, porque um Cloudflare Tunnel manda cada hostname para um serviço. Cada
overlay define quatro coisas que precisam combinar:

- Os `hostnames` dos papéis `web` do `web-ui` e do `gateway`.
- O `Cors__AllowedOrigins__0` do gateway, o endereço da interface web, para que o navegador deixe a página chamar o
  gateway.
- O `AllowedHosts` do gateway, os nomes de host a que ele responde. Ele recusa qualquer outro com
  `400 Bad Request`.
- O `ADMIN_BASE_ADDRESS`, o `CASHIER_BASE_ADDRESS` e o `BARISTA_BASE_ADDRESS` da interface web, o endereço do gateway
  mais `/admin`, `/cashier` e `/barista`. O contêiner os escreve no `config.json` quando sobe.

Esses hostnames são do autor do NCafe. Para publicar a sua própria cópia, troque-os nos dois overlays por hostnames da
sua própria zona na Cloudflare, e troque o `account_id` em `ingress` no `berthy.yml` pela sua conta da Cloudflare.

## Antes de começar {#before-you-start}

Você precisa de:

- **Um servidor Linux** com systemd, em amd64 ou arm64, com um endereço privado que a sua máquina alcança, por exemplo
  pelo [WireGuard](https://www.wireguard.com/) ou pelo [Tailscale](https://tailscale.com/). Você entra com uma chave SSH,
  como `root` ou como um usuário com `sudo` que não pede senha. O Berthy instala o Docker lá se ele não existir.
- **A CLI do Berthy**, versão 1.0.0 ou mais nova, na sua máquina. Baixe das
  [releases do Berthy](https://github.com/fredimachado/berthy/releases) e confira com `berthy version`.
- **Uma conta na Cloudflare** que tenha a zona dos seus hostnames, e um
  [token de API](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/) que possa editar os
  túneis da conta e os registros DNS da zona.

Você não precisa de .NET, Node.js nem Docker na sua máquina. As imagens são públicas, então o servidor as baixa sem
senha.

## Passo 1: prepare o servidor {#step-1-set-up-the-server}

O `berthy setup` transforma um servidor vazio num servidor do Berthy. Ele não publica nada. Veja a prévia primeiro: o
`--dry-run` conecta por SSH e conta o que mudaria, sem mudar nada. Use o seu próprio login SSH e o seu endereço privado.

```sh
berthy setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710 --dry-run
berthy setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710
```

O setup instala o Docker se ele não existir, liga o modo Swarm, instala o agente como um serviço que escuta em
`10.0.0.5:7710` e cria a rede `ncafe-dev`. Ele guarda um token de administrador na sua máquina e uma cópia da chave de
criptografia do agente em `~/.berthy/keys`. Guarde uma segunda cópia dessa chave num gerenciador de senhas. Sem ela, os
segredos se perdem se o servidor se perder.

Prepare o `prod` do mesmo jeito com `-e prod`, no mesmo servidor ou em outro.

## Passo 2: defina os segredos {#step-2-set-the-secrets}

O manifesto cita três segredos. Num terminal, o setup já se oferece para defini-los, então este passo pode já estar
feito.

| Segredo | O que é | Quem escolhe |
|---|---|---|
| `REDIS_PASSWORD` | A senha do Redis | O Berthy gera. Ninguém precisa saber. |
| `RABBITMQ_PASSWORD` | A senha do usuário `ncafe` do RabbitMQ | Você, porque você entra na interface de gerenciamento do RabbitMQ com ela. Use só letras e dígitos: ela entra numa URL do jeito que está. |
| `CLOUDFLARE_API_TOKEN` | O token de API da Cloudflare de [Antes de começar](#before-you-start) | Você |

Defina os que faltam. Cada `set` pede o valor num prompt escondido, então ele nunca vai parar no histórico do seu shell:

```sh
berthy secret generate -e dev
berthy secret set RABBITMQ_PASSWORD -e dev
berthy secret set CLOUDFLARE_API_TOKEN -e dev
berthy secret list -e dev
```

O RabbitMQ cria o usuário só na primeira vez que sobe, enquanto o volume de dados dele está vazio. Definir um novo
`RABBITMQ_PASSWORD` depois muda as strings de conexão dos serviços, mas não a senha que o RabbitMQ confere. Mude as duas
juntas, ou [comece de novo](#start-over-with-empty-data).

## Passo 3: publique {#step-3-deploy}

Confira o manifesto, suba o túnel e depois publique tudo:

::: code-group
```sh [Bash]
berthy config validate -e dev
berthy ingress apply -e dev
berthy deploy -e dev \
  --version admin=0.1.1-alpha.132 --version admin-worker=0.1.1-alpha.132 \
  --version cashier=0.1.1-alpha.131 --version cashier-worker=0.1.1-alpha.131 \
  --version barista=0.1.1-alpha.131 --version barista-worker=0.1.1-alpha.131 \
  --version gateway=0.0.0-alpha.280 --version web-ui=0.0.0-alpha.280
```
```powershell [PowerShell]
berthy config validate -e dev
berthy ingress apply -e dev
berthy deploy -e dev `
  --version admin=0.1.1-alpha.132 --version admin-worker=0.1.1-alpha.132 `
  --version cashier=0.1.1-alpha.131 --version cashier-worker=0.1.1-alpha.131 `
  --version barista=0.1.1-alpha.131 --version barista-worker=0.1.1-alpha.131 `
  --version gateway=0.0.0-alpha.280 --version web-ui=0.0.0-alpha.280
```
:::

O `ingress apply` cria o túnel `ncafe-dev`, sobe o conector dele e acrescenta uma rota e um registro DNS para cada um dos
dois hostnames. O `deploy` sem app publica os onze, cada um depois dos apps de que ele depende, e espera cada um ficar
saudável.

As versões acima são exemplos. O workflow de cada serviço marca as imagens com uma versão que o
[MinVer](https://github.com/adamralph/minver) calcula a partir do histórico do Git, e a API e o worker de um serviço
dividem a mesma versão. O `berthy versions admin -e dev` lista as tags das imagens do Admin. A primeira publicação de um
app de imagem precisa da versão dele. Depois disso, um app que você deixa de fora mantém a versão que está rodando. Os
apps Compose não recebem versão: os arquivos Compose deles dão o nome das imagens.

O `prod` é protegido. Uma publicação lá cita cada imagem pelo digest, como `sha256:4f2a…`, que não pode mudar como uma
tag pode. Num terminal você ainda pode passar tags: a CLI resolve cada uma para o digest dela, mostra o plano e pergunta
antes de publicar.

## Passo 4: confira {#step-4-check-it}

```sh
berthy ps -e dev
berthy ingress status -e dev
```

O `ps` lista os apps com as réplicas, a saúde e as versões deles. Depois abra `https://ncafe-dev.skynet.homes` e siga o
[Experimente](/pt-BR/run/try-it).

## Lance uma nova versão {#ship-a-new-version}

Quando uma mudança chega à `main`, o workflow de cada serviço que ela toca publica imagens novas. Publique a nova versão
de um app pelo nome:

```sh
berthy deploy cashier -e dev --version 0.1.1-alpha.140
berthy deploy cashier-worker -e dev --version 0.1.1-alpha.140
```

O Berthy sobe a versão nova ao lado da antiga e passa o tráfego quando a nova fica saudável. Se ela nunca ficar
saudável, o Berthy põe a versão antiga de volta sozinho. O `berthy history cashier -e dev` lista as releases, e o
`berthy rollback cashier -e dev` volta para a anterior.

Uma mudança num arquivo Compose ou nas configurações de um banco de dados chega ao servidor com
`berthy deploy <app> -e dev`. Se ela fosse recriar o contêiner de um banco de dados, o Berthy recusa até você acrescentar
`--allow-recreate`. Os dados continuam no volume, mas o banco fica fora do ar enquanto o contêiner dele é trocado.

## Olhe por dentro {#look-inside}

```sh
berthy logs cashier -e dev --since 10m
berthy ui -e dev
```

O `logs` mostra o que os contêineres de um app escreveram. O `berthy ui` é um painel no terminal com os apps, os logs
deles e a CPU, a memória e o disco do servidor.

A interface do KurrentDB e a interface de gerenciamento do RabbitMQ ficam no loopback do servidor, então abra um túnel
SSH até elas:

```sh
ssh -L 2113:127.0.0.1:2113 -L 15672:127.0.0.1:15672 ops@10.0.0.5
```

Enquanto ele estiver aberto, a interface do KurrentDB fica em `http://localhost:2113`, e a do RabbitMQ em
`http://localhost:15672`, onde você entra como `ncafe` com o `RABBITMQ_PASSWORD`. Se dois ambientes dividem um servidor,
as portas deles colidem: defina `KURRENTDB_UI_PORT` e `RABBITMQ_UI_PORT` nos apps `eventstore` e `rabbitmq` de um dos
overlays.

O `berthy exec` roda um comando no contêiner de um app. Use-o onde as páginas de operação usam `docker compose exec`.
Por exemplo, para listar as filas do RabbitMQ:

```sh
berthy exec rabbitmq -e dev --service rabbitmq -- rabbitmqctl list_queues
```

## Comece de novo com dados vazios {#start-over-with-empty-data}

O `berthy destroy` remove tudo o que o Berthy criou num ambiente, e com `--volumes` os dados também. Ele mantém os
segredos. Os três bancos precisam ser resetados juntos, como [Apague e reconstrua os dados](/pt-BR/operations/reset)
explica, e este comando reseta todos. Leia o plano antes de rodar de verdade, porque os dados não voltam:

```sh
berthy destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --dry-run
berthy destroy -e dev --confirm ncafe/dev --volumes --allow-recreate
```

Depois repita o [Passo 3](#step-3-deploy), com as versões. O RabbitMQ cria o usuário de novo com a senha guardada.

<div class="deeper">

**Para ir mais fundo:** [Experimente](/pt-BR/run/try-it) guia você por um pedido. O
[guia do usuário](https://github.com/fredimachado/berthy/blob/main/docs/user-guide.md) do Berthy explica cada comando e
cada chave do manifesto, e o `berthy docs` mostra a referência do manifesto.

</div>

## Saiba mais {#learn-more}

- Berthy, [site](https://berthy.pages.dev/) e [guia do usuário](https://github.com/fredimachado/berthy/blob/main/docs/user-guide.md)
- Docker, [Swarm mode overview](https://docs.docker.com/engine/swarm/)
- Cloudflare, [Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/)
