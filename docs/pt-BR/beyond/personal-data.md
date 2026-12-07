# Dados pessoais num log de eventos

::: tip Em resumo
O NCafe guarda o nome do cliente em eventos que nunca são alterados nem apagados, e o copia para mensagens, modelos de
leitura e logs. As leis de privacidade dão às pessoas o direito de ter seus dados apagados, o que é difícil quando o
armazenamento principal só aceita anexar. Esta página explica o problema, as técnicas comuns e exatamente onde o NCafe
guarda o nome hoje. Não é orientação jurídica: uma empresa de verdade perguntaria aos seus advogados o que vale para
ela.
:::

## Um nome em cada página do caderno {#a-name-on-every-page-of-the-book}

O caixa escreve "Ana, um latte" no caderno de pedidos. O barista copia o nome numa comanda, e o quadro da retirada também
o mostra. Um mês depois, a Ana pede que o café a esqueça. Apagar o nome dela do quadro é fácil. Mas o caderno de pedidos
é escrito à caneta, e o café prometeu a si mesmo nunca arrancar uma página.

O [event sourcing](/pt-BR/concepts/event-sourcing) faz a mesma promessa: guarda cada evento para sempre e nunca edita
nenhum. A lei de privacidade pode exigir que você remova os dados de uma pessoa quando ela pede.

## Por que isso importa {#why-it-matters}

