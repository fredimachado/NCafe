# As ideias em palavras simples

::: tip Em resumo
O NCafe usa cerca de vinte ideias que aparecem o tempo todo em sistemas grandes. Esta página explica cada uma em
poucas frases, com um exemplo da cafeteria, e aponta para a página que vai mais fundo. Leia uma vez, de cima a baixo.
Volte aqui quando uma palavra em outra página não for familiar.
:::

## Dividindo a cafeteria em serviços {#splitting-the-cafe-into-services}

**Serviço.** Um programa que faz uma tarefa e roda sozinho. O NCafe tem três: Admin (o cardápio), Cashier (o balcão)
e Barista (as bebidas). Montar um sistema a partir de muitos serviços pequenos se chama
[microsserviços](https://en.wikipedia.org/wiki/Microservices).
→ [Microsserviços](/pt-BR/concepts/microservices)

**Bounded context (contexto delimitado).** A parte do negócio pela qual um serviço é responsável, com as suas próprias
palavras e regras. Para o Cashier, "pedido" significa um carrinho, um pagamento e uma retirada. Para o Barista, é só uma
comanda para preparar. Cada serviço tem a sua própria ideia de pedido. O termo vem do
[domain-driven design](https://en.wikipedia.org/wiki/Domain-driven_design).
→ [Microsserviços](/pt-BR/concepts/microservices)

**API.** O conjunto de endereços web que um serviço atende, como `POST /orders/place`. A interface web os chama por
[HTTP](https://developer.mozilla.org/docs/Web/HTTP/Overview), o mesmo protocolo que o seu navegador usa para carregar
páginas.
→ [APIs HTTP](/pt-BR/concepts/http-apis)

**Gateway.** Uma única porta de entrada para todas as APIs. A interface web só conhece o endereço do gateway, e o
gateway encaminha cada requisição para o serviço certo.
→ [Gateway](/pt-BR/services/gateway)

## Guardando o que aconteceu {#storing-what-happened}

**Evento.** Um fato sobre algo que já aconteceu, com nome no passado: `OrderPlaced`, `OrderPaid`, `ProductDeleted`.
Depois de guardado, um evento nunca é alterado nem apagado.
→ [Event sourcing](/pt-BR/concepts/event-sourcing)

**Stream.** A lista de eventos de uma coisa, em ordem. O pedido do Sam tem o seu próprio stream: `OrderCreated`,
`OrderItemAdded`, `OrderPlaced`, `OrderChargeRequested`, `OrderPaid` e assim por diante.
→ [Event sourcing](/pt-BR/concepts/event-sourcing)

**Event sourcing.** Guardar os streams de eventos como o registro da verdade, em vez de uma linha de tabela com os
valores mais recentes. Para saber o estado atual do pedido do Sam, o serviço lê o stream e reaplica os eventos em ordem.
Um extrato bancário funciona do mesmo jeito. O seu saldo é a soma de todas as linhas.
→ [Event sourcing](/pt-BR/concepts/event-sourcing)

**Agregado.** O objeto no código que é dono de um stream e das regras dele, por exemplo um `Order`. Você pede para ele
fazer algo ("faça o pedido"), ele confere as regras ("não se o carrinho estiver vazio") e registra eventos novos.
→ [Event sourcing](/pt-BR/concepts/event-sourcing)

## Lendo dados rapidamente {#reading-data-quickly}

**Comando e consulta.** Um comando pede ao sistema para mudar algo ("faça este pedido"). Uma consulta faz uma pergunta e
não muda nada ("quais pedidos estão abertos?").
→ [CQRS](/pt-BR/concepts/cqrs)

**CQRS.** Command Query Responsibility Segregation (separação de responsabilidades entre comandos e consultas) significa
que comandos e consultas usam modelos diferentes. Os comandos trabalham com agregados e eventos. As consultas leem dados
preparados, montados para a tela.
→ [CQRS](/pt-BR/concepts/cqrs)

**Modelo de leitura e projeção.** Um modelo de leitura são esses dados preparados, por exemplo a lista de pedidos
abertos, guardada no Redis, um banco de dados rápido que mantém os dados em memória. Uma projeção é o código em segundo
plano que lê os eventos e mantém o modelo de leitura atualizado. Ela lembra até onde já leu com um **checkpoint**, como
um marcador de página.
→ [Projeções e modelos de leitura](/pt-BR/concepts/projections)

**Consistência eventual.** Como a projeção roda em segundo plano, um modelo de leitura pode ficar uma fração de segundo
atrás dos eventos. Ele logo se atualiza. Em software, isso se chama
[consistência eventual](https://en.wikipedia.org/wiki/Eventual_consistency). As telas do NCafe foram escritas para lidar
com isso.
→ [Projeções e modelos de leitura](/pt-BR/concepts/projections)

## Conversando entre serviços {#talking-between-services}

**Mensagem e message broker.** Uma mensagem é um recado que um serviço envia a outro, como `OrderPlacedMessage`. Um
[message broker](https://en.wikipedia.org/wiki/Message_broker) (o NCafe usa o RabbitMQ) recebe mensagens, guarda as
mensagens em **filas** e as entrega aos serviços que querem recebê-las, mesmo que esses serviços estivessem fora do ar
quando a mensagem foi enviada.
→ [Mensageria com RabbitMQ](/pt-BR/concepts/messaging)

**Confirmação (ack).** Quando um serviço termina de tratar uma mensagem, ele avisa o broker: "pronto". Até lá, o broker
guarda a mensagem e vai entregá-la de novo se o serviço cair.
→ [Mensageria com RabbitMQ](/pt-BR/concepts/messaging)

**Entrega pelo menos uma vez (at-least-once) e idempotência.** Por causa das novas tentativas, uma mensagem pode chegar
duas vezes. Um handler é [idempotente](https://en.wikipedia.org/wiki/Idempotence) quando tratar a mesma mensagem duas
vezes tem o mesmo efeito que tratá-la uma vez. Os handlers de mensagens do NCafe são escritos assim.
→ [Duplicatas e idempotência](/pt-BR/concepts/idempotency)

**Outbox.** Um jeito de garantir que uma mensagem seja enviada se, e somente se, a mudança que ela descreve foi salva. O
NCafe salva só o evento. Um **relay** separado, no worker, lê os eventos salvos e publica as mensagens, tentando de novo
até o broker aceitá-las.
→ [O outbox](/pt-BR/concepts/outbox)

## Quando duas pessoas agem ao mesmo tempo {#when-two-people-act-at-once}

**Versão e conflito.** Cada stream tem um número de versão que sobe um a cada evento. As telas enviam de volta a versão
que viram. Se outra pessoa alterou o pedido nesse meio-tempo, as versões não batem, a API responde **409 Conflict** e a
tela recarrega. Isso se chama
[concorrência otimista](https://en.wikipedia.org/wiki/Optimistic_concurrency_control).
→ [Versões e conflitos](/pt-BR/concepts/concurrency)

**Atualizações ao vivo.** Normalmente uma página só fica sabendo de mudanças quando pergunta. A página Barista também
mantém uma conexão aberta, e o servidor envia os pedidos novos por ela no momento em que chegam. O NCafe usa
[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) sobre
[WebSockets](https://developer.mozilla.org/docs/Web/API/WebSockets_API) para isso.
→ [Atualizações ao vivo](/pt-BR/concepts/real-time)

## Rodando e observando {#running-and-watching-it}

**Contêiner.** Um programa empacotado com tudo de que precisa para rodar. KurrentDB, RabbitMQ e Redis rodam em
contêineres [Docker](https://docs.docker.com/get-started/docker-overview/), então você não precisa instalá-los.
→ [O que instalar](/pt-BR/run/prerequisites)

**.NET Aspire.** Uma ferramenta que sobe todas as peças do NCafe com um comando, configura os endereços delas e mostra
um painel com os logs e traces de cada programa.
→ [Rode com o Aspire](/pt-BR/run/aspire)

**Observabilidade e traces.** Observabilidade significa que você consegue saber o que um sistema em execução está
fazendo a partir do que ele informa. Um **trace** acompanha uma requisição por todos os serviços que ela toca, então você
vê o pedido do Sam ir do Cashier ao Barista e voltar numa única linha do tempo.
→ [Observabilidade](/pt-BR/concepts/observability)

**Teste de contrato.** Um teste que confere se dois serviços concordam sobre o formato de uma mensagem, sem rodar os
dois ao mesmo tempo.
→ [Testes de contrato](/pt-BR/concepts/contract-testing)
