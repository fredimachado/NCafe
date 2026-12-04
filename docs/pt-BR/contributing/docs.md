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

## Como o site é publicado {#how-the-site-is-published}

O [workflow Docs](https://github.com/fredimachado/NCafe/blob/main/.github/workflows/docs.yml) roda quando uma mudança
mexe em `docs/`, em `images/` ou no próprio workflow.

- Em um pull request, ele faz o build do site. Um link quebrado ou um erro de Markdown faz a verificação falhar.
- Em um push para a `main`, ele faz o build do site e publica no GitHub Pages.

O GitHub Pages precisa estar configurado, uma vez, para publicar a partir do GitHub Actions, em
**Settings → Pages → Build and deployment → Source** no repositório.

Toda página tem um link **Sugira uma mudança nesta página** no fim. Ele abre o arquivo Markdown da página no GitHub,
pronto para editar.
