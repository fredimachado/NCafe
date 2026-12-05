# Microsserviços

::: tip Em resumo
Um microsserviço é um programa pequeno que faz um trabalho, é dono dos próprios dados e só conversa com outros
serviços por mensagens ou APIs combinadas. O NCafe tem três: Admin, Cashier e Barista. Esta página explica por que
você dividiria um sistema assim, quanto isso custa e as regras que o NCafe segue para manter os serviços independentes.
:::

## Um programa ou vários? {#one-program-or-many}

O jeito mais simples de construir o café seria um programa com um banco de dados. O cardápio, os pedidos e a fila do
barista seriam tabelas do mesmo banco, e qualquer parte do código poderia ler qualquer tabela. Isso se chama
[monolito](https://en.wikipedia.org/wiki/Monolithic_application), e para a maioria dos sistemas pequenos é a escolha
certa.

Os problemas começam quando o sistema e o time crescem:

- Uma mudança no código do cardápio obriga a testar e publicar o programa inteiro, inclusive a parte do barista.
- Se a tela do barista ficar sobrecarregada, você só consegue rodar mais cópias do programa inteiro, não só da parte
  ocupada.
- Qualquer código lê qualquer tabela, então com o tempo tudo depende de tudo. Mudar uma tabela quebra código que você
  nem sabia que existia.

[Microsserviços](https://en.wikipedia.org/wiki/Microservices) dividem o sistema seguindo as linhas do negócio. Cada
serviço tem o próprio código, os próprios dados e a própria publicação. A divisão do NCafe segue as pessoas do café:

| Serviço | É dono de | Roda como |
|---|---|---|
| [Admin](/pt-BR/services/admin) | Os produtos: nome, descrição, preço | Uma API, um worker |
| [Cashier](/pt-BR/services/cashier/) | Os pedidos do jeito que o balcão vê: carrinho, pagamento, cancelamento, reembolso, remake, retirada. Também a própria cópia do cardápio. | Uma API, um worker |
| [Barista](/pt-BR/services/barista/) | As comandas a preparar: o que fazer, se já começou, se já terminou | Duas cópias da API, um worker |

O Barista roda com duas cópias para mostrar como duas instâncias de um serviço dividem o trabalho: uma fila, um modelo
de leitura e atualizações ao vivo passadas entre elas pelo Redis. Admin e Cashier rodam uma cópia cada. Com
microsserviços, você escolhe o número de cópias de cada serviço separadamente.

## Bounded contexts: a mesma palavra, significados diferentes {#bounded-contexts-the-same-word-different-meanings}

Para o Cashier, um pedido é um carrinho que vira um pedido feito, é pago e é entregue. Para o Barista, um pedido é uma
comanda: itens a preparar e o nome de um cliente para chamar. O Barista não sabe nada de pagamentos, e o quadro dele
não mostra preços.

O [domain-driven design](https://en.wikipedia.org/wiki/Domain-driven_design) chama cada uma dessas áreas de
[bounded context](https://martinfowler.com/bliki/BoundedContext.html) (contexto delimitado), uma fronteira dentro da
qual uma palavra tem um significado exato. No NCafe cada serviço é um bounded context, e cada um tem os próprios tipos
para a mesma ideia. Um [agregado](/pt-BR/concepts/event-sourcing#aggregates-the-object-that-guards-one-stream) é o objeto
no código que guarda as regras e o histórico de um pedido:

- O agregado do Cashier é `Order`
  ([código](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Domain/Entities/Order.cs)).
- O agregado do Barista é `BaristaOrder`
  ([código](https://github.com/fredimachado/NCafe/blob/main/src/Barista/NCafe.Barista.Domain/Entities/BaristaOrder.cs)).

Até as mensagens são declaradas duas vezes. O Cashier tem o próprio record `OrderPlacedMessage` e o Barista tem o dele,
cada um na sua pasta `Messages`. Nenhuma biblioteca compartilhada liga os dois. Um
[teste de contrato](/pt-BR/concepts/contract-testing) verifica se os dois continuam de acordo.

## A regra de integração {#the-integration-rule}

O NCafe segue uma regra à risca:

> Um serviço só lê e escreve nos próprios streams e nas próprias chaves do Redis. Tudo o que passa entre serviços é uma
> mensagem de integração no RabbitMQ.

Dá para ver a regra nos dados:

- Os eventos de cada serviço ficam nos próprios [streams](/pt-BR/concepts/event-sourcing) no KurrentDB: `product-…`
  para o Admin, `order-…` para o Cashier, `baristaOrder-…` para o Barista.
- Os modelos de leitura de cada serviço, os dados preparados para as telas dele, ficam sob o próprio prefixo de chave
  no Redis: `admin:`, `cashier:` e `barista:`. O prefixo é a configuração `ReadModels:KeyPrefix` no
  `appsettings.json` de cada API e de cada worker.

Então como o Cashier conhece o cardápio? Ele guarda a própria cópia. O Admin publica `ProductCreatedMessage`,
`ProductChangedMessage` e `ProductDeletedMessage`, e o Cashier guarda o que precisa delas em `cashier:product`.
[Catálogo de produtos](/pt-BR/services/cashier/catalog) explica como essa cópia se mantém correta.

```mermaid
flowchart LR
  subgraph Admin
    AK[("streams de produto")]
  end
  subgraph Cashier
    CK[("streams de pedido")]
    CP[("cashier:product")]
  end
  subgraph Barista
    BK[("streams de baristaOrder")]
  end
  Admin -- "mensagens de produto" --> Cashier
  Cashier -- "pedido feito, cancelado, refeito" --> Barista
  Barista -- "preparo iniciado, pronto" --> Cashier
```

::: details Para ir mais fundo: por que não deixar o Cashier ler os streams do Admin direto?
Uma versão antiga do NCafe fazia exatamente isso. O Cashier assinava o stream `$ce-product` do Admin no KurrentDB.
Funcionava, mas quebrava a regra. O NCafe passou a usar mensagens por estes motivos:

- Os eventos do Admin continuam privados. O mapper de outbox do Admin decide o que é público, e o teste de contrato fixa
  esse formato. O Admin pode renomear ou dividir os próprios eventos sem quebrar o Cashier.
- Cada consumidor ganha a própria fila durável, a própria fila de dead letters e a própria política de retry. Ler um
  stream direto não dá nada disso.
- O Cashier não depende do armazenamento, dos nomes de stream nem dos tipos de evento do Admin, então qualquer um dos
  lados pode trocar o event store ou o schema sozinho.
- Cashier e Barista já conversam pelo RabbitMQ, então todo o tráfego entre serviços usa um só transporte.
:::

Hoje só a revisão de código garante essa regra. [Segurança num sistema de verdade](/pt-BR/beyond/security) mostra como
o broker e o Redis também poderiam garanti-la.

## Conversar sem esperar {#talking-without-waiting}

Os serviços do NCafe nunca chamam as APIs uns dos outros. Eles mandam mensagens pelo
[RabbitMQ](/pt-BR/concepts/messaging), e quem envia não espera resposta. Quando o Cashier faz um pedido, ele não sabe
nem quer saber se o Barista está rodando. A mensagem espera na fila do Barista até uma cópia do Barista pegá-la.

É o que faz a cafeteria de Gregor Hohpe. O caixa escreve o pedido no copo e segue em frente. Isso também significa que
cada serviço pode ser parado, reiniciado ou escalado sem que os outros percebam, tirando as mensagens que chegam um
pouco depois.

[Sagas](/pt-BR/concepts/sagas) explica como um processo que atravessa serviços funciona sem uma transação
compartilhada. [Chamar outro serviço diretamente](/pt-BR/beyond/calling-services) mostra o que acrescentar quando um
serviço precisa esperar uma resposta.

## Quanto custa {#what-it-costs}

Microsserviços não são de graça. O NCafe mostra os custos com a mesma clareza que os benefícios:

- **Mais peças em movimento.** Em vez de um programa e um banco de dados, você roda três APIs, três workers, um gateway,
  uma web UI, KurrentDB, RabbitMQ e Redis. Ferramentas como o [Aspire](/pt-BR/run/aspire) e a
  [observabilidade](/pt-BR/concepts/observability) existem para deixar isso administrável.
- **Os dados são copiados e ficam atrasados.** O cardápio do Cashier é uma cópia do cardápio do Admin, e fica um
  instante atrás. As telas precisam lidar com dados que têm
  [consistência eventual](https://en.wikipedia.org/wiki/Eventual_consistency).
- **Mensagens podem chegar duas vezes ou fora de ordem.** Todo handler precisa ser
  [idempotente](/pt-BR/concepts/idempotency), e todo serviço precisa aceitar mensagens em qualquer ordem.
- **As falhas são parciais.** Um serviço pode estar fora do ar enquanto os outros rodam.
  [Quando algo dá errado](/pt-BR/operations/failures) descreve o que o NCafe faz em cada caso.

Para um café de verdade desse tamanho, um monolito seria mais simples. O NCafe é dividido de propósito, para você ver
esses problemas e as soluções deles numa base de código pequena.

[Onde dividir os serviços](/pt-BR/beyond/boundaries) mostra como escolher as linhas entre os serviços e os sinais de
que elas foram traçadas no lugar errado.

## Para saber mais {#learn-more}

- Martin Fowler e James Lewis, [Microservices](https://martinfowler.com/articles/microservices.html)
- Martin Fowler, [MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html)
- Microsoft, [.NET microservices architecture guide](https://learn.microsoft.com/dotnet/architecture/microservices/)
- Gregor Hohpe, [Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
