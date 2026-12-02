import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { formatCurrency } from '@/lib/format'
import { CashierPage } from './cashier-page'

const cashier = 'http://cashier'
const products = [
  { id: 'latte', name: 'Latte', price: 4.9, isDeleted: false },
  { id: 'mocha', name: 'Mocha', price: 5.4, isDeleted: false },
]

// Testing Library collapses whitespace in the DOM, including the non-breaking space some locales put after "USD".
const money = (amount: number) => formatCurrency(amount).replace(/\s+/g, ' ')

type Call = { method: string; path: string; body: unknown }

afterEach(() => vi.unstubAllGlobals())

function stubApi(overrides: Record<string, () => Response> = {}) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    const path = url.slice(cashier.length)
    calls.push({ method, path, body: init?.body ? JSON.parse(String(init.body)) : undefined })

    const override = overrides[`${method} ${path}`]
    if (override) return override()
    if (method === 'GET' && path === '/products') return new Response(JSON.stringify(products))
    if (method === 'POST' && path === '/orders') return new Response('"order-1"', { status: 201 })
    return new Response(null, { status: 202 })
  }))
  return {
    writes: () => calls.filter((call) => call.method !== 'GET'),
    ofPath: (path: string) => calls.filter((call) => call.path === path),
  }
}

function renderPage() {
  const router = createMemoryRouter([{ path: '/cashier', element: <CashierPage /> }], { initialEntries: ['/cashier'] })
  render(
    <ConfigProvider value={{ adminBaseAddress: 'http://admin', cashierBaseAddress: cashier, baristaBaseAddress: 'http://barista' }}>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <ThemeProvider>
          <RouterProvider router={router} />
          <Toaster />
        </ThemeProvider>
      </QueryClientProvider>
    </ConfigProvider>,
  )
}

const menu = () => screen.getByRole('region', { name: 'Menu' })
const order = () => screen.getByRole('region', { name: 'Current order' })
const latteLine = () => within(order()).getByRole('listitem')
const addItem = (productId: string) =>
  ({ method: 'POST', path: '/orders/add-item', body: { orderId: 'order-1', productId, quantity: 1 } })

async function addLattes(count: number, api: ReturnType<typeof stubApi>) {
  const user = userEvent.setup()
  const latte = await within(await screen.findByRole('region', { name: 'Menu' })).findByRole('button', { name: /Latte/ })
  for (let i = 0; i < count; i++) await user.click(latte)
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(count))
  return user
}

test('a fast double click creates one order and then adds the item twice', async () => {
  const api = stubApi()
  renderPage()
  const latte = await within(await screen.findByRole('region', { name: 'Menu' })).findByRole('button', { name: /Latte/ })

  fireEvent.click(latte)
  fireEvent.click(latte)

  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))
  expect(api.writes()).toEqual([
    { method: 'POST', path: '/orders', body: { createdBy: 'cashier-1' } },
    addItem('latte'),
    addItem('latte'),
  ])
  expect(latteLine()).toHaveTextContent('Latte')
  expect(within(latteLine()).getByText('2')).toBeInTheDocument()
  expect(within(latteLine()).getByText(money(9.8))).toBeInTheDocument()
  expect(screen.getByRole('button', { name: /^View order/ })).toHaveTextContent(`View order · 2 items · ${money(9.8)}`)
  expect(within(menu()).getByRole('button', { name: /Latte.*2 in order/ })).toBeInTheDocument()
})

test('decrementing and placing the order sends both calls in order and empties the cart', async () => {
  const api = stubApi()
  renderPage()
  const user = await addLattes(2, api)

  await user.click(within(order()).getByRole('button', { name: 'Remove one Latte' }))
  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  const dialog = await screen.findByRole('dialog', { name: 'Place order' })
  expect(within(dialog).getByLabelText('Customer name')).toHaveFocus()
  await user.keyboard('Ana{Enter}')

  expect(await screen.findByText('Order placed for Ana')).toBeInTheDocument()
  expect(api.writes().slice(3)).toEqual([
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 1 } },
    { method: 'POST', path: '/orders/place', body: { orderId: 'order-1', customer: { name: 'Ana' } } },
  ])
  expect(within(order()).getByText('Tap a product to start an order')).toBeInTheDocument()
})

test('placing without a customer name shows a message and sends nothing', async () => {
  const api = stubApi()
  renderPage()
  const user = await addLattes(1, api)

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  await user.keyboard('   {Enter}')

  expect(await screen.findByText('Enter the customer’s name')).toBeInTheDocument()
  expect(api.ofPath('/orders/place')).toHaveLength(0)
})

test('removing a line asks first and restores the whole line when the server refuses', async () => {
  const api = stubApi({ 'POST /orders/remove-item': () => new Response(null, { status: 500 }) })
  renderPage()
  const user = await addLattes(3, api)

  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  const confirm = await screen.findByRole('alertdialog', { name: 'Remove Latte?' })
  await user.click(within(confirm).getByRole('button', { name: 'Cancel' }))
  expect(api.ofPath('/orders/remove-item')).toHaveLength(0)
  expect(within(latteLine()).getByText('3')).toBeInTheDocument()

  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove' }))

  expect(await screen.findByText('Couldn’t remove Latte')).toBeInTheDocument()
  expect(api.ofPath('/orders/remove-item')).toEqual([
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 3 } },
  ])
  expect(within(latteLine()).getByText('3')).toBeInTheDocument()
})

test("shows the server's reason when placing the order is refused", async () => {
  const detail = 'The customer name must have at least 2 characters.'
  const api = stubApi({
    'POST /orders/place': () => Response.json({ title: 'Bad Request', status: 400, detail }, {
      status: 400,
      headers: { 'Content-Type': 'application/problem+json' },
    }),
  })
  renderPage()
  const user = await addLattes(1, api)

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  await user.keyboard('A{Enter}')

  expect(await screen.findByText('Couldn’t place the order')).toBeInTheDocument()
  expect(await screen.findByText(detail)).toBeInTheDocument()
})

test('shows an empty state linking to Admin when there are no products', async () => {
  stubApi({ 'GET /products': () => new Response('[]') })
  renderPage()

  expect(await screen.findByText('No products yet')).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'Go to Admin' })).toHaveAttribute('href', '/admin')
})
