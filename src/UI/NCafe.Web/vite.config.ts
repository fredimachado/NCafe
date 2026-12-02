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
        const adminBaseAddress = serviceAddress('admin-api')
        const cashierBaseAddress = serviceAddress('cashier-api')
        const baristaBaseAddress = serviceAddress('barista-api')
        if (!adminBaseAddress || !cashierBaseAddress || !baristaBaseAddress) return next()

        response.setHeader('Content-Type', 'application/json')
        response.end(JSON.stringify({ adminBaseAddress, cashierBaseAddress, baristaBaseAddress }))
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
