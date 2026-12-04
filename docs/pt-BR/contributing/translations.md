# Traduza este site

::: tip Em resumo
O site está em inglês e em português do Brasil. Cada idioma guarda as páginas na própria pasta, com os mesmos nomes de
arquivo das páginas em inglês, mais um arquivo com o texto do menu e da interface. O build falha quando falta uma
página ou uma seção em um idioma, então os idiomas não ficam desencontrados. Esta página mostra como mudar uma página
em todos os idiomas, como traduzir uma página e como adicionar um idioma novo.
:::

## Como os idiomas estão organizados {#how-the-languages-are-laid-out}

| Idioma | Páginas | Texto da interface | Endereço |
|---|---|---|---|
| Inglês | `docs/` | `docs/.vitepress/locales/en.ts` | `/NCafe/concepts/outbox` |
| Português do Brasil | `docs/pt-BR/` | `docs/.vitepress/locales/pt-BR.ts` | `/NCafe/pt-BR/concepts/outbox` |

O inglês é a fonte. Cada outro idioma tem uma página para cada página em inglês, no mesmo caminho dentro da sua pasta,
para que o menu de idiomas na barra do topo leve quem lê para a mesma página em outro idioma.

Três arquivos ligam os idiomas:

- `docs/.vitepress/structure.ts` lista as páginas e os grupos na ordem de leitura. Todos os idiomas usam esse arquivo,
  então a barra lateral e o menu do topo têm a mesma forma em todos eles.
- `docs/.vitepress/locales/<idioma>.ts` dá a um idioma os seus textos: o nome e a bandeira do idioma no menu, os nomes
  da barra lateral e do menu do topo, e o texto que o próprio VitePress mostra, como "Nesta página" e "Próxima página".
- `docs/.vitepress/locales/index.ts` lista os idiomas. A chave de cada um é o nome da pasta e o começo do endereço.

O README do repositório também tem traduções, ao lado dele: `README.pt-BR.md`. Uma linha no topo de cada README leva aos
outros. Quando você mudar o `README.md`, faça a mesma mudança nas traduções. O build não confere os READMEs.

## Quando você muda uma página em inglês {#when-you-change-an-english-page}

Faça a mesma mudança em cada tradução daquela página, no mesmo pull request. Se você não escreve em um idioma, copie o
seu texto novo em inglês para a página daquele idioma, mantenha a mesma estrutura e avise no pull request, para que
alguém que fala o idioma traduza depois. Uma página com um trecho em inglês é melhor do que uma página desatualizada.

Depois de gerar o site, o build confere três coisas e falha com uma lista do que está errado:

1. **Todo idioma tem todas as páginas.** Uma página nova em inglês precisa de uma página no mesmo caminho em cada pasta
   de idioma.
