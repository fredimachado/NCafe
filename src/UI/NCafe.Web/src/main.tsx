import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { ThemeProvider } from '@/components/theme-provider'
import { Card, CardDescription, CardHeader } from '@/components/ui/card'
import { Toaster } from '@/components/ui/sonner'
import { loadConfig } from '@/lib/config'
import { ConfigProvider } from '@/lib/config-context'
import { createAppRouter } from './router'
import './index.css'

const container = document.getElementById('root')
if (!container) throw new Error('Missing root element')
const root = createRoot(container)

loadConfig().then(
  (config) => root.render(
    <StrictMode>
      <ConfigProvider value={config}>
        <QueryClientProvider client={new QueryClient()}>
          <ThemeProvider>
            <RouterProvider router={createAppRouter()} />
            <Toaster richColors />
          </ThemeProvider>
        </QueryClientProvider>
      </ConfigProvider>
    </StrictMode>,
  ),
  (error: unknown) => root.render(
    <main className="grid min-h-svh place-items-center p-4">
      <Card className="w-full max-w-md shadow-sm" role="alert">
        <CardHeader>
          <h1 className="text-lg font-semibold">NCafe could not start</h1>
          <CardDescription>{error instanceof Error ? error.message : String(error)}</CardDescription>
        </CardHeader>
      </Card>
    </main>,
  ),
)
