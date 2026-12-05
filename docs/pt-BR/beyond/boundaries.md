# Onde dividir os serviços

::: tip Em resumo
Uma divisão entre serviços é difícil de mudar depois de feita, então ela deve seguir o negócio, não o código. Esta
página mostra como achar boas linhas, os sinais de que uma divisão deu errado e virou um "monolito distribuído", o que
os serviços podem compartilhar com segurança, usando o `src/Common` do NCafe como exemplo, e dois caminhos mais
seguros: um monolito modular primeiro, e um strangler fig para sair de um sistema antigo.
:::

## Um café que cresceu {#a-cafe-that-grew}

Imagine o café depois de dois bons anos. Agora ele vende grãos pela internet, tem um cartão fidelidade e uma segunda
loja. A dona contrata uma desenvolvedora, que pergunta onde o código novo deve ficar. Os pontos de fidelidade ficam no
Cashier? A loja on-line ganha um serviço próprio ou usa os pedidos do Cashier?

Uma resposta errada custa caro. Se a loja on-line ganhar um serviço próprio mas ler os pedidos do Cashier direto, os
dois nunca vão poder mudar separados. Mover uma fronteira depois significa mover dados, mensagens e times, não só uma
classe. [Microsserviços](/pt-BR/concepts/microservices) explica os bounded contexts e a regra de integração do NCafe.
Esta página trata de decidir onde esses contextos começam e terminam.

## Ache as linhas no negócio {#find-the-lines-in-the-business}

Boas fronteiras vêm de como o negócio funciona, não das tabelas do banco de dados nem das camadas do código. Três
perguntas ajudam.

