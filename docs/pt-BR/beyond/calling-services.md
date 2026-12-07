# Chamar outro serviço diretamente

::: tip Em resumo
Os serviços do NCafe nunca chamam uns aos outros, mas um sistema real às vezes precisa, porque alguém está esperando a
resposta. Uma chamada direta amarra o seu serviço à saúde do serviço que você chama. Esta página explica como um
serviço lento pode derrubar outros, as defesas de sempre (timeouts, novas tentativas com backoff e jitter, circuit
breakers, bulkheads e fallbacks), o pacote do .NET que reúne essas defesas, e onde o NCafe está hoje.
:::

## Quando esperar é a escolha certa {#when-waiting-is-the-right-choice}

No café, o caixa escreve o pedido no copo e segue em frente. Ninguém espera o barista dizer "anotado". É assim que os
serviços do NCafe conversam, por mensagens no [RabbitMQ](/pt-BR/concepts/messaging), como
[Conversar sem esperar](/pt-BR/concepts/microservices#talking-without-waiting) explica.

Receber um pagamento com cartão é diferente. O cliente está no caixa com o cartão na mão. O caixa não pode entregar o
recibo até a maquininha dizer sim ou não, então o caixa espera. Uma chamada em que quem chama para e espera a resposta
se chama **síncrona**.

Uma chamada síncrona é a escolha certa quando quem chama não consegue seguir sem a resposta, e uma pessoa está
esperando por ela agora. Pagamento é o caso clássico. Se ninguém está esperando, uma mensagem costuma ser melhor,
porque quem recebe pode ficar fora do ar por um tempo sem que ninguém perceba. O preço de esperar é que o seu serviço
passa a ser tão saudável quanto o serviço que ele chama, e não mais que isso.

## Como um serviço lento derruba outros {#how-one-slow-service-takes-down-others}

Imagine uma manhã movimentada. A maquininha para de responder, mas também não diz não. Ela simplesmente trava. O
primeiro caixa espera, e a fila atrás dele cresce. O segundo caixa manda o pagamento para a mesma maquininha e trava
também. Logo todos os caixas estão parados, até para clientes que queriam pagar em dinheiro.

Software falha do mesmo jeito. Cada requisição que espera ocupa uma conexão, um pouco de memória e uma thread, e um
servidor tem um número limitado de cada uma. Se uma dependência trava, as requisições se acumulam até o servidor
esgotar esses recursos, e aí ele não consegue responder mais nada, nem requisições que nunca tocam na dependência
quebrada. Quem chama esse servidor agora espera por ele, e a falha se espalha para trás, um serviço de cada vez. Isso
é uma **falha em cascata** (cascading failure). O
[capítulo do Google sobre falhas em cascata](https://sre.google/sre-book/addressing-cascading-failures/) descreve
casos reais.

Um serviço que falha rápido é muito menos perigoso que um que trava. A maioria das técnicas abaixo transforma uma
trava numa falha rápida e clara.

## As defesas de sempre {#the-usual-defences}

### Timeouts {#timeouts}

Um **timeout** é o tempo máximo que quem chama espera por uma resposta antes de desistir. Toda chamada pela rede
precisa de um, porque sem ele uma chamada travada espera para sempre.

Os timeouts também precisam se encaixar. Uma requisição muitas vezes passa por várias camadas: o navegador chama o
gateway, o gateway chama a API, a API chama o provedor de pagamento. O timeout de cada camada deve ser menor que o de
quem a chama. Se o gateway desiste depois de 30 segundos, mas a API espera 60 segundos pelo provedor, a API continua
trabalhando numa requisição que ninguém mais espera. Pior, o pagamento pode dar certo depois que o caixa já viu um
erro. Alguns sistemas mandam um **prazo** (deadline) junto com a requisição, para cada camada saber quanto tempo ainda
resta.

### Novas tentativas com backoff e jitter {#retries-with-backoff-and-jitter}

Muitas falhas são **transitórias**: uma conexão que caiu, ou um servidor que reiniciou há um instante. Tentar de novo
um pouco depois muitas vezes funciona. Uma **nova tentativa** (retry) faz exatamente isso.

Duas coisas tornam as novas tentativas educadas. O
[backoff exponencial](https://en.wikipedia.org/wiki/Exponential_backoff) dobra a espera depois de cada falha, então um
serviço em apuros ganha mais folga a cada vez. O **jitter** soma um valor aleatório a cada espera. Sem ele, mil
clientes que falharam no mesmo segundo tentam de novo todos no mesmo segundo, de novo e de novo. O artigo da AWS sobre
[timeouts, retries e backoff com jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/)
mostra por que isso importa.

Só tente de novo o que pode dar certo mais tarde. Um cartão recusado é uma resposta, não uma falha, e tentar de novo
não adianta.

### Tempestades de retries e orçamentos de retries {#retry-storms-and-retry-budgets}

As novas tentativas se multiplicam. Suponha que o navegador, o gateway e a API tentem cada um uma chamada que falha 3
vezes no total. Um clique vira 3 × 3 × 3 = 27 chamadas ao provedor, justo quando ele está em apuros. Isso é uma
**tempestade de retries** (retry storm), e ela pode manter fora do ar um serviço que, sem ela, voltaria. A Microsoft a
descreve como o [antipadrão Retry Storm](https://learn.microsoft.com/azure/architecture/antipatterns/retry-storm/).

Os remédios de sempre são tentar de novo em uma camada só, normalmente a mais próxima da chamada que falha, e definir
um **orçamento de retries** (retry budget): um teto para as novas tentativas como fração de todas as requisições, por
exemplo 10 por cento. Quando o orçamento acaba, a chamada falha na hora em vez de tentar de novo.

### Chaves de idempotência tornam as novas tentativas seguras {#idempotency-keys-make-retries-safe}

Repetir uma leitura não faz mal. Repetir uma cobrança faz, a menos que o provedor consiga perceber que a segunda
requisição é a mesma cobrança. Uma [chave de idempotência](/pt-BR/concepts/idempotency) resolve isso: quem chama manda a mesma
chave em toda tentativa, e o provedor responde a uma chave repetida com a primeira resposta. O pagamento do NCafe já
funciona assim. Cada cobrança leva a chave `{orderId}-{attempt}`, como
[Chaves de idempotência](/pt-BR/services/cashier/payment#idempotency-keys) mostra.

### Circuit breakers {#circuit-breakers}

Se um provedor falhou nas últimas 20 chamadas, a 21ª quase certamente vai falhar também. Esperar o timeout dela só
desperdiça tempo. Um [circuit breaker](https://martinfowler.com/bliki/CircuitBreaker.html), nome que vem do disjuntor
elétrico, observa as falhas e para de chamar por um tempo.

```mermaid
stateDiagram-v2
  state "Fechado, as chamadas passam" as Closed
  state "Aberto, as chamadas falham na hora" as Open
  state "Meio aberto, uma chamada de teste" as HalfOpen
  [*] --> Closed
  Closed --> Open: falhas demais
  Open --> HalfOpen: o tempo de pausa acabou
  HalfOpen --> Closed: a chamada de teste funciona
  HalfOpen --> Open: a chamada de teste falha
```

Enquanto o circuit breaker está aberto, quem chama recebe um erro na hora, o provedor ganha tempo para se recuperar, e
nada se acumula.

### Bulkheads {#bulkheads}

Um navio é dividido em compartimentos estanques, os bulkheads, para que um furo não afunde o navio inteiro. O
[padrão Bulkhead](https://learn.microsoft.com/azure/architecture/patterns/bulkhead) faz o mesmo com um serviço. Cada
dependência ganha seu próprio conjunto limitado de conexões ou de chamadas simultâneas. Se o provedor de pagamento
trava, ele só consegue esgotar o conjunto do pagamento, e as requisições que nunca tocam no pagamento continuam
funcionando. No café, a maquininha ganha um caixa só para ela, e quem paga em dinheiro nunca fica na fila atrás dela.

### Fallbacks {#fallbacks}

Um **fallback** é o que você faz quando a chamada falha mesmo assim, como mostrar um preço guardado em cache. O
pagamento não tem uma resposta de fallback honesta, porque não dá para fingir que um cartão foi aprovado. O fallback é
outro caminho para a pessoa: avisar o caixa que o pagamento com cartão está fora do ar, e deixar o cliente pagar
depois.

## O handler de resiliência padrão do .NET {#the-standard-resilience-handler-in-net}

O .NET reúne essas defesas no pacote
[`Microsoft.Extensions.Http.Resilience`](https://learn.microsoft.com/dotnet/core/resilience/http-resilience), feito
sobre o [Polly](https://www.pollydocs.org/), uma biblioteca .NET de estratégias de resiliência. O handler de
resiliência padrão envolve cada chamada de um `HttpClient` em cinco estratégias, da mais externa para a mais interna:

| Ordem | Estratégia | Padrão |
|---|---|---|
| 1 | Limitador de taxa, um teto de chamadas em andamento | 1.000 ao mesmo tempo, nenhuma na fila |
| 2 | Timeout total, para a chamada e todas as novas tentativas | 30 segundos |
| 3 | Nova tentativa | 3 novas tentativas, backoff exponencial com jitter, começando em 2 segundos |
| 4 | Circuit breaker | Abre por 5 segundos quando falham 10% de pelo menos 100 chamadas em 30 segundos |
| 5 | Timeout por tentativa | 10 segundos |

O limitador de taxa funciona como um bulkhead simples. Os timeouts já se encaixam: cada tentativa tem 10 segundos, e
todas juntas, 30.

O NCafe já tem esse handler. `AddServiceDefaults()` em
[`Extensions.cs`](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.ServiceDefaults/Extensions.cs)
chama `AddStandardResilienceHandler()` para todo `HttpClient` criado por `IHttpClientFactory`. Mas o código do NCafe
não faz nenhuma chamada desse tipo, então o handler nunca roda. [Observabilidade](/pt-BR/concepts/observability) também
comenta isso.

::: details Para ir mais fundo: o handler padrão repete um POST
Por padrão, o handler padrão tenta de novo qualquer método HTTP, inclusive `POST`. Ele tenta de novo com HTTP 408, 429
e qualquer código 500 ou acima, e com `HttpRequestException` e o `TimeoutRejectedException` do Polly. Um `POST` repetido
que cria algo pode criar duas vezes. Mande uma chave de idempotência que o servidor respeite, ou desligue as novas
tentativas nessas chamadas com `options.Retry.DisableForUnsafeHttpMethods()`, que deixa de fora `POST`, `PUT`, `PATCH`,
`DELETE` e `CONNECT`.
:::

## Onde o NCafe está {#where-ncafe-stands}

O NCafe tem dois lugares onde um programa espera outro.

**O gateway de pagamento.** O `PayForOrderHandler` do Cashier espera `gateway.Charge(...)` enquanto o caixa espera no
diálogo **Take payment**. O gateway é o
[`FakePaymentGateway`](https://github.com/fredimachado/NCafe/blob/main/src/Cashier/NCafe.Cashier.Api/Payments/FakePaymentGateway.cs),
que roda dentro da API do Cashier e responde na hora, então nenhuma rede está envolvida. A chamada não tem timeout
próprio. O endpoint `/orders/pay` também chama `mediator.Send(command)` sem o cancellation token da requisição, então
nada cancela a chamada se o navegador desistir. Se o gateway lança uma exceção, o Cashier responde 500 e mantém o
solicitação de cobrança armazenada. Nada tenta de novo em segundo plano e nenhum circuito abre: o caixa tenta de novo com
**Take payment**, e a chave de idempotência torna isso seguro. O cartão de teste inacessível, que
[Quebre você mesmo](/pt-BR/run/break-it) usa, mostra esse caminho.
[O gateway de pagamento não responde](/pt-BR/operations/failures#the-payment-gateway-cannot-be-reached) descreve o que
o caixa vê, e **Pay later** no diálogo é o fallback.

**O gateway na frente das APIs.** O gateway encaminha cada requisição do navegador com o cliente HTTP do próprio YARP,
que o handler padrão não envolve. O NCafe não define timeout nas rotas, então só vale o
[activity timeout](https://learn.microsoft.com/aspnet/core/fundamentals/servers/yarp/timeouts) padrão do YARP, de 100
segundos. É por isso que uma requisição a um Barista parado espera 100 segundos antes de falhar com 504, como
[Solução de problemas](/pt-BR/operations/troubleshooting#barista-requests-wait-100-seconds-then-fail-with-504)
descreve. A web UI também não define timeout nas suas requisições. Tirando os 100 segundos do YARP, nenhuma camada tem
timeout, então nenhuma tem um timeout menor que o de quem a chama.

## O que o NCafe acrescentaria primeiro {#what-ncafe-would-add-first}

Se o NCafe recebesse pagamentos com cartão de verdade, os primeiros passos seriam estes.

1. **Um adapter real com um `HttpClient` tipado.** O handler padrão já o envolveria. Os timeouts seriam ajustados para
   que a cobrança inteira, com as novas tentativas, termine bem antes de o gateway do NCafe desistir. Cada requisição
   levaria o cabeçalho de chave de idempotência do provedor, como o `Idempotency-Key` da Stripe, para que as novas
   tentativas do handler não possam cobrar duas vezes.
2. **Timeouts nas rotas do gateway**, com o
   [middleware de request timeouts](https://learn.microsoft.com/aspnet/core/performance/timeouts) e um `Timeout` em cada
   rota, menor que a paciência do navegador e maior que o prazo da própria API.
3. **Uma mensagem clara quando o circuit breaker estiver aberto**, como "Pagamento com cartão indisponível, receba
   depois", em vez de um erro genérico, com **Pay later** como caminho.
4. **Telemetria do circuit breaker e dos timeouts**, como [O que vigiar em produção](/pt-BR/beyond/monitoring)
   descreve.

<div class="deeper">

**Para ir mais fundo:** [Pagamento](/pt-BR/services/cashier/payment) mostra como o Cashier armazena cada cobrança antes
de chamar o gateway, e [Carga e backpressure](/pt-BR/beyond/load) trata do que acontece quando um serviço manda mais
trabalho do que outro consegue fazer.

</div>

## Saiba mais {#learn-more}

- Martin Fowler, [CircuitBreaker](https://martinfowler.com/bliki/CircuitBreaker.html)
- Amazon Builders' Library, [Timeouts, retries, and backoff with jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/)
- Microsoft, [Build resilient HTTP apps](https://learn.microsoft.com/dotnet/core/resilience/http-resilience)
- Google SRE book, [Addressing Cascading Failures](https://sre.google/sre-book/addressing-cascading-failures/)
- Microsoft, [Retry Storm antipattern](https://learn.microsoft.com/azure/architecture/antipatterns/retry-storm/)
