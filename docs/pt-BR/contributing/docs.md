# Edite este site

::: tip Em resumo
Este site é uma pasta de arquivos Markdown na pasta `docs/` do repositório. O [VitePress](https://vitepress.dev/)
transforma esses arquivos no site, e um workflow do GitHub Actions publica o site no GitHub Pages quando uma mudança
nele chega à `main`. Esta página mostra como ver sua mudança antes de publicar, onde fica cada tipo de página e como
as páginas deste site são escritas.
:::

## Veja o site na sua máquina {#preview-the-site-on-your-machine}

Você precisa do [Node.js](https://nodejs.org/) 24, a mesma versão que a web UI usa. A partir da raiz do repositório:

```sh
cd docs
npm ci
npm run dev
```

Abra o endereço que ele mostra, `http://localhost:5173/NCafe/`. A página recarrega sozinha quando você salva um
arquivo Markdown. As páginas em português ficam em `http://localhost:5173/NCafe/pt-BR/`.

Antes de abrir um pull request, faça o build do site uma vez:

```sh
npm run build
```

O build falha se alguma página tiver um link para uma página ou um título que não existe, então um link quebrado
nunca chega ao site publicado. Ele também falha quando falta uma página ou uma seção em uma tradução; veja
[Traduza este site](/pt-BR/contributing/translations). O `npm run preview` serve o site pronto para você conferir.

## Onde fica cada coisa {#where-things-live}

| Caminho | O que tem |
|---|---|
| `docs/index.md` | A página inicial |
| `docs/guide/` | Comece aqui: as páginas de visão geral |
| `docs/run/` | Como instalar e rodar o NCafe |
| `docs/concepts/` | Uma ideia por página, explicada do zero |
| `docs/services/` | Uma página ou pasta por serviço, com os detalhes do código |
| `docs/operations/` | Falhas, dead letters, eventos estacionados, resets e solução de problemas |
| `docs/reference/` | Endpoints, mensagens, configurações, portas, o mapa do projeto, as tecnologias e o glossário |
| `docs/contributing/` | Páginas para quem muda o NCafe, como esta |
| `docs/pt-BR/` | A cópia em português do Brasil de cada página, nos mesmos caminhos |
| `docs/.vitepress/config.mts` | As configurações do site |
| `docs/.vitepress/structure.ts` | As páginas e os grupos da barra lateral e do menu do topo, na ordem de leitura |
| `docs/.vitepress/locales/` | Um arquivo por idioma, com os nomes da barra lateral e os textos da interface |
| `docs/.vitepress/theme/` | As cores, alguns estilos por cima do tema padrão e os menus de idioma com bandeiras |
| `docs/book/` | Os livros em PDF feitos destas páginas: o script de build, o layout de impressão, o texto próprio do livro e a versão dele |
| `images/` (raiz do repositório) | Diagramas, capturas de tela e o GIF de demonstração, compartilhados com o README |

Para adicionar uma página, crie o arquivo Markdown, adicione o caminho dele em `docs/.vitepress/structure.ts` e dê a
ele um nome na barra lateral em cada arquivo de `docs/.vitepress/locales/`. Depois adicione a tradução no mesmo
caminho em cada pasta de idioma, como `docs/pt-BR/`. A ordem em `structure.ts` é a ordem de leitura, da visão geral
até a referência.

## Como uma página é escrita {#how-a-page-is-written}

O site é para quem está conhecendo essas ideias agora, então toda página segue o mesmo formato.

1. **Uma abertura curta.** Comece com uma caixa `::: tip Em resumo` de duas ou três frases que diz o que a página
   cobre.
2. **Primeiro a versão simples.** Explique a ideia com palavras do dia a dia, com um exemplo do café quando couber.
3. **Depois a versão do NCafe.** Mostre como o código faz isso, com um diagrama se houver um fluxo ou um conjunto de
   estados.
4. **Os detalhes no fim, recolhidos.** Coloque números exatos, casos de borda e condições de corrida em um bloco
   `::: details`, para que um iniciante possa pular.
5. **Um caminho para descer.** Termine uma seção com um "Para ir mais fundo" que aponta para a próxima página, mais
   detalhada, ou para o arquivo do código:

   ```md
   <div class="deeper">

   **Para ir mais fundo:** [O outbox](/pt-BR/concepts/outbox) explica como um evento armazenado vira uma mensagem.

   </div>
   ```

Algumas regras deixam as páginas fáceis de ler:

- Explique cada termo técnico na primeira vez que a página usa, com um link para uma boa fonte, como a Wikipédia, o
  Microsoft Learn, o MDN ou a documentação da própria ferramenta. Adicione termos novos ao
  [glossário](/pt-BR/reference/glossary).
- Escreva frases curtas na voz ativa: "o Cashier armazena o evento", e não "o evento é armazenado".
- Use os nomes exatos do código, entre crases: `OrderPlaced`, `POST /orders/pay`, `RabbitMq:QueuePrefix`.
- Confira cada fato no código. O código é a fonte da verdade, e uma página errada é pior do que uma página que não
  existe.
- Escreva títulos só com a primeira letra maiúscula e use palavras simples: "usar", e não "utilizar".

## Diagramas e imagens {#diagrams-and-images}

Desenhe fluxos e ciclos de vida com [Mermaid](https://mermaid.js.org/) em um bloco cercado. O site desenha os
diagramas no navegador e acompanha o modo claro e o escuro:

````md
```mermaid
sequenceDiagram
  Cashier->>RabbitMQ: OrderPlacedMessage
  RabbitMQ->>Barista: entrega
```
````

Mantenha cada diagrama pequeno, com uns dez blocos no máximo. Divida uma história maior em dois diagramas. A coluna de
texto tem uns 700 pixels de largura, e um diagrama mais largo encolhe para caber. Quem lê pode clicar em um diagrama ou
imagem que encolheu para ver no tamanho real, o que `docs/.vitepress/theme/index.ts` cuida, mas um diagrama que cabe é
mais fácil de ler. Uma cadeia longa de blocos cabe melhor como `flowchart TB` do que como `flowchart LR`.

As imagens ficam na pasta `images/` do repositório, para que o README e o site compartilhem os mesmos arquivos. Antes
de cada `npm run dev` e `npm run build`, o `docs/scripts/copy-images.mjs` copia essa pasta para `docs/public/images`,
que o git ignora. Use uma imagem em qualquer página com um caminho que começa com `/images/`, por exemplo
`![Remake](/images/ncafe-remake.svg)`. As imagens são as mesmas em todos os idiomas. Os SVGs animados são gerados por
scripts; [Diagramas e o GIF de demonstração](/pt-BR/contributing/diagrams) explica como mudá-los.

## Gere os livros em PDF {#make-the-pdf-books}

As mesmas páginas também geram dois livros em PDF, um em inglês e um em português do Brasil. Cada grupo da barra
lateral vira uma parte do livro e cada página um capítulo, na ordem da barra lateral. O livro acrescenta o que um livro
impresso tem: uma capa, uma folha de rosto, uma página de agradecimentos, um sumário com números de página, cabeçalhos
no alto de cada página, figuras numeradas e uma última página sobre o autor.

Uma página marcada com `book: false` no `structure.ts` fica no site, mas não nos livros, como esta página e
[Traduza este site](/pt-BR/contributing/translations): elas tratam do site. Um link de um capítulo para ela vai para o
site.

O build usa um navegador de verdade, o [Chromium](https://www.chromium.org/), por meio do
[Playwright](https://playwright.dev/). Instale uma vez e depois faça o build:

```sh
cd docs
npm ci
npx playwright install chromium
npm run book
```

Os livros ficam em `docs/book/dist/`, que o git ignora, com a versão no nome: `NCafe-v1.0.0-en.pdf` e
`NCafe-v1.0.0-pt-BR.pdf`. Cada um leva um ou dois minutos. Duas opções ajudam enquanto você mexe no layout:

- `npm run book -- --lang pt-BR` gera um idioma só.
- `npm run book -- --sample` gera um livro curto, com os dois primeiros capítulos de cada parte, em poucos segundos.
- `npm run book -- --print` gera a edição para imprimir em papel, e `--shop mixam` a faz para a Mixam em vez da Lulu.
  As duas estão descritas [mais abaixo](#print-the-book).

### Como o livro é feito {#how-the-book-is-made}

O `docs/book/build.ts` lê o `docs/.vitepress/structure.ts` para saber a ordem e transforma cada página em HTML com o
próprio renderizador de Markdown do VitePress, então o código fica destacado do mesmo jeito que no site. Depois o
Chromium diagrama as páginas com o [Paged.js](https://pagedjs.org/), uma biblioteca que divide uma página web em
páginas de livro, e imprime tudo em PDF. O [pdf-lib](https://pdf-lib.js.org/) acrescenta o título, o autor e rótulos
de página que batem com os números impressos.

| Arquivo | O que faz |
|---|---|
| `docs/book/build.ts` | Junta as páginas, monta o HTML do livro, imprime o PDF e acrescenta os metadados |
| `docs/book/client.js` | Roda no navegador: reescreve os links, monta as figuras, desenha os diagramas Mermaid |
| `docs/book/book.css` | O layout de impressão: tamanho da página, margens, cabeçalhos e a aparência de cada bloco |
| `docs/book/print.css` | A edição para imprimir em papel, por cima do `book.css`. O `build.ts` lista o tamanho da página, a sangria e as margens de cada gráfica |
| `docs/book/cover.css` | A capa do livro impresso: quarta capa, lombada e capa numa página só |
| `docs/book/locales/` | O texto que só o livro tem, por idioma: título, agradecimentos, prefácio, apresentação das partes, sobre o autor |
| `docs/book/author.jpg` | A foto do autor, na última página |
| `docs/book/edition.json` | A versão do livro e a data de publicação |
| `docs/book/CHANGELOG.md` | O que mudou em cada versão do livro |

Algumas coisas ficam diferentes no papel:

- Um link para outra página leva ao capítulo dela no PDF, e uma nota "Para ir mais fundo" mostra o número da página.
- Os blocos `::: details` saem abertos, e um grupo de abas de código mostra todas as abas.
- Um SVG animado mostra o último passo, parado, com o endereço da página onde ele roda. O GIF de demonstração mostra um
  quadro.
- Um diagrama Mermaid encolhe até caber numa página.
- Uma palavra nunca se divide entre duas páginas, e um parágrafo dividido entre duas páginas deixa pelo menos duas
  linhas em cada uma.

O build avisa quando um link sai do livro para o site, quando algo é mais largo que a coluna de texto, quando um texto
passa do pé da página (o PDF o deixaria de fora), quando um parágrafo deixa uma linha sozinha numa página e quando um
título fecha uma página. Leia os avisos e depois abra o PDF e olhe as páginas que você mudou.

### Imprima o livro em papel {#print-the-book}

Os livros de uma release são feitos para ler na tela. Para encomendar exemplares impressos numa gráfica sob demanda,
gere a edição de impressão. Ela é feita para uma de duas gráficas, a [Lulu](https://www.lulu.com/) (a padrão) ou a
[Mixam](https://mixam.com.au/):

```sh
npm run book -- --print
npm run book -- --print --shop mixam
```

Cada comando grava um livro por idioma ao lado dos outros livros, com o nome da gráfica, como
`NCafe-v1.0.0-pt-BR-lulu.pdf`, e uma capa para ele, como `NCafe-v1.0.0-pt-BR-lulu-cover.pdf`. Nem uma release nem o
workflow Book geram esses arquivos, então eles não mudam nada nos livros que as pessoas baixam. O texto da edição de
impressão é o mesmo, com estas diferenças:

- A página tem um tamanho que a gráfica oferece, com sangria em cada lado: papel que a gráfica corta fora. Escolha esse
  tamanho ao fazer o pedido.

  | Gráfica | Tamanho | Sangria | Margem na lombada |
  |---|---|---|---|
  | Lulu | Executive, 7 × 10 polegadas | 0,125 polegada | 1,125 polegada |
  | Mixam | Royal, 156 × 234 mm | 3 mm | 22 mm |

  As margens mantêm o texto fora das áreas de segurança de cada gráfica: 0,5 polegada do corte na Lulu e, na Mixam,
  12 mm da lombada e 5 mm das outras bordas. A página menor da Mixam dá um livro com mais páginas.
- Não há página de capa. A gráfica imprime a capa de um arquivo próprio, descrito mais abaixo.
- Nada é transparente e nenhuma página é preenchida de cor. Os diagramas animados ficam claros, e eles e os diagramas
  Mermaid mais largos ficam deitados numa página só deles, para que nenhum rótulo fique menor que 5 pt. Nenhuma linha
  é mais fina que 0,5 pt.
- Uma captura de tela com menos de 200 pixels por polegada sai menor, mas nunca com menos de 3 polegadas de largura.
  Uma figura que ainda fica abaixo de 200 assim, como a `architecture.png` em
  [Clean Architecture](/pt-BR/concepts/clean-architecture), é ampliada suavemente, o que não acrescenta detalhe. Uma
  captura escura, como o terminal do Berthy, fica clara, e as partes transparentes de uma figura ficam brancas.

As cores continuam. Escolha na gráfica o miolo colorido, ou o preto e branco, que custa menos e imprime as cores em
tons de cinza. As cores do PDF são RGB, como o Chromium as grava, e a gráfica as converte para a impressora. A Mixam
prefere arquivos em CMYK, mas aceita RGB.

O arquivo da capa é uma página só: a quarta capa, a lombada e a capa lado a lado, com a sangria em volta. A capa é a
primeira página do livro para baixar. A quarta capa tem alguns parágrafos sobre o livro, escritos em `backCover` em
`docs/book/locales/`, e deixa vazio o canto de baixo à direita para o código de barras do ISBN da gráfica. A lombada
tem o título e o autor, lidos de cima para baixo.

A largura da lombada depende do número de páginas e do papel:

- Para a Lulu, o build calcula essa largura para o papel padrão dela, que dá 1,119 polegada para 470 páginas.
- A Mixam mostra a largura no carrinho de compras depois que você escolhe o papel e o número de páginas, então o
  primeiro build não gera a capa e avisa isso.

Quando a gráfica mostrar uma largura que o build não sabe, gere de novo a capa desse idioma com ela, em milímetros ou
polegadas:

```sh
npm run book -- --print --shop mixam --lang pt-BR --spine 28.4mm
```

Ao enviar a capa, confira se o tamanho dela é o tamanho que a gráfica pede.

### Publique uma nova versão {#release-a-new-book-version}

A versão impressa na capa e na página de créditos vem do `docs/book/edition.json`. Aumente o último número para
correções, o do meio quando páginas forem acrescentadas ou reescritas, e o primeiro quando a estrutura do livro mudar.

1. Mude `version` e `date` no `docs/book/edition.json`.
2. Acrescente uma seção para a versão no topo do `docs/book/CHANGELOG.md`.
3. Faça o merge da mudança na `main`.
4. Crie no commit a tag `book-v` mais a versão, como `book-v1.1.0`, e faça o push da tag.

O [workflow Book](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/book.yml) então gera os dois
livros, confere se a tag bate com o `edition.json` e publica os livros como uma release do GitHub, com a seção do
changelog como notas. A release também traz cada livro com um nome sem a versão, como `NCafe-pt-BR.pdf`, e fica marcada
como a release mais recente (latest) do repositório. Os links da página inicial e do README apontam para
`releases/latest/download/NCafe-pt-BR.pdf`, então sempre levam ao livro mais novo. Outra release marcada como latest
quebraria esses links, então nenhuma outra release deste repositório pode ser marcada como latest. Um pull request que muda `docs/book/` também gera os livros e os anexa à execução do workflow,
para você baixar e conferir.

## Como o site é publicado {#how-the-site-is-published}

O [workflow Docs](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) roda quando uma mudança
mexe em `docs/`, em `images/` ou no próprio workflow.

- Em um pull request, ele faz o build do site. Um link quebrado ou um erro de Markdown faz a verificação falhar.
- Em um push para a `main`, ele faz o build do site e publica no GitHub Pages.

O GitHub Pages precisa estar configurado, uma vez, para publicar a partir do GitHub Actions, em
**Settings → Pages → Build and deployment → Source** no repositório.

Toda página tem um link **Sugira uma mudança nesta página** no fim. Ele abre o arquivo Markdown da página no GitHub,
pronto para editar.
