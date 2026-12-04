import type { Locale } from './types'

export default {
  label: 'Português (Brasil)',
  lang: 'pt-BR',
  description:
    'Aprenda microsserviços, CQRS e event sourcing em .NET acompanhando pedidos em um pequeno café.',

  groups: {
    start: 'Comece aqui',
    run: 'Rode o NCafe',
    concepts: 'Conceitos',
    services: 'Os serviços',
    operations: 'Quando algo dá errado',
    reference: 'Referência',
    contributing: 'Como contribuir',
  },

  pages: {
    '/guide/what-is-ncafe': 'O que é o NCafe?',
    '/guide/big-picture': 'O panorama geral',
    '/guide/order-flow': 'Acompanhe um pedido',
    '/guide/key-ideas': 'As ideias em palavras simples',

    '/run/prerequisites': 'O que instalar',
    '/run/aspire': 'Rode com o Aspire',
    '/run/docker': 'Rode com o Docker Compose',
    '/run/standalone': 'Rode cada parte por conta própria',
    '/run/try-it': 'Experimente',
    '/run/look-inside': 'Olhe por dentro',

    '/concepts/microservices': 'Microsserviços',
    '/concepts/clean-architecture': 'Clean Architecture',
    '/concepts/http-apis': 'APIs HTTP',
    '/concepts/event-sourcing': 'Event sourcing',
    '/concepts/cqrs': 'CQRS',
    '/concepts/projections': 'Projeções e modelos de leitura',
    '/concepts/messaging': 'Mensageria com RabbitMQ',
    '/concepts/outbox': 'O outbox',
    '/concepts/idempotency': 'Duplicatas e idempotência',
    '/concepts/concurrency': 'Versões e conflitos',
    '/concepts/real-time': 'Atualizações ao vivo',
    '/concepts/observability': 'Observabilidade',
    '/concepts/contract-testing': 'Testes de contrato',

    '/services/admin': 'Admin',
    '/services/cashier/': 'Cashier',
    '/services/cashier/catalog': 'Catálogo de produtos',
    '/services/cashier/payment': 'Pagamento',
    '/services/cashier/cancel-and-refund': 'Cancelamento e reembolso',
    '/services/cashier/remake': 'Remake',
    '/services/cashier/pickup': 'Retirada',
    '/services/barista/': 'Barista',
    '/services/barista/replicas': 'Duas instâncias do Barista',
    '/services/workers': 'Workers',
    '/services/gateway': 'Gateway',
    '/services/web-ui/': 'Web UI',
    '/services/web-ui/barista-board': 'Como o quadro do Barista se mantém certo',

    '/operations/failures': 'O que acontece quando uma parte falha',
    '/operations/dead-letters': 'Mensagens em dead letter',
    '/operations/parked-events': 'Eventos estacionados',
    '/operations/reset': 'Apague e reconstrua os dados',
    '/operations/troubleshooting': 'Solução de problemas',

    '/reference/admin': 'API e eventos do Admin',
    '/reference/cashier': 'API e eventos do Cashier',
    '/reference/barista': 'API e eventos do Barista',
    '/reference/messages': 'Mensagens entre serviços',
    '/reference/configuration': 'Configuração',
    '/reference/ports': 'Portas e URLs',
    '/reference/project-map': 'Mapa do projeto',
    '/reference/tech-stack': 'Stack de tecnologia',
    '/reference/glossary': 'Glossário',

    '/contributing/checks': 'Rode as verificações',
    '/contributing/ci': 'Integração contínua',
    '/contributing/contracts': 'Mude um contrato de mensagem',
    '/contributing/diagrams': 'Diagramas e o GIF de demonstração',
    '/contributing/docs': 'Edite este site',
    '/contributing/translations': 'Traduza este site',
  },

  theme: {
    outline: { level: [2, 3], label: 'Nesta página' },
    footer: { message: 'O NCafe é um código de exemplo para aprender. Não foi feito para produção.' },
    docFooter: { prev: 'Página anterior', next: 'Próxima página' },
    lastUpdated: { text: 'Atualizado em' },
    langMenuLabel: 'Mudar idioma',
    returnToTopLabel: 'Voltar ao topo',
    sidebarMenuLabel: 'Menu',
    darkModeSwitchLabel: 'Aparência',
    lightModeSwitchTitle: 'Mudar para o tema claro',
    darkModeSwitchTitle: 'Mudar para o tema escuro',
    skipToContentLabel: 'Pular para o conteúdo',
    notFound: {
      title: 'PÁGINA NÃO ENCONTRADA',
      quote: 'Este pedido não está no balcão de retirada.',
      linkLabel: 'ir para a página inicial',
      linkText: 'Voltar ao início',
    },
  },

  editLinkText: 'Sugira uma mudança nesta página',

  search: {
    button: { buttonText: 'Pesquisar', buttonAriaLabel: 'Pesquisar' },
    modal: {
      displayDetails: 'Mostrar lista detalhada',
      resetButtonTitle: 'Limpar a pesquisa',
      backButtonTitle: 'Fechar a pesquisa',
      noResultsText: 'Nenhum resultado para',
      footer: {
        selectText: 'para escolher',
        selectKeyAriaLabel: 'Enter',
        navigateText: 'para navegar',
        navigateUpKeyAriaLabel: 'seta para cima',
        navigateDownKeyAriaLabel: 'seta para baixo',
        closeText: 'para fechar',
        closeKeyAriaLabel: 'Esc',
      },
    },
  },

  diagrams: {
    dialogLabel: 'Diagrama ampliado',
    enlargeHint: 'Clique para ver no tamanho real',
  },
} satisfies Locale
