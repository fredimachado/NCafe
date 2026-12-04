import en from './en.ts'
import ptBR from './pt-BR.ts'
import type { BookLocale } from './types.ts'

// Every language that gets a book. To add one, translate the site first (see "Translate this site"), then write its
// file next to en.ts and add it here.
export const books: BookLocale[] = [en, ptBR]
