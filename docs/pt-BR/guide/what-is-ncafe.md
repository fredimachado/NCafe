# O que é o NCafe?

::: tip Em resumo
O NCafe é uma cafeteria de mentira escrita em .NET. Ele recebe pedidos, cobra o pagamento, prepara as bebidas e as
entrega, e faz cada uma dessas tarefas em um programa separado. Ele existe para você aprender como esses programas
trabalham juntos, lendo e rodando um exemplo pequeno e completo.
:::

## Uma cafeteria como sistema de software {#a-cafe-as-a-software-system}

Pense no que acontece quando você compra um café.

1. Alguém montou o cardápio: quais bebidas existem e quanto custam.
2. No balcão, o **caixa** anota o seu pedido e o seu nome, e recebe o pagamento.
3. O **barista** lê o pedido, prepara a bebida e a coloca no balcão.
4. Alguém chama o seu nome e **entrega a bebida a você**.

O caixa não fica parado esperando a sua bebida ficar pronta. Ele atende o próximo cliente enquanto o barista trabalha.
O barista também não pede permissão ao caixa a cada passo. Cada pessoa faz o seu trabalho, e elas trocam pequenos
recados: "um latte para o Sam", "o latte do Sam está pronto".

O NCafe copia isso. Ele tem um programa para cada tarefa:

| Programa | Tarefa na cafeteria | O que você faz na página dele |
|---|---|---|
| **Admin** | Monta o cardápio | Cria, edita e apaga produtos |
| **Cashier** | Cuida do balcão | Monta um pedido, recebe o pagamento, cancela, reembolsa, pede para refazer |
| **Barista** | Prepara as bebidas | Vê os pedidos abertos, começa e conclui cada um |
| **Pickup** (parte do Cashier) | Entrega as bebidas | Vê os pedidos prontos pelo nome, entrega cada um |

Esses programas rodam separados e trocam mensagens entre si, do mesmo jeito que o caixa e o barista trocam recados.
Esse jeito de construir software se chama [microsserviços](https://en.wikipedia.org/wiki/Microservices). Cada programa
é um **serviço**.

![O app web do NCafe em uso: criar e editar um produto, fazer e pagar o pedido do Sam, começar e concluir o pedido no Barista, entregar no Pickup](/images/ncafe-in-action.gif)

## Por que uma cafeteria? {#why-a-cafe}

Em 2004, Gregor Hohpe escreveu um artigo curto,
[Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html)
("Sua cafeteria não usa two-phase commit"). Ele percebeu que uma cafeteria movimentada já resolve problemas com os quais
os sistemas de software sofrem:

- O caixa e o barista trabalham cada um no seu ritmo. O caixa nunca espera uma bebida ficar pronta. Em software, isso
  se chama [mensageria assíncrona](https://en.wikipedia.org/wiki/Asynchronous_communication).
- O seu nome no copo liga o seu pedido à sua bebida. Em software, isso se chama
  [identificador de correlação](https://www.enterpriseintegrationpatterns.com/patterns/messaging/CorrelationIdentifier.html)
  (correlation identifier).
- Quando algo dá errado, a cafeteria escolhe uma solução sensata. Ela joga fora uma bebida errada (uma baixa, ou
  write-off), faz de novo (uma nova tentativa, ou retry) ou devolve o seu dinheiro (uma compensação).

O NCafe implementa cada uma dessas situações. Ele se inspira muito no projeto
[microcafe](https://github.com/rbanks54/microcafe), de Richard Banks, e na palestra dele
[Architecting Microservices in .NET](https://www.slideshare.net/rbanks54/architecting-microservices-in-net).

## O que você pode aprender com ele {#what-you-can-learn-from-it}

Cada ideia abaixo tem a sua própria página em **Conceitos**. Você ainda não precisa conhecer nenhuma delas.

- [Microsserviços](/pt-BR/concepts/microservices): dividir um sistema em serviços pequenos, cada um dono dos seus dados.
- [Event sourcing](/pt-BR/concepts/event-sourcing): guardar tudo o que aconteceu, em vez de só o estado mais recente.
- [CQRS](/pt-BR/concepts/cqrs): usar um modelo para alterar os dados e outro, diferente, para lê-los.
- [Mensageria com RabbitMQ](/pt-BR/concepts/messaging): serviços que conversam por um message broker em vez de chamar
  uns aos outros diretamente.
- [O outbox](/pt-BR/concepts/outbox): nunca perder uma mensagem, mesmo quando o broker está fora do ar.
- [Duplicatas e idempotência](/pt-BR/concepts/idempotency): tratar a mesma mensagem duas vezes sem fazer o trabalho duas
  vezes.
- [Versões e conflitos](/pt-BR/concepts/concurrency): impedir que duas telas sobrescrevam uma à outra.
- [Atualizações ao vivo](/pt-BR/concepts/real-time): enviar os pedidos novos para a tela do barista no momento em que
  chegam.
- [Observabilidade](/pt-BR/concepts/observability): acompanhar um pedido por todos os serviços com traces e logs.

## O que o NCafe não é {#what-ncafe-is-not}

O NCafe é código de exemplo. O autor o criou como um sandbox para praticar essas ideias, e ele foi escrito para ser lido.

- **Não há login.** Qualquer pessoa que consiga abrir as páginas pode usar todas as telas. A autenticação ficou de fora
  de propósito, porque ela acrescentaria muito código sem ensinar nada sobre as ideias acima.
  [Segurança num sistema de verdade](/pt-BR/beyond/security) diz o que um sistema de verdade acrescentaria.
- **O pagamento é falso.** Um gateway de pagamento é o serviço externo que cobra um cartão. O Cashier usa um falso,
  embutido no próprio serviço. Ele aprova todos os cartões, menos um cartão de teste que ele recusa de propósito. Um
  segundo cartão de teste é aprovado, mas o primeiro reembolso dele falha. Com um terceiro, a primeira cobrança falha
  como se o gateway estivesse fora de alcance. Nenhum dinheiro de verdade se move.
- **Ele não é um modelo para um sistema novo.** O NCafe é dividido em serviços desde o início porque praticar
  microsserviços, e os problemas que eles trazem, é o objetivo. Para um sistema de verdade, o autor recomenda começar
  com um monolito modular e dividir depois, só onde valer a pena.
  [Por qual começar](/pt-BR/concepts/microservices#which-to-start-with) compara os dois.
- **Os dados podem ser descartados.** O NCafe não migra dados antigos. Quando o formato dos dados muda, você apaga tudo
  e começa de novo. [Apague e reconstrua os dados](/pt-BR/operations/reset) mostra como.

## Para onde ir agora {#where-to-go-next}

- [O panorama geral](/pt-BR/guide/big-picture) mostra os programas que formam o NCafe e como eles se conectam.
- [Acompanhe um pedido](/pt-BR/guide/order-flow) leva um café por todo o sistema.
- Se você prefere experimentar primeiro, vá para [O que instalar](/pt-BR/run/prerequisites).
