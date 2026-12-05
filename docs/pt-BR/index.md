---
layout: home

hero:
  name: NCafe
  text: Aprenda microsserviços acompanhando um pedido de café
  tagline: Uma pequena cafeteria feita com .NET. Cada pedido vai do balcão ao barista e ao balcão de retirada, e cada etapa mostra uma ideia que sistemas grandes usam.
  image:
    src: /logo.svg
    alt: Logo do NCafe, uma xícara de café
  actions:
    - theme: brand
      text: Comece aqui
      link: /pt-BR/guide/what-is-ncafe
    - theme: alt
      text: Rode na sua máquina
      link: /pt-BR/run/prerequisites
    - theme: alt
      text: Ver no GitHub
      link: https://github.com/fredimachado/NCafe

features:
  - title: 1. Comece aqui
    details: O que é o NCafe, as partes que o compõem e um pedido acompanhado do balcão até o cliente. Ainda sem código.
    link: /pt-BR/guide/what-is-ncafe
    linkText: Leia a visão geral
  - title: 2. Rode o projeto
    details: Instale as ferramentas, suba tudo com um comando, faça um pedido e veja ele andar.
    link: /pt-BR/run/prerequisites
    linkText: Coloque para rodar
  - title: 3. Aprenda as ideias
    details: Event sourcing, CQRS, filas de mensagens, o outbox e idempotência, cada um explicado do zero e depois mostrado no código do NCafe.
    link: /pt-BR/concepts/microservices
    linkText: Leia os conceitos
  - title: 4. Conheça cada serviço a fundo
    details: Admin, Cashier, Barista, os workers, o gateway e a interface web. Cada endpoint, evento e mensagem, com links para o código.
    link: /pt-BR/services/admin
    linkText: Explore os serviços
  - title: Quando algo dá errado
    details: O que acontece quando o RabbitMQ ou o Redis param, como funcionam as novas tentativas e as filas de dead letters, e como apagar os dados.
    link: /pt-BR/operations/failures
    linkText: Leia sobre falhas
  - title: Referência
    details: Endpoints da API, mensagens, configurações, portas, o mapa de pastas e um glossário com todos os termos deste site.
    link: /pt-BR/reference/glossary
    linkText: Abra a referência
---

## Como este site está organizado {#how-this-site-is-organized}

O site vai do simples ao detalhado. Você pode parar em qualquer nível.

1. **Comece aqui** explica o que o NCafe faz em palavras do dia a dia. Se você for ler só quatro páginas, leia essas.
2. **Rode o projeto** coloca a cafeteria para rodar no seu computador, para você testar cada ideia enquanto lê sobre ela.
3. **Conceitos** ensina uma ideia por página. Cada página começa pela ideia em geral e depois mostra como o NCafe a usa.
4. **Os serviços** e **Referência** descrevem o código de verdade: cada endpoint, evento, mensagem e configuração.
5. **Quando algo dá errado** mostra o que o NCafe faz quando uma parte falha e como você se recupera.
6. **Além do NCafe** trata do que o NCafe escolheu não fazer e um sistema de verdade precisa, de mudar eventos com
   segurança a backups e dados pessoais. **Como contribuir** mostra como rodar as verificações e alterar o NCafe ou
   este site.

Palavras que talvez você não conheça têm um link na primeira vez que aparecem numa página. O [glossário](/pt-BR/reference/glossary)
reúne todas elas num só lugar.

Alguns diagramas são mais largos que a página e encolhem para caber. Clique em um para ver no tamanho real, e clique de
novo ou aperte Escape para fechar.

## Leia como livro {#read-it-as-a-book}

Todas as páginas deste site também estão num livro em PDF, organizado para ser lido do começo ao fim, com sumário,
números de página e links entre os capítulos. Baixe a versão mais recente:

- [NCafe, em português do Brasil (PDF)](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-pt-BR.pdf)
- [NCafe, em inglês (PDF)](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-en.pdf)

O site é sempre o mais novo. O livro é publicado a partir dele de tempos em tempos, e a página de créditos diz qual
versão você tem.

## Um pedido, do balcão à retirada {#one-order-from-counter-to-pickup}

![Um pedido vai da página Cashier, passando pela Cashier API, pelo KurrentDB, pelo relay do outbox e pelo RabbitMQ, até o Barista, e depois volta para o Cashier e para a página Pickup](/images/ncafe-order-to-pickup.svg)

A animação roda sozinha. [Acompanhe um pedido](/pt-BR/guide/order-flow) mostra cada passo em detalhe.
