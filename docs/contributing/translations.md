# Translate this site

::: tip In short
The site is in English and Brazilian Portuguese. Each language keeps its pages in its own folder, with the same file
names as the English pages, plus one file with its menu and interface text. The build fails when a language is missing
a page or a section, so the languages can't drift apart. This page shows how to change a page in every language, how
to translate one, and how to add a new language.
:::

## How the languages are laid out

| Language | Pages | Interface text | Address |
|---|---|---|---|
| English | `docs/` | `docs/.vitepress/locales/en.ts` | `/NCafe/concepts/outbox` |
| Brazilian Portuguese | `docs/pt-BR/` | `docs/.vitepress/locales/pt-BR.ts` | `/NCafe/pt-BR/concepts/outbox` |

English is the source. Every other language has one page for each English page, at the same path inside its folder,
so the language menu in the top bar can take a reader to the same page in another language.

Three files tie the languages together:

- `docs/.vitepress/structure.ts` lists the pages and groups in reading order. Every language shares it, so the sidebar
  and the top menu have the same shape in every language.
- `docs/.vitepress/locales/<language>.ts` gives one language its text: the language's name and flag in the menu, the
  sidebar and top menu names, and the text VitePress itself shows, such as "On this page" and "Next page".
- `docs/.vitepress/locales/index.ts` lists the languages. Its key for each one is the folder name and the start of
  the address.

The repository's README has translations too, next to it: `README.pt-BR.md`. A line at the top of each README links to
the others. When you change `README.md`, change its translations the same way. The build does not check them.

## When you change an English page

Make the same change in every translation of that page in the same pull request. If you can't write a language, copy
your new English text into that language's page, keep the structure the same, and say so in the pull request so a
speaker can translate it later. A page that is partly in English is better than a page that is out of date.

The build checks three things after it builds the site, and fails with a list of what is wrong:

1. **Every language has every page.** A new English page needs a page at the same path in each language folder.
2. **Every translated page has the same headings as its English page.** The check compares the
   [anchors](#headings-keep-their-english-anchors) of the headings, so a section added to the English page fails the
   build until each translation has it too.
3. **Every link to a heading works.** VitePress already fails the build for a link to a page that does not exist. This
   check also catches a link like `/reference/glossary#outbox` when the page has no `outbox` heading.

A new page also needs its sidebar name in every language file, next to its path in `structure.ts`. The build stops
with the name of the language file if one is missing.

## How to translate a page

Write for the same reader as the English page: someone new to these ideas. Use short sentences, the active voice and
everyday words in the target language, and translate the meaning, not each word. Do not add or drop facts. The English
page was checked against the code.

Keep these exactly as they are:

- Code blocks and inline code: `OrderPlaced`, `POST /orders/place`, file paths, commands, settings and log output.
  Code copied from the repository keeps its comments in English too, so it still matches the source; say what a
  comment means in the text around the block if it matters. Only comments in shell commands may be translated.
- Names of services and tools: Admin, Cashier, Barista, Workers, Gateway, Web UI, KurrentDB, RabbitMQ, Redis, Aspire.
- Text from the running app and from tools, such as button and tab names. NCafe's screens are in English, so the page
  should name what the reader sees.
- Links to other websites, and image paths such as `/images/ncafe-remake.svg`. Translate the image's alt text.

Change these:

- **Links to other pages of this site** start with the language folder: `/concepts/outbox` becomes
  `/pt-BR/concepts/outbox`.
- **Box titles**: `::: tip In short` becomes `::: tip Em resumo`. Give every box a title, because VitePress's default
  titles are in English.
- **Diagram labels**: translate the text in Mermaid boxes and arrows, and keep the ids, the service names and the
  message names.

### Headings keep their English anchors

A heading's anchor is the part of the address after `#`. VitePress makes it from the heading's text, so a translated
heading would get a different anchor and every link to it would need changing in every language. Instead, each
translated heading ends with the English anchor in braces:

```md
## Por que o modelo de leitura fica atrasado {#why-the-read-model-lags-behind}
```

The anchor is the English heading in lower case, with each run of spaces and punctuation replaced by one `-`. Accents
are dropped, and a leading digit gets an `_` in front. If you are unsure, build the site, open the English page and
copy the anchor from the `#` link next to the heading.

### Use the same words everywhere

Pick one translation for each term and use it on every page. Many technical terms stay in English because that is how
developers who speak the language say them. Brazilian Portuguese uses these:

| English | Brazilian Portuguese |
|---|---|
| order, customer, menu | pedido, cliente, cardápio |
| pickup, refund, ticket (Barista's order) | retirada, reembolso, comanda |
| event, command, query | evento, comando, consulta |
| event sourcing, event store, stream, outbox, checkpoint | kept in English |
| aggregate, projection, read model | agregado, projeção, modelo de leitura |
| message, queue, consumer, handler | mensagem, fila, consumidor, handler |
| dead letter, parked event | dead letter, evento estacionado (parked) |
| retry, idempotency, optimistic concurrency | nova tentativa (retry), idempotência, concorrência otimista |
| live updates, observability, contract testing | atualizações ao vivo, observabilidade, testes de contrato |
| In short, Go deeper | Em resumo, Para ir mais fundo |

## Add a new language

1. **Pick the language tag.** Use the [BCP 47 tag](https://developer.mozilla.org/docs/Web/HTML/Global_attributes/lang),
   such as `es` for Spanish or `fr` for French. It becomes the folder name and the start of the address.
2. **Write the interface text.** Copy `docs/.vitepress/locales/pt-BR.ts` to `docs/.vitepress/locales/es.ts` and
   translate every string. Start from the Portuguese file, not the English one, because it lists all of VitePress's
   interface text, while the English file leaves out what VitePress already shows in English. Add the flag the menu
   shows next to the language's name as an SVG in `docs/public/flags/`, and point `flag` at it.
3. **List the language** in `docs/.vitepress/locales/index.ts`:

   ```ts
   import es from './es'

   export const locales: Record<string, Locale> = {
     root: en,
     'pt-BR': ptBR,
     es,
   }
   ```

4. **Translate the pages** into `docs/es/`, one file for each English page, following
   [How to translate a page](#how-to-translate-a-page). Add the language's words to the table above.
5. **Build the site** with `npm run build`. The check lists every page and heading that is still missing.
6. **Translate the README** into `README.es.md` at the repository root, with links to the pages under `/NCafe/es/`,
   and add the language, with its flag, to the line at the top of every README.

<div class="deeper">

**Go deeper:** [VitePress's internationalization guide](https://vitepress.dev/guide/i18n) explains the `locales`
setting that `docs/.vitepress/config.mts` builds from these files.

</div>