2. **Toda página traduzida tem os mesmos títulos da página em inglês.** A verificação compara as
   [âncoras](#headings-keep-their-english-anchors) dos títulos, então uma seção nova na página em inglês faz o build
   falhar até que cada tradução também tenha essa seção.
3. **Todo link para um título funciona.** O VitePress já faz o build falhar quando um link aponta para uma página que
   não existe. Esta verificação também pega um link como `/pt-BR/reference/glossary#outbox` quando a página não tem
   um título com a âncora `outbox`.

Uma página nova também precisa do seu nome na barra lateral em cada arquivo de idioma, além do caminho em
`structure.ts`. Se faltar um nome, o build para e diz qual arquivo de idioma está incompleto.

## Como traduzir uma página {#how-to-translate-a-page}

Escreva para o mesmo leitor da página em inglês: alguém que está conhecendo essas ideias agora. Use frases curtas, a
voz ativa e palavras do dia a dia no idioma da tradução, e traduza o sentido, não palavra por palavra. Não acrescente
nem tire fatos. A página em inglês foi conferida com o código.

Mantenha estas coisas exatamente como estão:

- Blocos de código e código no texto: `OrderPlaced`, `POST /orders/place`, caminhos de arquivo, comandos,
  configurações e saída de log. O código copiado do repositório mantém os comentários em inglês também, para continuar
  igual ao original; se um comentário importa, diga o que ele significa no texto em volta do bloco. Só os comentários
  em comandos de shell podem ser traduzidos.
- Os nomes dos serviços e das ferramentas: Admin, Cashier, Barista, Workers, Gateway, Web UI, KurrentDB, RabbitMQ,
  Redis, Aspire.
- O texto do app rodando e das ferramentas, como nomes de botões e de abas. As telas do NCafe estão em inglês, então a
  página deve usar o nome que quem lê vai ver.
- Links para outros sites e caminhos de imagem como `/images/ncafe-remake.svg`. Traduza o texto alternativo da imagem.

Mude estas:

- **Links para outras páginas deste site** começam com a pasta do idioma: `/concepts/outbox` vira
  `/pt-BR/concepts/outbox`.
- **Títulos das caixas**: `::: tip In short` vira `::: tip Em resumo`. Dê um título a toda caixa, porque os títulos
  padrão do VitePress estão em inglês.
- **Textos dos diagramas**: traduza o texto nos blocos e nas setas do Mermaid, e mantenha os ids, os nomes dos serviços
  e os nomes das mensagens.

### Os títulos mantêm as âncoras em inglês {#headings-keep-their-english-anchors}

A âncora de um título é a parte do endereço depois do `#`. O VitePress cria a âncora a partir do texto do título, então
um título traduzido ganharia outra âncora, e todo link para ele precisaria mudar em cada idioma. Em vez disso, cada
título traduzido termina com a âncora em inglês entre chaves:

```md
## Por que o modelo de leitura fica atrasado {#why-the-read-model-lags-behind}
```

A âncora é o título em inglês em letras minúsculas, com cada sequência de espaços e pontuação trocada por um `-`. Os
acentos são removidos, e um número no começo ganha um `_` na frente. Na dúvida, gere o site, abra a página em inglês e
copie a âncora do link `#` ao lado do título.

### Use as mesmas palavras em todo lugar {#use-the-same-words-everywhere}

Escolha uma tradução para cada termo e use a mesma em todas as páginas. Muitos termos técnicos ficam em inglês, porque
é assim que os desenvolvedores que falam o idioma dizem. O português do Brasil usa estes:

| Inglês | Português do Brasil |
|---|---|
| order, customer, menu | pedido, cliente, cardápio |
| pickup, refund, ticket (o pedido do Barista) | retirada, reembolso, comanda |
| event, command, query | evento, comando, consulta |
| event sourcing, event store, stream, outbox, checkpoint | ficam em inglês |
| aggregate, projection, read model | agregado, projeção, modelo de leitura |
| message, queue, consumer, handler | mensagem, fila, consumidor, handler |
| dead letter, parked event | dead letter, evento estacionado (parked) |
| retry, idempotency, optimistic concurrency | nova tentativa (retry), idempotência, concorrência otimista |
| live updates, observability, contract testing | atualizações ao vivo, observabilidade, testes de contrato |
| In short, Go deeper | Em resumo, Para ir mais fundo |

## Adicione um idioma novo {#add-a-new-language}

1. **Escolha a tag do idioma.** Use a
   [tag BCP 47](https://developer.mozilla.org/docs/Web/HTML/Global_attributes/lang), como `es` para espanhol ou `fr`
   para francês. Ela vira o nome da pasta e o começo do endereço.
2. **Escreva o texto da interface.** Copie `docs/.vitepress/locales/pt-BR.ts` para `docs/.vitepress/locales/es.ts` e
   traduza cada texto. Comece pelo arquivo em português, e não pelo em inglês, porque ele lista todo o texto da
   interface do VitePress, enquanto o arquivo em inglês deixa de fora o que o VitePress já mostra em inglês. Coloque a
   bandeira que o menu mostra ao lado do nome do idioma como um SVG em `docs/public/flags/` e aponte `flag` para ela.
3. **Liste o idioma** em `docs/.vitepress/locales/index.ts`:

   ```ts
   import es from './es'

   export const locales: Record<string, Locale> = {
     root: en,
     'pt-BR': ptBR,
     es,
   }
   ```

4. **Traduza as páginas** em `docs/es/`, um arquivo para cada página em inglês, seguindo
   [Como traduzir uma página](#how-to-translate-a-page). Adicione as palavras do idioma à tabela acima.
5. **Gere o site** com `npm run build`. A verificação lista cada página e cada título que ainda faltam.
6. **Traduza o README** em `README.es.md`, na raiz do repositório, com links para as páginas em `/NCafe/es/`, e
   adicione o idioma, com a bandeira, à linha no topo de cada README.

<div class="deeper">

**Para ir mais fundo:** o [guia de internacionalização do VitePress](https://vitepress.dev/guide/i18n) explica a
configuração `locales` que o `docs/.vitepress/config.mts` monta a partir desses arquivos.

</div>
