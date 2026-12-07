# Publique com o Kedgr

::: tip Em resumo
O [Kedgr](https://kedgr.pages.dev/) publica o NCafe no seu próprio servidor Linux e o deixa acessível pela internet.
Os bancos de dados rodam como apps do Docker Compose, os serviços como serviços do Docker Swarm, e um Cloudflare Tunnel
traz o tráfego público para dentro. O painel do Aspire roda ao lado deles e mostra o que os serviços e o próprio Kedgr
reportam. Os manifestos ficam na pasta `.kedgr/` do repositório. Esta página mostra o que eles descrevem e depois como
preparar um servidor, publicar, lançar uma nova versão e olhar por dentro. Sem um domínio, o NCafe também roda lá, e
você o alcança por um túnel SSH. A última seção mostra o `Kedgr.Aspire.Hosting`, um pacote que escreve o manifesto a
partir do AppHost do Aspire.
:::

## O que é o Kedgr {#what-kedgr-is}

As outras páginas rodam o NCafe na sua própria máquina. Para outras pessoas usarem, ele precisa rodar num servidor que
fica sempre ligado, com um endereço público. Alguém precisa subir cada programa lá, na ordem certa, com as configurações
certas, e trocá-lo quando sai uma nova versão.

O [Kedgr](https://github.com/fredimachado/kedgr) faz esse trabalho. É um programa só, com duas metades. No servidor ele
roda como o **agente**, ao lado do Docker. Na sua máquina, ou num job de CI, ele é a **CLI**, que conversa com o agente
por uma rede privada. Você descreve o que deve rodar num **manifesto**, um arquivo YAML no repositório, e o Kedgr deixa
o servidor igual a ele.

O Kedgr também põe o que publica na internet. Dê um hostname a um app, um subdomínio de um domínio seu na Cloudflare,
como `ncafe-dev.example.com`, e o Kedgr cria um
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), roda o
conector dele no servidor e acrescenta a rota e o registro DNS do hostname quando o app fica saudável. O app passa a
responder por HTTPS nesse endereço, e o servidor não abre nenhuma porta para a internet.

O Kedgr não compila nada. Os workflows do GitHub Actions do NCafe já constroem uma imagem de cada serviço e a enviam
para o
[GitHub Container Registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-container-registry),
e o Kedgr publica essas imagens. Três palavras aparecem em todo comando:

- O **projeto** é o NCafe, `project: ncafe` no manifesto.
- Um **ambiente** é um lugar onde o projeto roda. Os manifestos descrevem três, `dev`, `prod` e `private`, e todo
  comando escolhe um, como `-e dev`. Cada ambiente tem a sua própria rede Docker, como `ncafe-dev`, e os seus próprios
  segredos. A cópia do autor roda no `dev`. O `prod` está lá para mostrar como fica um segundo ambiente, e o `private`
  roda o NCafe sem um domínio.
- Um **app** é uma coisa que o Kedgr roda. Um **app de imagem** roda uma imagem como um
  [serviço do Docker Swarm](https://docs.docker.com/engine/swarm/how-swarm-mode-works/services/), que consegue trocar os
  contêineres um por um sem ficar fora do ar. Um **app Compose** roda um arquivo do Docker Compose, o que combina com os
  bancos de dados.

## Os arquivos em `.kedgr/` {#the-files-in-kedgr}

| Arquivo | O que ele guarda |
|---|---|
| [`kedgr.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.yml) | O manifesto base: os treze apps, as configurações deles, as verificações de saúde e a ordem, e para onde o Kedgr manda a sua própria telemetria |
| [`kedgr.dev.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.dev.yml) | O ambiente `dev`: os endereços públicos dele |
| [`kedgr.prod.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.prod.yml) | Um ambiente `prod` de exemplo: os endereços públicos dele e `protected: true`. Nada é publicado nele. |
| [`kedgr.private.yml`](https://github.com/fredimachado/NCafe/blob/main/.kedgr/kedgr.private.yml) | O ambiente `private`, sem domínio: sem túnel, com o proxy e os endereços que um túnel SSH dá |
| [`compose/`](https://github.com/fredimachado/NCafe/tree/main/.kedgr/compose) | Um arquivo Compose para cada banco de dados, `eventstore.yml`, `rabbitmq.yml` e `redis.yml`, o `otel-collector.yml` para o coletor e o `proxy.yml` para o proxy |

Um arquivo como o `kedgr.dev.yml` é um **overlay**. O Kedgr lê o `kedgr.yml` e põe por cima dele o overlay do
ambiente escolhido. O Kedgr procura o `kedgr.yml` na pasta atual e depois em `.kedgr/`, então rode os comandos dele a
partir da raiz do repositório.

Onze dos treze apps são os mesmos programas do [Docker Compose](/pt-BR/run/docker). O painel e o coletor mostram o que
os outros fazem, e o `private` acrescenta um proxy:

| App | Tipo | O que ele roda | O nome dele na rede |
|---|---|---|---|
| `eventstore`, `rabbitmq`, `redis` | Compose | KurrentDB, RabbitMQ e Redis | `eventstore`, `rabbitmq`, `redis` |
| `admin`, `cashier`, `barista` | Imagem | As três APIs, no papel `api`. O Barista roda duas vezes. | `admin-api`, `cashier-api`, `barista-api` |
| `admin-worker`, `cashier-worker`, `barista-worker` | Imagem | Os três workers, no papel `worker` | Ninguém chama |
| `gateway` | Imagem | O gateway, no papel `web`. Público. | `gateway-web` |
| `web-ui` | Imagem | A interface web, no papel `web`. Pública. | `web-ui-web` |
| `aspire-dashboard` | Imagem | O [painel do Aspire](https://aspire.dev/dashboard/standalone/) sozinho, no papel `web`. Público. | `aspire-dashboard-web` |
| `otel-collector` | Compose | Um [OpenTelemetry Collector](https://opentelemetry.io/docs/collector/) que repassa a telemetria do próprio Kedgr para o painel | Ninguém na rede chama |
| `proxy` | Compose | Só no `private`: um nginx que põe a interface web, o gateway e o painel no loopback do servidor | Ninguém na rede chama |

Um **papel** (role) é um jeito de rodar a imagem de um app, com as suas próprias réplicas e verificação de saúde. Na
rede do ambiente, o Kedgr chama cada papel de `<app>-<role>`, então a API do Admin é `admin-api`. Um serviço Compose
recebe o nome que o arquivo Compose dele dá.

```mermaid
flowchart LR
  B["Navegador"] --> CF["Cloudflare"]
  CF -- "túnel" --> C["cloudflared<br/>no servidor"]
  C --> UI["web-ui"]
  C --> GW["gateway"]
  C --> D["aspire-dashboard"]
  GW --> API["admin-api<br/>cashier-api<br/>barista-api ×2"]
  API --> S[("eventstore<br/>rabbitmq<br/>redis")]
  W["três workers"] --> S
```

Nada no servidor escuta numa porta pública. O Kedgr roda o `cloudflared`, o conector de um
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/), que abre
a conexão de dentro para fora até a Cloudflare e traz as requisições dos visitantes de volta para a interface web, o
gateway e o painel.

A telemetria segue o seu próprio caminho até o painel. Cada serviço .NET manda a sua direto para lá. O agente do Kedgr
roda no servidor, fora da rede do ambiente, então manda a dele pelo coletor:

```mermaid
flowchart LR
  N["cada serviço .NET"] --> D["aspire-dashboard"]
  A["agente do Kedgr<br/>no servidor"] --> OC["otel-collector"] --> D
```

::: details Para ir mais fundo: no que o manifesto difere do Docker Compose
- **Configurações de produção.** Todo serviço .NET roda com `ASPNETCORE_ENVIRONMENT=Production`. Assim as APIs não
  mostram o Swagger, `/health` e `/alive` não são mapeados e o `appsettings.Development.json` não é lido.
- **Verificações de saúde.** A verificação de saúde de cada app de imagem chama `/healthz` com o `wget`, que as imagens
  têm. Todo serviço .NET e o nginx da interface web respondem a ele em qualquer ambiente. Uma nova versão só recebe
  tráfego depois que fica saudável. Os arquivos Compose também dão uma verificação de saúde a cada banco de dados. A
  imagem do painel não tem verificação de saúde, nem shell ou `wget` para rodar uma. Então o Kedgr considera uma cópia
  iniciada depois que ela roda por 10 segundos (`health.uptime`), e então chama o `/health` dela pela rede
  (`readiness`). A imagem do coletor também não tem verificação de saúde, e ele roda sem uma.
- **Senhas.** O Redis pede uma senha, e o usuário do RabbitMQ é `ncafe`, com uma senha própria. O Kedgr guarda as duas
  no agente, criptografadas. O manifesto dá o nome dos segredos e monta as strings de conexão com eles por meio do
  `env.template`: `amqp://ncafe:${RABBITMQ_PASSWORD}@rabbitmq:5672` e `redis:6379,password=${REDIS_PASSWORD}`. O
  KurrentDB roda sem TLS e sem usuários, como nas outras formas de rodar. Só a rede do ambiente e o loopback do servidor
  chegam até ele.
- **Dados que ficam.** Os três bancos de dados são `stateful: true`. O Kedgr nunca recria os contêineres deles, a não
  ser que um comando cite o app e passe `--allow-recreate`.
- **Telemetria.** Todo serviço .NET manda os seus logs, traces e métricas por OTLP para a porta 18889 do painel,
  `http://aspire-dashboard-web:18889`, com o nome que o AppHost dá a ele, como `cashier-api`. As duas cópias do Barista
  se apresentam como `barista-api-1` e `barista-api-2`, pelo número de slot que o Swarm dá a cada cópia. O painel só
  aceita telemetria com a chave `OTLP_API_KEY` no cabeçalho `x-otlp-api-key`, que os serviços mandam por meio do
  `OTEL_EXPORTER_OTLP_HEADERS`.
- **A telemetria do próprio Kedgr.** A seção `telemetry` do manifesto faz o agente do Kedgr mandar as suas métricas,
  as do servidor e as de cada contêiner, e um registro de log quando cada operação começa e termina. O agente roda no
  servidor, fora da rede do ambiente: ele não alcança o `aspire-dashboard-web` e não conhece a chave. Então ele manda
  para o `otel-collector` no loopback do servidor, porta 4318, e o coletor repassa tudo com a chave.
- **Ordem.** O `depends_on` decide a ordem de uma publicação completa: os bancos de dados e o painel, depois o coletor e
  as APIs, depois os workers, depois o gateway, depois a interface web. Os serviços não esperam o painel: sem ele, eles
  rodam e a telemetria deles se perde. Os workers do Admin e do Barista vêm depois da API do Cashier, e o
  worker do Cashier depois da API do Barista, porque o relay de cada worker publica em filas que essas APIs criam.
- **Como as APIs são encontradas.** Aqui o gateway não tem configurações de descoberta de serviços. A descoberta de
  serviços então pergunta à rede pelos nomes que estão na configuração do gateway, como `http://admin-api:8080`, e os
  nomes dos papéis no Kedgr batem com eles. [A página do gateway](/pt-BR/services/gateway#how-the-gateway-finds-the-services)
  explica por quê.
- **Duas cópias do Barista.** `replicas: 2` roda duas cópias da API do Barista. O Swarm divide as conexões entre elas, e
  o gateway abre uma conexão nova para cada requisição (`Upstream__PooledConnectionLifetime: "00:00:00"`), então cada
  requisição pode chegar a qualquer uma das cópias, como no Aspire.
- **Limites de memória.** Cada serviço .NET e o painel podem usar 512 MB e a interface web 128 MB, para que um serviço
  não deixe os outros sem memória. Num Raspberry Pi, o Docker não consegue aplicar os limites até que o cgroup de
  memória seja ligado. A partir do Kedgr 2.1.0, o `kedgr doctor` avisa disso com `memory_limit`, e o
  [guia do usuário do Kedgr](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md#step-1-prepare-a-server-and-set-it-up) mostra a correção.
- **As páginas web dos bancos de dados.** A interface do KurrentDB escuta na porta 2113 e a interface de
  gerenciamento do RabbitMQ na porta 15672, nos endereços que estão em `KURRENTDB_UI_ADDRESS` e `RABBITMQ_UI_ADDRESS`:
  o loopback do servidor no `kedgr.yml`, e o endereço dele na rede de casa, `192.168.0.186`, no overlay do `dev`. A
  porta do KurrentDB também serve o próprio banco, que não tem usuários, então quem chega nela pode ler e mudar
  qualquer evento. A página do RabbitMQ pede uma senha. Dê a elas só um endereço numa rede em que você confia, ou
  deixe-as no loopback e use um túnel SSH, como [Olhe por dentro](#look-inside) mostra.
:::

## Os endereços públicos {#the-public-addresses}

| Ambiente | Interface web | Gateway | Painel do Aspire |
|---|---|---|---|
| `dev` | `https://ncafe-dev.skynet.homes` | `https://ncafe-api-dev.skynet.homes` | `https://ncafe-dashboard-dev.skynet.homes` |
| `prod` | `https://ncafe.skynet.homes` | `https://ncafe-api.skynet.homes` | `https://ncafe-dashboard.skynet.homes` |

Só os endereços do `dev` respondem. Os do `prod` são os que o overlay dele publicaria. O `private` não tem nenhum:
[Publique sem domínio](#deploy-without-a-domain) o alcança por um túnel SSH.

Cada app público tem um hostname, porque um Cloudflare Tunnel manda cada hostname para um serviço. O painel não precisa
de mais nada. Para a interface web e o gateway, cada overlay define quatro coisas que precisam combinar:

- Os `hostnames` dos papéis `web` do `web-ui` e do `gateway`.
- O `Cors__AllowedOrigins__0` do gateway, o endereço da interface web, para que o navegador deixe a página chamar o
  gateway.
- O `AllowedHosts` do gateway, os nomes de host a que ele responde. Ele recusa qualquer outro com
  `400 Bad Request`.
- O `ADMIN_BASE_ADDRESS`, o `CASHIER_BASE_ADDRESS` e o `BARISTA_BASE_ADDRESS` da interface web, o endereço do gateway
  mais `/admin`, `/cashier` e `/barista`. O contêiner os escreve no `config.json` quando sobe.

O `skynet.homes` é o domínio do autor do NCafe, e estas páginas o mostram como exemplo. A sua cópia precisa de um
domínio seu: [Adapte os manifestos](#make-the-manifests-yours) mostra o que mudar.

## Antes de começar {#before-you-start}

Você precisa de:

- **Um servidor Linux** com systemd, em amd64 ou arm64, com um endereço privado que a sua máquina alcança, por exemplo
  pelo [WireGuard](https://www.wireguard.com/) ou pelo [Tailscale](https://tailscale.com/). Você entra com uma chave SSH,
  como `root` ou como um usuário com `sudo` que não pede senha. O guia do usuário do Kedgr mostra
  [como preparar os dois](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md#log-in-with-a-key-and-sudo-without-a-password). O Kedgr instala o Docker lá se ele
  não existir.
- **A CLI do Kedgr**, versão 2.0.0 ou mais nova, na sua máquina. Baixe das
  [releases do Kedgr](https://github.com/fredimachado/kedgr/releases) e confira com `kedgr version`. Algumas coisas
  nesta página precisam da 2.1.0, na sua máquina e no servidor. A página avisa onde elas aparecem.
- **Um domínio seu, na Cloudflare.** Os endereços públicos são hostnames de um domínio que é seu, e a Cloudflare
  precisa cuidar do DNS desse domínio, para que o túnel possa publicá-los. Se você não tem um domínio, compre um em
  qualquer registrador, ou na própria Cloudflare. Depois
  [adicione-o à sua conta da Cloudflare](https://developers.cloudflare.com/fundamentals/manage-domains/add-site/) e, no
  registrador, troque os nameservers dele pelos dois que a Cloudflare der. A Cloudflare chama um domínio na sua conta de
  **zona**.
- **Um [token de API](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/) da Cloudflare**
  que possa editar os túneis da sua conta e os registros DNS da sua zona.

Você não precisa de .NET, Node.js nem Docker na sua máquina. As imagens são públicas, então o servidor as baixa sem
senha. Sem um domínio, você não precisa dos dois últimos: [Publique sem domínio](#deploy-without-a-domain) mostra como.

## Adapte os manifestos {#make-the-manifests-yours}

Os manifestos em `.kedgr/` publicam a cópia do NCafe do autor. Três coisas neles são do domínio, da conta da
Cloudflare e do servidor do autor, e uma publicação com elas falha nos seus. Mude-as antes de publicar:

| O quê | Onde | Mude para |
|---|---|---|
| O domínio, `skynet.homes` | Os dois overlays, `kedgr.dev.yml` e `kedgr.prod.yml`: os `hostnames`, o `AllowedHosts` e o `Cors__AllowedOrigins__0` do gateway, e as três configurações `*_BASE_ADDRESS` da interface web | O seu domínio |
| A conta da Cloudflare | O `account_id` em `ingress`, no `kedgr.yml` | O ID da sua conta, que a [Cloudflare mostra como achar](https://developers.cloudflare.com/fundamentals/account/find-account-and-zone-ids/) |
| O endereço do servidor na rede de casa, `192.168.0.186` | O `KURRENTDB_UI_ADDRESS` e o `RABBITMQ_UI_ADDRESS`, no `kedgr.dev.yml` | O endereço do seu servidor numa rede em que você confia, ou apague as duas configurações para deixar as páginas no loopback do servidor |

Cada overlay cita o domínio dez vezes, então troque-o com um comando só. Da pasta raiz do repositório, com o seu domínio
no lugar de `example.com`:

::: code-group
```sh [Bash]
perl -pi -e 's/skynet\.homes/example.com/g' \
  .kedgr/kedgr.dev.yml .kedgr/kedgr.prod.yml
```
```powershell [PowerShell]
foreach ($file in '.kedgr/kedgr.dev.yml', '.kedgr/kedgr.prod.yml') {
  $text = (Get-Content $file) -replace 'skynet\.homes', 'example.com'
  Set-Content $file $text
}
```
:::

Os nomes antes do domínio, como `ncafe-dev` e `ncafe-api-dev`, podem ficar. A publicação cria os registros DNS deles na
sua zona.

## Passo 1: prepare o servidor {#step-1-set-up-the-server}

O `kedgr setup` transforma um servidor vazio num servidor do Kedgr. Ele não publica nada. Veja a prévia primeiro: o
`--dry-run` conecta por SSH e conta o que mudaria, sem mudar nada. Use o seu próprio login SSH e o seu endereço privado.

```sh
kedgr setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710 --dry-run
kedgr setup -e dev --host ops@10.0.0.5 --listen 10.0.0.5:7710
```

O setup instala o Docker se ele não existir, liga o modo Swarm, instala o agente como um serviço que escuta em
`10.0.0.5:7710` e cria a rede `ncafe-dev`. Ele guarda um token de administrador na sua máquina e uma cópia da chave de
criptografia do agente em `~/.kedgr/keys`. Guarde uma segunda cópia dessa chave num gerenciador de senhas. Sem ela, os
segredos se perdem se o servidor se perder. O repositório do Kedgr tem um script que
[copia a chave para um cofre do Bitwarden](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md#copy-the-key-to-a-bitwarden-vault).

O NCafe para por aqui. Para experimentar um segundo ambiente, prepare o `prod` do mesmo jeito com `-e prod`, no mesmo
servidor ou em outro.

## Passo 2: defina os segredos {#step-2-set-the-secrets}

O manifesto cita quatro segredos. Num terminal, o setup já se oferece para defini-los, então este passo pode já estar
feito.

| Segredo | O que é | Quem escolhe |
|---|---|---|
| `REDIS_PASSWORD` | A senha do Redis | O Kedgr gera. Ninguém precisa saber. |
| `OTLP_API_KEY` | A chave que os serviços e o coletor mandam com a telemetria deles, e que o painel confere | O Kedgr gera. Ninguém precisa saber. |
| `RABBITMQ_PASSWORD` | A senha do usuário `ncafe` do RabbitMQ | Você, porque você entra na interface de gerenciamento do RabbitMQ com ela. Use só letras e dígitos: ela entra numa URL do jeito que está. |
| `CLOUDFLARE_API_TOKEN` | O token de API da Cloudflare de [Antes de começar](#before-you-start) | Você |

Defina os que faltam. Cada `set` pede o valor num prompt escondido, então ele nunca vai parar no histórico do seu shell:

```sh
kedgr secret generate -e dev
kedgr secret set RABBITMQ_PASSWORD -e dev
kedgr secret set CLOUDFLARE_API_TOKEN -e dev
kedgr secret list -e dev
```

Onde os apps já rodam, o Kedgr não gera um segredo que falta, caso um app em execução guarde um valor antigo. Para um
segredo que o manifesto acabou de ganhar, nenhum guarda, então gere-o pelo nome com `--replace`:
`kedgr secret generate OTLP_API_KEY -e dev --replace`.

O RabbitMQ cria o usuário só na primeira vez que sobe, enquanto o volume de dados dele está vazio. Definir um novo
`RABBITMQ_PASSWORD` depois muda as strings de conexão dos serviços, mas não a senha que o RabbitMQ confere. Mude as duas
juntas, ou [comece de novo](#start-over-with-empty-data).

## Passo 3: publique {#step-3-deploy}

Confira o manifesto, suba o túnel e depois publique tudo:

::: code-group
```sh [Bash]
kedgr config validate -e dev
kedgr ingress apply -e dev
kedgr deploy -e dev --version aspire-dashboard=17.0.0 \
  --version admin=0.1.1-alpha.132 --version admin-worker=0.1.1-alpha.132 \
  --version cashier=0.1.1-alpha.131 --version cashier-worker=0.1.1-alpha.131 \
  --version barista=0.1.1-alpha.131 --version barista-worker=0.1.1-alpha.131 \
  --version gateway=0.0.0-alpha.280 --version web-ui=0.0.0-alpha.280
```
```powershell [PowerShell]
kedgr config validate -e dev
kedgr ingress apply -e dev
kedgr deploy -e dev --version aspire-dashboard=17.0.0 `
  --version admin=0.1.1-alpha.132 --version admin-worker=0.1.1-alpha.132 `
  --version cashier=0.1.1-alpha.131 --version cashier-worker=0.1.1-alpha.131 `
  --version barista=0.1.1-alpha.131 --version barista-worker=0.1.1-alpha.131 `
  --version gateway=0.0.0-alpha.280 --version web-ui=0.0.0-alpha.280
```
:::

O `ingress apply` cria o túnel `ncafe-dev` e sobe o conector dele. O `deploy` sem app publica os treze, cada um depois
dos apps de que ele depende, e espera cada um ficar saudável. Quando um app com hostname fica saudável, o deploy
acrescenta a rota e o registro DNS dele, então cada um dos três hostnames só entra no ar quando o app dele pode
responder.

A partir do Kedgr 2.1.0, um deploy que roda antes do `ingress apply` não falha mais. Ele publica os apps, não
publica nenhum hostname e avisa disso, e o próximo `ingress apply` os publica.

As versões acima são exemplos. O workflow de cada serviço marca as imagens com uma versão que o
[MinVer](https://github.com/adamralph/minver) calcula a partir do histórico do Git, e a API e o worker de um serviço
dividem a mesma versão. O `kedgr versions admin -e dev` lista as tags das imagens do Admin. A primeira publicação de um
app de imagem precisa da versão dele. Depois disso, um app que você deixa de fora mantém a versão que está rodando. A
versão do painel é a versão dos pacotes do Aspire no `Directory.Packages.props`. Os apps Compose não recebem versão: os
arquivos Compose deles dão o nome das imagens.

O `prod` é protegido. Uma publicação lá cita cada imagem pelo digest, como `sha256:4f2a…`, que não pode mudar como uma
tag pode. Num terminal você ainda pode passar tags: a CLI resolve cada uma para o digest dela, mostra o plano e pergunta
antes de publicar.

## Passo 4: confira {#step-4-check-it}

```sh
kedgr ps -e dev
kedgr ingress status -e dev
```

O `ps` lista os apps com as réplicas, a saúde e as versões deles. Depois abra o endereço da interface web, como
`https://ncafe-dev.skynet.homes`, e siga o [Experimente](/pt-BR/run/try-it). O painel tem o próprio endereço, como
`https://ncafe-dashboard-dev.skynet.homes`, e [O painel do Aspire](#the-aspire-dashboard) mostra como entrar.

## Publique sem domínio {#deploy-without-a-domain}

Sem um domínio seu, o NCafe ainda pode rodar no seu servidor, só para você. O ambiente `private` não põe nada na
internet e não precisa de conta na Cloudflare. O overlay dele, `kedgr.private.yml`, tira o túnel com `ingress: null`,
não dá hostname a nenhum app e acrescenta um app, o `proxy`. Um túnel SSH da sua máquina alcança então a interface
web, o gateway e o painel pelo proxy:

```mermaid
flowchart LR
  B["Navegador"] --> T["ssh -L<br/>na sua máquina"]
  T -- "SSH" --> P["proxy<br/>no loopback do servidor"]
  P --> UI["web-ui"]
  P --> GW["gateway"]
  P --> D["aspire-dashboard"]
```

O proxy existe porque o Kedgr não consegue publicar a porta de um app de imagem no servidor: a `port` de um papel só
fica aberta na rede do ambiente, e só o ingress gerenciado a leva adiante. Um app Compose pode publicar portas, então o
`proxy` roda um nginx na rede e publica três portas no loopback do servidor: 8080 para a interface web, 8081 para o
gateway e 18888 para o painel.

Siga os passos acima com `-e private` no lugar de `-e dev`, e com estas mudanças:

- **Adapte os manifestos:** pule. O overlay `private` não cita nenhum domínio, e a conta da Cloudflare sai junto com o
  túnel.
- **Passo 1:** num servidor que já roda outro ambiente, como o `dev`, deixe o `--listen` de fora. O setup acrescenta o
  `private` ao lado dele.
- **Passo 2:** o manifesto cita três segredos. Não há `CLOUDFLARE_API_TOKEN`.
- **Passo 3:** pule o `kedgr ingress apply`. O deploy publica catorze apps, o proxy depois dos três que ele serve.
- **Passo 4:** no lugar dos endereços públicos, abra o túnel SSH, com o seu próprio login SSH e o seu servidor:

::: code-group
```sh [Bash]
ssh -N -L 8080:127.0.0.1:8080 -L 8081:127.0.0.1:8081 \
  -L 18888:127.0.0.1:18888 -L 2114:127.0.0.1:2114 \
  -L 15673:127.0.0.1:15673 ops@10.0.0.5
```
```powershell [PowerShell]
ssh -N -L 8080:127.0.0.1:8080 -L 8081:127.0.0.1:8081 `
  -L 18888:127.0.0.1:18888 -L 2114:127.0.0.1:2114 `
  -L 15673:127.0.0.1:15673 ops@10.0.0.5
```
:::

Enquanto ele estiver aberto, o NCafe fica na sua máquina:

| Endereço | O que ele alcança |
|---|---|
| `http://localhost:8080` | A interface web. Siga o [Experimente](/pt-BR/run/try-it) a partir daqui. |
| `http://localhost:8081` | O gateway |
| `http://localhost:18888` | O painel do Aspire. O link de login no log dele funciona do jeito que está. |
| `http://localhost:2114` | A interface do KurrentDB |
| `http://localhost:15673` | A interface de gerenciamento do RabbitMQ |

O `-N` mantém o túnel aberto sem um shell no servidor, até você apertar Ctrl+C. A interface web e o gateway conhecem os
seus endereços como `http://localhost:8080` e `http://localhost:8081`, então mantenha essas portas e o nome
`localhost`: o gateway só responde à página em `http://localhost:8080`. Se um programa na sua máquina já usa uma das
portas, pare-o enquanto o túnel estiver aberto.

Toda porta que o `private` abre no servidor é diferente das do `dev`, então os dois ambientes podem dividir um
servidor: as páginas dos bancos de dados ficam nas portas 2114 e 15673, e o coletor na 4319. O resto desta página
funciona do mesmo jeito com `-e private`. Para parar os apps, acrescente o `proxy` aos apps Compose do segundo laço.
Para remover o ambiente, deixe de fora o `--tunnel` e o token da Cloudflare.

## Lance uma nova versão {#ship-a-new-version}

Quando uma mudança chega à `main`, o workflow de cada serviço que ela toca publica imagens novas. Publique a nova versão
de um app pelo nome:

```sh
kedgr deploy cashier -e dev --version 0.1.1-alpha.140
kedgr deploy cashier-worker -e dev --version 0.1.1-alpha.140
```

O Kedgr sobe a versão nova ao lado da antiga e passa o tráfego quando a nova fica saudável. Se ela nunca ficar
saudável, o Kedgr põe a versão antiga de volta sozinho. O `kedgr history cashier -e dev` lista as releases, e o
`kedgr rollback cashier -e dev` volta para a anterior.

Uma mudança num arquivo Compose ou nas configurações de um banco de dados chega ao servidor com
`kedgr deploy <app> -e dev`. Se ela fosse recriar o contêiner de um banco de dados, o Kedgr recusa até você acrescentar
`--allow-recreate`. Os dados continuam no volume, mas o banco fica fora do ar enquanto o contêiner dele é trocado.

[Deploy sem parar o sistema](/pt-BR/beyond/deploying) explica o que roda lado a lado durante um deploy e o que um
sistema de verdade faz para versões antigas e novas conviverem.

## Olhe por dentro {#look-inside}

O Kedgr mostra os logs dos apps e os números do servidor, na linha de comando ou na interface de terminal dele. O
painel do Aspire guarda os logs, os traces e as métricas dos serviços. O KurrentDB e o RabbitMQ têm páginas web
próprias, e o `kedgr exec` roda um comando no contêiner de qualquer app.

### Leia os logs {#read-the-logs}

O `kedgr logs` mostra as últimas 100 linhas que os contêineres de um app escreveram:

```sh
kedgr logs cashier -e dev
kedgr logs cashier -e dev --since 10m
kedgr logs cashier-worker -e dev --follow
kedgr logs barista -e dev --tail 500 --grep "fail|error"
```

Cada linha começa com a hora, em UTC, e a origem dela: o papel e o começo do ID do contêiner. O Barista roda duas
réplicas, então as linhas dele vêm de duas origens:

```text
2026-12-05T06:23:18Z api.68c89e083d92       Now listening on: http://[::]:8080
2026-12-05T06:23:18Z api.3032ce1e42f9       Now listening on: http://[::]:8080
```

| Opção | O que faz |
|---|---|
| `--since <when>` | Só as linhas a partir de um momento: há quanto tempo, como `10m` ou `2h`, ou uma hora, como `2026-12-05T06:00:00Z`. |
| `--tail <n>` | Começa pelas últimas `n` linhas em vez de 100, no máximo 1000. |
| `--follow`, `-f` | Continua mostrando as linhas novas até você apertar Ctrl+C. |
| `--grep <regex>` | Só as linhas que batem com uma expressão regular. |
| `--replica <id>` | Só uma réplica, pelo começo do ID do contêiner dela, como `68c89e`. |
| `--role <name>` | Só um papel de um app de imagem, ou um serviço de um app Compose. |

O Kedgr escreve `[redacted]` no lugar de qualquer coisa que pareça o valor de um segredo. Ele não guarda logs: cada
comando os lê do Docker. Para acompanhar um pedido por vários serviços, use os traces do painel do Aspire.

A partir do Kedgr 2.1.0, os logs dos bancos de dados são lidos do mesmo jeito, pelo nome do app, como em
`kedgr logs rabbitmq -e dev`.

### A interface de terminal {#the-terminal-ui}

O `kedgr ui` abre uma visão do ambiente em tela cheia, que se atualiza sozinha:

```sh
kedgr ui -e dev
```

Ela tem quatro abas. Aperte de `1` a `4`, ou Tab, para passar de uma para outra, `?` para ver todas as teclas, e `q`
para sair.

**Apps** lista os apps com o tipo, os papéis, as réplicas (rodando e desejadas), a saúde e a versão. As setas escolhem
um app, o Enter abre os detalhes dele, como os contêineres e as últimas publicações, e o `l` acompanha os logs dele.

![A interface de terminal do Kedgr na aba Apps: os catorze apps de ncafe/dev com o tipo, os papéis, as réplicas, a saúde e a versão](/images/kedgr-ui-apps.png)

**Logs** pede um app e depois acompanha os logs dele: as últimas 200 linhas, e depois cada linha nova que chega. O `f`
pausa e retoma, o `p` mostra as linhas de uma réplica por vez, e a `/` busca com uma expressão regular.

![A interface de terminal do Kedgr na aba Logs, acompanhando a API do Barista: cada linha tem a hora, a origem e a mensagem](/images/kedgr-ui-logs.png)

**Server** mostra a CPU, a memória, os discos, a carga e a rede do servidor, o espaço que o Docker usa, e todos os
contêineres, do mais ocupado para o menos. A partir do Kedgr 2.1.0 ela também mostra a temperatura da CPU, num
servidor que tem sensor, o número de núcleos e há quanto tempo o servidor está ligado.

![A interface de terminal do Kedgr na aba Server: medidores de CPU, memória e discos, e depois os contêineres em ordem de CPU](/images/kedgr-ui-server.png)

**Approvals** lista as mudanças que agentes de IA pediram e que esperam uma pessoa aprovar.

A maioria das teclas só mostra. Duas mudam coisas: o `R` reinicia o app escolhido, e o `b` o volta para uma release
anterior, que você escolhe numa lista.

### O painel do Aspire {#the-aspire-dashboard}

O painel do Aspire mostra os logs, os traces e as métricas dos serviços, como no Aspire. Ele roda sem o AppHost, então
não tem as páginas Resources e Console. O agente do Kedgr também aparece, como `kedgr-agent`: a CPU, a memória, o
disco e a rede do servidor e de cada contêiner, e um registro de log quando cada operação, como uma publicação, começa e
termina. Uma publicação fica então na mesma lista que os logs do serviço que ela mudou.

O painel pede um token de login, e mostra um link com ele toda vez que sobe. Leia o link no log dele:

```sh
kedgr logs aspire-dashboard -e dev --tail 1000 --grep login
```

O link começa com `http://localhost:18888`. Ponha o endereço do painel, como `https://ncafe-dashboard-dev.skynet.homes`,
no lugar e abra. O painel guarda tudo na memória, então ao reiniciar ou ganhar uma nova versão ele começa vazio, com
um token novo.

### As páginas do KurrentDB e do RabbitMQ {#the-kurrentdb-and-rabbitmq-pages}

No `dev`, as páginas web dos bancos de dados ficam abertas para qualquer máquina na rede de casa do servidor. No
servidor do autor, a interface do KurrentDB fica em `http://192.168.0.186:2113`, e a interface de gerenciamento do
RabbitMQ em `http://192.168.0.186:15672`, onde você entra como `ncafe` com o `RABBITMQ_PASSWORD`. O overlay do `dev`
as põe lá com `KURRENTDB_UI_ADDRESS` e `RABBITMQ_UI_ADDRESS`.

Isso as deixa abertas para todo mundo nessa rede, e a interface do KurrentDB não tem login. Se você preferir que não,
deixe as duas configurações fora do seu overlay. As páginas então ficam no loopback do servidor, como no `prod`, e um
túnel SSH a partir da sua máquina chega até elas:

```sh
ssh -L 2113:127.0.0.1:2113 -L 15672:127.0.0.1:15672 ops@10.0.0.5
```

Enquanto ele estiver aberto, a interface do KurrentDB fica em `http://localhost:2113`, e a do RabbitMQ em
`http://localhost:15672`. Se dois ambientes dividem um servidor, as portas deles colidem: defina `KURRENTDB_UI_PORT`
e `RABBITMQ_UI_PORT` nos apps `eventstore` e `rabbitmq` de um dos overlays, e `OTEL_COLLECTOR_PORT` no
`otel-collector`, com a mesma porta no `otlp_endpoint` de `telemetry`, como faz o `kedgr.private.yml`.

### Rode um comando num contêiner {#run-a-command-in-a-container}

O `kedgr exec` roda um comando no contêiner de um app. Use-o onde as páginas de operação usam `docker compose exec`.
Por exemplo, para listar as filas do RabbitMQ:

```sh
kedgr exec rabbitmq -e dev --service rabbitmq -- rabbitmqctl list_queues
```

O Kedgr esconde o valor de qualquer segredo no que o `kedgr exec` imprime, então ele não mostra uma senha que você
esqueceu. O Docker no servidor mostra, por SSH. Por exemplo, a do RabbitMQ:

```sh
ssh ops@10.0.0.5 sudo docker exec ncafe-dev-rabbitmq-rabbitmq-1 printenv RABBITMQ_DEFAULT_PASS
```

Esse é o segredo como está agora. O RabbitMQ confere essa senha, a não ser que você tenha mudado o segredo depois da
primeira vez que o RabbitMQ subiu, como o [Passo 2](#step-2-set-the-secrets) explica.

## Pare e suba de novo {#stop-and-start-again}

Para liberar o servidor por um tempo, pare todos os apps e mantenha os dados. O Kedgr não tem um comando único para
isso, então são dois laços: primeiro os serviços, depois os bancos de dados e o coletor que eles usam.

::: code-group
```sh [Bash]
for app in aspire-dashboard web-ui gateway admin admin-worker \
    cashier cashier-worker barista barista-worker; do
  kedgr scale "$app" -e dev --replicas 0
done
for app in otel-collector redis rabbitmq eventstore; do
  kedgr remove "$app" -e dev --allow-recreate
done
```
```powershell [PowerShell]
$apps = 'aspire-dashboard', 'web-ui', 'gateway', 'admin', 'admin-worker',
  'cashier', 'cashier-worker', 'barista', 'barista-worker'
$apps | ForEach-Object { kedgr scale $_ -e dev --replicas 0 }
$stores = 'otel-collector', 'redis', 'rabbitmq', 'eventstore'
$stores | ForEach-Object { kedgr remove $_ -e dev --allow-recreate }
```
:::

O `kedgr scale` com `--replicas 0` para um app de imagem, e o app mantém a versão que roda. Ele só funciona com apps de
imagem, então os quatro apps Compose saem do ar com o `kedgr remove`. Sem `--volumes`, o `remove` mantém os volumes
deles, então o KurrentDB, o RabbitMQ e o Redis mantêm os dados. Ele pede `--allow-recreate` só porque o Kedgr sabe que
esses três guardam dados. O conector do túnel continua rodando, e os três hostnames mostram uma página de erro da
Cloudflare até os apps voltarem.

Para subir de novo, publique tudo, sem versões:

```sh
kedgr deploy -e dev
```

Os apps Compose sobem nos volumes que mantiveram, e cada app de imagem volta na versão que rodava, com as réplicas que
o manifesto dá a ele. Para trazer de volta só um app de imagem, escale-o de novo até o número dele:

```sh
kedgr scale barista -e dev --replicas 2
```

## Comece de novo com dados vazios {#start-over-with-empty-data}

O `kedgr destroy` remove tudo o que o Kedgr criou num ambiente, e com `--volumes` os dados também. Ele mantém os
segredos. Os três bancos precisam ser resetados juntos, como [Apague e reconstrua os dados](/pt-BR/operations/reset)
explica, e este comando reseta todos. Leia o plano antes de rodar de verdade, porque os dados não voltam:

```sh
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --dry-run
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate
```

Depois repita o [Passo 3](#step-3-deploy), com as versões. O RabbitMQ cria o usuário de novo com a senha guardada.

## Remova o ambiente {#remove-the-environment}

Quando você não precisar mais de um ambiente, três passos o tiram do servidor e da Cloudflare.

::: warning Isto apaga os dados
O `--volumes` apaga os volumes dos apps: todos os eventos do KurrentDB, todas as mensagens do RabbitMQ e tudo o que
está no Redis. Para o NCafe isso não é problema, porque os dados dele só servem para experimentar. Num projeto em que
os dados importam, faça um backup antes. O Kedgr ajuda nisso: uma entrada em `backups` no manifesto envia um volume,
ou a saída de um comando como o dump de um banco, para um bucket compatível com S3. O
`kedgr backup run <name> -e dev` roda um backup, o `kedgr restore` o traz de volta, e o `kedgr docs` descreve as
chaves.
:::

Primeiro, remova tudo o que o Kedgr criou para o ambiente. Leia o plano antes de rodar de verdade:

```sh
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel --dry-run
kedgr destroy -e dev --confirm ncafe/dev --volumes --allow-recreate --tunnel
```

Isso remove os treze apps e os volumes deles, as rotas e os registros DNS dos três hostnames públicos, o conector do
túnel e, por causa do `--tunnel`, o próprio Cloudflare Tunnel. Ficam os segredos, o estado e o histórico do Kedgr, e a
rede compartilhada.

Depois apague os quatro segredos:

```sh
kedgr secret delete REDIS_PASSWORD -e dev
kedgr secret delete OTLP_API_KEY -e dev
kedgr secret delete RABBITMQ_PASSWORD -e dev
kedgr secret delete CLOUDFLARE_API_TOKEN -e dev
```

O token de API da Cloudflare continua valendo na Cloudflare. Se nada mais o usa, apague-o na página API Tokens da
Cloudflare.

Por último, tire o ambiente do servidor, junto com o estado dele:

```sh
kedgr setup --remove -e dev --host ops@10.0.0.5 --purge --dry-run
kedgr setup --remove -e dev --host ops@10.0.0.5 --purge
```

O Kedgr recusa isso para o último ambiente de um servidor, e não tem um comando que desinstale o agente dele. Se o
`dev` é o único ambiente ali, o agente e o registro do `dev` ficam no servidor.

## Gere o manifesto a partir do AppHost {#generate-the-manifest-from-the-apphost}

O NCafe é descrito duas vezes. O [AppHost](/pt-BR/run/aspire) diz em C# quais programas rodam na sua máquina, de quais
bancos de dados cada um precisa e em que ordem eles sobem. O `.kedgr/kedgr.yml` diz as mesmas coisas de novo, à mão,
para o servidor. Quando um serviço entra, os dois precisam mudar, e só quem revisa percebe se eles se afastam.

O [`Kedgr.Aspire.Hosting`](https://github.com/fredimachado/kedgr-aspire) é um pacote NuGet para o AppHost que elimina a
segunda descrição. Ele escreve o manifesto base a partir do modelo de aplicação do Aspire e deixa os próprios comandos
do Aspire publicarem com a CLI do Kedgr. O NCafe não usa o pacote: os manifestos dele são escritos à mão, e as imagens
vêm do workflow de cada serviço. Esta seção mostra o que o pacote faz e o que mudaria com ele.

### O que ele acrescenta {#what-it-adds}

O pacote precisa do Aspire 17, que o NCafe usa, e do Kedgr 2.0.0 ou mais novo. Ele ensina o Kedgr a três comandos da
[CLI do Aspire](https://aspire.dev/get-started/install-cli/):

| Comando | O que ele faz |
|---|---|
| `aspire publish -o .kedgr` | Escreve na pasta o `kedgr.yml` e um `compose/<app>.yml` para cada app Compose. Nunca chama o Kedgr. |
| `aspire deploy -o .kedgr` | Constrói e envia a imagem de cada app de imagem, depois roda `kedgr deploy` com o digest de cada imagem que enviou. |
| `aspire destroy` | Mostra o plano do `kedgr destroy`, pergunta, e então remove os apps do ambiente. Os volumes ficam, a menos que o AppHost chame `WithDestroyVolumes()`. |

Todo o resto continua com a CLI do Kedgr: o setup, os segredos, o ingress, os logs, o rollback, a interface de
terminal e a publicação de um app só.

### Como usar {#how-you-use-it}

Adicione o pacote ao projeto do AppHost:

```sh
dotnet add package Kedgr.Aspire.Hosting
```

Depois diga para qual registry as imagens vão, qual é o projeto do Kedgr e em qual ambiente publicar. Para o NCafe
seria assim:

```csharp
#pragma warning disable ASPIRECOMPUTE003 // experimental in Aspire 17
builder.AddContainerRegistry("registry", "ghcr.io", "fredimachado");
#pragma warning restore ASPIRECOMPUTE003

builder.AddKedgrProject("ncafe")
    .WithDeployment(builder.Configuration["Kedgr:Environment"] ?? "dev");
```

O resto do AppHost fica como está. Na pasta do AppHost, gere os arquivos e confira o resultado:

```sh
aspire publish -o .kedgr
kedgr config validate -e dev --manifest-dir .kedgr
```

Cada arquivo gerado começa com um comentário que diz isso, e o próximo `aspire publish` o sobrescreve, então você
nunca edita um deles. Você faz commit deles, como de qualquer outro manifesto. Os overlays, `kedgr.<ambiente>.yml`,
continuam sendo seus para escrever, e o pacote nunca mexe num arquivo sem aquele comentário. A publicação para se o
overlay do ambiente não existe.

### Como o AppHost vira um manifesto {#how-the-apphost-becomes-a-manifest}

| No AppHost | No manifesto gerado |
|---|---|
| `AddKedgrProject("ncafe")` | `project: ncafe` |
| Um recurso que o Aspire constrói, como um projeto .NET | Um app de imagem com um papel: `web` quando ele tem um endpoint HTTP, `worker` quando não tem |
| Um recurso que o Aspire baixa, como `AddRabbitMQ` ou `AddRedis` | Um app Compose com um arquivo Compose gerado, marcado `stateful: true` quando monta um volume |
| Um parâmetro secreto | Um segredo do Kedgr. Um que o Aspire gera vira um segredo que o `kedgr setup` gera. |
| Uma connection string montada com um segredo | Uma entrada em `env.template` com `${SECRET}` dentro |
| Uma referência ao endpoint de outro recurso | O endereço dele na rede do ambiente: `<app>-<role>` para um app de imagem, o nome do app para um app Compose |
| `WaitFor` | `depends_on` |
| `WithHttpHealthCheck` ou uma probe de readiness | O `readiness.path` do papel |

Algumas chaves nunca são geradas, porque mudam de um ambiente para outro: `protected`, `replicas`, `resources`,
`hostnames`, `ingress`, `backups`, alertas, jobs, migrações e hooks. Elas vão nos overlays.

O Kedgr se recusa a publicar um papel de imagem sem verificação de saúde. As imagens que o .NET constrói não têm
nenhuma, e o pacote não escreve nenhuma por conta própria. Você define uma no AppHost, por exemplo:

```csharp
builder.AddKedgrProject("ncafe")
    .WithDeployment(builder.Configuration["Kedgr:Environment"] ?? "dev")
    .ConfigureManifest(manifest =>
        manifest.Apps["gateway"].Roles["web"].Health = new() { Uptime = "20s" });
```

### Com e sem o pacote {#with-and-without-the-package}

| | À mão, como o NCafe faz | Com o `Kedgr.Aspire.Hosting` |
|---|---|---|
| Onde os apps são descritos | Duas vezes: no AppHost para a sua máquina, no `kedgr.yml` para o servidor | Uma vez, no AppHost. O `kedgr.yml` é gerado a partir dele. |
| Acrescentar um serviço ou um banco de dados | Mudar os dois, e mantê-los iguais na revisão | Mudar o AppHost e gerar de novo |
| Um manifesto desatualizado | Nada percebe | Um passo opcional de CI, `aspire do publish-and-diff`, falha quando os arquivos no repositório não batem mais com o AppHost |
| Os arquivos Compose dos bancos de dados | Escritos à mão, em `.kedgr/compose/` | Gerados a partir dos recursos do Aspire |
| Hostnames, réplicas, limites de memória, ingress | No `kedgr.yml` e nos overlays | Só nos overlays, à mão como antes |
| Verificações de saúde | Um bloco `health` em cada papel | Definidas no AppHost com `ConfigureManifest` |
| Quem constrói as imagens | O workflow do GitHub de cada serviço, com a versão do MinVer como tag | O `aspire deploy`, na máquina ou no job de CI que o roda |
| O que uma publicação nomeia | A tag de versão que você escolhe para cada app | O digest de cada imagem recém-enviada, para todos os apps de imagem de uma vez |
| Publicar um app só, ou um dry run | `kedgr deploy cashier -e dev --version …` | Não pelo `aspire deploy`. Use a CLI do Kedgr. |

O pacote serve melhor quando o AppHost já é o lugar onde o sistema é descrito, e quando um único pipeline pode
construir e publicar tudo junto. Escrever o manifesto à mão mantém cada chave à vista e deixa cada serviço ser lançado
sozinho, ao custo de dizer as coisas duas vezes.

### O que mudaria no NCafe {#what-would-change-in-ncafe}

Levar o NCafe para o pacote seria mais do que uma nova referência de pacote:

- **Nomes dos apps.** Cada projeto vira um app de imagem com o mesmo nome. O papel dele é `web`, porque todo programa
  do NCafe, os workers inclusive, tem um endpoint HTTP. O app `admin` de hoje, com o papel `api`, seria o app
  `admin-api` com o papel `web`, conhecido na rede como `admin-api-web`. Hoje o gateway encontra as APIs pelos nomes
  `admin-api`, `cashier-api` e `barista-api`, pelo
  [DNS](/pt-BR/services/gateway#how-the-gateway-finds-the-services). Ele passaria a receber os novos endereços das
  referências no AppHost, como acontece no Aspire. `PublishAsKedgrApp(role: …)` dá outro nome a um papel.
- **Verificações de saúde.** O `WithHttpHealthCheck("/alive")` do AppHost viraria `readiness.path: /alive`. Os serviços
  só respondem `/alive` em `Development`, e o manifesto os roda em `Production`, onde as verificações chamam `/healthz`.
  Um dos dois teria que mudar.
- **Duas cópias do Barista.** O `WithReplicas(2)` não é levado para o manifesto, porque `replicas` nunca é gerada. Ela
  iria para os overlays.
- **O painel, o coletor e o proxy.** Nenhum deles está no AppHost, porque o Aspire traz o próprio painel. Eles seriam
  acrescentados ao AppHost como contêineres, ou ficariam em arquivos escritos à mão.
- **Imagens e versões.** O `aspire deploy` constrói e envia as imagens ele mesmo e as publica pelo digest. As imagens e
  as tags de versão que os workflows dos serviços publicam deixariam de ser o que o servidor roda.

<div class="deeper">

**Para ir mais fundo:** [Experimente](/pt-BR/run/try-it) guia você por um pedido. O
[guia do usuário](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md) do Kedgr explica cada comando e
cada chave do manifesto, e o `kedgr docs` mostra a referência do manifesto.

</div>

## Saiba mais {#learn-more}

- Kedgr, [site](https://kedgr.pages.dev/) e [guia do usuário](https://github.com/fredimachado/kedgr/blob/main/docs/user-guide.md)
- Kedgr, [Kedgr.Aspire.Hosting](https://github.com/fredimachado/kedgr-aspire), o pacote no [NuGet](https://www.nuget.org/packages/Kedgr.Aspire.Hosting)
- Docker, [Swarm mode overview](https://docs.docker.com/engine/swarm/)
- Cloudflare, [Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/)
