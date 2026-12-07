# A Web UI

::: tip Em resumo
Todas as telas do NCafe ficam em um único app React em `src/UI/NCafe.Web`. As suas quatro estações são Admin, Cashier,
Barista e Pickup. O app fala com os serviços só pelo gateway. Boa parte do código dele mantém a tela certa enquanto os
dados por trás dela ainda estão um pouco desatualizados.
:::

## O que é um app de página única {#what-a-single-page-app-is}

Um site clássico manda uma nova página HTML do servidor a cada clique. Uma
[aplicação de página única](https://developer.mozilla.org/en-US/docs/Glossary/SPA) (single-page application), ou SPA,
funciona de outro jeito. O navegador carrega uma página HTML e um pacote de JavaScript uma única vez. A partir daí, esse
JavaScript desenha cada tela sozinho e pede ao servidor só os dados, em
[JSON](https://developer.mozilla.org/en-US/docs/Learn_web_development/Core/Scripting/JSON).

No NCafe, ir do Cashier para o Barista não carrega uma página nova. O app troca a tela no navegador e pede à API do
Barista os pedidos abertos.

## As ferramentas usadas {#the-tools-it-is-built-with}

| Ferramenta | O que é | Para que o NCafe usa |
|---|---|---|
| [React](https://react.dev/learn) | Uma biblioteca para montar telas a partir de **componentes**, funções que devolvem como uma parte da tela deve ficar | Cada página, diálogo e botão |
| [TypeScript](https://www.typescriptlang.org/docs/) | JavaScript com tipos, verificados antes de o app rodar | Todo o código. `npm run build` falha com um erro de tipo |
| [Vite](https://vite.dev/guide/) | Um servidor de desenvolvimento e ferramenta de build | Serve o app enquanto você trabalha e recarrega quando você salva. Empacota tudo em `dist` para produção |
| [Tailwind CSS](https://tailwindcss.com/docs) e [shadcn/ui](https://ui.shadcn.com/docs) | Classes de estilo e componentes prontos feitos sobre o [Radix](https://www.radix-ui.com/primitives/docs/overview/introduction) | Layout, cores, diálogos, tabelas, a barra lateral |
| [React Router](https://reactrouter.com/) | Liga o endereço no navegador a uma página | `/admin`, `/cashier`, `/barista`, `/pickup` |
| [TanStack Query](https://tanstack.com/query/latest/docs/framework/react/overview) | Um cache de dados do servidor no navegador | Cada GET, o polling e as gravações fora do carrinho |
| [Zod](https://zod.dev/) | Verifica se os dados têm o formato esperado | Cada resposta das APIs, cada mensagem do hub e o `config.json` |
| [React Hook Form](https://react-hook-form.com/get-started) | Estado e validação de formulários | O formulário de produto e o nome do cliente |
| [Sonner](https://ui.shadcn.com/docs/components/sonner) | Toasts, pequenos avisos que aparecem em um canto e somem | Cada mensagem de sucesso e de erro |
| [Cliente SignalR](https://learn.microsoft.com/aspnet/core/signalr/javascript-client) | A biblioteca da Microsoft para mensagens ao vivo vindas de um servidor .NET | As comandas ao vivo na página Barista |

Os componentes React guardam dados com **hooks**, funções como `useState` que deixam um componente lembrar um valor
entre um desenho e outro. O NCafe também escreve os seus próprios hooks, por exemplo `useCart` para o carrinho e
`useOrderHub` para a conexão ao vivo. Veja o [react.dev](https://react.dev/reference/react/hooks) para os hooks que já
vêm com o React.

## Como o app inicia {#how-the-app-starts}

Antes de desenhar qualquer coisa, o app precisa saber onde estão as três APIs. Ele lê isso de um arquivo pequeno,
`/config.json`, que fica ao lado do próprio app.

```mermaid
flowchart LR
  B["O navegador abre o app"] --> C["GET /config.json"]
  C --> V{"Os três endereços<br/>estão lá?"}
  V -- "sim" --> R["Desenha o app"]
  V -- "não" --> E["Mostra 'NCafe could not start'"]
```

O arquivo guarda três endereços, um por serviço:

```json
{
  "adminBaseAddress": "http://localhost:5050/admin",
  "cashierBaseAddress": "http://localhost:5050/cashier",
  "baristaBaseAddress": "http://localhost:5050/barista"
}
```

O `main.tsx` chama `loadConfig` em
[`config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/config.ts), que busca o arquivo
com o cache do navegador desligado, confere o conteúdo com o Zod e tira as barras do final. Se a requisição falha ou
falta uma chave, a página mostra um cartão com o título **NCafe could not start** e o motivo, por exemplo
`config.json: missing or invalid "cashierBaseAddress"`.

Os três endereços apontam para o [gateway](/pt-BR/services/gateway), nas rotas `/admin`, `/cashier` e `/barista`.

### De onde vem o config.json {#where-config-json-comes-from}

O mesmo app roda de cinco formas, e cada uma gera o `config.json` do seu jeito.

| Como você roda | Quem escreve o `config.json` | Endereço do gateway |
|---|---|---|
| `npm run dev` sozinho | O Vite serve o arquivo `public/config.json` como ele está | `http://localhost:5050` |
| [Aspire](/pt-BR/run/aspire) | Um pequeno plugin em `vite.config.ts` monta o arquivo a cada requisição | O endereço do gateway que o Aspire passa |
| [Docker Compose](/pt-BR/run/docker) | Um script no contêiner o escreve na inicialização a partir de variáveis de ambiente | `http://localhost:5050`, vindo de `.env-local` |
| [Kedgr](/pt-BR/run/kedgr) | O mesmo script, na mesma imagem | O endereço público do gateway, vindo do overlay do ambiente |
| `npm run preview` | O Vite serve o arquivo `public/config.json` como ele está | `http://localhost:5050` |

::: details Para ir mais fundo: as versões do Aspire e do Docker
**Aspire.** O AppHost sobe o app com `AddViteApp("web-ui", ...)` e `.WithReference(gateway)`
([código](https://github.com/fredimachado/NCafe/blob/main/src/Aspire/NCafe.AppHost/Program.cs)). Essa referência passa
para o processo do Vite o endereço do gateway nas variáveis de ambiente `services__gateway__http__0` e, se o gateway
tiver, `services__gateway__https__0`. O plugin `ncafe-dev-config` em
[`vite.config.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/vite.config.ts) responde
`/config.json` com esse endereço mais `/admin`, `/cashier` e `/barista`. Ele prefere o endereço https. Se nenhuma das
variáveis está definida, ele sai do caminho e o Vite serve o arquivo estático. O mesmo arquivo lê `PORT`. Quando ela
está definida, o Vite usa essa porta e se recusa a escolher outra. Sem ela, o Vite usa a 5173.

**Docker.** A imagem roda o nginx. Antes de o nginx iniciar, o script
[`40-write-config.sh`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/docker-entrypoint.d/40-write-config.sh)
escreve o `config.json` a partir de `ADMIN_BASE_ADDRESS`, `CASHIER_BASE_ADDRESS` e `BARISTA_BASE_ADDRESS` e o imprime
no log. Se qualquer uma das três estiver faltando, o script para e o contêiner não sobe. O Compose pega os valores de
`.env-local`.

**Preview.** O plugin só se liga ao servidor de desenvolvimento, então `npm run preview` sempre serve o arquivo
estático.
:::

O navegador chama o gateway em uma porta diferente da página, então o gateway precisa permitir isso. Essa regra do
navegador se chama [CORS](https://developer.mozilla.org/en-US/docs/Web/HTTP/CORS). A configuração
`Cors:AllowedOrigins` do gateway lista os endereços que servem o app. A página [Gateway](/pt-BR/services/gateway) tem a
lista de cada forma de rodar.

## Páginas e rotas {#pages-and-routes}

O React Router liga cada endereço a uma página
([código](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/router.tsx)).

| Endereço | Página |
|---|---|
| `/` | Home: um banner e um cartão por estação |
| `/admin` | Admin: o cardápio |
| `/admin/create-product` | Admin com o diálogo **Create product** aberto, para você poder criar um link para ele |
| `/cashier` | Cashier: recebe pedidos e pagamentos |
| `/barista` | Barista: a fila de comandas |
| `/pickup` | Pickup: pedidos prontos por nome |
| qualquer outro | **Page not found**, com **Back to Home** |

Todas as páginas usam o mesmo layout. Uma barra lateral à esquerda lista Home e as quatro estações. Ela se recolhe e
mostra só ícones, e Ctrl+B (Cmd+B no Mac) a abre e fecha. O cabeçalho mostra onde você está, por exemplo
"NCafe › Cashier", e o título da aba do navegador acompanha, por exemplo "Cashier · NCafe". Um botão **Choose theme**
(escolher tema) no cabeçalho oferece **Light**, **Dark** e **System**. O app guarda a sua escolha no
[localStorage](https://developer.mozilla.org/en-US/docs/Web/API/Window/localStorage) do navegador, em `ncafe-theme`.

## Como o app fala com os serviços {#how-the-app-talks-to-the-services}

Todas as chamadas HTTP passam por uma pequena função, `apiFetch`
([código](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/lib/api.ts)). Ela junta um endereço base
do `config.json` com um caminho e envia JSON. A não ser que quem chama informe um método, ela envia um POST quando há
corpo e um GET quando não há.

```mermaid
sequenceDiagram
  participant UI as Web UI
  participant GW as Gateway
  participant API as API do Cashier
  UI->>GW: POST /cashier/orders/place
  GW->>API: POST /orders/place
  API-->>GW: 202 {version, total}
  GW-->>UI: 202 {version, total}
```

Quando uma requisição falha, a API responde com um corpo de
[problem details](https://www.rfc-editor.org/rfc/rfc9457), um pequeno erro em JSON com um `type`, um `title` e um
`detail`. O `apiFetch` transforma isso em um erro cuja mensagem é o `detail`, ou o `title` se não houver detail. As
páginas mostram essa mensagem em um toast, então você vê o motivo dado pelo próprio servidor.

A página Barista também mantém uma conexão ao vivo aberta com `{baristaBaseAddress}/orderHub`, usando
[SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) sobre
[WebSockets](https://developer.mozilla.org/en-US/docs/Web/API/WebSockets_API). Isso permite que o servidor envie
comandas novas para a página. [Atualizações ao vivo](/pt-BR/concepts/real-time) explica a ideia.

### Dois tipos de 409 {#two-kinds-of-409}

Toda gravação em um produto ou pedido que já existe envia de volta a `version` que a tela mostrava. Se outra pessoa
mudou o item nesse meio-tempo, a API recusa com
[HTTP 409](https://developer.mozilla.org/en-US/docs/Web/HTTP/Status/409) e o tipo de problema
`/problems/version-conflict`. O app chama isso de **conflito de versão**.

Um 409 também pode significar que uma regra de negócio disse não, como ao fazer um pedido vazio. Esses têm outro tipo
de problema. O app os trata como erros comuns e mostra o motivo.

Depois de um conflito de versão, uma página nunca envia a gravação de novo sozinha. Ela recarrega, ou descarta o que
você estava fazendo, e avisa "... was changed elsewhere". [Versões e conflitos](/pt-BR/concepts/concurrency) explica
por quê.

### Por que as telas ficam atrasadas, e o que elas fazem a respeito {#why-the-screens-lag-and-what-they-do-about-it}

Gravações e leituras seguem caminhos diferentes no NCafe. Uma gravação guarda um evento no KurrentDB, o event store.
Um [worker](/pt-BR/services/workers), um programa em segundo plano, depois atualiza um
[modelo de leitura](/pt-BR/concepts/projections) no Redis, a cópia dos dados que os endpoints GET leem. Essa
atualização leva um instante. Um GET enviado logo depois de uma gravação ainda pode devolver os dados antigos.

Se uma página simplesmente mostrasse cada GET assim que ele volta, o que você acabou de fazer piscaria de volta. Um
produto que você apagou reapareceria, ou um nome que você entregou voltaria para o quadro do Pickup. Cada página tem
uma pequena regra contra isso, descrita na seção dela mais abaixo.

## O cache de consultas {#the-query-cache}

O TanStack Query guarda o resultado de cada GET em um cache no navegador. Cada entrada tem uma **query key** (chave da
consulta), uma lista curta que dá nome a ela, como `['cashier','orders']`. Uma página pede uma chave, e o TanStack
Query devolve os dados do cache e os atualiza em segundo plano. Uma gravação é uma **mutation**.

O app cria o cache com os padrões do TanStack
([código](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/main.tsx)). Isso quer dizer que os dados
contam como desatualizados na hora, uma página busca de novo quando abre e quando a janela do navegador volta a ter o
foco, e uma entrada que você não usa mais é descartada depois de 5 minutos.

A lista Orders do Cashier e o quadro do Pickup perguntam de novo a cada 3 segundos. Perguntar de novo em um
temporizador se chama [polling](https://en.wikipedia.org/wiki/Polling_(computer_science)). Cashier e Pickup fazem
polling porque nada envia o andamento do Barista para eles. O TanStack Query pausa esse polling enquanto a aba está em
segundo plano. A página Barista recarrega a lista a cada 10 segundos como uma rede de segurança para as mensagens ao
vivo.

::: details Para ir mais fundo: cada query key e quando ela é atualizada
| Query key | Requisição | Quando é atualizada | Mantida depois que você sai da página |
|---|---|---|---|
| `['admin','products']` | `GET {admin}/products` | Ao abrir e ao ganhar foco, e até 5 vezes depois de uma gravação | 5 minutos |
| `['cashier','products']` | `GET {cashier}/products` | Ao abrir e ao ganhar foco | 5 minutos |
| `['cashier','orders']` | `GET {cashier}/orders` | A cada 3 segundos | Até a aba recarregar |
| `['cashier','ready-orders']` | `GET {cashier}/orders/ready` | A cada 3 segundos | Até a aba recarregar |
| `['barista','orders']` | `GET {barista}/orders` | A cada 10 segundos enquanto visível, ao aparecer, ao reconectar | 5 minutos |
:::

::: details Para ir mais fundo: novas tentativas e regras de mesclagem
Só o cardápio do Cashier usa o padrão do TanStack de 3 novas tentativas. Todas as outras consultas definem
`retry: false`. No Cashier, no Pickup e no Barista, o próximo polling é a nova tentativa, então um servidor com falha
recebe uma requisição por intervalo e nenhuma rajada.

Os pedidos do Cashier, o Pickup e o Barista definem uma função `structuralSharing`. O TanStack Query a chama em toda
escrita no cache, tanto nos resultados buscados quanto nas chamadas `setQueryData` do próprio app. A função mescla os
dados novos com o que a página já sabe, em vez de substituí-los. Essas mesclagens são as regras contra o atraso das
seções abaixo.

As duas consultas de pedidos do Cashier mantêm as entradas para sempre (`gcTime: Infinity`), então as regras contra o
atraso sobrevivem a uma ida a outra página.
:::

## Admin {#admin}

**O que mostra.** Uma tabela chamada **Menu items** com o nome, a descrição e o preço de cada produto. **Name** e
**Price** ordenam a tabela; um segundo clique inverte a ordem. Cada linha tem um botão de editar (lápis) e um de apagar
(lixeira). Sem produtos, a página mostra **No products yet** e **Create your first product**.

| Você clica | Requisição | Resposta |
|---|---|---|
| **New product**, preenche o formulário, **Create product** | `POST {admin}/products` com `{name, description, price}` | `201`, sem corpo |
| Lápis, muda um campo, **Save changes** | `PUT {admin}/products/{id}` com `{name, description, price, version}` | `{version}` |
| Lixeira, depois **Delete** | `DELETE {admin}/products/{id}?version=N` | `204` |

O formulário confere os campos antes de enviar qualquer coisa. O nome é obrigatório e tem no máximo 100 caracteres. A
descrição é opcional e tem no máximo 200 caracteres. O preço precisa ser maior que zero, com no máximo duas casas
decimais. **Save changes** fica desabilitado até você mudar um campo.

**Em um 409.** O toast diz "Latte was changed elsewhere" com "Reloading the menu.". A página recarrega os produtos e
fecha o diálogo de edição.

**Contra o atraso.** Depois de criar ou editar, a página recarrega o cardápio até a mudança aparecer. Depois de apagar,
ela esconde a linha na hora e a mantém escondida.

::: details Para ir mais fundo: polling depois da gravação e produtos apagados escondidos
`waitForProducts` em [`products.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/admin/products.ts)
busca o cardápio de novo até 5 vezes, com 600 ms de intervalo, e para antes assim que a mudança aparece.

- Depois de criar, ele espera um produto com aquele nome e um id que a página não conhecia antes. Dois produtos podem
  ter o mesmo nome, então só o nome não basta.
- Depois de editar, ele espera a `version` listada do produto chegar à que o `PUT` devolveu.
- Se a projeção for mais lenta que isso, o próximo foco na janela recarrega o cardápio de novo.

Apagar tira a linha do cache antes de a requisição sair e registra o id na chave
`['admin','deleted-product-ids']`. Todo GET depois disso filtra esses ids. Quando um GET não lista mais o produto, a
página esquece o id. Se a exclusão falha, a linha volta e um toast mostra o motivo.
:::

<div class="deeper">

**Para ir mais fundo:** [Admin](/pt-BR/services/admin) explica o serviço por trás desta página.

</div>

## Cashier {#cashier}

**O que mostra.** Três áreas:

- O cardápio, uma grade de botões de produto. Cada um mostra a primeira letra, o nome, a descrição e o preço do
  produto, e uma contagem quando ele está no carrinho.
- **Current order**, o carrinho, à direita. Em uma tela pequena, um botão flutuante **View order** o abre a partir de
  baixo.
- **Orders**, a lista de pedidos feitos, embaixo do cardápio. Cada linha mostra o cliente, os itens, o total, um selo
  de pagamento, um selo de status e os botões que se aplicam.

O cardápio vem de `GET {cashier}/products`, a cópia que o Cashier tem do cardápio do Admin. Com o cardápio vazio, a
página oferece **Go to Admin**.

Os botões desta página enviam as requisições para a API do Cashier. A maioria das respostas traz a nova `version` do
pedido, que a página envia na próxima gravação.

::: details Para ir mais fundo: cada requisição que a página Cashier envia
Todos os caminhos vão para o endereço base do Cashier.

| Você clica | Requisição | Corpo | Resposta |
|---|---|---|---|
| O primeiro produto de um carrinho novo | `POST /orders` | `{createdBy: "cashier-1"}` | `{id, version}` |
| Um produto, ou o botão de mais em uma linha | `POST /orders/add-item` | `{orderId, version, productId, quantity: 1}` | `{version, name, unitPrice}` |
| O botão de menos em uma linha, ou a lixeira e **Remove** | `POST /orders/remove-item` | `{orderId, version, productId, quantity}` | `{version}` |
| **Cancel order** embaixo do carrinho | `POST /orders/cancel` | `{orderId, version}` | não é lida |
| **Place order**, um nome, **Place order** | `POST /orders/place` | `{orderId, customer: {name}, version}` | `{version, total}` |
| **Charge**, ou um botão de cartão de teste | `POST /orders/pay` | `{orderId, version, paymentToken}` | `{version, payment, declineReason}` |
| **Cancel** em uma linha, depois **Cancel order** | `POST /orders/cancel` | `{orderId, version}` | `{version, payment, refundFailureReason}` |
| **Retry refund** em uma linha | `POST /orders/refund` | `{orderId, version}` | `{version, payment, refundFailureReason}` |
| **Remake** em uma linha, depois **Remake order** | `POST /orders/remake` | `{orderId, version}` | `{version, remake}` |
:::

O diálogo **Take payment** (receber pagamento) tem cinco botões. **Charge** mostra o total, por exemplo
**Charge $4.50**, e envia o token `tok_approve`. **Use declining test card** envia `tok_decline`.
**Use refund-failing test card** envia `tok_refund_fail`. **Use unreachable test card** envia `tok_unreachable`.
**Pay later** fecha o diálogo. Nenhum dinheiro de verdade se move. Quando o pagamento falha com um erro do servidor ou
uma conexão perdida, o diálogo fecha e a lista Orders recarrega: o Cashier pode ter guardado a solicitação de cobrança, o que
avançou a versão do pedido. [Pagamento](/pt-BR/services/cashier/payment) explica o gateway de cartão falso.

A lista Orders mostra os botões conforme o estado. **Take payment** aparece para um pedido Unpaid ou Declined que não
está cancelado. **Remake** aparece para um pedido Completed ou Handed over. **Cancel** aparece para um pedido Placed,
Preparing ou Completed. **Retry refund** aparece para um pedido Canceled cujo dinheiro ainda não foi devolvido.

### O carrinho {#the-cart}

O carrinho grava no servidor enquanto você clica. O seu primeiro produto cria o pedido no servidor. Cada clique depois
disso adiciona ou remove itens desse pedido. Quando você faz o pedido, ele já tem as suas linhas.

Toda gravação do carrinho passa por uma única fila, na ordem dos cliques. Cada gravação espera a anterior e envia a
`version` mais nova. A tela muda primeiro, então o carrinho parece instantâneo. Se uma gravação falha, a página desfaz
só a mudança daquela gravação e mostra um toast como "Couldn't add Latte" com o motivo dado pelo servidor.

**Em um 409.** A página esvazia o carrinho e mostra "This order was changed elsewhere" com "Start the order again.". O
seu próximo clique em um produto começa um pedido novo.

::: details Para ir mais fundo: gerações, adições pendentes e preços antigos
O código está em [`use-cart.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/use-cart.ts)
e [`serial-queue.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/serial-queue.ts).

- **Uma única criação.** Dois cliques rápidos em um carrinho vazio passam os dois pela fila, então só o primeiro cria o
  pedido. O segundo adiciona a ele.
- **Gerações.** Uma geração é a vida de um pedido do servidor no carrinho. Ela termina quando você faz ou cancela o
  pedido, quando um conflito de versão o descarta, ou quando a criação falha. Uma gravação de uma geração que já
  terminou e que ainda está esperando na fila nunca é enviada. Os diálogos abertos naquela geração se fecham.
- **Preços antigos.** A resposta do add-item traz o nome e o preço unitário que o pedido gravou. A página escreve esses
  valores por cima da linha, então o carrinho mostra o que o servidor vai cobrar, mesmo que o cardápio na tela esteja
  antigo.
- **Adições pendentes.** Enquanto uma adição em uma linha está em andamento, o botão de menos e o **Remove** daquela
  linha ficam desabilitados, porque eles enviam a quantidade mostrada. O **Place order** no diálogo também fica
  desabilitado, com "Confirming prices with the order…", porque o total ainda pode mudar.
- **Um pedido recusado.** Se o Cashier se recusa a fazer o pedido por outro motivo, por exemplo um nome de cliente com
  menos de dois caracteres, o diálogo continua aberto e o carrinho mantém as suas linhas.
:::

### A lista Orders e a camada de respostas {#the-orders-list-and-the-answers-overlay}

A lista Orders faz polling em `GET {cashier}/orders` a cada 3 segundos. É assim que uma linha passa para Preparing e
Completed depois que um barista clica em Start e Complete. Se um polling falha enquanto há linhas na tela, a lista as
mantém e diz **Not up to date, retrying**.

Pagar, cancelar, reembolsar e refazer respondem com o novo estado do pedido. A página mostra essa resposta na linha na
hora, antes mesmo de o modelo de leitura se atualizar. Pense nisso como um post-it na linha que a página joga fora
quando a própria lista mostra a mudança.

**Em um 409** de qualquer uma dessas ações, o diálogo aberto fecha, a lista recarrega e o toast diz "Sam's order was
changed elsewhere" com "Reloading the orders.". Um pagamento recusado não é um erro. O diálogo continua aberto com
"Declined: Card declined (test card)." para você tentar outro cartão.

::: details Para ir mais fundo: como a camada funciona
[`orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/cashier/orders.ts) guarda
`{orders, answers}` no cache.

1. A resposta de uma gravação é guardada por campo, com a versão que ela gerou. Os campos são `status`, `payment`,
   `paymentDeclineReason`, `refundFailureReason` e `remake`.
2. `shownOrders` desenha uma linha com um campo guardado só enquanto a versão do campo for maior que a `version` da
   linha.
3. `mergeOrders` roda a cada polling. Quando uma linha chega à versão de um campo, ele descarta esse campo. As respostas
   de pedidos que a lista ainda não mostra continuam guardadas.
4. Se duas respostas para o mesmo campo se encontram, vence a de versão maior.
5. A página grava as respostas sem mudar o horário de "última busca" do cache. Por isso o **Not up to date** continua
   dependendo só dos pollings de verdade.
:::

<div class="deeper">

**Para ir mais fundo:** [Cashier](/pt-BR/services/cashier/) trata do serviço, e
[Cancelamento e reembolso](/pt-BR/services/cashier/cancel-and-refund) e [Remake](/pt-BR/services/cashier/remake)
tratam desses fluxos.

</div>

## Barista {#barista}

**O que mostra.** Um cartão por comanda aberta, da mais antiga para a mais nova. Cada cartão mostra o cliente, há quanto
tempo o pedido chegou, os itens e os botões **Start** e **Complete**. O tempo fica âmbar depois de 5 minutos e vermelho
depois de 10, e é atualizado a cada 30 segundos. Uma comanda iniciada mostra um selo **Preparing** e perde o botão
**Start**. Uma refeita mostra **Remake**, ou **Remake 2** e assim por diante.

Uma pílula no cabeçalho mostra o estado da conexão ao vivo, que é **Connecting…**, **Live**, **Reconnecting…** ou
**Offline**. Um selo ao lado dela conta as comandas abertas.

| Você clica | Requisição | Resposta |
|---|---|---|
| (a página abre) | `GET {barista}/orders`, e uma conexão SignalR com `{barista}/orderHub` | as comandas abertas |
| **Start** | `POST {barista}/orders/started` com `{orderId, version}` | `{version}`, a versão a enviar com o Complete |
| **Complete** | `POST {barista}/orders/prepared` com `{orderId, version}` | `201`, sem corpo |

Os toasts dizem ao barista o que mudou, por exemplo "New order · Sam", "Remake · Sam", "Sam's order was canceled" com
"Stop preparing it.", e "Sam's order is ready" depois do seu próprio Complete.

**Em um 409.** A página esconde a comanda, diz "Sam's order was changed elsewhere" com "Reloading the orders." e
recarrega uma vez. Se esse recarregamento não puder rodar, por exemplo enquanto a rede está fora, um alerta diz
**Orders may be out of date** e oferece **Retry**.

**Contra o atraso.** Esta é a página mais difícil. As comandas chegam de duas fontes, a lista do GET e as mensagens ao
vivo, e qualquer uma pode chegar atrasada. A página mantém um registro (ledger) do que ela mesma aprendeu e o combina
com cada lista.

<div class="deeper">

**Para ir mais fundo:** [Como o quadro do Barista se mantém certo](/pt-BR/services/web-ui/barista-board) explica passo
a passo o registro, a conexão e as corridas que ele trata.

</div>

## Pickup {#pickup}

**O que mostra.** Um cartão por pedido pronto, Completed e Paid, com o nome do cliente em letras grandes e os itens. Um
selo no cabeçalho conta os pedidos. Sem nenhum, a página mostra **No orders ready**.

| Você clica | Requisição | Resposta |
|---|---|---|
| (a cada 3 segundos) | `GET {cashier}/orders/ready` | os pedidos prontos, do que ficou pronto há mais tempo primeiro |
| **Hand over** | `POST {cashier}/orders/hand-over` com `{orderId, version}` | `202`, sem corpo |

Pickup é uma página da Web UI. Os dados dela vêm da API do Cashier, não de um serviço próprio. Uma entrega bem-sucedida
mostra "Handed over to Sam" e tira o cartão.

**Em um 409.** O cartão some, o quadro recarrega e o toast diz "Sam's order was changed elsewhere" com
"Reloading the board.".

**Contra o atraso.** Um polling ainda pode listar um pedido que você acabou de entregar. A página lembra a versão que
entregou e mantém o cartão escondido até a lista passar dela.

::: details Para ir mais fundo: escondendo pedidos antigos no quadro do Pickup
[`ready-orders.ts`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/src/features/pickup/ready-orders.ts)
guarda `{orders, movedPast}`. `movedPast` liga o id de um pedido a uma versão.

1. Depois que uma entrega dá certo, ou falha com um conflito de versão, a página registra a versão do pedido em
   `movedPast`.
2. `awaitingPickup` esconde cada pedido listado cuja versão é igual ou menor que a sua entrada em `movedPast`.
3. `mergePickup` roda a cada polling. Ele descarta uma entrada quando o pedido sai da lista, ou quando a lista o mostra
   em uma versão maior, por exemplo depois que um remake o deixou pronto de novo.
4. O cache guarda isso para sempre, então sair do Pickup e voltar não traz um nome de volta.
5. O recarregamento depois de um 409 se junta a um polling que já está em andamento, em vez de cancelá-lo.
:::

<div class="deeper">

**Para ir mais fundo:** [Pickup](/pt-BR/services/cashier/pickup) explica a lista de prontos e a entrega do lado do
Cashier.

</div>

## Rodando no Docker {#running-in-docker}

O [`Dockerfile`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/Dockerfile) faz o build em dois
[estágios](https://docs.docker.com/build/building/multi-stage/). O primeiro estágio usa o Node 24 para rodar `npm ci` e
`npm run build`. O segundo copia só os arquivos gerados para uma imagem do [nginx](https://nginx.org/en/docs/), um
servidor web pequeno. O Compose a expõe na porta 5000.

O [`nginx.conf`](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/nginx.conf) define algumas regras. A
mais importante envia o `index.html` para qualquer endereço que não seja um arquivo, então recarregar `/barista` ainda
abre o app.

::: details Para ir mais fundo: cada regra do nginx
| Caminho | O que o nginx faz |
|---|---|
| `/config.json` | Envia com `Cache-Control: no-store`, para que um navegador nunca guarde uma cópia antiga |
| `/assets/` | Deixa os navegadores guardarem os arquivos empacotados em cache por um ano. Os nomes deles mudam a cada build |
| `/healthz` | Responde `200 Ok`, para um health check |
| qualquer outro caminho | Envia o `index.html` se nenhum arquivo corresponder, então `/barista` funciona quando você recarrega |

O nginx também comprime JavaScript, CSS e JSON com gzip.
:::

## Testes e lint {#tests-and-lint}

Rode estes comandos a partir de `src/UI/NCafe.Web`:

```sh
npm ci
npm run lint
npm test
npm run build
```

| Script | Roda |
|---|---|
| `npm run dev` | O servidor de desenvolvimento do Vite |
| `npm run lint` | O [ESLint](https://eslint.org/docs/latest/), uma ferramenta que aponta padrões de código arriscados |
| `npm test` | O [Vitest](https://vitest.dev/guide/) uma vez, todos os testes |
| `npm run build` | `tsc -b` para verificar os tipos, depois `vite build` |
| `npm run preview` | Serve o app gerado a partir de `dist` |

Os testes rodam no [jsdom](https://github.com/jsdom/jsdom), uma imitação de navegador que roda dentro do Node. Eles
usam a [React Testing Library](https://testing-library.com/docs/react-testing-library/intro/) para clicar em botões e
ler a tela como um usuário faria. Os testes de página trocam o `fetch` do navegador por um falso que devolve respostas
preparadas. Os testes da página Barista também trocam a biblioteca SignalR por um hub falso. Os testes que precisam do
temporizador de 10 segundos do Barista usam temporizadores falsos.

São mais de 200 testes. Os maiores grupos cobrem o quadro do Barista, com todas as ordens em que mensagens e GETs podem
chegar, e os fluxos de carrinho, pagamento, cancelamento, reembolso e remake do Cashier. Um teste sobe um servidor Vite
de verdade para conferir que o `/config.json` usa o endereço do gateway que o Aspire passa.

O ESLint usa as regras recomendadas para JavaScript, TypeScript e hooks do React
([configuração](https://github.com/fredimachado/NCafe/blob/main/src/UI/NCafe.Web/eslint.config.js)). O
[workflow de pull request](/pt-BR/contributing/ci) roda os quatro comandos em todo pull request para a `main`.

<div class="deeper">

**Para ir mais fundo:** a [pasta do código](https://github.com/fredimachado/NCafe/tree/main/src/UI/NCafe.Web) tem o
código. [Experimente](/pt-BR/run/try-it) passa por cada página.

</div>

## Saiba mais {#learn-more}

- React, [Quick start](https://react.dev/learn)
- TanStack Query, [Overview](https://tanstack.com/query/latest/docs/framework/react/overview) e
  [Caching](https://tanstack.com/query/latest/docs/framework/react/guides/caching)
- Vite, [Getting started](https://vite.dev/guide/)
- MDN, [Single-page application](https://developer.mozilla.org/en-US/docs/Glossary/SPA)
