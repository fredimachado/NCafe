# Deploy sem parar o sistema

::: tip Em resumo
Um sistema que nunca para precisa mudar enquanto roda, então por um tempo a versão antiga e a nova de um serviço
trabalham lado a lado. Esta página explica o que isso significa para mensagens, eventos, modelos de leitura e o web UI,
e as técnicas usuais que tornam isso seguro: rolling deploys, expandir e contrair, reconstruir um modelo de leitura ao
lado do antigo, feature flags e o `can-i-deploy` do Pact. Ela também conta como o NCafe é publicado hoje e quais dessas
técnicas ele deixa de lado.
:::

## Mudar o café com ele aberto {#changing-the-cafe-while-it-is-open}

Um café não fecha para treinar um barista novo. O barista novo começa numa manhã tranquila, ao lado de um que conhece o
trabalho, e assume o bar quando consegue acompanhar. Por uma hora, duas pessoas com hábitos diferentes dividem o mesmo
balcão. Se o caixa mudar o formato da comanda nesse mesmo dia, os dois baristas ainda precisam ler todas as comandas.

Deploys de software funcionam do mesmo jeito. Parar tudo, trocar os programas e subir tudo de novo é simples, mas o café
fica fechado enquanto isso. Para mantê-lo aberto, você troca as partes uma de cada vez. Enquanto isso, versões antigas e
novas rodam juntas, e cada uma precisa lidar com o que a outra escreve.

## Rolling deploys e versões misturadas {#rolling-deploys-and-mixed-versions}

