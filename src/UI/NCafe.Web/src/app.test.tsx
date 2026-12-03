import { StrictMode } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, within } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { routes } from './router'

function renderApp(path: string) {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  render(
    <StrictMode>
      <ConfigProvider value={{
        adminBaseAddress: 'http://a',
        cashierBaseAddress: 'http://b',
        baristaBaseAddress: 'http://c',
      }}>
        <QueryClientProvider client={new QueryClient()}>
          <ThemeProvider>
            <RouterProvider router={router} />
            <Toaster richColors />
          </ThemeProvider>
        </QueryClientProvider>
      </ConfigProvider>
    </StrictMode>,
  )
}

test('links to all four stations on the home page', () => {
  renderApp('/')
  const content = within(screen.getByRole('main'))

  expect(content.getAllByRole('link', { name: /admin/i })[0]).toHaveAttribute('href', '/admin')
  expect(content.getAllByRole('link', { name: /cashier/i })[0]).toHaveAttribute('href', '/cashier')
  expect(content.getAllByRole('link', { name: /barista/i })[0]).toHaveAttribute('href', '/barista')
  expect(content.getByRole('link', { name: /pickup/i })).toHaveAttribute('href', '/pickup')
})

test('opens the Pickup board at /pickup', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => Response.json([])))
  try {
    renderApp('/pickup')

    expect(screen.getByRole('heading', { name: 'Pickup' })).toBeInTheDocument()
    expect(await screen.findByText('No orders ready')).toBeInTheDocument()
  } finally {
    vi.unstubAllGlobals()
  }
})

test('shows Page not found for an unknown route', () => {
  renderApp('/nope')

  expect(screen.getByRole('heading', { name: 'Page not found' })).toBeInTheDocument()
})
