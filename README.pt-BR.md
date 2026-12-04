# <img src="images/logo.svg?raw=true" alt="Logo" width="28" /> NCafe

<img src="docs/public/flags/us.svg" alt="" width="21" height="15" /> [English](README.md) | <img src="docs/public/flags/br.svg" alt="" width="21" height="15" /> **Português (Brasil)**

Uma pequena cafeteria feita com microsserviços em .NET, para aprender. Os pedidos vão do caixa para o barista e depois
para o balcão de retirada, e cada etapa mostra uma ideia que sistemas grandes usam: event sourcing, CQRS, mensageria com
RabbitMQ, o padrão outbox, handlers idempotentes e concorrência otimista.

**Leia a documentação: [fredimachado.github.io/NCafe/pt-BR](https://fredimachado.github.io/NCafe/pt-BR/)**

O site começa pela visão geral, em palavras simples, e vai tão fundo quanto você quiser: uma página por conceito, uma
página por serviço e uma referência completa. Ele não exige que você já conheça essas ideias.

As mesmas páginas também existem como um livro em PDF, para ler offline ou do começo ao fim:
[baixe a versão mais recente do livro em português](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-pt-BR.pdf), ou
[em inglês](https://github.com/fredimachado/NCafe/releases/latest/download/NCafe-en.pdf).

## Como um pedido flui

![Um pedido vai da página Cashier, passando pela API do Cashier, pelo KurrentDB, pelo relay do outbox e pelo RabbitMQ, até o Barista, e depois volta para o Cashier e para a página Pickup](images/ncafe-order-to-pickup.svg)

[Acompanhe um pedido](https://fredimachado.github.io/NCafe/pt-BR/guide/order-flow) mostra o caminho passo a passo, e
também o que acontece em um cancelamento, em um remake e quando o broker cai.

## Rode o NCafe

Você precisa do [SDK do .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0), do
[Node.js 24](https://nodejs.org/), do [Docker](https://docs.docker.com/get-started/get-docker/) e da
[CLI do Aspire](https://aspire.dev). Com o Docker rodando, a partir da raiz do repositório:

```sh
aspire run
```

O Aspire sobe o KurrentDB, o RabbitMQ, o Redis, as três APIs (o Barista roda duas vezes), os três workers, o gateway e a
web UI, e mostra um link para o painel dele. Abra o endpoint `web-ui` por lá. Aperte Ctrl+C para parar tudo.

[Rode com o Aspire](https://fredimachado.github.io/NCafe/pt-BR/run/aspire) explica o que sobe e em que ordem. Para rodar
com o Docker Compose, ou para subir cada parte por conta própria, comece por
[O que instalar](https://fredimachado.github.io/NCafe/pt-BR/run/prerequisites). Para publicar o NCafe no seu próprio
servidor, veja [Publique com o Berthy](https://fredimachado.github.io/NCafe/pt-BR/run/berthy).
[Experimente](https://fredimachado.github.io/NCafe/pt-BR/run/try-it) é um passeio guiado pelas telas.

![O NCafe em uso: criar e editar um produto, fazer e pagar o pedido do Sam, começar e concluir o pedido no Barista, entregar no Pickup](images/ncafe-in-action.gif?raw=true)

## Stack de tecnologia

.NET 11 com minimal APIs do ASP.NET Core, .NET Aspire, YARP, KurrentDB (o event store), RabbitMQ, Redis, SignalR,
OpenTelemetry e uma web UI em React 19 feita com Vite, Tailwind CSS e shadcn/ui. Os testes usam xUnit, Testcontainers,
Pact e Vitest. A página [Stack de tecnologia](https://fredimachado.github.io/NCafe/pt-BR/reference/tech-stack) lista
todas as versões.

## Para onde ir agora

| Se você quer | Leia |
|---|---|
| Entender o que é o NCafe e como as partes se encaixam | [Comece aqui](https://fredimachado.github.io/NCafe/pt-BR/guide/what-is-ncafe) |
| Aprender uma ideia de cada vez | [Conceitos](https://fredimachado.github.io/NCafe/pt-BR/concepts/microservices) |
| Ver como um serviço funciona no código | [Os serviços](https://fredimachado.github.io/NCafe/pt-BR/services/admin) |
| Encontrar um endpoint, uma mensagem, uma configuração ou uma porta | [Referência](https://fredimachado.github.io/NCafe/pt-BR/reference/messages) |
| Se recuperar de uma falha ou apagar os dados | [Quando algo dá errado](https://fredimachado.github.io/NCafe/pt-BR/operations/failures) |
| Rodar os testes e as verificações, ou mudar um contrato de mensagem | [Como contribuir](https://fredimachado.github.io/NCafe/pt-BR/contributing/checks) |

O código do site está em [`docs/`](docs). Para ver o site na sua máquina, rode `npm ci` e `npm run dev` nessa pasta.

## Créditos

O NCafe se inspira muito no [microcafe](https://github.com/rbanks54/microcafe) de Richard Banks e na palestra dele
[Architecting Microservices in .NET](https://www.slideshare.net/rbanks54/architecting-microservices-in-net). A própria
cafeteria vem do artigo de Gregor Hohpe
[Your Coffee Shop Doesn't Use Two-Phase Commit](https://www.enterpriseintegrationpatterns.com/ramblings/18_starbucks.html).

Este é um código de exemplo: um lugar para praticar ideias de microsserviços. Não há login, os pagamentos são de
mentira, e os dados podem ser apagados a qualquer momento.
