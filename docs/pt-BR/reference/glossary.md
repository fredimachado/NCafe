---
outline: 2
---

# Glossário

::: tip Em resumo
Todos os termos que este site usa, em ordem alfabética do termo em inglês, com uma definição simples, um link para uma
boa explicação de fora e a página deste site que se aprofunda no assunto. Use a busca do navegador (Ctrl+F ou Cmd+F) ou
a busca do site para ir direto a uma palavra.
:::

## A {#a}

### Pedido abandonado (Abandoned order) {#abandoned-order}
Um carrinho que o caixa cancelou antes de fazer o pedido. O Cashier armazena `OrderAbandoned`. O pedido nunca chega à
visão de pedidos, ao Barista nem à retirada. Veja [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund).

### Confirmação (Acknowledgement) {#acknowledgement}
A mensagem de um consumidor para o broker dizendo "terminei esta mensagem, pode apagar". Até o broker receber essa
confirmação, a mensagem fica na fila e é entregue de novo se o consumidor se desconectar. Costuma ser abreviada como
**ack**; o contrário é um **nack**. [RabbitMQ: consumer acknowledgements](https://www.rabbitmq.com/docs/confirms). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Agregado (Aggregate) {#aggregate}
O objeto no código que é dono de um stream de eventos e das regras para mudá-lo. Você pede que ele faça algo, ele
verifica as regras e registra novos eventos. Os agregados do NCafe são `Product` (Admin), `Order` (Cashier) e
`BaristaOrder` (Barista). [Martin Fowler: DDD Aggregate](https://martinfowler.com/bliki/DDD_Aggregate.html). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing).

### AMQP {#amqp}
Advanced Message Queuing Protocol, o protocolo de rede que os programas usam para falar com o RabbitMQ. É por isso que
as connection strings do RabbitMQ começam com `amqp://`. [RabbitMQ: AMQP concepts](https://www.rabbitmq.com/tutorials/amqp-concepts).
Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### API {#api}
Sigla de application programming interface (interface de programação de aplicações). É o conjunto de requisições que
um programa atende. No NCafe, são os endpoints HTTP que cada serviço oferece, como `POST /orders/place`.
[Wikipedia](https://en.wikipedia.org/wiki/API). Veja [APIs HTTP](/pt-BR/concepts/http-apis).

### Append-only file (AOF) {#append-only-file-aof}
O log do Redis com todas as escritas, salvo em disco. O NCafe roda o Redis com `appendonly yes` e `appendfsync everysec`,
então uma queda perde no máximo cerca de um segundo de escritas. [Redis persistence](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/).
Veja [Projeções e modelos de leitura](/pt-BR/concepts/projections).

### AppHost {#apphost}
O projeto do Aspire que descreve o app inteiro, em `src/Aspire/NCafe.AppHost`. O `Program.cs` dele lista cada programa
e cada store, como eles se conectam e em que ordem sobem. [aspire.dev](https://aspire.dev). Veja
[Rode com o Aspire](/pt-BR/run/aspire).

### Aspire {#aspire}
Um conjunto de ferramentas, antes chamado .NET Aspire, que sobe um app distribuído para desenvolvimento. Você roda o
[AppHost](#apphost) do NCafe, e o Aspire sobe cada peça na ordem certa e mostra um [painel](#dashboard).
[aspire.dev](https://aspire.dev). Veja [Rode com o Aspire](/pt-BR/run/aspire).

### Mensageria assíncrona (Asynchronous messaging) {#asynchronous-messaging}
Enviar uma mensagem sem esperar o destinatário tratá-la. O caixa não espera o barista; o Cashier não espera o Barista.
[Wikipedia](https://en.wikipedia.org/wiki/Asynchronous_communication). Veja
[Microsserviços](/pt-BR/concepts/microservices).

### Entrega pelo menos uma vez (At-least-once delivery) {#at-least-once-delivery}
A promessa de que uma mensagem é entregue uma ou mais vezes, nunca zero. Duplicatas podem acontecer, então quem recebe
precisa ser idempotente. Tanto os relays do outbox do NCafe quanto os consumidores do RabbitMQ funcionam assim.
[RabbitMQ: reliability](https://www.rabbitmq.com/docs/reliability). Veja
[Duplicatas e idempotência](/pt-BR/concepts/idempotency).

### Trilha de auditoria (Audit trail) {#audit-trail}
Um registro de quem mudou o quê e quando. Os eventos do NCafe já registram cada mudança e quando ela aconteceu, e nada
os edita. Sem login, eles não dizem quem fez a mudança. [Wikipedia](https://en.wikipedia.org/wiki/Audit_trail). Veja
[Segurança num sistema de verdade](/pt-BR/beyond/security#an-audit-trail-for-free).

## B {#b}

### Backoff {#backoff}
Esperar um pouco mais depois de cada tentativa que falhou antes de tentar de novo, muitas vezes dobrando a espera a cada
vez (backoff exponencial). O relay do outbox espera 1, 2, 4, 8 e 16 segundos, depois 30 segundos. As novas tentativas
entre serviços costumam somar [jitter](#jitter) à espera. [Wikipedia](https://en.wikipedia.org/wiki/Exponential_backoff).
Veja [O outbox](/pt-BR/concepts/outbox) e [Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### Backplane {#backplane}
Um canal compartilhado que permite que várias cópias de um servidor SignalR enviem atualizações ao vivo para os clientes
umas das outras. O NCafe usa o Redis como backplane para as duas cópias do Barista. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/redis-backplane).
Veja [Duas instâncias do Barista](/pt-BR/services/barista/replicas).

### Backpressure {#backpressure}
Um sinal que vai de um consumidor lento de volta ao produtor que o alimenta, dizendo "vá mais devagar". O RabbitMQ faz
isso com alarmes e controle de fluxo, que bloqueiam quem publica. No NCafe o sinal só chega aos relays do outbox, então
o caixa continua fazendo pedidos. [RabbitMQ: flow control](https://www.rabbitmq.com/docs/flow-control). Veja
[Carga e backpressure](/pt-BR/beyond/load).

### Binding {#binding}
Uma regra do RabbitMQ que liga uma fila a uma exchange para uma routing key. As mensagens publicadas na exchange com
essa key são copiadas para a fila. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-four-dotnet). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Bounded context {#bounded-context}
Contexto delimitado: a parte de um negócio pela qual um serviço responde, e dentro da qual cada palavra tem um único
significado exato. O "pedido" do Cashier e o "pedido" do Barista são coisas diferentes. [Martin Fowler](https://martinfowler.com/bliki/BoundedContext.html).
Veja [Microsserviços](/pt-BR/concepts/microservices).

### Bulkhead {#bulkhead}
Dar a cada dependência o seu próprio conjunto limitado de conexões ou chamadas simultâneas, como os compartimentos
estanques de um navio. Se uma dependência trava, ela esgota só o próprio conjunto, e as outras requisições continuam
funcionando. [Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/bulkhead). Veja
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

## C {#c}

### camelCase, PascalCase e snake_case {#camelcase-pascalcase-and-snake-case}
Três jeitos de juntar palavras em um nome. camelCase começa com letra minúscula (`orderId`), PascalCase com maiúscula
(`OrderId`), e snake_case usa letras minúsculas e sublinhados (`order_placed_message`). O JSON HTTP do NCafe é
camelCase, os corpos das mensagens são PascalCase e as routing keys são snake_case.
[Wikipedia: naming conventions](https://en.wikipedia.org/wiki/Naming_convention_(programming)). Veja
[Mensagens entre serviços](/pt-BR/reference/messages#naming-rules).

### Cancelado antes de ser feito (Canceled before placed) {#canceled-before-placed}
O registro do Barista de um cancelamento que chegou antes do pedido que ele cancela. O Barista armazena
`OrderCanceledBeforePlaced`, e o pedido que chega atrasado depois disso é ignorado. Veja [Barista](/pt-BR/services/barista/).

### Pedido cancelado (Canceled order) {#canceled-order}
Um pedido feito que o caixa cancelou. O Cashier armazena `OrderCanceled`, reembolsa o pagamento se houver um e avisa o
Barista. Um cancelamento é definitivo. Veja [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund).

### Falha em cascata (Cascading failure) {#cascading-failure}
Uma falha que se espalha de um serviço para os que o chamam. Uma dependência travada segura cada requisição que espera
por ela, quem chama fica sem conexões ou threads, e então quem chama esse serviço também passa a esperar.
[Google SRE book: addressing cascading failures](https://sre.google/sre-book/addressing-cascading-failures/). Veja
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### Stream de categoria (Category stream) {#category-stream}
Um stream do KurrentDB que liga todos os eventos de todos os streams de um mesmo tipo, com o nome `$ce-` mais o tipo.
`$ce-order` tem os eventos de todos os streams `order-{id}`. Uma [projeção de sistema](#system-projection) monta esse
stream. As projeções e os relays do outbox leem streams de categoria.
[KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing).

### Change data capture {#change-data-capture}
Captura de mudanças: ler cada mudança que um banco de dados faz a partir do log do próprio banco e transformar cada uma
em uma mensagem. Ferramentas como o Debezium fazem isso, o que as torna um relay do outbox pronto. O NCafe não precisa
disso, porque o relay dele assina os próprios eventos. A sigla é CDC.
[Wikipedia](https://en.wikipedia.org/wiki/Change_data_capture). Veja [Filas e logs](/pt-BR/beyond/log-brokers).

### Solicitação de cobrança (Charge request) {#charge-request}
O evento `OrderChargeRequested` que o Cashier armazena antes de pedir ao gateway de pagamento que cobre um cartão. Se a
resposta se perder, a solicitação armazenada permite que o Cashier peça de novo com a mesma chave. Veja
[Pagamento](/pt-BR/services/cashier/payment).

### Checkpoint {#checkpoint}
O marcador de página de uma projeção. É a posição do último evento que a projeção aplicou, para que, depois de
reiniciar, ela continue dali. O NCafe guarda o checkpoint no Redis ao lado dos modelos de leitura, em um campo
`$checkpoint`, e grava os dois juntos. Veja [Projeções e modelos de leitura](/pt-BR/concepts/projections).

### Coreografia (Choreography) {#choreography}
Um jeito de rodar uma saga sem ninguém no comando. Cada serviço escuta mensagens, faz a sua parte e anuncia o que
aconteceu. O pedido do NCafe funciona assim: não existe um coordenador de pedidos em lugar nenhum do código.
[Microsoft Learn: saga pattern](https://learn.microsoft.com/azure/architecture/patterns/saga). Veja
[Sagas](/pt-BR/concepts/sagas#choreography-and-orchestration).

### Circuit breaker {#circuit-breaker}
Disjuntor: uma proteção em volta das chamadas a uma dependência, que para de chamá-la por um tempo depois de falhas
demais. Enquanto o circuit breaker está aberto, as chamadas falham na hora. Depois de uma pausa, uma chamada de teste
decide se ele fecha de novo. [Martin Fowler](https://martinfowler.com/bliki/CircuitBreaker.html). Veja
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### Clean Architecture {#clean-architecture}
Um jeito de organizar o código em camadas para que as regras de negócio não dependam de nada técnico, e o código
técnico dependa das regras de negócio. [Microsoft Learn](https://learn.microsoft.com/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures#clean-architecture).
Veja [Clean Architecture](/pt-BR/concepts/clean-architecture).

### Cloudflare Access {#cloudflare-access}
Um serviço da Cloudflare que pede um login antes que um visitante chegue a um hostname. Uma política lista quem pode
entrar, por exemplo por endereço de email, e a Cloudflare manda um código de uso único para essas pessoas. O Kedgr o
põe na frente do painel do NCafe e das páginas web dos bancos de dados.
[Cloudflare docs](https://developers.cloudflare.com/cloudflare-one/access-controls/policies/). Veja
[Publique com o Kedgr](/pt-BR/run/kedgr).

### Cloudflare Tunnel {#cloudflare-tunnel}
Uma conexão que um programa no seu servidor, o `cloudflared`, abre de dentro para fora até a Cloudflare. Os visitantes
chegam ao seu site pela Cloudflare e pelo túnel, então o servidor não abre nenhuma porta pública. O Kedgr roda o do
NCafe. [Cloudflare docs](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/). Veja
[Publique com o Kedgr](/pt-BR/run/kedgr).

### Comando (Command) {#command}
Uma requisição para mudar algo, como `PlaceOrder` ou `StartOrder`. Um **command handler** carrega o agregado, pede que
ele aja e salva os novos eventos. [Martin Fowler: CQRS](https://martinfowler.com/bliki/CQRS.html). Veja
[CQRS](/pt-BR/concepts/cqrs).

### Compensação (Compensation) {#compensation}
Desfazer o efeito de um passo anterior com um passo novo, em vez de fazer rollback. Um reembolso compensa uma cobrança.
Uma [saga](#saga) compensa assim, porque os passos anteriores dela já foram confirmados.
[Microsoft Learn: compensating transaction](https://learn.microsoft.com/azure/architecture/patterns/compensating-transaction).
Veja [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) e [Sagas](/pt-BR/concepts/sagas).

### Consumidores concorrentes (Competing consumers) {#competing-consumers}
Várias cópias de um serviço lendo da mesma fila, de modo que cada mensagem vai para exatamente uma delas. As duas cópias
do Barista no NCafe dividem suas filas assim. [Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/competing-consumers).
Veja [Duas instâncias do Barista](/pt-BR/services/barista/replicas).

### Connection string {#connection-string}
String de conexão: uma linha de texto que diz a um programa onde está um store e como fazer login, como
`amqp://myuser:mypassword@localhost:5672` para o RabbitMQ. O NCafe lê três: `EventStore`, `RabbitMq` e `Redis`.
[Wikipedia](https://en.wikipedia.org/wiki/Connection_string). Veja
[Configuração](/pt-BR/reference/configuration#connection-strings).

### Consumidor (Consumer) {#consumer}
O código que recebe mensagens de uma fila. No NCafe, o `RabbitMqConsumerService` roda dentro das APIs do Cashier e do
Barista. Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Container {#container}
Um programa empacotado com tudo de que precisa para rodar, isolado do resto da máquina. O NCafe roda KurrentDB,
RabbitMQ e Redis em containers [Docker](https://docs.docker.com/get-started/docker-overview/). Veja
[O que instalar](/pt-BR/run/prerequisites).

### Teste de contrato (Contract test) {#contract-test}
Um teste que verifica se dois serviços concordam sobre o formato de uma mensagem, sem rodar os dois. O NCafe usa
message pacts do [Pact](https://docs.pact.io/), guardados em `contracts/pacts`. O **teste do consumidor** registra o que
quem recebe espera; a **verificação do provedor** confere a saída real de quem envia contra esse registro. Veja
[Testes de contrato](/pt-BR/concepts/contract-testing).

### Correlation id {#correlation-id}
Id de correlação: um id que amarra mensagens relacionadas, como o nome escrito no copo de café. O NCafe define o
`CorrelationId` de cada mensagem como o id do pedido ou do produto. [Enterprise Integration Patterns](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CorrelationIdentifier.html).
Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### CORS {#cors}
Sigla de cross-origin resource sharing (compartilhamento de recursos entre origens). Essas regras do navegador impedem
que uma página de um endereço chame uma API em outro endereço, a não ser que a API permita. O gateway do NCafe lista o
endereço da web UI em `Cors:AllowedOrigins`.
[MDN](https://developer.mozilla.org/docs/Web/HTTP/Guides/CORS). Veja [Gateway](/pt-BR/services/gateway).

### CQRS {#cqrs}
Sigla de command query responsibility segregation (separação de responsabilidade entre comandos e consultas). Significa
usar um modelo para mudar os dados e outro modelo para lê-los. No NCafe, os comandos trabalham com agregados no
KurrentDB e as consultas leem dados já preparados no Redis.
[Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/cqrs). Veja [CQRS](/pt-BR/concepts/cqrs).

### Crypto-shredding {#crypto-shredding}
Criptografar os dados de cada pessoa com uma chave só dela, guardada num armazenamento separado. Para apagar a pessoa,
você apaga a chave, e toda cópia dos dados criptografados fica ilegível sem mexer no log de eventos. O NCafe não
criptografa o nome do cliente. [Wikipedia](https://en.wikipedia.org/wiki/Crypto-shredding). Veja
[Dados pessoais num log de eventos](/pt-BR/beyond/personal-data).

### CVE {#cve}
Common Vulnerabilities and Exposures: a lista pública das falhas de segurança conhecidas em software. Cada entrada tem
um número, como `CVE-2024-3094`, e diz quais versões ela afeta. [CVE Program](https://www.cve.org/). Veja
[Segurança num sistema de verdade](/pt-BR/beyond/security#scan-the-running-images-every-day).

## D {#d}

### Painel (Dashboard) {#dashboard}
O painel do Aspire (Aspire dashboard), uma página web que lista cada peça do NCafe em execução, com endereço, logs,
traces e métricas. O AppHost mostra o link quando sobe. O Kedgr roda o mesmo painel sozinho no servidor.
[Aspire: dashboard overview](https://aspire.dev/dashboard/overview/). Veja [Rode com o Aspire](/pt-BR/run/aspire) e
[Publique com o Kedgr](/pt-BR/run/kedgr).

### Fila de dead letters (Dead-letter queue) {#dead-letter-queue}
Uma fila que guarda mensagens que não puderam ser tratadas, para que uma pessoa as examine em vez de elas se perderem
ou serem tentadas para sempre. Cada fila do NCafe tem uma, chamada `{queue}.dead-letter`. [RabbitMQ](https://www.rabbitmq.com/docs/dlx).
Veja [Mensagens em dead letter](/pt-BR/operations/dead-letters).

### Injeção de dependência (Dependency injection) {#dependency-injection}
Entregar a um objeto, de fora, as coisas de que ele precisa, em vez de deixar que ele mesmo as crie. O ASP.NET Core faz
isso em todos os serviços do NCafe. [Microsoft Learn](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection).
Veja [Clean Architecture](/pt-BR/concepts/clean-architecture).

### Inversão de dependência (Dependency inversion) {#dependency-inversion}
Fazer o código de negócio depender de interfaces (como `IRepository`) e deixar o código técnico implementá-las, para que
o código de negócio nunca dependa diretamente do KurrentDB ou do Redis. [Wikipedia](https://en.wikipedia.org/wiki/Dependency_inversion_principle).
Veja [Clean Architecture](/pt-BR/concepts/clean-architecture).

### Monolito distribuído (Distributed monolith) {#distributed-monolith}
Um sistema dividido em serviços que ainda não conseguem mudar nem rodar separados, por exemplo porque são publicados
juntos, chamam uns aos outros em cadeia ou dividem tabelas. Ele tem os custos dos microsserviços sem a liberdade.
[Microsoft Learn: identify microservice boundaries](https://learn.microsoft.com/azure/architecture/microservices/model/microservice-boundaries).
Veja [Onde dividir os serviços](/pt-BR/beyond/boundaries).

### Docker Compose {#docker-compose}
Uma ferramenta que sobe vários containers a partir de um arquivo YAML. O NCafe tem `infrastructure-compose.yaml` e
`services-compose.yaml`. [Docker docs](https://docs.docker.com/compose/). Veja [Rode com o Docker Compose](/pt-BR/run/docker).

### Docker Swarm {#docker-swarm}
O modo do Docker para rodar **serviços**: um serviço mantém um número de cópias de um contêiner rodando e as troca uma
por uma quando a imagem muda. O Kedgr roda as APIs, os workers, o gateway e a web UI do NCafe como serviços do
Swarm. [Docker docs](https://docs.docker.com/engine/swarm/). Veja [Publique com o Kedgr](/pt-BR/run/kedgr).

### Problema da escrita dupla (Dual-write problem) {#dual-write-problem}
Gravar a mesma mudança em dois sistemas, como um banco de dados e um message broker, sem nada que garanta que as duas
gravações deem certo ou as duas falhem. Uma queda entre as duas deixa os sistemas discordando. O outbox evita isso.
[microservices.io: transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html). Veja
[O outbox](/pt-BR/concepts/outbox).

### Durável (Durable) {#durable}
Que sobrevive a um reinício. Uma exchange ou fila durável do RabbitMQ continua existindo depois que o broker reinicia, e
uma mensagem persistente em uma fila durável também continua lá. Todas as exchanges e filas do NCafe são duráveis.
[RabbitMQ: queues](https://www.rabbitmq.com/docs/queues#durability). Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

## E {#e}

### Endpoint {#endpoint}
Um endereço que um programa atende, como `POST /orders/place` na API do Cashier ou `/orderHub` na API do Barista.
[MDN: an overview of HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview). Veja [APIs HTTP](/pt-BR/concepts/http-apis).

### Variável de ambiente (Environment variable) {#environment-variable}
Um valor com nome que o sistema operacional entrega a um programa quando ele inicia. O .NET lê essas variáveis como
configurações, com `__` no lugar de `:`, então `ConnectionStrings__Redis` define `ConnectionStrings:Redis`.
[Wikipedia](https://en.wikipedia.org/wiki/Environment_variable). Veja [Configuração](/pt-BR/reference/configuration).

### Evento (Event) {#event}
Um fato sobre algo que já aconteceu, com nome no passado, como `OrderPlaced`. Depois de armazenado, um evento nunca
muda. [Martin Fowler: domain event](https://martinfowler.com/eaaDev/DomainEvent.html). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing).

### Event-carried state transfer {#event-carried-state-transfer}
Transferência de estado levada pelo evento: colocar na mensagem os dados de que quem recebe precisa, para que ele
guarde a própria cópia e nunca precise perguntar de volta. O cardápio do Cashier é montado assim a partir das mensagens
de produto do Admin. A cópia tem só consistência eventual.
[Martin Fowler: what do you mean by "event-driven"?](https://martinfowler.com/articles/201701-event-driven.html). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging#what-a-message-carries).

### Event sourcing {#event-sourcing}
Guardar a lista completa de eventos como o registro da verdade e reconstruir o estado atual reproduzindo esses eventos.
[Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing).

### Event store {#event-store}
Um banco de dados feito para guardar streams de eventos. O NCafe usa o [KurrentDB](#kurrentdb).

### Consistência eventual (Eventual consistency) {#eventual-consistency}
Um modelo de leitura ou uma cópia pode ficar um instante atrás da última escrita, mas, se as escritas param, todas as
cópias chegam ao mesmo estado. No NCafe, tudo o que está fora de um stream funciona assim, e as telas foram feitas para
lidar com o atraso. [Wikipedia](https://en.wikipedia.org/wiki/Eventual_consistency). Veja
[Consistência eventual](/pt-BR/concepts/consistency) e [Projeções e modelos de leitura](/pt-BR/concepts/projections).

### Exchange {#exchange}
O objeto do RabbitMQ em que um serviço publica. Ela roteia cada mensagem para as filas ligadas a ela. O NCafe tem uma
topic exchange por serviço que publica: `admin`, `cashier` e `barista`. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet).
Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Expandir e contrair (Expand and contract) {#expand-and-contract}
Mudar um formato compartilhado em três deploys enquanto as versões antiga e nova rodam juntas. Primeiro você acrescenta
a forma nova ao lado da antiga, depois passa todos os leitores para ela e, por fim, remove a forma antiga. Também se
chama parallel change. [Martin Fowler: parallel change](https://martinfowler.com/bliki/ParallelChange.html). Veja
[Deploy sem parar o sistema](/pt-BR/beyond/deploying#expand-and-contract).

## F {#f}

### Gateway de pagamento falso (Fake payment gateway) {#fake-payment-gateway}
O processador de cartão de mentira que vem embutido no Cashier. Ele aprova todos os cartões, exceto os tokens de teste
`tok_decline` (recusado) e `tok_refund_fail` (aprovado, mas o primeiro reembolso falha). Nenhum dinheiro se move. Veja
[Pagamento](/pt-BR/services/cashier/payment).

### Fallback {#fallback}
O que quem chama faz quando a chamada falha mesmo assim, como mostrar um valor guardado em cache. Um pagamento não tem
uma resposta alternativa honesta, então o fallback do NCafe é outro caminho: **Pay later** no diálogo de pagamento.
[Polly: fallback](https://www.pollydocs.org/strategies/fallback.html). Veja
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### Feature flag {#feature-flag}
Uma configuração que liga ou desliga um trecho de código enquanto o programa roda. Com ela, você publica código novo
desligado e o libera depois, ou o desliga sem um novo deploy. O NCafe não tem nenhuma.
[Martin Fowler: feature toggles](https://martinfowler.com/articles/feature-toggles.html). Veja
[Deploy sem parar o sistema](/pt-BR/beyond/deploying#feature-flags).

### fsync {#fsync}
Forçar os dados que um programa escreveu a chegarem de fato ao disco, para que sobrevivam a uma queda. As escritas no
catálogo do Cashier esperam o Redis fazer fsync (`WAITAOF`) antes de confirmar uma mensagem. [Wikipedia](https://en.wikipedia.org/wiki/Sync_(Unix)).
Veja [Catálogo de produtos](/pt-BR/services/cashier/catalog).

## G {#g}

### Gateway {#gateway}
Uma porta de entrada única para várias APIs. O gateway do NCafe usa o YARP para encaminhar `/admin/…`, `/cashier/…` e
`/barista/…` para o serviço certo. [Wikipedia: reverse proxy](https://en.wikipedia.org/wiki/Reverse_proxy). Veja
[Gateway](/pt-BR/services/gateway).

### GET log {#get-log}
Na página Barista, a lista das requisições `GET /orders` que essa tela enviou e a mais recente que falhou. Ela decide se
o alerta de carga aparece e se um conflito ainda precisa do seu recarregamento. Veja
[Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board).

### GetLatest {#getlatest}
Carregar um agregado na versão em que ele estiver agora, para uma escrita que nenhuma tela fez a partir de uma versão
conhecida, como uma mensagem de outro serviço. O salvamento ainda falha se outra escrita chegar antes. Veja
[Versões e conflitos](/pt-BR/concepts/concurrency).

## H {#h}

### Entregue (Handed over) {#handed-over}
O status do pedido depois que o cliente o retirou (`OrderHandedOver`). Só um pedido pronto pode ser entregue. Veja
[Retirada](/pt-BR/services/cashier/pickup).

### Hash {#hash}
Um valor do Redis que guarda vários campos com nome sob uma única chave, como uma pequena tabela. O NCafe guarda cada
modelo de leitura em um hash, como `cashier:order`, com um campo por id de pedido. [Redis: hashes](https://redis.io/docs/latest/develop/data-types/hashes/).
Veja [Projeções e modelos de leitura](/pt-BR/concepts/projections).

### Health check {#health-check}
Um endpoint que diz se um serviço está vivo. Todo serviço .NET do NCafe responde em `/healthz`, e também em `/health` e
`/alive` no ambiente Development. As verificações de saúde dos contêineres no Kedgr chamam `/healthz`. Um
[liveness check](#liveness-check) e um [readiness check](#readiness-check) fazem perguntas diferentes.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks). Veja
[Rode com o Aspire](/pt-BR/run/aspire) e [O que vigiar em produção](/pt-BR/beyond/monitoring#liveness-readiness-and-startup).

### Alta disponibilidade (High availability) {#high-availability}
Manter um sistema rodando enquanto um servidor falha, sem restauração nenhuma. Cada armazenamento roda em vários
servidores, em geral três, e só aceita uma escrita quando a maioria a tem. Não é backup: um bug que apaga dados apaga
em todas as cópias. O NCafe roda cada armazenamento num único servidor.
[Wikipedia](https://en.wikipedia.org/wiki/High_availability). Veja
[Backups e alta disponibilidade](/pt-BR/beyond/backup#high-availability).

### Hosted service {#hosted-service}
Código que o ASP.NET Core inicia junto com o app e roda em segundo plano, como uma projeção, um relay do outbox ou um
consumidor de mensagens. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services).
Veja [Workers](/pt-BR/services/workers).

### Código de status HTTP (HTTP status code) {#http-status-code}
O número de três dígitos em toda resposta HTTP. O NCafe usa 200 OK, 201 Created, 202 Accepted, 204 No Content, 400 Bad
Request, 404 Not Found, 409 Conflict e 500 Internal Server Error. [MDN](https://developer.mozilla.org/docs/Web/HTTP/Status).
Veja [APIs HTTP](/pt-BR/concepts/http-apis).

### Hub {#hub}
Uma classe do SignalR à qual os clientes se conectam para receber atualizações ao vivo. O hub do Barista é o `OrderHub`,
em `/orderHub` (pelo gateway, `/barista/orderHub`). [Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/hubs).
Veja [Atualizações ao vivo](/pt-BR/concepts/real-time).

## I {#i}

### Idempotência (Idempotency) {#idempotency}
Tratar a mesma requisição ou mensagem duas vezes tem o mesmo efeito que tratá-la uma vez. Todo handler de mensagens do
NCafe é idempotente. [Wikipedia](https://en.wikipedia.org/wiki/Idempotence). Veja
[Duplicatas e idempotência](/pt-BR/concepts/idempotency).

### Chave de idempotência (Idempotency key) {#idempotency-key}
Uma chave enviada com uma cobrança ou um reembolso para que um gateway que veja a mesma chave duas vezes faça o
trabalho uma vez só. O Cashier usa `{orderId}-{attempt}` para cobranças e `{orderId}-refund-{attempt}` para reembolsos,
com o id do pedido escrito como 32 dígitos hexadecimais. [Stripe: idempotent requests](https://docs.stripe.com/api/idempotent_requests).
Veja [Pagamento](/pt-BR/services/cashier/payment).

### Mensagem de integração (Integration message) {#integration-message}
Uma mensagem que um serviço envia a outro pelo RabbitMQ, como `OrderPlacedMessage`. Ela é montada a partir de um evento
armazenado por um relay do outbox.
[Microsoft Learn: integration events](https://learn.microsoft.com/dotnet/architecture/microservices/multi-container-microservice-net-applications/integration-event-based-microservice-communications).
Todas as mensagens estão listadas em [Mensagens entre serviços](/pt-BR/reference/messages).

### Regra de integração (Integration rule) {#integration-rule}
A regra do NCafe de que um serviço lê e grava apenas os próprios streams e chaves do Redis, e tudo o que passa entre
serviços é uma mensagem de integração no RabbitMQ. Veja [Microsserviços](/pt-BR/concepts/microservices).

## J {#j}

### Jitter {#jitter}
Um valor aleatório somado a cada espera entre novas tentativas. Sem ele, muitos clientes que falharam no mesmo instante
tentam de novo todos no mesmo instante, de novo e de novo.
[Amazon Builders' Library: timeouts, retries and backoff with jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/).
Veja [Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### JSON {#json}
Um formato de texto para dados, com nomes e valores entre chaves, como `{ "orderId": "...", "version": 3 }`. Os corpos
HTTP, as mensagens, os eventos e os modelos de leitura do NCafe são todos JSON. [Wikipedia](https://en.wikipedia.org/wiki/JSON).
Veja [APIs HTTP](/pt-BR/concepts/http-apis).

## K {#k}

### Kedgr {#kedgr}
Uma ferramenta que publica apps nos seus próprios servidores Linux: apps de imagem como serviços do Docker Swarm e
bancos de dados como apps do Docker Compose, descritos num manifesto no repositório. Os manifestos do NCafe ficam em
`.kedgr/`. Um pacote, o `Kedgr.Aspire.Hosting`, consegue escrever o manifesto a partir de um AppHost do Aspire.
[Kedgr](https://kedgr.com/). Veja [Publique com o Kedgr](/pt-BR/run/kedgr).

### KurrentDB {#kurrentdb}
O event store que o NCafe usa. Ele se chamava EventStoreDB, e é por isso que o código ainda diz `EventStore` em nomes de
tipos e em configurações. [kurrent.io](https://www.kurrent.io/). Veja [Event sourcing](/pt-BR/concepts/event-sourcing).

## L {#l}

### Launch profile {#launch-profile}
Perfil de inicialização: um jeito com nome de iniciar um projeto .NET, guardado no `Properties/launchSettings.json` do
projeto. Ele define o endereço e as variáveis de ambiente que o `dotnet run` usa, como `http://localhost:5020` para a
API do Cashier.
[Microsoft Learn: environments and launchSettings.json](https://learn.microsoft.com/aspnet/core/fundamentals/environments).
Veja [Rode cada parte por conta própria](/pt-BR/run/standalone).

### Menor privilégio (Least privilege) {#least-privilege}
Dar a cada usuário ou serviço só os direitos de que o trabalho dele precisa. Hoje todo serviço do NCafe entra no
RabbitMQ e no Redis com o mesmo usuário, e o KurrentDB não tem usuários. Com um usuário limitado por serviço, os
armazenamentos garantiriam a regra de integração. [Wikipedia](https://en.wikipedia.org/wiki/Principle_of_least_privilege).
Veja [Segurança num sistema de verdade](/pt-BR/beyond/security).

### Ledger {#ledger}
Na página Barista, o que essa tela descobriu por conta própria, como comandas anunciadas, inícios, conclusões,
cancelamentos e escritas recusadas. Ele fica ao lado da última lista buscada, para que um GET atrasado não o desfaça.
Veja [Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board).

### Lei de Little (Little's law) {#little-s-law}
Num sistema estável, o número médio de itens esperando é igual à taxa em que eles chegam vezes o tempo médio que cada
um espera. Invertida, ela dá a espera: o acúmulo dividido pela velocidade com que ele é atendido.
[Wikipedia](https://en.wikipedia.org/wiki/Little%27s_law). Veja [Carga e backpressure](/pt-BR/beyond/load).

### Liveness check {#liveness-check}
Check de liveness: um health check que responde se um programa ainda funciona. Se a resposta é não, a plataforma mata o
programa e sobe outro, então o check deve olhar só o próprio programa, nunca os armazenamentos. O `/alive` do NCafe é
um deles. [Kubernetes: liveness, readiness and startup probes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/).
Veja [O que vigiar em produção](/pt-BR/beyond/monitoring#liveness-readiness-and-startup).

### Descarte de carga (Load shedding) {#load-shedding}
Recusar parte do trabalho de propósito quando o sistema inteiro está sobrecarregado, para que o resto continue sendo
atendido. O serviço responde na hora com 503, muitas vezes com um cabeçalho `Retry-After`. Um bom descarte joga fora
primeiro o trabalho menos importante.
[Google SRE book: handling overload](https://sre.google/sre-book/handling-overload/). Veja
[Carga e backpressure](/pt-BR/beyond/load).

### Broker de log (Log broker) {#log-broker}
Um message broker que anexa cada mensagem a um log e a mantém depois de lida. Cada leitor guarda o próprio
[offset](#offset), então um leitor novo pode começar do início e fazer replay do histórico. O Apache Kafka e os
RabbitMQ Streams funcionam assim. O NCafe usa filas. [Apache Kafka: introduction](https://kafka.apache.org/intro). Veja
[Filas e logs](/pt-BR/beyond/log-brokers).

### Compactação de log (Log compaction) {#log-compaction}
Um jeito de manter um log pequeno guardando pelo menos a última mensagem de cada chave e descartando as mais antigas.
Um tópico compactado com o id do produto como chave guarda a versão mais recente de cada produto. Uma mensagem com
chave e valor vazio é um [tombstone](#tombstone) que apaga a chave.
[Confluent: log compaction](https://docs.confluent.io/kafka/design/log_compaction.html). Veja
[Filas e logs](/pt-BR/beyond/log-brokers#retention-and-compaction).

### Script Lua (Lua script) {#lua-script}
Um pequeno programa que o Redis roda como um passo só, sem nenhum outro comando no meio. O NCafe usa scripts Lua para
gravar um modelo de leitura junto com o checkpoint dele e para manter a maior revisão de um produto.
[Redis docs](https://redis.io/docs/latest/develop/interact/programmability/eval-intro/). Veja
[Projeções e modelos de leitura](/pt-BR/concepts/projections).

## M {#m}

### Mandatory routing {#mandatory-routing}
Roteamento obrigatório: uma flag em uma mensagem publicada que pede ao RabbitMQ que devolva a mensagem se nenhuma fila
estiver ligada para recebê-la, em vez de descartá-la. Os relays do outbox do NCafe publicam com essa flag, então uma
mensagem que não pode ser roteada conta como publicação que falhou e é tentada de novo.
[RabbitMQ: unroutable messages](https://www.rabbitmq.com/docs/publishers#unroutable). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### MediatR {#mediatr}
Uma biblioteca .NET que passa um objeto de comando ou de consulta para o único handler que o trata. Os endpoints do
NCafe chamam `mediator.Send(...)`. [GitHub](https://github.com/jbogard/MediatR). Veja [APIs HTTP](/pt-BR/concepts/http-apis).

### Message broker {#message-broker}
Broker de mensagens: um programa que recebe mensagens, guarda essas mensagens em filas e as entrega aos serviços que as
querem. O NCafe usa o RabbitMQ. [Wikipedia](https://en.wikipedia.org/wiki/Message_broker). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### MessageId {#messageid}
O id único de uma mensagem. O NCafe usa como MessageId o id do evento armazenado que deu origem à mensagem, então uma
mensagem publicada duas vezes mantém o mesmo id. Veja [O outbox](/pt-BR/concepts/outbox).

### Microsserviços (Microservices) {#microservices}
Construir um sistema como vários serviços pequenos, cada um dono dos próprios dados, que conversam por APIs ou
mensagens. [Wikipedia](https://en.wikipedia.org/wiki/Microservices). Veja [Microsserviços](/pt-BR/concepts/microservices).

### Minimal API {#minimal-api}
O jeito curto do ASP.NET Core de declarar endpoints HTTP no `Program.cs`, como `app.MapPost("/orders/place", ...)`.
[Microsoft Learn](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis). Veja [APIs HTTP](/pt-BR/concepts/http-apis).

### Monolito modular (Modular monolith) {#modular-monolith}
Um único programa, publicado como uma unidade só, com o código dividido em módulos pelas linhas do negócio. Cada módulo
é dono dos seus dados, e os outros só chegam a ele pela interface pública ou pelos eventos dele. Mais tarde, um módulo
pode virar um serviço. [Martin Fowler: MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html). Veja
[Onde dividir os serviços](/pt-BR/beyond/boundaries#start-with-a-modular-monolith).

### Monolito (Monolith) {#monolith}
Um sistema construído como um único programa com um único banco de dados. [Wikipedia](https://en.wikipedia.org/wiki/Monolithic_application).
Veja [Microsserviços](/pt-BR/concepts/microservices) e [Onde dividir os serviços](/pt-BR/beyond/boundaries).

## O {#o}

### Observabilidade (Observability) {#observability}
Conseguir saber o que um sistema em execução está fazendo a partir dos logs, das métricas e dos traces que ele reporta.
[OpenTelemetry: observability primer](https://opentelemetry.io/docs/concepts/observability-primer/). Veja
[Observabilidade](/pt-BR/concepts/observability).

### Offset {#offset}
A posição de um leitor num log, como um marcador de página. Ler não remove nada, então um leitor pode voltar o offset e
ler mensagens antigas de novo. Os checkpoints das projeções do NCafe fazem o mesmo papel no KurrentDB.
[RabbitMQ: streams](https://www.rabbitmq.com/docs/streams). Veja [Filas e logs](/pt-BR/beyond/log-brokers).

### OpenID Connect {#openid-connect}
Um protocolo padrão de login construído sobre o OAuth 2.0. Um provedor de identidade confere a senha da pessoa e
entrega ao app um token de acesso assinado, que diz quem ela é e quais papéis tem. O NCafe não tem login, e esse é o
jeito comum de acrescentar um. [OpenID Foundation: how OpenID Connect works](https://openid.net/developers/how-connect-works/).
Veja [Segurança num sistema de verdade](/pt-BR/beyond/security).

### OpenTelemetry {#opentelemetry}
Um padrão aberto e um conjunto de bibliotecas para logs, métricas e traces. Os serviços do NCafe reportam por ele, e o
painel do Aspire mostra o resultado. [opentelemetry.io](https://opentelemetry.io/docs/what-is-opentelemetry/). Veja
[Observabilidade](/pt-BR/concepts/observability).

### OpenTelemetry Collector {#opentelemetry-collector}
Um programa que recebe telemetria por OTLP e a repassa. Quando o Kedgr publica o NCafe, um deles leva a telemetria do
próprio Kedgr até o painel do Aspire, que o agente do Kedgr não alcança sozinho.
[OpenTelemetry: Collector](https://opentelemetry.io/docs/collector/). Veja [Publique com o Kedgr](/pt-BR/run/kedgr).

### Concorrência otimista (Optimistic concurrency) {#optimistic-concurrency}
Deixar qualquer um tentar gravar e rejeitar a escrita se os dados mudaram desde que quem grava os leu. O NCafe compara
versões e responde 409 Conflict. [Wikipedia](https://en.wikipedia.org/wiki/Optimistic_concurrency_control). Veja
[Versões e conflitos](/pt-BR/concepts/concurrency).

### Orquestração (Orchestration) {#orchestration}
Um jeito de rodar uma saga em que um componente, o orquestrador, conhece o fluxo inteiro. Ele manda um comando a cada
serviço, espera a resposta e decide o próximo passo. O NCafe não usa orquestração.
[microservices.io: saga](https://microservices.io/patterns/data/saga.html). Veja
[Sagas](/pt-BR/concepts/sagas#choreography-and-orchestration).

### Mensagem de progresso do pedido (Order progress message) {#order-progress-message}
A mensagem do Barista para o Cashier dizendo que um pedido avançou: `OrderPreparationStartedMessage` ou
`OrderPreparedMessage`. Cada uma leva o número do remake. Veja [Cashier](/pt-BR/services/cashier/).

### Status do pedido (Order status) {#order-status}
Em que ponto está um pedido do Cashier: Placed, Preparing, Completed, HandedOver ou Canceled. Um carrinho é New ou
Abandoned e nunca aparece na visão de pedidos. Veja [Cashier](/pt-BR/services/cashier/).

### Visão de pedidos (Order view) {#order-view}
O modelo de leitura do Cashier com os pedidos feitos, no hash do Redis `cashier:order`. A lista Orders e o quadro
Pickup leem dele. Veja [Cashier](/pt-BR/services/cashier/).

### OTLP {#otlp}
O protocolo do OpenTelemetry, o formato que os programas usam para enviar logs, traces e métricas para um coletor. Sob o
Aspire e o Kedgr, cada programa do NCafe envia OTLP para o painel no endereço que está em
`OTEL_EXPORTER_OTLP_ENDPOINT`.
[OpenTelemetry: OTLP](https://opentelemetry.io/docs/specs/otlp/). Veja [Observabilidade](/pt-BR/concepts/observability).

### Outbox {#outbox}
Um jeito de garantir que uma mensagem seja enviada se, e somente se, a mudança que ela descreve foi salva. O NCafe usa o
próprio event store como outbox. [microservices.io](https://microservices.io/patterns/data/transactional-outbox.html).
Veja [O outbox](/pt-BR/concepts/outbox).

### Relay do outbox (Outbox relay) {#outbox-relay}
O código em cada worker que lê os eventos armazenados do seu serviço e publica as mensagens de integração
correspondentes no RabbitMQ, tentando de novo até o RabbitMQ confirmar. Veja [O outbox](/pt-BR/concepts/outbox).

## P {#p}

### Pact {#pact}
Uma ferramenta de testes de contrato. Os testes de quem recebe escrevem o que ele espera em um arquivo de pact, e os
testes de quem envia conferem as mensagens reais contra esse arquivo. Os arquivos de pact do NCafe ficam em
`contracts/pacts`. [docs.pact.io](https://docs.pact.io/). Veja [Testes de contrato](/pt-BR/concepts/contract-testing).

### Evento estacionado (Parked event) {#parked-event}
Um evento que o relay do outbox desistiu de enviar depois das novas tentativas, movido para um stream separado de
"parked" para que uma pessoa o examine e o reenvie. [KurrentDB: parked messages](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html#parked-messages).
Veja [Eventos estacionados](/pt-BR/operations/parked-events).

### Status do pagamento (Payment status) {#payment-status}
Unpaid, Declined, Paid, RefundFailed ou Refunded. Ele fica ao lado do status do pedido. Veja
[Pagamento](/pt-BR/services/cashier/payment).

### Assinatura persistente (Persistent subscription) {#persistent-subscription}
Uma assinatura do KurrentDB cuja posição o servidor lembra, compartilhada por um **grupo** de leitores com nome. Cada
relay do outbox lê por uma delas: `cashier-outbox-relay`, `admin-outbox-relay` e `barista-outbox-relay`.
[KurrentDB: persistent subscriptions](https://docs.kurrent.io/server/v26.0/features/persistent-subscriptions.html). Veja
[O outbox](/pt-BR/concepts/outbox).

### Quadro de retirada (Pickup board) {#pickup-board}
A página `/pickup` da web UI. Ela lista cada pedido pronto pelo nome do cliente e deixa o caixa entregar cada um. Veja
[Retirada](/pt-BR/services/cashier/pickup).

### Polling {#polling}
Pedir dados novos a um servidor de tempos em tempos. A lista Orders do Cashier e o quadro Pickup fazem polling a cada 3
segundos. [Wikipedia](https://en.wikipedia.org/wiki/Polling_(computer_science)). Veja
[Atualizações ao vivo](/pt-BR/concepts/real-time).

### Prefetch {#prefetch}
Quantas mensagens ainda sem confirmação o RabbitMQ entrega de uma vez a um consumidor. O NCafe define esse valor como 1,
para que um consumidor ocupado não acumule mensagens. [RabbitMQ](https://www.rabbitmq.com/docs/consumer-prefetch). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Problem details {#problem-details}
Um formato JSON padrão para erros HTTP, definido na RFC 9457, com `type`, `title`, `status` e `detail`. O NCafe usa o
type `/problems/version-conflict` para conflitos de versão. [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457). Veja
[APIs HTTP](/pt-BR/concepts/http-apis).

### Process manager {#process-manager}
Gerenciador de processo: um componente que guarda o estado de cada processo em andamento, recebe cada mensagem sobre
ele e decide o próximo passo a partir desse estado. Um orquestrador costuma ser feito como um process manager. Alguns
frameworks, como o NServiceBus, chamam essa classe de saga.
[Enterprise Integration Patterns](https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html).
Veja [Sagas](/pt-BR/concepts/sagas#choreography-and-orchestration).

### Catálogo de produtos (Product catalog) {#product-catalog}
A cópia própria do Cashier dos produtos do Admin, mantida a partir das mensagens de produto no hash do Redis
`cashier:product`. Veja [Catálogo de produtos](/pt-BR/services/cashier/catalog).

### Revisão do produto (Product revision) {#product-revision}
A versão de um produto no stream do Admin, levada em toda mensagem de produto. O Cashier guarda a maior que já viu.
Veja [Catálogo de produtos](/pt-BR/services/cashier/catalog).

### Projeção (Projection) {#projection}
Código em segundo plano que lê eventos e mantém um modelo de leitura atualizado. Cada worker roda uma.
[Microsoft Learn: materialized view](https://learn.microsoft.com/azure/architecture/patterns/materialized-view). Veja
[Projeções e modelos de leitura](/pt-BR/concepts/projections).

### Atraso da projeção (Projection lag) {#projection-lag}
Quão atrás dos eventos está um modelo de leitura. No NCafe, é o número do último evento do stream de categoria menos o
checkpoint da projeção. Um atraso curto é normal. Um atraso que só cresce quer dizer que uma projeção travou. Veja
[O que vigiar em produção](/pt-BR/beyond/monitoring).

### Published language {#published-language}
Linguagem publicada: um formato compartilhado e documentado que os serviços usam para conversar entre si, um termo do
domain-driven design. As mensagens de integração do NCafe são uma. Cada serviço converte seus eventos privados nelas,
então pode mudar os próprios eventos à vontade.
[Domain Language: DDD reference](https://www.domainlanguage.com/ddd/reference/). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging#what-a-message-carries).

### Publisher confirms {#publisher-confirms}
O RabbitMQ dizendo a quem publica "recebi sua mensagem com segurança". O relay do NCafe só confirma um evento depois
dessa confirmação do RabbitMQ. [RabbitMQ](https://www.rabbitmq.com/docs/confirms). Veja [O outbox](/pt-BR/concepts/outbox).

## Q {#q}

### Consulta (Query) {#query}
Uma requisição de dados que não muda nada, como `GET /orders`. Um **query handler** lê um modelo de leitura no Redis.
[Martin Fowler: CQRS](https://martinfowler.com/bliki/CQRS.html). Veja [CQRS](/pt-BR/concepts/cqrs).

### Fila (Queue) {#queue}
Uma lista do RabbitMQ com mensagens esperando um consumidor. As filas do NCafe têm o nome
`{QueuePrefix}.{exchange}.{routingKey}`, por exemplo `barista-service.cashier.order_placed_message`.
[RabbitMQ: queues](https://www.rabbitmq.com/docs/queues). Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Quorum queue {#quorum-queue}
Um tipo de fila durável do RabbitMQ feito para a segurança dos dados, com um limite próprio de quantas vezes uma
mensagem pode ser entregue de novo. Todas as filas do NCafe são quorum queues. [RabbitMQ](https://www.rabbitmq.com/docs/quorum-queues).
Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

## R {#r}

### RabbitMQ {#rabbitmq}
O message broker que o NCafe usa. [rabbitmq.com](https://www.rabbitmq.com/). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Limitação de taxa (Rate limiting) {#rate-limiting}
Limitar quantas requisições um cliente pode fazer num período de tempo. O ASP.NET Core e o YARP têm limitadores de
taxa. O ASP.NET Core responde a uma requisição recusada com 503, a não ser que você o configure para 429 Too Many
Requests. O NCafe não tem limitação de taxa. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/performance/rate-limit).
Veja [Carga e backpressure](/pt-BR/beyond/load).

### React {#react}
Uma biblioteca JavaScript para montar interfaces de usuário a partir de componentes. A web UI do NCafe é escrita em
React. [react.dev](https://react.dev/). Veja [Web UI](/pt-BR/services/web-ui/).

### Modelo de leitura (Read model) {#read-model}
Dados preparados para leitura, no formato de que uma tela precisa, como a lista de comandas abertas do Barista. O NCafe
guarda os modelos de leitura em hashes do Redis. [Microsoft Learn: materialized view](https://learn.microsoft.com/azure/architecture/patterns/materialized-view).
Veja [Projeções e modelos de leitura](/pt-BR/concepts/projections).

### Read-your-writes {#read-your-writes}
Ler as próprias escritas: a garantia de que, depois que você grava, as suas próprias leituras nunca mostram o estado de
antes da sua escrita. Os modelos de leitura do NCafe não dão essa garantia, então cada tela guarda a resposta da própria
mudança até o modelo de leitura chegar àquela versão. [Jepsen](https://jepsen.io/consistency/models/read-your-writes).
Veja [Consistência eventual](/pt-BR/concepts/consistency#read-your-own-writes).

### Readiness check {#readiness-check}
Check de readiness: um health check que responde se um programa pode receber trabalho agora. Se a resposta é não, a
plataforma não manda tráfego para ele, mas também não o reinicia, então o check pode olhar os armazenamentos do
programa. O `/health` do NCafe se comporta como um.
[Kubernetes: liveness, readiness and startup probes](https://kubernetes.io/docs/concepts/configuration/liveness-readiness-startup-probes/).
Veja [O que vigiar em produção](/pt-BR/beyond/monitoring#liveness-readiness-and-startup).

### Pronto para retirada (Ready for pickup) {#ready-for-pickup}
Um pedido do Cashier que está Completed e Paid, esperando o cliente. Veja [Retirada](/pt-BR/services/cashier/pickup).

### Reconciliação (Reconciliation) {#reconciliation}
Comparar com regularidade os seus registros com os de um sistema de fora, como a lista de cobranças e reembolsos de um
provedor de pagamento, e corrigir cada diferença. Ela pega registros errados, que nenhum timeout vê. O NCafe não tem
reconciliação. [Stripe: payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation). Veja
[Processos que nunca terminam](/pt-BR/beyond/deadlines#reconciliation) e
[Backups e alta disponibilidade](/pt-BR/beyond/backup).

### Reentrega (Redelivery) {#redelivery}
O broker enviando uma mensagem de novo porque ela não foi confirmada, por exemplo depois de uma queda. Os handlers
precisam ser idempotentes para lidar com isso. [RabbitMQ: acknowledgements](https://www.rabbitmq.com/docs/confirms).
Veja [Duplicatas e idempotência](/pt-BR/concepts/idempotency).

### Redis {#redis}
Um banco de dados em memória, rápido, que salva em disco. O NCafe usa o Redis para os modelos de leitura, os
checkpoints e o backplane do SignalR. [redis.io](https://redis.io/). Veja
[Projeções e modelos de leitura](/pt-BR/concepts/projections).

### Reembolso (Refund) {#refund}
Devolver, pelo gateway de pagamento, o valor pago em um pedido cancelado. **Refund failed** (reembolso falhou) quer
dizer que o gateway recusou (Retry refund tenta de novo). **Refund due** (reembolso pendente) quer dizer que o pedido
está cancelado e ainda Paid, porque a resposta do reembolso nunca foi armazenada. Veja
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund).

### Remake {#remake}
Refazer um pedido Completed ou já entregue (Handed-over), sem cobrança. O caixa pede o remake, o pedido volta para
Placed e o pagamento não muda. Veja [Remake](/pt-BR/services/cashier/remake).

### Número do remake (Remake number) {#remake-number}
0 para o preparo original e n para o n-ésimo remake. O Cashier atribui esse número, e toda mensagem de progresso do
Barista o leva, então uma mensagem atrasada sobre uma bebida mais antiga é ignorada. Veja [Remake](/pt-BR/services/cashier/remake).

### Réplica (Replica) {#replica}
Uma de várias cópias em execução do mesmo serviço. O Barista roda duas. Veja
[Duas instâncias do Barista](/pt-BR/services/barista/replicas).

### Orçamento de retries (Retry budget) {#retry-budget}
Um limite de novas tentativas como fração de todas as requisições, como 10 por cento. Quando o orçamento acaba, a
chamada falha na hora em vez de tentar de novo, o que impede uma [tempestade de retries](#retry-storm).
[Google SRE book: handling overload](https://sre.google/sre-book/handling-overload/). Veja
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### Tempestade de retries (Retry storm) {#retry-storm}
Novas tentativas que se multiplicam pelas camadas justo quando um serviço está com dificuldade. Se três camadas tentam
cada uma 3 vezes uma chamada que falha, um clique vira 27 chamadas, o que pode manter o serviço fora do ar.
[Microsoft Learn: Retry Storm antipattern](https://learn.microsoft.com/azure/architecture/antipatterns/retry-storm/).
Veja [Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### Proxy reverso (Reverse proxy) {#reverse-proxy}
Um servidor que recebe requisições e as encaminha para outros servidores. O gateway do NCafe é um proxy reverso.
[Wikipedia](https://en.wikipedia.org/wiki/Reverse_proxy). Veja [Gateway](/pt-BR/services/gateway).

### Rolling deploy {#rolling-deploy}
Trocar as cópias de um serviço uma de cada vez: subir uma cópia nova, esperar ela ficar saudável, mandar tráfego para
ela e só então parar uma cópia antiga. Enquanto isso, as versões antiga e nova rodam lado a lado. O Kedgr publica os
serviços do NCafe assim. [Docker docs: rolling updates](https://docs.docker.com/engine/swarm/swarm-tutorial/rolling-update/).
Veja [Deploy sem parar o sistema](/pt-BR/beyond/deploying).

### Routing key {#routing-key}
Chave de roteamento: um rótulo em uma mensagem do RabbitMQ que a exchange usa para escolher as filas. O NCafe usa o nome
do tipo da mensagem em snake_case, como `order_placed_message`. [RabbitMQ tutorial](https://www.rabbitmq.com/tutorials/tutorial-four-dotnet).
Veja [Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### RPO e RTO {#rpo-and-rto}
Dois números para um plano de backup. O objetivo de ponto de recuperação (RPO, recovery point objective) é quanto dado
recente você aceita perder, medido em tempo. O objetivo de tempo de recuperação (RTO, recovery time objective) é quanto
tempo você aceita ficar fora do ar enquanto restaura.
[Wikipedia: disaster recovery](https://en.wikipedia.org/wiki/Disaster_recovery). Veja
[Backups e alta disponibilidade](/pt-BR/beyond/backup#rpo-and-rto).

## S {#s}

### Saga {#saga}
Um processo de negócio feito de transações locais, uma por serviço, em que cada uma dispara a próxima, em geral com uma
mensagem. Ela não consegue desfazer passos já confirmados, então roda ações compensatórias. O pedido do NCafe é uma
saga entre o Cashier e o Barista. [Microsoft Learn](https://learn.microsoft.com/azure/architecture/patterns/saga). Veja
[Sagas](/pt-BR/concepts/sagas).

### Scavenge {#scavenge}
Uma operação do KurrentDB que remove dos arquivos do banco os eventos apagados e expirados. Até ela rodar, esses eventos
continuam no disco e podem ser lidos pelo `$all`. Você mesmo a inicia, em cada nó de um cluster.
[KurrentDB: scavenging](https://docs.kurrent.io/server/v26.0/operations/scavenge.html). Veja
[Dados pessoais num log de eventos](/pt-BR/beyond/personal-data).

### Mensagem agendada (Scheduled message) {#scheduled-message}
Uma mensagem que o broker segura e entrega num horário marcado, como "às 10:30, confira o pedido 42". O handler só age
se o processo ainda estiver esperando. Também se chama mensagem atrasada (delayed message). As quorum queues do
RabbitMQ 4.4 têm esse recurso, mas o NCafe não o usa.
[Particular: saga timeouts](https://docs.particular.net/nservicebus/sagas/timeouts). Veja
[Processos que nunca terminam](/pt-BR/beyond/deadlines#scheduled-messages).

### Descoberta de serviços (Service discovery) {#service-discovery}
Encontrar o endereço de outro serviço pelo nome, em vez de deixá-lo fixo no código. O Aspire fornece os endereços, e o
gateway os consulta. Sem endereço definido, ele pergunta o nome ao DNS, como no Kedgr. [Microsoft Learn](https://learn.microsoft.com/dotnet/core/extensions/service-discovery). Veja
[Gateway](/pt-BR/services/gateway).

### SignalR {#signalr}
Uma biblioteca do ASP.NET Core para enviar atualizações ao vivo do servidor para o navegador. O Barista usa o SignalR
para mostrar novos pedidos na hora. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/signalr/introduction).
Veja [Atualizações ao vivo](/pt-BR/concepts/real-time).

### Single active consumer {#single-active-consumer}
Consumidor ativo único: uma configuração de fila do RabbitMQ, `x-single-active-consumer`, que entrega para um consumidor
por vez. Se esse consumidor sai, outro assume. As mensagens mantêm a ordem, mas a fila perde o trabalho em paralelo.
[RabbitMQ: consumers](https://www.rabbitmq.com/docs/consumers#single-active-consumer). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging#messages-can-arrive-out-of-order).

### Single-page application {#single-page-application}
Aplicação de página única (SPA): um site que carrega uma vez e depois redesenha partes da página no navegador, em vez de
carregar páginas novas. [MDN](https://developer.mozilla.org/docs/Glossary/SPA). Veja [Web UI](/pt-BR/services/web-ui/).

### SLO {#slo}
Sigla de service level objective (objetivo de nível de serviço). Ele transforma um sintoma numa meta, como "99% dos
pedidos chegam ao quadro do Barista em até 5 segundos". A equipe recebe um alerta quando a meta está em risco, e não a
cada pedido lento. [Google SRE book](https://sre.google/sre-book/service-level-objectives/). Veja
[O que vigiar em produção](/pt-BR/beyond/monitoring).

### Snapshot {#snapshot}
O estado de um agregado salvo depois de uma versão conhecida, para que uma carga reproduza só os eventos posteriores.
Os eventos continuam sendo o registro da verdade. O NCafe não guarda snapshots, porque os streams dele são curtos.
[Kurrent: snapshots in event sourcing](https://kurrentdb.kurrent.io/blog/snapshots-in-event-sourcing). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing#long-streams-and-snapshots).

### Span {#span}
Um passo cronometrado dentro de um trace, como "o Cashier tratou POST /orders/place" ou "o relay publicou OrderPlaced".
[OpenTelemetry: spans](https://opentelemetry.io/docs/concepts/signals/traces/#spans). Veja
[Observabilidade](/pt-BR/concepts/observability).

### Mensagem obsoleta (Stale message) {#stale-message}
Uma mensagem sobre um estado mais antigo do que o que o destinatário já tem, como uma mensagem de progresso do remake 0
depois que o remake 1 foi pedido. O destinatário confirma a mensagem e não muda nada. Veja
[Duplicatas e idempotência](/pt-BR/concepts/idempotency).

### Strangler fig {#strangler-fig}
Figueira estranguladora: substituir um sistema antigo aos poucos. Um roteador manda algumas rotas para um serviço novo
e o resto para o sistema antigo, até ninguém mais chamar o código antigo. O gateway do NCafe já roteia por caminho,
então poderia fazer a parte do roteamento. [Martin Fowler](https://martinfowler.com/bliki/StranglerFigApplication.html).
Veja [Onde dividir os serviços](/pt-BR/beyond/boundaries#move-out-with-a-strangler-fig).

### Stream {#stream}
A lista ordenada de eventos de uma coisa, como `order-{id}` para um pedido do Cashier.
[Microsoft Learn: event sourcing](https://learn.microsoft.com/azure/architecture/patterns/event-sourcing). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing).

### Consistência forte (Strong consistency) {#strong-consistency}
Toda leitura depois de uma escrita vê essa escrita. No NCafe, cada agregado tem consistência forte, porque um comando
sempre carrega o stream inteiro do KurrentDB. Tudo o que está fora de um stream tem só
[consistência eventual](#eventual-consistency). [Wikipedia](https://en.wikipedia.org/wiki/Strong_consistency). Veja
[Consistência eventual](/pt-BR/concepts/consistency).

### Grupo de assinatura (Subscription group) {#subscription-group}
O nome sob o qual o KurrentDB lembra até onde um leitor de uma assinatura persistente chegou, como
`cashier-outbox-relay`. Veja [Assinatura persistente](#persistent-subscription).

### Swagger {#swagger}
Uma página web que lista os endpoints de uma API e deixa você chamá-los pelo navegador, gerada a partir de uma
descrição [OpenAPI](https://www.openapis.org/). Cada API do NCafe mostra essa página em `/swagger` no ambiente
Development. Veja [Experimente](/pt-BR/run/try-it).

### Job de varredura (Sweeper) {#sweeper}
Um job em segundo plano que acorda num timer, acha o trabalho atrasado e envia um comando para cada item, como um
cancelamento para pedidos sem pagamento há 30 minutos. O comando precisa conferir o agregado, sem confiar no modelo de
leitura em que o job buscou. O NCafe não tem nenhum.
[Microsoft Learn: Scheduler Agent Supervisor](https://learn.microsoft.com/azure/architecture/patterns/scheduler-agent-supervisor).
Veja [Processos que nunca terminam](/pt-BR/beyond/deadlines#sweeper-jobs).

### Projeção de sistema (System projection) {#system-projection}
Uma projeção que vem com o KurrentDB. Uma delas monta os streams de categoria `$ce-` que os workers do NCafe leem, então
ela precisa estar rodando. O Docker Compose a liga com `KURRENTDB_START_STANDARD_PROJECTIONS=true`.
[KurrentDB: system projections](https://docs.kurrent.io/server/v26.0/features/projections/system.html). Veja
[Event sourcing](/pt-BR/concepts/event-sourcing).

## T {#t}

### Testcontainers {#testcontainers}
Uma biblioteca que sobe bancos de dados reais em containers Docker para um teste e os remove depois. Os testes de
infraestrutura do NCafe a usam para KurrentDB, RabbitMQ e Redis. [dotnet.testcontainers.org](https://dotnet.testcontainers.org/).
Veja [Rode as verificações](/pt-BR/contributing/checks).

### Comanda (Ticket) {#ticket}
A visão do Barista de um pedido aberto: cliente, itens, número do remake, versão e se o preparo já começou. Veja
[Barista](/pt-BR/services/barista/).

### Timeout {#timeout}
O tempo máximo que quem chama espera uma resposta antes de desistir. Toda chamada pela rede precisa de um, e o timeout
de cada camada deve ser menor que o de quem a chama. Entre o navegador e as APIs, o único que o NCafe tem é o padrão do
YARP no gateway, de 100 segundos. [Wikipedia](https://en.wikipedia.org/wiki/Timeout_(computing)). Veja
[Chamar outro serviço diretamente](/pt-BR/beyond/calling-services).

### TLS {#tls}
Transport Layer Security, a criptografia por trás do `https://`. O KurrentDB de desenvolvimento do NCafe roda sem TLS, e
é por isso que as connection strings dele terminam em `tls=false`. [Wikipedia](https://en.wikipedia.org/wiki/Transport_Layer_Security).
Veja [Portas e URLs](/pt-BR/reference/ports#development-logins).

### Leitor tolerante (Tolerant reader) {#tolerant-reader}
Um leitor que pega só os campos de que precisa, ignora os campos que não conhece e dá um significado razoável a um
campo que falta. Os leitores do NCafe, com System.Text.Json, funcionam assim por padrão. Onde um valor padrão poderia
estar errado, o NCafe marca o campo com `[JsonRequired]`. [Martin Fowler](https://martinfowler.com/bliki/TolerantReader.html).
Veja [Mudar eventos e mensagens](/pt-BR/beyond/changing-events).

### Tombstone {#tombstone}
Lápide: um registro de que algo foi apagado, mantido para que uma mensagem atrasada não traga esse algo de volta. O
Cashier mantém um tombstone para cada produto apagado. [Wikipedia](https://en.wikipedia.org/wiki/Tombstone_(data_store)).
Veja [Catálogo de produtos](/pt-BR/services/cashier/catalog).

### Topic exchange {#topic-exchange}
Uma exchange do RabbitMQ que copia uma mensagem para cada fila cujo binding combina com a routing key da mensagem. Todas
as exchanges do NCafe são topic exchanges, e cada binding usa uma routing key exata.
[RabbitMQ: topics tutorial](https://www.rabbitmq.com/tutorials/tutorial-five-dotnet). Veja
[Mensagens entre serviços](/pt-BR/reference/messages#naming-rules).

### Trace {#trace}
O registro de uma requisição enquanto ela passa por vários serviços, feito de spans em uma mesma linha do tempo.
[OpenTelemetry](https://opentelemetry.io/docs/concepts/signals/traces/). Veja [Observabilidade](/pt-BR/concepts/observability).

### Falhas transitórias e permanentes (Transient and permanent failures) {#transient-and-permanent-failures}
Uma falha transitória pode dar certo se tentada de novo, como um timeout. Uma permanente nunca vai dar, como uma
mensagem que não pode ser lida. O consumidor do NCafe faz novas tentativas nas falhas transitórias e manda as
permanentes direto para dead letter.
[Microsoft Learn: transient faults](https://learn.microsoft.com/azure/architecture/best-practices/transient-faults). Veja
[Mensageria com RabbitMQ](/pt-BR/concepts/messaging).

### Two-phase commit (2PC) {#two-phase-commit-2pc}
Commit em duas fases: um protocolo que faz vários bancos de dados confirmarem uma mudança juntos. Um coordenador
primeiro pede a cada um que se prepare e segure seus bloqueios, depois manda todos confirmarem ou desfazerem. Todos
esperam no meio do caminho, e um coordenador que cai trava o resto, então os serviços evitam o 2PC.
[Wikipedia](https://en.wikipedia.org/wiki/Two-phase_commit_protocol). Veja [Sagas](/pt-BR/concepts/sagas#two-phase-commit).

## U {#u}

### Cobrança não resolvida (Unresolved charge) {#unresolved-charge}
Uma solicitação de cobrança que ainda não tem resposta armazenada. O próximo Take payment ou Cancel pergunta de novo ao
gateway com a mesma chave e o mesmo token. Veja [Pagamento](/pt-BR/services/cashier/payment).

### Upcasting {#upcasting}
Converter um evento antigo para o formato atual no momento da leitura, antes que outro código o veja. O JSON guardado
continua como estava. O NCafe não tem upcasters e apaga os dados quando o formato de um evento muda.
[Greg Young: Versioning in an Event Sourced System](https://leanpub.com/esversioning). Veja
[Mudar eventos e mensagens](/pt-BR/beyond/changing-events#upcasting).

## V {#v}

### Versão (Version) {#version}
A posição do último evento de um agregado no stream dele, começando em 0 no primeiro evento. As telas devolvem a versão
em cada mudança. Veja [Versões e conflitos](/pt-BR/concepts/concurrency).

### Conflito de versão (Version conflict) {#version-conflict}
A resposta 409 quando a versão que uma tela enviou não bate mais com a armazenada. O problem type é
`/problems/version-conflict`, e a tela recarrega. [MDN: 409 Conflict](https://developer.mozilla.org/docs/Web/HTTP/Status/409).
Veja [Versões e conflitos](/pt-BR/concepts/concurrency).

### Vite {#vite}
A ferramenta que serve a web UI durante o desenvolvimento e empacota o código para produção. [vite.dev](https://vite.dev/guide/).
Veja [Web UI](/pt-BR/services/web-ui/).

### Varredura de vulnerabilidades (Vulnerability scan) {#vulnerability-scan}
Uma conferência de uma imagem de contêiner contra a lista de falhas de segurança conhecidas, a lista [CVE](#cve). Uma
varredura da semana passada pode deixar escapar uma falha publicada depois, então o Kedgr pode examinar as imagens do
NCafe em execução toda noite com o Trivy. [Trivy](https://trivy.dev/). Veja
[Segurança num sistema de verdade](/pt-BR/beyond/security#scan-the-running-images-every-day).

## W {#w}

### WebSocket {#websocket}
Uma conexão entre navegador e servidor que fica aberta, para que qualquer um dos lados envie dados a qualquer momento.
[MDN](https://developer.mozilla.org/docs/Web/API/WebSockets_API). Veja [Atualizações ao vivo](/pt-BR/concepts/real-time).

### Worker {#worker}
O programa em segundo plano que roda a projeção e o relay do outbox de um serviço. O NCafe tem três: `admin-worker`,
`cashier-worker` e `barista-worker`. [Microsoft Learn: worker services](https://learn.microsoft.com/dotnet/core/extensions/workers).
Veja [Workers](/pt-BR/services/workers).

### Descarte (Write-off) {#write-off}
Jogar fora uma bebida que foi feita para um pedido que depois foi cancelado. O Barista mantém o cancelamento mesmo quando
ele chega depois que a bebida está pronta. Veja [Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund).

## Y {#y}

### YARP {#yarp}
Yet Another Reverse Proxy, a biblioteca da Microsoft para construir gateways em .NET. O gateway do NCafe é feito com
ela. [Microsoft Learn](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/yarp-overview). Veja
[Gateway](/pt-BR/services/gateway).
