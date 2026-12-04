// Copies the repository's images/ folder into docs/public/images, so pages can show the same diagrams, screenshots
// and GIF as the README with paths like /images/ncafe-remake.svg. Runs before `npm run dev` and `npm run build`.
// The copy is ignored by git; images/ stays the only place to change them.
import { cpSync, rmSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const docs = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const source = resolve(docs, '..', 'images')
const target = resolve(docs, 'public', 'images')

rmSync(target, { recursive: true, force: true })
cpSync(source, target, { recursive: true })
console.log(`Copied ${source} to ${target}`)
