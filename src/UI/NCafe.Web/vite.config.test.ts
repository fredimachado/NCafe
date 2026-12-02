import { resolve } from 'node:path'
import { createServer, type ViteDevServer } from 'vite'
import { afterEach, assert, expect, test, vi } from 'vitest'

let server: ViteDevServer | undefined

afterEach(async () => {
  try {
    await server?.close()
  } finally {
    vi.unstubAllEnvs()
  }
})

test('serves config.json with the gateway routes from Aspire service discovery', async () => {
  vi.stubEnv('services__gateway__https__0', undefined)
  vi.stubEnv('services__gateway__http__0', 'http://gateway.test:1234')
  server = await createServer({
    configFile: resolve(import.meta.dirname, 'vite.config.ts'),
    server: { port: 0 },
    logLevel: 'silent',
  })
  await server.listen()
  const localUrl = server.resolvedUrls?.local[0]
  assert.isDefined(localUrl)

  const response = await fetch(new URL('/config.json', localUrl))

  expect(await response.json()).toEqual({
    adminBaseAddress: 'http://gateway.test:1234/admin',
    cashierBaseAddress: 'http://gateway.test:1234/cashier',
    baristaBaseAddress: 'http://gateway.test:1234/barista',
  })
})