**Dado pessoal** é qualquer informação sobre uma pessoa que possa ser identificada, diretamente ou junto com outros
dados. O [GDPR](https://gdpr-info.eu/art-4-gdpr/) da União Europeia o define assim, e outras leis usam palavras
parecidas. Um primeiro nome, o horário de um pedido e uma loja podem bastar para apontar uma pessoa.

O [Artigo 17 do GDPR](https://gdpr-info.eu/art-17-gdpr/), o direito ao apagamento, permite que uma pessoa peça a uma
empresa que apague seus dados sem demora injustificada em vários casos, por exemplo quando os dados não são mais
necessários ou quando ela retira o consentimento. Há exceções, como dados que a empresa precisa guardar por lei. Outros
países têm as próprias regras:

- A [LGPD](https://www.planalto.gov.br/ccivil_03/_ato2015-2018/2018/lei/l13709.htm) do Brasil dá às pessoas o direito
  à anonimização, ao bloqueio ou à eliminação de dados desnecessários ou excessivos, e à eliminação dos dados tratados
  com o seu consentimento (Artigo 18).
- A Privacy Act 1988 da Austrália não tem hoje um direito geral ao apagamento. O seu
  [princípio 11](https://www.oaic.gov.au/privacy/australian-privacy-principles/australian-privacy-principles-guidelines/chapter-11-app-11-security-of-personal-information)
  exige que uma empresa destrua ou desidentifique as informações pessoais de que não precisa mais. A maioria das
  pequenas empresas, com faturamento anual de até AUD 3 milhões, fica fora da lei, e há mudanças em discussão.

Qual lei se aplica, e o que conta como apagado, são questões jurídicas. A questão de projeto é se o sistema consegue
apagar os dados de uma pessoa em todo lugar, num prazo razoável, quando a resposta for "apague".

## Por que um log só de anexar dificulta {#why-an-append-only-log-makes-it-hard}

Numa tabela, apagar é um `UPDATE` ou um `DELETE`. Num event store, o nome está dentro de um evento sobre o qual outros
eventos se apoiam, que as projeções já copiaram e que o relay do outbox já publicou. Editá-lo quebraria a promessa de
que [eventos nunca são alterados](/pt-BR/concepts/event-sourcing#why-events-are-never-changed).

O event store também é só a primeira cópia. Mensagens em filas, modelos de leitura, logs, traces e backups guardam
outras, e um apagamento que esquece uma delas não apagou os dados.

## As técnicas comuns {#the-usual-techniques}

### Deixe os dados pessoais fora dos eventos {#keep-personal-data-out-of-events}

A solução mais limpa é nunca pôr dados pessoais num evento. O evento guarda uma referência, como um id de cliente, e os
dados pessoais ficam num armazenamento separado que permite apagar de verdade. Apagar uma pessoa vira um único delete
nesse armazenamento. Os eventos continuam dizendo "o cliente 8f3c pediu um latte", mas nada liga mais 8f3c à Ana.

O custo é um segundo armazenamento e uma consulta toda vez que uma tela precisa do nome. Cada outro serviço que precisa
do nome tem que pedi-lo ou manter a própria cópia apagável. Coletar menos é melhor ainda: muitos cafés chamam um número.

### Crypto-shredding {#crypto-shredding}

O [crypto-shredding](https://en.wikipedia.org/wiki/Crypto-shredding) criptografa os dados de cada pessoa com uma chave
só dela, guardada num cofre de chaves separado. Os eventos guardam só o valor criptografado. Para apagar uma pessoa,
você apaga a chave dela. Toda cópia do valor criptografado, em eventos, mensagens e backups, fica ilegível na hora, sem
mexer no log.

Qualquer coisa que guardou o valor já decifrado, como um modelo de leitura ou uma linha de log, continua sendo uma cópia
aberta. Perca o cofre de chaves e você perde todos os nomes. Faça backup dele e o backup guarda as chaves. Se dados
criptografados com a chave apagada contam como apagados é, de novo, uma pergunta para advogados.

### Apague ou trunque o stream {#delete-or-truncate-the-stream}

O KurrentDB consegue [apagar um stream](https://docs.kurrent.io/server/v26.0/features/streams.html). Um soft delete
esconde o stream na hora e deixa que ele receba eventos de novo depois. Um hard delete grava um tombstone, e o stream
nunca mais pode ser usado. Os metadados do stream também podem esconder os eventos mais antigos com `$tb` (truncate
before) ou fazê-los expirar com `$maxAge` e `$maxCount`.

Nada disso tira os bytes do disco na hora. Eventos apagados e expirados continuam nos arquivos do banco, e legíveis
pelo stream `$all`, até que um [scavenge](https://docs.kurrent.io/server/v26.0/operations/scavenge.html) os remova.
Você mesmo inicia o scavenge, em cada nó de um cluster. Os links nos streams de categoria, como `$ce-order`, ficam para
trás apontando para o nada, então todo leitor de um stream de categoria precisa pulá-los.

A documentação do KurrentDB recomenda copiar o stream sem os dados para um stream novo, apagar o antigo e rodar o
scavenge. Uma ferramenta licenciada de [redação](https://docs.kurrent.io/server/v26.0/operations/redaction.html)
(redaction) pode apagar o conteúdo de eventos escolhidos no lugar, e a documentação a chama de último recurso.

### Ache as outras cópias {#find-the-other-copies}

Seja o que for feito no event store, o mesmo pedido precisa chegar a todas as cópias:

- **Modelos de leitura.** Reconstrua-os depois que os eventos mudarem, ou apague direto as linhas da pessoa.
- **Filas de mensagens.** Uma mensagem em dead letter pode ficar semanas na fila.
- **Logs e traces.** São difíceis de editar, então mantenha os dados pessoais fora deles e guarde-os só por pouco tempo.
- **Backups.** Guarde-os por um prazo fixo, para que os dados apagados saiam com o tempo, e reaplique os apagamentos
  recentes depois de uma restauração.

## Prazos de retenção {#retention-periods}

Apagar quando pedem é metade do trabalho. A outra metade é decidir por quanto tempo você precisa de cada tipo de dado e
apagá-lo quando esse prazo acaba. Um café precisa do nome do cliente até a bebida ser entregue. As regras fiscais podem
exigir registros de vendas por anos, mas eles raramente precisam de um nome. Quando o sistema aplica prazos de
retenção, a maioria dos pedidos de apagamento não encontra mais nada para apagar.

## Onde o NCafe está {#where-ncafe-stands}

O NCafe pede uma só coisa sobre o cliente: um nome. A janela de registrar pedido chama o campo de "Customer name", com
o exemplo "e.g. Ana". O Cashier só confere que ele tenha pelo menos dois caracteres, então nada impede alguém de digitar
um nome completo. O NCafe não tem apagamento, prazo de retenção nem criptografia do nome. Ele nunca apaga sozinho um
stream, uma linha de modelo de leitura ou uma mensagem.

Estes são todos os lugares por onde o nome passa:

| Onde | O que guarda o nome |
|---|---|
| KurrentDB, Cashier | `OrderPlaced` em cada stream `order-…`, como `Customer.Name`. `$ce-order` aponta para ele. |
| RabbitMQ | `OrderPlacedMessage.CustomerName`, na fila do Barista e, se falhou, na fila de dead letters dela. |
| KurrentDB, Barista | O próprio `OrderPlaced` do Barista em cada stream `baristaOrder-…`, como `Customer`. |
| Modelos de leitura no Redis | `CustomerName` em `cashier:order` e `barista:baristaOrder`. As projeções só criam e atualizam, então todo pedido fica. |
| Atualizações ao vivo do Barista | O `Order` enviado às telas do Barista pelo SignalR tem `Customer`. Entre as duas cópias do Barista ele passa pelo Redis, que não o guarda. |
| Logs | A API do Barista registra "Received {MessageType} Message: {@Message}" em Information, com a mensagem inteira, nome incluído. |
| Traces | O span de publicação do relay e o span de recebimento do consumidor têm uma tag `message` com a mensagem inteira em texto. |
| Telas | A lista Orders do Cashier, o quadro Pickup, a página Barista e os seus avisos, como "Couldn't cancel Ana's order". |

No [Aspire](/pt-BR/run/aspire) e no [Kedgr](/pt-BR/run/kedgr), os logs e os traces vão para o painel do Aspire. No
Docker Compose nada é exportado, e os logs ficam na saída de console de cada contêiner. O NCafe não faz backups.

`OrderChargeRequested` também guarda o token de pagamento que a maquininha deu. Não é um número de cartão, mas uma
revisão de privacidade de verdade o incluiria também.

::: details Para ir mais fundo: apagar um stream exigiria antes uma mudança no código
Um link em `$ce-order` cujo stream foi apagado chega aos leitores sem evento. O relay do outbox trata isso: ele
estaciona esse link e segue em frente
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreOutboxRelay.cs)).
A projeção não tem esse caso. Ela lê o tipo do evento apontado logo de cara, então um link para um stream apagado a
faria falhar e tentar de novo, como
[Um handler de projeção num worker](/pt-BR/operations/failures#a-projection-handler-in-a-worker) descreve
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/EventStore/EventStoreProjectionService.cs)).
O NCafe nunca apaga um stream, então isso não acontece hoje.
:::

Se o NCafe fosse um café de verdade, as primeiras mudanças seriam:

1. Parar de registrar mensagens inteiras nos logs e tirar a tag `message` dos spans. Logs e traces devem levar ids, não
   nomes.
2. Deixar o nome fora dos eventos. Guardá-lo num armazenamento apagável com o id do pedido como chave, ou chamar um
   número de retirada.
3. Apagar os nomes um tempo depois da entrega, nesse armazenamento e nos modelos de leitura, e guardar logs e traces
   só por pouco tempo.

<div class="deeper">

**Para ir mais fundo:** [Por que eventos nunca são alterados](/pt-BR/concepts/event-sourcing#why-events-are-never-changed)
explica a promessa que esta página contorna, e [Segurança num sistema de verdade](/pt-BR/beyond/security) trata de quem pode
ler os dados, para começo de conversa.

</div>

## Saiba mais {#learn-more}

- GDPR, [Article 17: Right to erasure](https://gdpr-info.eu/art-17-gdpr/)
- UK ICO, [Right to erasure](https://ico.org.uk/for-organisations/uk-gdpr-guidance-and-resources/individual-rights/individual-rights/right-to-erasure/)
- Kurrent, [Deleting streams and events](https://docs.kurrent.io/server/v26.0/features/streams.html)
- Wikipedia, [Crypto-shredding](https://en.wikipedia.org/wiki/Crypto-shredding)
