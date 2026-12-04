import en from './en'
import ptBR from './pt-BR'
import type { Locale } from './types'

// Every language of the site. The key is the folder its pages live in under docs/, and the start of its URLs;
// English is the root, so its pages sit directly in docs/. To add a language, write its file next to en.ts, add it
// here and translate the pages into docs/<key>/. The "Translate this site" page has the steps.
export const locales: Record<string, Locale> = {
  root: en,
  'pt-BR': ptBR,
}

// The URL prefix of a language's pages: '' for English, '/pt-BR' for Brazilian Portuguese.
export function prefix(key: string) {
  return key === 'root' ? '' : `/${key}`
}
