# Backups e alta disponibilidade

::: tip Em resumo
O NCafe roda cada armazenamento de dados num único servidor, e nada faz backup de nenhum deles. Esta página diz de qual
armazenamento um NCafe de verdade precisa fazer backup, quais ele consegue reconstruir, e o que dá errado quando um
armazenamento volta de um backup mais antigo. Ela termina com alta disponibilidade: rodar cada armazenamento em vários
servidores, para que perder um não pare nada.
:::

## O caderno de pedidos e o quadro branco {#the-order-book-and-the-whiteboard}

Um café mantém um caderno de pedidos onde cada venda é anotada, e um quadro branco copiado dele. Se alguém apaga o quadro,
basta copiá-lo de novo do caderno. Se o caderno pega fogo, o quadro não o traz de volta, e ninguém sabe o que foi vendido
nem quem pagou.

Por isso o café guarda uma fotocópia do caderno em outro lugar. Isso é um **backup**. Se o café não pode fechar nem por
uma hora, ele mantém dois cadernos em dia o tempo todo, para que qualquer um siga sozinho. Isso é **alta
disponibilidade**.

## O que cada armazenamento guarda {#what-each-store-holds}

O NCafe tem três armazenamentos, e eles não valem a mesma coisa.
[Apague e reconstrua os dados](/pt-BR/operations/reset#why-the-three-stores-go-together) explica como eles apontam uns
para os outros.

| Armazenamento | O que ele guarda | Se ele se perde |
|---|---|---|
| KurrentDB | Todo evento de todo serviço, e a posição de cada relay do outbox | Vai tudo embora. Este é o caderno de pedidos. |
| Redis, modelos de leitura projetados | As listas que as telas mostram, com seus checkpoints | Os workers reconstroem tudo a partir do KurrentDB. |
| Redis, `cashier:product` | A cópia do cardápio no Cashier, feita a partir das mensagens do Admin | Ela não se reconstrói sozinha. Alguém precisa fazer o relay do Admin enviar todos os produtos de novo. |
| RabbitMQ | Mensagens que foram enviadas e ainda não foram tratadas | Essas mensagens se perdem. Elas podem ser enviadas de novo a partir dos eventos. |

Então o KurrentDB é o único armazenamento que precisa de backup. Os eventos conseguem refazer os outros.

## Backup do KurrentDB {#backing-up-kurrentdb}

O KurrentDB guarda seus dados em arquivos no disco: **arquivos de chunk**, com os eventos, arquivos de índice e
pequenos **arquivos de checkpoint**, que dizem até onde cada parte chegou. O
[guia de backup do KurrentDB](https://docs.kurrent.io/server/v26.0/operations/backup.html) descreve duas maneiras de
copiá-los.

- **Um snapshot de disco.** Num servidor na nuvem ou numa máquina virtual, a plataforma copia o disco inteiro num único
  instante. É a opção mais simples.
- **Uma cópia de arquivos.** Copie os arquivos numa ordem fixa: os checkpoints do índice, os outros arquivos do índice,
  os checkpoints do banco e, por fim, os arquivos de chunk. A ordem importa porque o KurrentDB continua escrevendo
  durante a cópia.

Para restaurar, pare o KurrentDB, copie os arquivos de volta e copie `chaser.chk` por cima de `truncate.chk`, para que
o KurrentDB corte, ao iniciar, qualquer dado copiado pela metade no fim do log. Nunca restaure num servidor que está
rodando.

## O Redis pode ser reconstruído {#redis-can-be-rebuilt}

Os modelos de leitura projetados não precisam de backup, porque um worker sempre consegue copiar os eventos de novo. O
NCafe já lida com um Redis que volta mais antigo, por uma queda, uma chave apagada ou um backup velho. No próximo evento,
o worker percebe que o checkpoint não é o que ele esperava e aplica de novo os eventos que faltam.
[Projeções e modelos de leitura](/pt-BR/concepts/projections#when-redis-goes-back-in-time) explica isso.

O cardápio do Cashier é a exceção. `cashier:product` não tem checkpoint, então um backup velho do Redis traz de volta
um cardápio velho, e ninguém percebe. O conserto é dar ao relay do Admin um novo
grupo de assinatura, para que ele envie de novo todos os eventos de produto.
[Apague e reconstrua os dados](/pt-BR/operations/reset#recover-cashier-s-menu) mostra como.

## O RabbitMQ guarda mensagens a caminho {#rabbitmq-holds-messages-in-flight}

As filas do NCafe são [quorum queues](https://www.rabbitmq.com/docs/quorum-queues), que são duráveis, e suas mensagens
são persistentes, então sobrevivem a um reinício. Mas um backup das mensagens numa fila raramente serve para alguma
coisa. Restauradas mais tarde, elas descreveriam momentos que já passaram.

Como o KurrentDB é o outbox do NCafe, uma fila perdida pode ser preenchida de novo a partir dos eventos. Um novo grupo do
relay envia todos os eventos de novo, e cada consumidor é [idempotente](/pt-BR/concepts/idempotency), então as cópias
que ele já tratou não mudam nada. Cada API declara suas próprias filas quando inicia, então elas também não precisam de
backup.

## O que uma restauração para um ponto anterior quebra {#what-a-restore-to-an-older-point-breaks}

Restaure o KurrentDB a partir do backup de ontem à noite, e todo evento desde então desaparece. O resto do mundo não
voltou junto.

- **O Redis está à frente.** Os checkpoints no Redis apontam para depois do fim restaurado dos streams de categoria. Os
  eventos novos ganham posições que os checkpoints já cobrem, então as projeções os pulam, e as listas ficam erradas sem
  nenhum erro. Depois de restaurar o KurrentDB, esvazie o Redis, deixe as projeções reconstruírem e recupere o cardápio
  do Cashier.
- **Mensagens já chegaram.** Uma mensagem sobre um evento perdido pode ainda estar numa fila. O Barista então cria uma
  comanda para um pedido que o Cashier não tem mais, e o Cashier manda para dead letter o progresso que o Barista envia
  sobre ele, como um pedido de que nunca ouviu falar.
- **Versões se repetem.** O Cashier guarda a maior versão que já viu de cada produto. Se o Admin perdeu suas duas
  últimas edições do latte, a próxima edição ganha uma versão que o Cashier já tem, e o Cashier a ignora.
- **O dinheiro já se moveu.** O provedor de pagamento cobrou e reembolsou cartões de pedidos que não existem mais no
  NCafe. Nada dentro do NCafe consegue encontrar esses casos.

Alguns hábitos do NCafe amenizam isso. Todo handler decide a partir do estado que já guardou, então uma segunda cópia
de uma mensagem não muda nada. Se `OrderChargeRequested` sobreviveu mas a resposta se perdeu, o próximo **Take payment** envia a mesma
[chave de idempotência](/pt-BR/services/cashier/payment#idempotency-keys), e um provedor de pagamento que a respeita
devolve sua primeira resposta em vez de cobrar de novo. O resto precisa de **reconciliação**: comparar os registros do
NCafe com a lista de cobranças do provedor de pagamento, um a um, e corrigir cada diferença à mão ou com um script.

Num sistema de verdade, muitas vezes cada serviço tem seu próprio banco. Restaurar um deles para um ponto anterior faz
ele discordar de todos os outros serviços, então as equipes se esforçam muito para nunca restaurar um serviço sozinho.

## RPO e RTO {#rpo-and-rto}

Dois números dizem quão bom um plano de backup precisa ser.

- O **objetivo de ponto de recuperação**, ou RPO (recovery point objective), é quanto dado recente você aceita perder,
  medido em tempo. Um backup por noite quer dizer um RPO de até um dia de pedidos.
- O **objetivo de tempo de recuperação**, ou RTO (recovery time objective), é quanto tempo você aceita ficar fora do ar
  enquanto restaura.

Essas duas respostas decidem com que frequência fazer backup, e se um backup sozinho basta.

## Alta disponibilidade {#high-availability}

A alta disponibilidade mantém o sistema rodando enquanto um servidor falha, sem restauração nenhuma.

| Armazenamento | Como ele fica altamente disponível |
|---|---|
| KurrentDB | Um [cluster](https://docs.kurrent.io/server/v26.0/configuration/cluster.html) de três ou cinco nós. Uma escrita só vale quando a maioria a tem, então três nós sobrevivem à perda de um. |
| RabbitMQ | Um cluster de três nós. As quorum queues copiam cada mensagem para vários nós e continuam funcionando enquanto a maioria está de pé. |
| Redis | O [Sentinel](https://redis.io/docs/latest/operate/oss_and_stack/management/sentinel/), que vigia um primário e suas réplicas e promove uma réplica se o primário falha, ou o Redis Cluster, que também divide os dados entre servidores. |

Três é o mínimo comum: cada sistema só aceita uma escrita quando uma **maioria** dos seus nós a tem, e um nó de dois não
é maioria. Mas alta disponibilidade não é backup. Um bug que apaga dados apaga em todas as cópias ao mesmo tempo.

::: details Para ir mais fundo: por que o cardápio do Cashier precisaria de cuidado num Redis replicado
O escritor do cardápio do Cashier pede ao Redis que confirme que cada escrita está no disco antes de confirmar a
mensagem, com `WAITAOF`. Essa prova cobre um único servidor, e o NCafe se recusa a iniciar com uma connection string do
Redis que tenha mais de um endpoint. O Redis copia as escritas para as réplicas um instante depois, então um failover
pode perder uma escrita que o primário já confirmou. Num Redis replicado, o escritor também teria que esperar uma
réplica, o que o segundo argumento do `WAITAOF` faz.
[Projeções e modelos de leitura](/pt-BR/concepts/projections#cashier-s-catalog-a-read-model-with-no-checkpoint) explica
o escritor.
:::

## Teste suas restaurações {#test-your-restores}

Um backup nunca testado pode não restaurar. Restaure-o em outro servidor com frequência fixa, inicie o NCafe nele e
confira se os pedidos estão lá. Cronometre também: esse tempo é o seu RTO de verdade.

## Onde o NCafe está hoje {#where-ncafe-stands-today}

- Cada armazenamento é um único servidor. O manifesto do [Kedgr](/pt-BR/run/kedgr) roda o KurrentDB com
  `KURRENTDB_CLUSTER_SIZE: "1"`, um nó de RabbitMQ e um servidor de Redis.
- Cada armazenamento guarda seus dados num volume do Docker. O Kedgr marca os três armazenamentos como `stateful` e
  mantém seus volumes, a não ser que você passe `--volumes`.
- Nada faz backup. Perder o volume do KurrentDB perde todos os eventos.

Isso está bem para uma demo, cujos dados [podem ser jogados fora](/pt-BR/guide/what-is-ncafe#what-ncafe-is-not).

## O que o NCafe acrescentaria primeiro {#what-ncafe-would-add-first}

1. Um backup agendado do volume do KurrentDB, copiado para outra máquina, e uma restauração que alguém testa.
2. Um procedimento de restauração escrito: restaurar o KurrentDB, esvaziar o Redis, recuperar o cardápio do Cashier,
   olhar as filas de dead letters.
3. Um cluster de KurrentDB com três nós, depois um cluster de RabbitMQ com três nós, antes do Redis, que pode ser
   reconstruído.

<div class="deeper">

**Para ir mais fundo:** [Apague e reconstrua os dados](/pt-BR/operations/reset) cobre cada passo do conserto, e
[O que acontece quando uma parte falha](/pt-BR/operations/failures) mostra o que acontece enquanto um armazenamento está
fora do ar.

</div>

## Saiba mais {#learn-more}

- Kurrent, [Backup and restore](https://docs.kurrent.io/server/v26.0/operations/backup.html)
- Kurrent, [Clustering](https://docs.kurrent.io/server/v26.0/configuration/cluster.html)
- RabbitMQ, [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)
- Redis, [High availability with Redis Sentinel](https://redis.io/docs/latest/operate/oss_and_stack/management/sentinel/)
- Wikipedia, [Disaster recovery](https://en.wikipedia.org/wiki/Disaster_recovery)