**Uma palavra muda de sentido?** Para o caixa, um pedido tem preço e pagamento. Para o barista, é uma comanda com
bebidas e um nome para chamar. Onde uma palavra muda de sentido, provavelmente há uma fronteira de
[bounded context](/pt-BR/concepts/microservices#bounded-contexts-the-same-word-different-meanings).

**Quem é dono da decisão?** A gerente define os preços. O caixa recebe o pagamento. O barista decide quando a bebida
está pronta. O serviço que guarda uma decisão deve pertencer às pessoas que a tomam. O NCafe segue isso: o Admin é dono
dos preços, o Cashier do pagamento e o Barista do preparo.

**O que muda junto?** Regras que sempre mudam na mesma semana, pelo mesmo motivo, ficam no mesmo serviço. Regras que
mudam em ritmos diferentes, por pessoas diferentes, podem ficar separadas. O cardápio muda quando a gerente decide, e a
rotina do balcão muda quando os baristas acham um jeito melhor.

O [Event Storming](https://www.eventstorming.com/), uma oficina criada por Alberto Brandolini, ajuda a responder essas
perguntas. Pessoas do negócio e desenvolvedores colam na parede uma nota para cada coisa que acontece, como "pedido
registrado", e depois procuram onde a linguagem e os donos mudam.

A [lei de Conway](https://en.wikipedia.org/wiki/Conway%27s_law) acrescenta que um sistema tende a copiar a estrutura
dos times que o constroem. Então uma fronteira que obriga dois times a publicar juntos vai brigar com você.

## Sinais de um monolito distribuído {#signs-of-a-distributed-monolith}

Um **monolito distribuído** é um sistema dividido em serviços que ainda não conseguem mudar nem rodar separados. Ele tem
os custos dos microsserviços, como rede, cópias e falhas parciais, sem a liberdade. Estes são os sinais comuns, e onde
o NCafe está em cada um:

| Sinal | Como aparece | O NCafe hoje |
|---|---|---|
| Serviços publicados juntos | Uma funcionalidade exige publicar três serviços numa ordem fixa | Cada serviço tem o próprio workflow, a própria imagem e a própria tag de versão (`adm-`, `cas-`, `bar-`) |
| Chamadas síncronas em cadeia | Uma requisição espera uma sequência de chamadas a outros serviços, então um serviço lento deixa todos lentos | Nenhuma. Os serviços nunca chamam uns aos outros. Eles mandam mensagens pelo RabbitMQ |
| Um banco de dados compartilhado | Serviços leem e escrevem as tabelas uns dos outros | Um KurrentDB, um Redis e um RabbitMQ atendem os três, mas cada serviço só mexe nos próprios streams e chaves |
| Uma mudança atinge muitos serviços | Renomear um campo exige pull requests em todos os serviços | Uma mudança de mensagem atinge quem envia e quem recebe, e o [teste de contrato](/pt-BR/concepts/contract-testing) pega a diferença. Uma mudança em `src/Common` atinge os três |
| Uma biblioteca de domínio compartilhada | Uma classe `Order` usada por todos os serviços | Nenhuma. O Cashier tem `Order`, o Barista tem `BaristaOrder`, e cada lado declara os próprios records de mensagem |

O NCafe compartilha servidores de banco de dados, não dados. Um sistema real daria pelo menos credenciais próprias a
cada serviço, para que o servidor garanta a regra de integração, e não só a boa educação.

## O que é seguro compartilhar {#what-is-safe-to-share}

Compartilhar código não é errado por si só. A pergunta é o que uma mudança no código compartilhado impõe aos serviços
que o usam.

Encanamento técnico é seguro de compartilhar: a configuração de logs, funções de retry, um invólucro em volta do
cliente do broker. Ele muda por motivos técnicos e não diz nada sobre cafés. Fica mais seguro ainda como um pacote com
versão, como um pacote [NuGet](https://learn.microsoft.com/nuget/what-is-nuget), para cada serviço atualizar quando
estiver pronto.

Modelos de domínio não são. Uma classe `Order` compartilhada obriga todos os serviços a concordar sobre o que é um
pedido, que é justamente o que os bounded contexts evitam. Contratos como classes compartilhadas também são
arriscados. Uma biblioteca com os records das mensagens parece organizada, mas aí nenhum serviço pode acrescentar um
campo até que todos os outros adotem a biblioteca nova, e eles acabam sendo publicados juntos. Compartilhe a forma da
mensagem, escrita como um schema ou um arquivo de pact, não a classe.

## `src/Common` como exemplo {#src-common-as-a-worked-example}

O [src/Common](https://github.com/fredimachado/NCafe/tree/main/src/Common) do NCafe tem três projetos que os serviços
usam. O [Mapa do projeto](/pt-BR/reference/project-map#common) lista o que há neles.

- `NCafe.Core` tem tipos base como `AggregateRoot`, `Event`, `IRepository`, `IBusMessage` e as categorias de exceção.
  Nenhum deles sabe nada de café, pedidos ou produtos.
- `NCafe.Infrastructure` tem o código de KurrentDB, RabbitMQ e Redis. Todo tipo nele é internal, menos
  `DependencyRegistration`, então os serviços só o usam pelas interfaces do Core.
- `NCafe.Shared` tem os tipos de atualização ao vivo `Order`, `CompletedOrder` e `CanceledOrder`. Só o
  `NCafe.Barista.Api` faz referência a ele.

Então o `src/Common` não compartilha tipos de domínio nem contratos de mensagem. As mensagens são declaradas duas vezes
de propósito.

Três coisas precisariam de trabalho num sistema real:

- **Referências de projeto, não pacotes.** Cada API e cada worker faz referência direta ao `src/Common`. O workflow de
  cada serviço roda em qualquer mudança dentro de `src/Common/**`, então uma mudança ali gera e publica os três de novo.
- **Encanamento que chega aos dados.** O record base `Event` define parte do JSON que todo serviço armazena, como a
  versão do evento. Mudá-lo é mudar os eventos armazenados dos três serviços, mesmo que pareça uma pequena refatoração.
- **`NCafe.Shared` é do Barista.** Ele é a forma das atualizações da tela do próprio Barista. Deixá-lo em Common
  convida os outros serviços a usá-lo.

::: details Para ir mais fundo: o nome da classe faz parte do contrato
Não compartilhar código não quer dizer não compartilhar nada. O NCafe monta a routing key a partir do nome da classe da
mensagem em snake case, então as duas cópias de `OrderPlacedMessage` precisam manter exatamente esse nome para se
encontrar em `order_placed_message`. A cópia de quem consome também diz de qual exchange a mensagem vem, com
`[Message("cashier")]`. Renomear uma das cópias quebra a entrega, e é o
[teste de contrato](/pt-BR/concepts/contract-testing) que percebe.
([código](https://github.com/fredimachado/NCafe/blob/main/src/Common/NCafe.Infrastructure/MessageBrokers/RabbitMQ/RabbitMqWireFormat.cs))
:::

## Comece com um monolito modular {#start-with-a-modular-monolith}

Você não precisa começar com serviços separados. Um **monolito modular** é um programa só, publicado como uma unidade,
cujo código é dividido em módulos seguindo as mesmas linhas do negócio. Cada módulo é dono dos seus dados, talvez num
schema próprio do banco, e os outros só chegam a ele pela sua interface pública ou pelos seus eventos.

Você ganha quase tudo o que as fronteiras oferecem, sem a rede, as cópias e as falhas parciais. Mover uma fronteira é
uma refatoração num só repositório. Quando um módulo precisa escalar ou ser publicado sozinho, você o tira de lá, e a
interface dele vira a sua API ou as suas mensagens. O texto
[MonolithFirst](https://martinfowler.com/bliki/MonolithFirst.html), de Martin Fowler, defende esse caminho, e
[Microsserviços](/pt-BR/concepts/microservices#what-it-costs) admite que um café deste tamanho seria mais simples como
um programa só.

## Saia com um strangler fig {#move-out-with-a-strangler-fig}

Muitos times partem de um monolito antigo que já funciona. Reescrever tudo de uma vez é arriscado. O padrão
[strangler fig](https://martinfowler.com/bliki/StranglerFigApplication.html) (figueira estranguladora) o substitui aos
poucos, como a figueira que cresce em volta de uma árvore até ficar de pé sozinha.

```mermaid
flowchart LR
  U["Telas"] --> P["Roteador ou gateway"]
  P -- "/loyalty" --> N["Novo serviço de fidelidade"]
  P -- "todo o resto" --> M["Monolito antigo"]
  M -- "eventos" --> N
```

Um roteador fica na frente do sistema antigo. Você constrói um serviço novo e manda as rotas dele para lá. O sistema
antigo publica eventos, para o serviço novo manter os dados de que precisa. Aos poucos, mais rotas mudam, até que nada
mais chama o código antigo.

O [gateway](/pt-BR/services/gateway) do NCafe já faz a parte do roteamento. Ele encaminha `/admin`, `/cashier` e
`/barista` pelo caminho, então um serviço novo poderia assumir um caminho com mais uma rota.

## Onde o NCafe está {#where-ncafe-stands}

O NCafe foi dividido desde o início, para mostrar os problemas dos microsserviços num código pequeno. As linhas dele
seguem os papéis do café. Se fosse um produto real, as primeiras mudanças seriam:

1. Dar a cada serviço credenciais próprias no KurrentDB, no Redis e no RabbitMQ, limitadas aos próprios streams, chaves
   e filas.
2. Publicar `NCafe.Core` e `NCafe.Infrastructure` como pacotes com versão, para que uma mudança ali não publique mais
   todos os serviços.
3. Mover `NCafe.Shared` para dentro do Barista.

<div class="deeper">

**Para ir mais fundo:** [Testes de contrato](/pt-BR/concepts/contract-testing) mostra como duas cópias de uma mensagem
continuam de acordo, e [Mudar eventos e mensagens](/pt-BR/beyond/changing-events) explica como mudá-las sem publicar
os dois lados juntos.

</div>

## Saiba mais {#learn-more}

- Microsoft, [Identify microservice boundaries](https://learn.microsoft.com/azure/architecture/microservices/model/microservice-boundaries)
- Martin Fowler, [Strangler Fig Application](https://martinfowler.com/bliki/StranglerFigApplication.html)
- Alberto Brandolini, [EventStorming](https://www.eventstorming.com/)
- Shopify Engineering, [Deconstructing the Monolith](https://shopify.engineering/deconstructing-monolith-designing-software-maximizes-developer-productivity)
- Sam Newman, [Monolith to Microservices](https://samnewman.io/books/monolith-to-microservices/)