Num **rolling deploy**, a plataforma sobe uma cópia da versão nova, espera o health check dela passar, manda tráfego
para ela e só então para uma cópia antiga. Ela repete isso até não sobrar cópia antiga. Se a cópia nova nunca fica
saudável, a antiga continua rodando. Um
[blue-green deployment](https://martinfowler.com/bliki/BlueGreenDeployment.html) é uma variação: você sobe um segundo
conjunto inteiro de cópias e depois troca todo o tráfego de uma vez.

Os deploys do NCafe no servidor são rolling. O [Berthy](/pt-BR/run/berthy#ship-a-new-version) roda cada API, cada
worker, o gateway e o web UI como um serviço do Docker Swarm. Um deploy sobe a versão nova ao lado da antiga e move o
tráfego quando a nova está saudável. Se ela nunca fica saudável, o Berthy põe a versão antiga de volta. Os armazenamentos
de dados são diferentes: substituir o contêiner do KurrentDB, do RabbitMQ ou do Redis para aquele armazenamento até o
contêiner novo rodar, e o Berthy pede `--allow-recreate` antes. Na sua máquina, o
[Docker Compose](/pt-BR/run/docker) e o [Aspire](/pt-BR/run/aspire) simplesmente param e sobem os programas.

As versões se misturam mesmo fora de um deploy. Admin, Cashier e Barista têm suas próprias imagens, versões e workflows,
e o Berthy publica cada app pelo nome. Uma API e o worker dela também são dois apps. Então uma API nova do Cashier pode
rodar ao lado de um worker antigo do Cashier e de um Barista antigo pelo tempo que for.

Isto é o que as versões misturadas afetam no NCafe:

| Parte | O que pode se misturar | O que dá errado se não for compatível |
|---|---|---|
| Mensagens | Um provedor antigo e um consumidor novo, o contrário, e mensagens que já estão numa fila | O consumidor não consegue ler uma mensagem e a manda para dead letter, ou o relay não acha fila e estaciona o evento |
| Eventos | Uma API nova guarda um tipo de evento que o worker antigo não conhece | O relay antigo estaciona o evento, porque não consegue carregar a classe. A projeção antiga o pula como não mapeado |
| Modelos de leitura | Workers antigos e novos escrevem o mesmo hash do Redis, e APIs antigas e novas o leem | Um campo muda de tipo ou de significado, e a outra versão falha ao lê-lo ou o lê errado |
| Web UI | Um navegador mantém o JavaScript antigo até alguém recarregar a página, e ele chama as APIs novas | O UI verifica cada resposta com Zod. Um campo a mais é descartado, um campo obrigatório que falta reprova a verificação |
| As duas cópias do Barista | Durante o deploy do Barista, uma cópia antiga e uma nova pegam mensagens das mesmas filas | Cada mensagem precisa funcionar em qualquer uma das cópias |

[Projeções e modelos de leitura](/pt-BR/concepts/projections#two-copies-of-one-worker) mostra que duas cópias de um
worker podem dividir um modelo de leitura com segurança. O formato dos dados é a parte mais difícil.

### Leitores antes de escritores {#readers-before-writers}

Uma regra cobre quase toda a tabela: **publique o código que lê uma coisa nova antes do código que a escreve.**

- Um tipo de evento novo: publique o worker primeiro, depois a API. O worker novo entende todo evento antigo, então é
  seguro rodá-lo antes.
- Uma mensagem nova: publique o consumidor primeiro, para que a fila dele exista. Depois publique o provedor.
- Um campo novo que o web UI mostra: publique a API primeiro, depois o web UI.

Um `berthy deploy` completo, sem nome de app, vai no sentido contrário para eventos. Ele segue o `depends_on`, que põe
as APIs antes dos workers para que as filas existam. Quando uma mudança acrescenta um tipo de evento, publique o worker
sozinho primeiro.

::: details Para ir mais fundo: por que uma projeção antiga perde o evento de vez
Quando uma projeção encontra um evento sem handler, ela registra "Skipping event '…' because it is not mapped." e
mantém o checkpoint onde estava. O próximo evento mapeado grava uma posição mais adiante. O evento pulado fica atrás do
checkpoint, então o worker novo também nunca o aplica. Só uma reconstrução do modelo de leitura o traz de volta, como
[Apague e reconstrua os dados](/pt-BR/operations/reset#rebuild-one-read-model) mostra. O relay é mais generoso: um
evento estacionado pode ser reenviado quando o worker novo estiver rodando
([Eventos estacionados](/pt-BR/operations/parked-events)).
:::

## Expandir e contrair {#expand-and-contract}

Algumas mudanças não são acréscimos. Para renomear um campo, remover um ou mudar o tipo dele enquanto as duas versões
rodam, você divide a mudança em três deploys. Isso se chama **expandir e contrair** (expand and contract), ou também
[mudança paralela](https://martinfowler.com/bliki/ParallelChange.html) (parallel change):

1. **Expandir.** Acrescente a forma nova ao lado da antiga. Quem escreve preenche as duas.
2. **Migrar.** Passe todo leitor para a forma nova.
3. **Contrair.** Quando nada mais ler a forma antiga, pare de escrevê-la e apague-a.

Veja como fica numa renomeação no NCafe. O Cashier manda para o Barista uma `OrderPlacedMessage` com um `CustomerName`.
Digamos que ele deva virar `PickupName`.

| Passo | Mudança | Deploy |
|---|---|---|
| Expandir | O record do Cashier ganha `PickupName` ao lado de `CustomerName`, e o `CashierOutboxMapper` preenche os dois. O pact não muda, porque campos a mais são permitidos. | `cashier-worker`, onde o relay monta a mensagem |
| Migrar | O record do Barista lê `PickupName` e recorre a `CustomerName` para mensagens enviadas antes da expansão. Atualize `Barista-Cashier.json`. | `barista` |
| Contrair | Quando essas mensagens mais antigas tiverem saído das filas, o Barista tira o recurso ao nome antigo. Depois o Cashier para de enviar `CustomerName`. O pact não o cita mais, então o teste de provedor do Cashier continua passando. | `barista`, depois `cashier-worker` |

[Mude um contrato de mensagem](/pt-BR/contributing/contracts#who-changes-first) dá a mesma ordem para todo tipo de
mudança em mensagem. A ideia vale para qualquer formato compartilhado: uma coluna num banco de dados, um campo numa
resposta HTTP que o web UI lê, um campo num modelo de leitura. Os eventos guardados são a exceção. Não dá para
contraí-los, porque os antigos ficam para sempre. [Mudar eventos e mensagens](/pt-BR/beyond/changing-events) trata
deles.

## Reconstruir um modelo de leitura lado a lado {#rebuilding-a-read-model-side-by-side}

Quando uma projeção muda, o modelo de leitura dela muitas vezes precisa ser montado de novo desde o primeiro evento. O
NCafe faz isso no lugar: apague a chave do Redis, reinicie o worker, e a projeção a preenche de novo
([Apague e reconstrua os dados](/pt-BR/operations/reset#rebuild-one-read-model)). A lista fica vazia ou parcial até a
projeção alcançar o fim. Com os poucos pedidos de uma demo, isso leva um instante. Com anos de eventos poderia levar
horas, e as telas ficariam erradas o tempo todo.

Um sistema real monta o modelo de leitura novo ao lado do antigo:

1. Rode a projeção nova numa chave nova, como `cashier-v2:order`, desde o primeiro evento. A projeção antiga continua
   preenchendo `cashier:order`, e a API continua lendo dela.
2. Espere a projeção nova alcançar o fim do stream.
3. Troque a API para ler a chave nova.
4. Pare a projeção antiga e apague a chave antiga.

Ninguém vê uma lista vazia, e se o modelo de leitura novo sair errado, o antigo ainda está lá.

O NCafe não consegue fazer isso do jeito que está. Um worker roda a projeção e o relay do outbox juntos, então um segundo
worker também subiria um segundo relay. A primeira parte da chave vem da configuração `ReadModels:KeyPrefix`, que a API
e o worker compartilham. Mudá-la na API do Cashier também moveria o cardápio do Cashier, `cashier:product`, para uma
chave nova que nada preenche.

## Feature flags {#feature-flags}

Uma **[feature flag](https://martinfowler.com/articles/feature-toggles.html)** é uma configuração que liga ou desliga
um trecho de código enquanto o programa roda. Ela separa publicar o código de lançar uma funcionalidade. Você publica o
código novo desligado, confere que o deploy está saudável e então liga a flag, talvez para um café primeiro. Se algo der
errado, você a desliga de novo sem um novo deploy. Flags também ajudam a expandir e contrair, porque a troca do antigo
para o novo pode ser uma flag só. O NCafe não tem feature flags.

## Quais versões combinam: can-i-deploy {#which-versions-fit-together-can-i-deploy}

Testes de contrato provam que um consumidor e um provedor combinam, mas só para o código contra o qual rodaram. Antes de
um deploy, a pergunta de verdade é se a versão que você vai publicar combina com as versões que já estão rodando.

Um [Pact Broker](https://docs.pact.io/pact_broker) responde isso. O CI de cada serviço publica seus pacts e seus
resultados de verificação no broker, marcados com a versão. Depois de cada deploy, o pipeline diz ao broker qual versão
roda agora em cada lugar:

```sh
pact-broker record-deployment --pacticipant Barista --version 1.4.2 --environment production
```

Antes do próximo deploy, ele pergunta:

```sh
pact-broker can-i-deploy --pacticipant Cashier --version 1.5.0 --to-environment production
```

O [`can-i-deploy`](https://docs.pact.io/pact_broker/can_i_deploy) procura as versões que rodam naquele ambiente e
verifica se a versão nova tem verificações aprovadas com cada uma delas. Ele sai com 0 para sim e 1 para não, então um
pipeline pode parar num não.

O NCafe não tem broker. Os pacts dele são arquivos em `contracts/pacts`, commitados ao lado do código, e toda mudança
num pact roda os testes dos três serviços no CI.
[Testes de contrato](/pt-BR/concepts/contract-testing#why-no-broker-is-needed) explica por que isso basta aqui: um repositório, um dono e deploys feitos à mão. Isso prova que o código de um commit
combina. Não prova que as versões que rodam no servidor combinam. As regras de ordem em
[Mude um contrato de mensagem](/pt-BR/contributing/contracts#who-changes-first) cobrem essa lacuna à mão. Um broker
passa a valer o trabalho de mantê-lo quando os serviços vivem em repositórios separados, ou quando equipes os publicam
cada uma no seu ritmo.

## Onde o NCafe está {#where-ncafe-stands}

O NCafe já tem algumas das peças. O Berthy faz rolling deploy de cada serviço e volta uma versão que não fica saudável.
O Barista roda duas cópias. Duas cópias de um worker dividem um modelo de leitura com segurança. Os pacts verificam cada
mensagem, e a página de contratos dá a ordem para mudar uma mensagem.

O resto ele deixa de lado. Ele não tem feature flags, nem reconstrução lado a lado, nem broker, nem migração de dados:
quando um formato muda, ele [zera os três armazenamentos](/pt-BR/operations/reset). Uma mudança no contêiner de um
armazenamento de dados para aquele armazenamento por um momento. Para uma demo cujos dados ninguém precisa, isso mantém
o código pequeno.

Se o NCafe precisasse ficar sempre aberto, ele acrescentaria primeiro:

1. Uma ordem de deploy escrita para cada mudança, "leitores antes de escritores", conferida na revisão.
2. Um jeito de rodar uma projeção sem o relay, para que um modelo de leitura novo possa ser montado ao lado do antigo.
3. Um Pact Broker, com `record-deployment` depois de cada deploy do Berthy e `can-i-deploy` antes.

<div class="deeper">

**Para ir mais fundo:** [Mudar eventos e mensagens](/pt-BR/beyond/changing-events) explica como eventos e mensagens
mudam de formato com segurança, e [Publique com o Berthy](/pt-BR/run/berthy) mostra como o NCafe lança uma versão nova
hoje.

</div>

## Saiba mais {#learn-more}

- Danilo Sato, [Parallel Change](https://martinfowler.com/bliki/ParallelChange.html)
- Martin Fowler, [Blue Green Deployment](https://martinfowler.com/bliki/BlueGreenDeployment.html)
- Pete Hodgson, [Feature Toggles](https://martinfowler.com/articles/feature-toggles.html)
- Pact, [Can I Deploy](https://docs.pact.io/pact_broker/can_i_deploy)
- Docker, [Apply rolling updates to a service](https://docs.docker.com/engine/swarm/swarm-tutorial/rolling-update/)
