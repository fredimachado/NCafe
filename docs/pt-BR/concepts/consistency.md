# Consistência eventual

::: tip Em resumo
Algumas coisas no NCafe estão sempre atualizadas, e outras alcançam a mudança um instante depois. Esta página explica
onde fica essa linha. Um pedido ou um produto é a unidade que está sempre certa, e toda cópia dele em outro lugar fica
certa com o tempo. Ela mostra como cada tela ainda mostra as suas próprias mudanças na hora, e por que o NCafe não
consegue impedir que dois produtos se chamem "Latte".
:::

## A comanda e o quadro {#the-order-slip-and-the-board}

No balcão de um café, cada pedido tem uma comanda. Quando o caixa escreve "pago" na comanda do Sam, quem pegar essa
comanda vê "pago". Existe uma comanda e uma caneta, então não há momento em que a comanda diga duas coisas.

O quadro de retirada na parede é diferente. Alguém copia das comandas para o quadro quando tem um tempinho. Por alguns
segundos depois que o Sam paga, o quadro ainda pode mostrar o pedido dele como não pago. Logo vai dizer "pago", desde
que ninguém pare de copiar.

Esses são os dois tipos de "atualizado":

- **Consistência forte.** Toda leitura depois de uma escrita vê essa escrita. A comanda funciona assim. A
  [Wikipedia](https://en.wikipedia.org/wiki/Strong_consistency) tem a versão formal.
- **Consistência eventual.** Uma leitura pode devolver dados antigos por um tempo, mas, se as escritas pararem, toda
  cópia chega ao mesmo estado mais recente. O quadro funciona assim.
  [Projeções e modelos de leitura](/pt-BR/concepts/projections#what-lag-means-for-screens) explica o atraso em si e
  quanto ele dura.

Consistência forte em todo lugar significaria atualizar todas as cópias antes de qualquer escrita terminar. Aí uma
cópia lenta ou quebrada pararia todas as escritas. A consistência eventual deixa cada parte trabalhar sozinha, e em
troca todo leitor precisa lidar com dados de um instante atrás.

## O agregado é a fronteira de consistência {#the-aggregate-is-the-consistency-boundary}

No NCafe, um pedido ou um produto é um [stream](/pt-BR/concepts/event-sourcing) de eventos, protegido por um
**agregado**, o objeto que verifica as regras dele. Dentro dessa fronteira, tudo tem consistência forte:

- Um comando carrega o agregado direto do KurrentDB, o event store, lendo o stream inteiro. Ele nunca lê uma cópia,
  então sempre decide com base no estado mais recente.
- Ele só grava eventos novos se o stream não mudou desde que o carregou.
  [Versões e conflitos](/pt-BR/concepts/concurrency) mostra essa verificação de **concorrência otimista**. Duas escritas
  no mesmo pedido nunca ganham as duas.

Então qualquer regra que precise só dos eventos de um pedido sempre vale. Por exemplo, `Order.HandOver` recusa entregar
um pedido não pago, e o pagamento e a entrega vivem no mesmo stream. Nenhuma questão de tempo deixa passar uma bebida
não paga.

Entre dois agregados não existe essa garantia. Dois produtos são dois streams, e nada escreve nos dois de uma vez. Uma
regra que abrange muitos agregados só pode ser verificada numa cópia, e cópias ficam atrasadas. Por isso o
[domain-driven design](https://martinfowler.com/bliki/DDD_Aggregate.html) pede que você desenhe os agregados em volta
das regras que precisam valer sempre. O que precisa ser verdade de imediato fica dentro de uma fronteira só.

## O que o NCafe mantém consistente só com o tempo {#what-ncafe-keeps-consistent-only-eventually}

Tudo o que fica fora de um stream é uma cópia, e toda cópia alcança a mudança depois:

```mermaid
flowchart LR
  C["Comando"] -- "grava" --> S[("Stream no KurrentDB<br/>sempre atual")]
  S -- "projeção" --> R[("Modelo de leitura no Redis")]
  S -- "relay do outbox" --> MQ{{"RabbitMQ"}}
  MQ --> O["Cópia do outro serviço"]
```

| Cópia | De quê | Atualizada por | O que você pode ver enquanto isso |
|---|---|---|---|
| `admin:product`, `cashier:order`, `barista:baristaOrder` | Os streams do próprio serviço | A [projeção](/pt-BR/concepts/projections) no worker dele | Uma lista que ainda não mostra uma escrita |
| `cashier:product`, o cardápio do Cashier | Os produtos do Admin | O relay do outbox, o RabbitMQ e o consumidor do Cashier | Um produto novo que ainda não aparece no cardápio do Cashier. Um produto que o Admin acabou de excluir ainda pode entrar num carrinho |
| As comandas do Barista | Os pedidos feitos, cancelados e refeitos no Cashier | O relay do Cashier e o RabbitMQ | Um pedido feito que ainda não está na página do Barista. Um pedido cancelado que um barista ainda pode começar |
| O status do pedido no Cashier | O progresso do Barista | O relay do Barista, o RabbitMQ e a projeção do Cashier | Um pedido mostrado como Placed enquanto a bebida está sendo feita |

Cada um desses casos é tratado. O [catálogo](/pt-BR/services/cashier/catalog) do Cashier fica com a versão mais alta
do produto, e uma linha que já está num carrinho mantém o preço. O Barista e o Cashier ignoram mensagens atrasadas ou
repetidas, como [Duplicatas e idempotência](/pt-BR/concepts/idempotency) mostra. O progresso de um pedido cancelado
não muda nada, porque aquela bebida é dada como perda.

## Ler as próprias escritas {#read-your-own-writes}

O atraso importa mais para quem acabou de fazer a mudança. Se o caixa recebe o pagamento do Sam e a lista ainda diz
"Unpaid", ele vai tentar de novo. A garantia que resolve isso se chama
[read-your-writes](https://jepsen.io/consistency/models/read-your-writes) (ler as próprias escritas): depois que você
escreve, as suas próprias leituras nunca mostram o estado de antes da sua escrita. Ela não diz nada sobre as telas de
outras pessoas.

Os modelos de leitura do NCafe não dão essa garantia, então cada tela a dá ao seu próprio usuário. O segredo é que a
maioria dos comandos responde com a nova versão, a posição do último evento no stream. A tela guarda o que acabou de
fazer até o modelo de leitura chegar a essa versão:

- **Carrinho.** O carrinho nunca lê um modelo de leitura. Cada resposta traz a próxima versão, e fazer o pedido
  responde com a versão e o total, que abrem a janela de pagamento na hora.
- **Pedidos do Cashier.** Depois de um pagamento, cancelamento, reembolso ou remake, a página guarda a resposta com
  `recordAnswer` em
  [`orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/orders.ts). Ela
  mostra os campos que essa escrita mudou, como o status de pagamento, por cima da linha mais antiga, até uma linha
  buscada chegar à versão da resposta.
- **Admin.** Uma edição espera até a versão do produto chegar à da resposta. Uma criação responde sem corpo, então a
  página espera até aparecer um produto com aquele nome e um id que ela não conhecia. Uma exclusão esconde o produto até
  a lista parar de mostrá-lo.
- **Pickup.** Um pedido entregue continua escondido enquanto o modelo de leitura ainda o lista na versão antiga.
- **Barista.** A página guarda um ledger dos próprios cliques e das atualizações que o servidor envia.
  [Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board) explica passo a passo.

Isso vale só na aba do navegador que fez a mudança. Outra aba, ou a tela de outra pessoa, vê a mudança quando o modelo
de leitura alcança. A página do Barista é a exceção, porque a API envia cada mudança para todos os quadros abertos. Um
pedido recém-feito também espera o modelo de leitura. Ele aparece na lista Orders na primeira recarga depois que a
projeção o gravou.

::: details Para ir mais fundo: outras formas de ler as próprias escritas
O NCafe guarda a resposta no navegador. Outros sistemas usam uma destas:

- **Ler do lado da escrita.** Depois de uma escrita, carregar o agregado do seu stream em vez do modelo de leitura.
  Isso está sempre atual, mas custa uma leitura do stream inteiro e só funciona para um item, não para uma lista.
- **Esperar a posição.** O comando devolve a posição do seu evento, e a consulta espera até o checkpoint da projeção
  passar dela. O NCafe guarda esse checkpoint, mas as consultas dele não esperam por ele.
- **Tokens de sessão.** Alguns bancos de dados entregam ao cliente um token depois de cada escrita e fazem as leituras
  seguintes com esse token esperarem a réplica alcançar. A
  [consistência de sessão](https://learn.microsoft.com/azure/cosmos-db/consistency-levels#session-consistency) do Azure
  Cosmos DB funciona assim.
:::

## Unicidade entre agregados {#uniqueness-across-aggregates}

Um cardápio com duas bebidas chamadas "Latte" confunde todo mundo. Parece uma regra simples: dois produtos não podem
ter o mesmo nome. No NCafe, nada garante isso.

O handler `CreateProduct` do Admin cria um id novo com `Guid.NewGuid()`, monta um `Product` e o salva. `Product`
verifica que o nome não está vazio e tem no máximo 100 caracteres, e mais nada. Uma edição também pode renomear um
produto para um nome que outro produto já tem. A web UI tem até um teste para isso, "waits for the newly created
product even when the name already exists".
([código](https://github.com/fredimachado/NCafe/blob/main/src/Admin/NCafe.Admin.Domain/Commands/CreateProduct.cs))

A regra é difícil porque abrange todos os produtos. Cada produto é o seu próprio agregado, e um agregado só vê o
próprio stream. Consultar antes o modelo de leitura `admin:product` também não resolve. Duas pessoas podem criar "Latte"
no mesmo instante, as duas não veem nenhum Latte na lista, e as duas conseguem. Uma criação também pode chegar um
instante depois de outra, antes de a projeção gravar a primeira.

Estas são as respostas de costume:

- **Reservar o nome primeiro.** Gravar a reserva num lugar que consiga recusar uma segunda reserva, e depois criar o
  produto. No KurrentDB isso pode ser um stream por nome, como `productName-latte`, gravado com a expectativa de que
  ele ainda não exista. O Barista já usa essa verificação `NoStream` para registrar cada pedido uma vez só. A gravação
  é atômica, então só uma reserva ganha. O problema é que a reserva e o produto são duas escritas. Se o produto nunca
  for criado, o nome fica preso até algo liberá-lo, e renomear precisa reservar o nome novo e liberar o antigo.
- **Um índice único em outro armazenamento.** Uma tabela de banco de dados com uma restrição de unicidade no nome faz o
  mesmo trabalho. Ela tem o mesmo problema das duas escritas e acrescenta um armazenamento que precisa de backup e de
  ficar em sincronia com os eventos.
- **Aceitar e detectar depois.** Deixar as duplicatas acontecerem e fazer uma projeção percebê-las e sinalizá-las para
  uma pessoa: "dois produtos se chamam Latte". Isso custa pouco e serve para regras em que uma duplicata faz pouco
  estrago e é rara.
- **Perguntar se a regra importa.** O Cashier e o Barista usam ids de produto, nunca nomes, então dois Lattes não
  quebram nada no código. Talvez o café queira um Latte pequeno e um Latte grande. Udi Dahan defende, em
  [Race Conditions Don't Exist](https://udidahan.com/2010/08/31/race-conditions-dont-exist/), que uma regra assim
  muitas vezes esconde uma pergunta de negócio que vale fazer antes.

::: details Para ir mais fundo: uma criação repetida também gera uma duplicata
A API do Admin cria o id do produto, e a criação responde sem id. Se a resposta se perder, por exemplo porque a rede
cai depois que o evento foi gravado, a pessoa vê um erro e clica em Create product de novo. Agora há dois produtos com o
mesmo nome e ids diferentes. Se o navegador criasse o id e o enviasse, uma repetição poderia gravar com `NoStream` e falhar,
do jeito que o Barista trata um `OrderPlacedMessage` repetido.
:::

O NCafe é uma demo, e um nome de produto duplicado custa no máximo um caixa confuso, então ele aceita duplicatas. Um
sistema real que precisasse da regra provavelmente reservaria o nome num stream próprio primeiro, porque o NCafe já
usa essa verificação em outro lugar e ela não precisa de armazenamento novo. Ele também tiraria os espaços das pontas
e ignoraria maiúsculas, para que "Latte" e "latte " contem como o mesmo nome.

<div class="deeper">

**Para ir mais fundo:** [Versões e conflitos](/pt-BR/concepts/concurrency) mostra a verificação que protege cada
agregado, e [Sagas](/pt-BR/concepts/sagas) mostra como coordenar um trabalho que abrange vários agregados ou serviços.

</div>

## Saiba mais {#learn-more}

- Werner Vogels, [Eventually Consistent - Revisited](https://www.allthingsdistributed.com/2008/12/eventually_consistent.html)
- Jepsen, [Consistency models](https://jepsen.io/consistency)
- Vaughn Vernon, [Effective Aggregate Design](https://www.dddcommunity.org/library/vernon_2011/)
- Udi Dahan, [Race Conditions Don't Exist](https://udidahan.com/2010/08/31/race-conditions-dont-exist/)
