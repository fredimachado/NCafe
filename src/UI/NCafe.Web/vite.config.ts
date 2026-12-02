import { fileURLToPath } from 'node:url'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import type { Plugin } from 'vite'
import { defineConfig } from 'vitest/config'

const serviceAddress = (name: string) =>
  process.env[`services__${name}__https__0`] ?? process.env[`services__${name}__http__0`]

function devConfigPlugin(): Plugin {
  return {
    name: 'ncafe-dev-config',
    configureServer(server) {
      server.middlewares.use('/config.json', (_request, response, next) => {
        // Prefixes match the routes in src/Gateway/NCafe.Gateway/appsettings.json.
        const gateway = serviceAddress('gateway')
        if (!gateway) return next()

        response.setHeader('Content-Type', 'application/json')
        response.end(JSON.stringify({
          adminBaseAddress: `${gateway}/admin`,
          cashierBaseAddress: `${gateway}/cashier`,
          baristaBaseAddress: `${gateway}/barista`,
        }))
      })
    },
  }
}

export default defineConfig({
  plugins: [react(), tailwindcss(), devConfigPlugin()],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: {
    port: process.env.PORT ? Number(process.env.PORT) : 5173,
    strictPort: Boolean(process.env.PORT),
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    globals: false,
  },
})
