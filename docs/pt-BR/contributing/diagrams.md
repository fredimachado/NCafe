# Diagramas e o GIF de demonstração

::: tip Em resumo
Os diagramas animados dos fluxos, o diagrama de CQRS, o GIF do app em uso e as capturas de tela da interface de
terminal do Berthy ficam todos em `images/`, e scripts geram todos eles. Para mudar um, mude o script dele e rode de
novo. Nunca edite esses arquivos à mão.
:::

## Feitos por scripts, não à mão {#made-by-scripts-not-by-hand}

Pense em um quadro de cardápio impresso. Para mudar um preço, você muda o modelo e imprime o quadro de novo. Você não
pinta por cima do quadro antigo, porque a próxima impressão traria o preço antigo de volta.

As imagens do NCafe funcionam do mesmo jeito. Cada uma vem de um script em
[`tools/`](https://github.com/fredimachado/NCafe/tree/main/tools), e o script reescreve o arquivo em
[`images/`](https://github.com/fredimachado/NCafe/tree/main/images) toda vez que roda:

| Arquivo em `images/` | O que mostra | Gerado por |
|---|---|---|
| `ncafe-order-to-pickup.svg` | Do pedido à retirada | `tools/diagrams/animations.mjs` |
| `ncafe-cancel-and-refund.svg` | Cancelamento e reembolso | `tools/diagrams/animations.mjs` |
| `ncafe-remake.svg` | Refazer sem cobrança | `tools/diagrams/animations.mjs` |
| `ncafe-when-things-fail.svg` | Quando o RabbitMQ ou uma réplica falha | `tools/diagrams/animations.mjs` |
| `ncafe-cqrs-event-sourcing.svg` | CQRS e event sourcing, como imagem parada | `tools/diagrams/cqrs.mjs` |
| `ncafe-in-action.gif` | Admin, Cashier, Barista e Pickup em uso | `tools/demo-gif/record.mjs` |
| `berthy-ui-apps.png`, `berthy-ui-logs.png`, `berthy-ui-server.png` | A interface de terminal do Berthy em três das abas dela | `tools/berthy-ui/screenshots.mjs` |

Este site copia `images/` para o build, então uma página aponta para uma imagem como `/images/ncafe-remake.svg`. Veja
[Edite este site](/pt-BR/contributing/docs#diagrams-and-images).

Os diagramas são arquivos [SVG](https://en.wikipedia.org/wiki/Scalable_Vector_Graphics). SVG é um formato de imagem
escrito como texto, por isso fica nítido em qualquer tamanho. Os quatro diagramas de fluxo se movem com
[SMIL](https://developer.mozilla.org/docs/Web/SVG/Guides/SVG_animation_with_SMIL), tags de animação dentro do próprio
SVG. Eles não precisam de JavaScript, então rodam em lugares que bloqueiam scripts, como um README no GitHub.

## Mude um diagrama de fluxo {#change-a-flow-diagram}

Edite o [`tools/diagrams/animations.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/diagrams/animations.mjs)
e rode-o com o [Node.js](https://nodejs.org/) a partir da raiz do repositório. O comando é igual no Bash e no
PowerShell:

```sh
node tools/diagrams/animations.mjs
```

Ele reescreve os quatro SVGs de fluxo e imprime uma linha por arquivo, com o número de passos, quanto dura um ciclo e o
tamanho do arquivo. O script usa só os módulos nativos do Node, então não há nada para instalar antes.

Cada diagrama é um **cenário**, um objeto simples perto do fim do arquivo. O `file` dele dá o nome do SVG, `title` é o
título desenhado nele e `steps` é a história, um passo de cada vez. Cada passo tem um `title`, um `text` e uma linha
`code` mostrados embaixo da imagem, e uma lista de `flows`, as fichas que se movem.

::: details Para ir mais fundo: como um cenário é escrito
- `N` dá a posição e o tamanho de cada caixa como `[x, y, width, height]`. `R` dá cada rota entre duas caixas, com o
  nome `'from>to'`, como `'pCashier>capi'`, como uma lista de pontos.
- Um fluxo diz a sua rota em `r`, o seu tipo em `k` e o seu rótulo em `l`. O tipo escolhe a cor: `http`, `event`,
  `msg`, `hub`, `rm` (modelo de leitura) ou `err`. Uma rota que não está em `R` para o script com `no route ...`.
- `then` muda o que uma caixa mostra quando a ficha chega, como adicionar um evento a um stream. `set` muda uma caixa
  no começo de um passo.
- `par: true` inicia um fluxo ao mesmo tempo que o anterior. `rev: true` percorre a rota de trás para frente.
  `fail: true` para a ficha no meio do caminho e desenha um X.
- A viagem de uma ficha leva o comprimento da rota a 430 pixels por segundo, mantida entre 0,55 e 1,5 segundo. Um passo
  dura 5,5 segundos, a menos que defina o próprio `min`, e mais se os fluxos dele precisarem de mais tempo.
- O laço no fim do arquivo, `for (const sc of [happy, cancel, remake, resilience])`, lista os cenários que serão
  gravados. Adicione um objeto de cenário novo a essa lista.
:::

## Mude o diagrama de CQRS {#change-the-cqrs-diagram}

Edite o [`tools/diagrams/cqrs.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/diagrams/cqrs.mjs) e rode-o
a partir da raiz do repositório:

```sh
node tools/diagrams/cqrs.mjs
```

Ele reescreve `images/ncafe-cqrs-event-sourcing.svg` e imprime `ncafe-cqrs-event-sourcing.svg written`. Este não se
move. Ele é desenhado no mesmo estilo dos diagramas de fluxo.

## Confira e faça commit de um diagrama {#check-and-commit-a-diagram}

1. Abra o SVG novo em um navegador e assista a um ciclo completo.
2. Para vê-lo neste site, rode `npm run dev` em `docs/`. Isso copia `images/` de novo antes de o site subir.
3. Faça commit do script e do SVG juntos, para que a próxima pessoa que rodar o script tenha a mesma imagem.

Um pull request que muda `images/` roda o [workflow Docs](/pt-BR/contributing/ci#the-docs-workflow), que refaz o build
do site com a imagem nova.

## Grave o GIF de demonstração {#record-the-demo-gif}

O [`tools/demo-gif/record.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/demo-gif/record.mjs) grava o
`images/ncafe-in-action.gif`. Ele usa o [Playwright](https://playwright.dev/), uma biblioteca que controla um navegador
real a partir de código, para clicar pelo app rodando como uma pessoa faria. Depois o [ffmpeg](https://ffmpeg.org/),
uma ferramenta de linha de comando para vídeo, transforma a gravação em um GIF.

```mermaid
flowchart LR
  S["record.mjs"] -- "confere e adiciona produtos" --> G["Gateway"]
  S -- "controla" --> B["Chromium"]
  B -- "clica pelo app" --> UI["Web UI"]
  B -- "vídeo" --> F["ffmpeg"]
  F -- "grava" --> GIF[("images/<br/>ncafe-in-action.gif")]
```

### O que você precisa {#what-you-need}

- Node.js, para rodar o script.
- O ffmpeg no seu [PATH](https://en.wikipedia.org/wiki/PATH_(variable)), a lista de pastas onde o seu shell procura
  comandos. Confira com `ffmpeg -version`.
- O [Chromium](https://playwright.dev/docs/browsers) do Playwright, o navegador open source por trás do Chrome. Os
  passos abaixo instalam esse navegador.
- O NCafe rodando, com o gateway e a web UI acessíveis da sua máquina. [Rode o NCafe](/pt-BR/run/prerequisites) mostra
  os três jeitos.
- Dados vazios. A demonstração cria um produto chamado "Flat white" e um pedido para Sam, então nenhum dos dois pode
  existir ainda. Zere o KurrentDB, o RabbitMQ e o Redis juntos, como mostra
  [Apague e reconstrua os dados](/pt-BR/operations/reset).

### Rode o script {#run-it}

Em `tools/demo-gif`, instale os pacotes do script e o navegador uma vez e depois grave. Os comandos são iguais no Bash
e no PowerShell:

```sh
npm ci
npx playwright install chromium
npm run record -- <web UI URL> <gateway URL>
```

O `--` diz ao npm para repassar os dois endereços ao script. O endereço da web UI vem primeiro, o do gateway em
segundo:

| Como o NCafe roda | URL da web UI | URL do gateway |
|---|---|---|
| [Docker Compose](/pt-BR/run/docker) | `http://localhost:5000` | `http://localhost:5050` |
| [Standalone](/pt-BR/run/standalone), web UI com Vite | `http://localhost:5173` | `http://localhost:5050` |
| [Aspire](/pt-BR/run/aspire) | O recurso `web-ui` | O recurso `gateway` |

Sob o Aspire, veja os dois endereços na página **Resources** do painel, ou rode `aspire describe`. Para o Docker
Compose, o comando completo é:

```sh
npm run record -- http://localhost:5000 http://localhost:5050
```

O script termina imprimindo `Wrote ` e o caminho do GIF. Cada execução deixa para trás o "Flat white" e o pedido de
Sam, então zere os dados de novo antes da próxima gravação.

### O que o script faz {#what-the-script-does}

1. Ele lê `/admin/products` e `/cashier/orders` pelo gateway. Se o "Flat white" ou qualquer pedido existir, ele para.
2. Ele cria Latte, Cappuccino e Long black com `POST /admin/products`, pulando os que já existem. Depois espera até
   cerca de 30 segundos para o cardápio do Cashier, `/cashier/products`, listar pelo menos três produtos.
3. Ele abre o Chromium em 1280 por 720 pixels no modo claro e grava um vídeo. O vídeo não mostra o ponteiro real do
   mouse, então o script desenha o seu próprio, com um anel em cada clique.
4. Ele percorre o app:
   - Em **Admin**, cria o Flat white a 4.50 e depois edita o Long black para 4.20.
   - Em **Cashier**, adiciona Flat white, Latte e Long black, faz o pedido para Sam, clica no botão que começa com
     **Charge** no diálogo de pagamento e rola até a lista de pedidos (Orders).
   - Em **Barista**, espera a comanda de Sam, clica em **Start** e depois em **Complete**.
   - Em **Pickup**, clica em **Hand over to Sam**.
   - De volta ao **Cashier**, mostra a lista Orders.
5. O ffmpeg transforma o vídeo em um GIF a 8 quadros por segundo, com 960 pixels de largura e uma paleta de 32 cores. O
   script apaga o vídeo e grava `images/ncafe-in-action.gif`.

O script encontra os botões pelos rótulos, como **New product**, **Place order** e **Hand over to Sam**, e os campos de
formulário pelo `id`, como `#product-name` e `#customer-name`. Se você renomear algum deles na web UI, mude o script
também.

::: details Para ir mais fundo: quando o gravador para
| Mensagem | O que significa |
|---|---|
| `Usage: npm run record -- <web UI URL> <gateway URL>` | Falta um dos endereços, ou os dois. Confira o `--`. |
| `Start from empty data: reset KurrentDB, RabbitMQ and Redis together (see https://fredimachado.github.io/NCafe/operations/reset), then run again.` | O "Flat white" ou um pedido já existe. Zere os três armazenamentos. |
| `GET /admin/products failed: ...` | O gateway respondeu com um erro. Confira a URL do gateway e se o Admin está rodando. |
| `Timed out waiting for the Cashier menu to list the seeded products` | A cópia do cardápio do Cashier não foi preenchida. Veja [O Cashier não mostra produtos](/pt-BR/operations/troubleshooting#cashier-shows-no-products). |
| Um erro que menciona `ffmpeg` e `ENOENT` | O ffmpeg não está no seu PATH. |

Se o Playwright disser que o executável do navegador não existe, rode `npx playwright install chromium` de novo.
:::

## Tire as capturas de tela do Berthy {#take-the-berthy-screenshots}

O [`tools/berthy-ui/screenshots.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/berthy-ui/screenshots.mjs)
tira as três imagens da interface de terminal do Berthy que estão em
[Publique com o Berthy](/pt-BR/run/berthy#the-terminal-ui): as abas Apps, Logs e Server. Ele escreve uma fita para o
[VHS](https://github.com/charmbracelet/vhs), uma lista de teclas que o VHS digita num terminal de verdade, com uma
captura de tela depois que cada aba abre. Depois o ffmpeg salva cada captura com uma paleta de 256 cores, o que mantém
cada pixel de um terminal e deixa o arquivo com mais ou menos metade do tamanho.

Ele precisa do VHS e dos dois programas que o VHS roda, o ttyd e o ffmpeg, no seu PATH. Também precisa da CLI `berthy`
com um contexto para o ambiente, e de todos os apps desse ambiente rodando: as imagens mostram o ambiente como ele
está naquele momento. Da raiz do repositório, para o `dev`:

```sh
node tools/berthy-ui/screenshots.mjs
```

Para tirar as imagens em outro ambiente, ponha o nome dele depois do script. O script termina mostrando `Wrote ` e o
caminho de cada imagem. A imagem da aba Logs acompanha o Barista, o quarto app da lista. Nunca a aponte para o
`aspire-dashboard`: o log do painel traz o link de login dele, com o token.

## Redesenhe os ícones da web UI {#redraw-the-web-ui-s-icons}

O [`tools/icons/render.mjs`](https://github.com/fredimachado/NCafe/blob/main/tools/icons/render.mjs) desenha o ícone da
aba do navegador e os dois ícones que o [manifesto do web app](https://developer.mozilla.org/docs/Web/Progressive_web_apps/Manifest)
cita, a partir da marca de café no topo da barra lateral e das cores do tema. Ele grava `favicon.ico`, `icon-192.png` e
`icon-512.png` em `src/UI/NCafe.Web/public`. Assim como o gravador do GIF, ele usa o Chromium do Playwright. Em
`tools/icons`:

```sh
npm ci
npx playwright install chromium
npm run render
```

<div class="deeper">

**Para ir mais fundo:** [Edite este site](/pt-BR/contributing/docs) explica como as páginas usam essas imagens. Os
scripts ficam em [`tools/diagrams`](https://github.com/fredimachado/NCafe/tree/main/tools/diagrams),
[`tools/demo-gif`](https://github.com/fredimachado/NCafe/tree/main/tools/demo-gif),
[`tools/berthy-ui`](https://github.com/fredimachado/NCafe/tree/main/tools/berthy-ui) e
[`tools/icons`](https://github.com/fredimachado/NCafe/tree/main/tools/icons).

</div>

## Saiba mais {#learn-more}

- MDN, [SVG animation with SMIL](https://developer.mozilla.org/docs/Web/SVG/Guides/SVG_animation_with_SMIL)
- Playwright, [Getting started](https://playwright.dev/docs/intro)
- Playwright, [Browsers](https://playwright.dev/docs/browsers)
- [Documentação do ffmpeg](https://ffmpeg.org/documentation.html)
- Charm, [VHS](https://github.com/charmbracelet/vhs)
