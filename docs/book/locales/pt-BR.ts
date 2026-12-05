import type { BookLocale } from './types.ts'

export default {
  site: 'pt-BR',
  file: 'pt-BR',
  lang: 'pt-BR',

  title: 'NCafe',
  subtitle: 'Aprenda microsserviços acompanhando um pedido de café',
  author: 'Fredi Machado',
  coverCredit: 'e o Claude, que digitou quase tudo',
  description:
    'Uma pequena cafeteria feita com .NET. Cada pedido vai do balcão ao barista e ao balcão de retirada, e cada etapa ' +
    'mostra uma ideia que sistemas grandes usam.',
  keywords: ['microsserviços', 'event sourcing', 'CQRS', '.NET', 'RabbitMQ', 'KurrentDB', 'outbox', 'idempotência'],
  thanks: `
<p>Quero agradecer à minha esposa, Mariana, o amor da minha vida, por estar sempre ao meu lado nos melhores e nos
piores momentos, mesmo quando priorizei minha carreira e não consegui dar a ela toda a atenção e o apoio de que ela
precisava.</p>
<p>Isabella (16) e Rafaella (11), amo muito vocês duas. Vocês são o motivo pelo qual a mãe de vocês e eu trabalhamos
tanto e fazemos o nosso melhor para dar a vocês a melhor educação e guiá-las para que sejam a melhor versão de vocês
mesmas.</p>`,
  aboutAuthor: {
    title: 'Sobre o autor',
    html: `
<p>Fredi Machado é engenheiro de software e mora em Queensland, na Austrália. Marido, pai, apaixonado por eletrônica
e guitarrista, Fredi é fascinado por tecnologia e astronomia.</p>
<p>O NCafe é onde Fredi coloca as ideias por trás de sistemas grandes num projeto pequeno o bastante para rodar num
computador só, e este livro acompanha essas ideias por ele.</p>
<p>Site: <a href="https://fredimachado.com">fredimachado.com</a><br>
GitHub: <a href="https://github.com/fredimachado">github.com/fredimachado</a></p>`,
  },
  backCover: {
    heading: 'Acompanhe um pedido de café por um sistema de microsserviços de verdade.',
    html: `
<p>O NCafe é uma pequena cafeteria feita com .NET. O caixa registra o pedido, o barista prepara e o cliente retira.
Por trás dessas três etapas estão as ideias das quais sistemas grandes dependem, e este livro mostra cada uma em código
que você pode rodar no seu computador.</p>
<ul>
<li>Serviços donos dos próprios dados, que conversam por eventos</li>
<li>Event sourcing com KurrentDB, e modelos de leitura feitos a partir dos eventos</li>
<li>Mensagens com RabbitMQ, o outbox, e handlers que podem rodar duas vezes sem problema</li>
<li>O que acontece quando uma parte falha, e como se recuperar</li>
</ul>
<p>Cada capítulo começa com a ideia em palavras do dia a dia e depois mostra o código. Leia até onde precisar.</p>`,
  },

  words: {
    cover: 'Capa',
    contents: 'Sumário',
    part: 'Parte',
    chapter: 'Capítulo',
    figure: 'Figura',
    version: 'Versão',
    edition: (version, date) => `Versão ${version}, publicada em ${date}`,
    builtFrom: (commit, dirty) =>
      dirty
        ? `Gerado a partir do commit ${commit}, com mudanças ainda não commitadas.`
        : `Gerado a partir do commit ${commit}.`,
    animated: 'Esta figura se move no site. Assista em',
  },

  colophon: [
    'Este livro é o site de documentação do NCafe em forma de livro. Os dois são feitos das mesmas páginas, então dizem ' +
      'a mesma coisa. O site é sempre o mais novo: {site}.',
    'O código que ele descreve, e o código-fonte deste livro, estão no GitHub: {repo}. Achou um erro? Abra uma issue lá.',
    'Algumas figuras são animações no site. O livro mostra um momento de cada uma e dá o link da página que a reproduz.',
  ],

  preface: {
    title: 'Sobre este livro',
    html: `
<p>O NCafe é uma pequena cafeteria feita com .NET. Cada pedido vai do balcão ao barista e ao balcão de retirada, e
cada etapa mostra uma ideia que sistemas grandes usam: microsserviços, event sourcing, CQRS, mensageria, o outbox e
idempotência. Este livro acompanha esses pedidos pelo código.</p>

<h2>Como este livro está organizado</h2>
<p>O livro vai do simples ao detalhado. Você pode parar em qualquer nível.</p>
<ol>
<li><strong>Comece aqui</strong> explica o que o NCafe faz em palavras do dia a dia. Se você for ler só quatro
capítulos, leia esses.</li>
<li><strong>Rode o NCafe</strong> coloca a cafeteria para rodar no seu computador, para você testar cada ideia enquanto
lê sobre ela, e termina com exercícios que a quebram de propósito.</li>
<li><strong>Conceitos</strong> ensina uma ideia por capítulo. Cada capítulo começa pela ideia em geral e depois mostra
como o NCafe a usa.</li>
<li><strong>Os serviços</strong> e <strong>Referência</strong> descrevem o código de verdade: cada endpoint, evento,
mensagem e configuração.</li>
<li><strong>Quando algo dá errado</strong> mostra o que o NCafe faz quando uma parte falha e como você se recupera.</li>
<li><strong>Além do NCafe</strong> trata do que o NCafe escolheu não fazer e um sistema de verdade precisa: mudar
eventos com segurança, prazos, carga, monitoramento, backups, segurança e dados pessoais. Cada capítulo diz o que o
NCafe acrescentaria primeiro.</li>
<li><strong>Como contribuir</strong> mostra como rodar as verificações e alterar o NCafe.</li>
</ol>

<h2>Como ler</h2>
<p>Palavras que talvez você não conheça têm um link na primeira vez que aparecem num capítulo, e o glossário, na parte
Referência, reúne todas elas. Links para outros capítulos levam até eles, e as notas “Para ir mais fundo” no fim de
uma seção dão a página para onde apontam. Links para o código abrem o arquivo no GitHub.</p>
<p>O livro é o site de documentação, {site}, organizado para ser lido do começo ao fim. Onde o site mostra uma
animação, o livro mostra um momento dela e dá o endereço da página que a reproduz.</p>
`,
  },

  parts: {
    start:
      'O que é o NCafe, as partes que o compõem e um pedido acompanhado do balcão até o cliente. Ainda sem código.',
    run: 'Instale as ferramentas, suba tudo com um comando, faça um pedido e veja ele andar.',
    concepts:
      'Event sourcing, CQRS, filas de mensagens, o outbox e idempotência, cada um explicado do zero e depois mostrado ' +
      'no código do NCafe.',
    services:
      'Admin, Cashier, Barista, os workers, o gateway e a interface web. Cada endpoint, evento e mensagem, com links ' +
      'para o código.',
    operations:
      'O que acontece quando o RabbitMQ ou o Redis param, como funcionam as novas tentativas e as filas de dead ' +
      'letters, e como apagar os dados.',
    beyond:
      'O que um sistema de verdade acrescenta e o NCafe deixa de fora: onde dividir os serviços, mudar eventos, chamar ' +
      'serviços diretamente, prazos, carga, monitoramento, backups, segurança e dados pessoais.',
    reference:
      'Endpoints da API, mensagens, configurações, portas, o mapa de pastas e um glossário com todos os termos deste livro.',
    contributing:
      'Como rodar as verificações, como funcionam os pipelines e como alterar um contrato de mensagem.',
  },
} satisfies BookLocale
