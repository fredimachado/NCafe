import { StrictMode } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { toast } from 'sonner'
import { afterEach, expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { routes } from '@/router'
import type { HubOrder } from './orders'

const hub = vi.hoisted(() => ({
  on: vi.fn<(name: string, handler: (order: HubOrder) => void) => void>(),
  onreconnected: vi.fn<(handler: () => void) => void>(),
  start: vi.fn(async () => {}),
}))

vi.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: class {
    withUrl() { return this }
    withAutomaticReconnect() { return this }
    build() {
      return {
        on: hub.on,
        onreconnecting() {},
        onreconnected: hub.onreconnected,
        onclose() {},
        start: hub.start,
        stop: async () => {},
      }
    }
  },
}))

const ana = {
  id: 'ana-order',
  customerName: 'Ana',
  items: [{ name: 'Latte', quantity: 2 }],
  orderPlacedAt: '2026-12-02T00:00:00Z',
  version: 4,
}
const ben: HubOrder = {
  id: 'ben-order',
  customer: 'Ben',
  orderItems: [{ name: 'Mocha', quantity: 1 }],
  orderPlacedAt: '2026-12-02T00:01:00Z',
  version: 0,
}
const cleo = { ...ana, id: 'cleo-order', customerName: 'Cleo', orderPlacedAt: '2026-12-02T00:02:00Z', version: 1 }
const baristaBaseAddress = 'http://c'

function renderBarista() {
  render(
    <StrictMode>
      <ConfigProvider value={{ adminBaseAddress: 'http://a', cashierBaseAddress: 'http://b', baristaBaseAddress }}>
        <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
          <ThemeProvider>
            <RouterProvider router={createMemoryRouter(routes, { initialEntries: ['/barista'] })} />
            <Toaster richColors />
          </ThemeProvider>
        </QueryClientProvider>
      </ConfigProvider>
    </StrictMode>,
  )
}

function receiveOrder(order: HubOrder) {
  const handler = hub.on.mock.calls.findLast(([name]) => name === 'ReceiveOrder')?.[1]
  act(() => handler?.(order))
}

function deferResponse(makeResponse: () => Response) {
  let release: () => void = () => { throw new Error('Response is missing a resolver') }
  const pending = new Promise<void>((resolve) => { release = resolve })
  return { respond: () => pending.then(makeResponse), release }
}

afterEach(() => {
  vi.unstubAllGlobals()
  // Sonner replays active toasts to the next test's Toaster.
  toast.dismiss()
  hub.on.mockClear()
  hub.onreconnected.mockClear()
  hub.start.mockClear()
})

test('shows live orders without fetching again and completes a ticket', async () => {
  const getOrders = vi.fn(() => Response.json([ana]))
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  expect(hub.start).toHaveBeenCalledTimes(1)
  expect(within(ticket).getByText('2 ×')).toBeInTheDocument()
  expect(within(ticket).getByText('Latte')).toBeInTheDocument()
  const getsBeforeEvent = getOrders.mock.calls.length

  receiveOrder(ben)
  expect(await screen.findByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(getOrders).toHaveBeenCalledTimes(getsBeforeEvent)

  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":4}' }),
  ))
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Ben' })).toBeInTheDocument()
})

test('restores a failed completion and keeps orders that arrived while it was pending', async () => {
  const prepared = deferResponse(() => new Response(null, { status: 500 }))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(ticket).not.toBeInTheDocument())

  receiveOrder(ben)
  prepared.release()

  expect(await screen.findByRole('article', { name: 'Ana' })).toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Ben' })).toBeInTheDocument()
})

test('a version conflict reloads the orders, says so, and does not retry', async () => {
  // Cleo is only in the reload after the POST, so seeing her proves the orders were reloaded. The reload is held
  // so the test can see that the stale ticket does not come back while it is pending.
  const reload = deferResponse(() => Response.json([cleo]))
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return posted() ? reload.respond() : Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) {
      return Response.json(
        { type: '/problems/version-conflict', title: 'Conflict', status: 409, detail: "BaristaOrder 'ana-order' was changed by someone else." },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      )
    }
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  reload.release()
  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  const urls = fetch.mock.calls.map(([url]) => url)
  expect(urls.filter((url) => url === `${baristaBaseAddress}/orders/prepared`)).toHaveLength(1)
  expect(urls.lastIndexOf(`${baristaBaseAddress}/orders`))
    .toBeGreaterThan(urls.indexOf(`${baristaBaseAddress}/orders/prepared`))
})

test('a completion that cancels a conflict reload still leaves the orders reloaded', async () => {
  // The conflict reload is held and never answered: completing Ben cancels it. Only a later read shows Cleo.
  let reloads = 0
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string, init?: RequestInit) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (!posted()) return Response.json([ana, { ...ana, id: 'ben-order', customerName: 'Ben', version: 0 }])
      reloads += 1
      return reloads === 1 ? new Promise<Response>(() => {}) : Response.json([cleo])
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) {
      if (String(init?.body).includes('ben-order')) return new Response(null, { status: 201 })
      return Response.json(
        { type: '/problems/version-conflict', title: 'Conflict', status: 409, detail: "BaristaOrder 'ana-order' was changed by someone else." },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      )
    }
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const anaTicket = await screen.findByRole('article', { name: 'Ana' })
  const benTicket = screen.getByRole('article', { name: 'Ben' })
  await user.click(within(anaTicket).getByRole('button', { name: 'Complete' }))
  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  await waitFor(() => expect(reloads).toBe(1))

  await user.click(within(benTicket).getByRole('button', { name: 'Complete' }))

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ben' })).not.toBeInTheDocument()
  const calls = fetch.mock.calls.map(([url, init]) => `${url} ${init?.body ?? ''}`)
  expect(calls.findLastIndex((call) => call.startsWith(`${baristaBaseAddress}/orders `)))
    .toBeGreaterThan(calls.findIndex((call) => call.includes('ben-order')))
})

test("shows the server's reason when completing an order fails", async () => {
  const detail = "Order 'ana-order' was not found."
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) {
      return Response.json({ title: 'Not Found', status: 404, detail }, {
        status: 404,
        headers: { 'Content-Type': 'application/problem+json' },
      })
    }
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))

  expect(await screen.findByText(detail)).toBeInTheDocument()
})

test('keeps an order that arrives while the initial GET is pending', async () => {
  const orders = deferResponse(() => Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn(orders.respond))
  renderBarista()

  await screen.findByText('Live')
  receiveOrder(ben)
  orders.release()

  expect(await screen.findByRole('article', { name: 'Ana' })).toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Ben' })).toBeInTheDocument()
})

test('keeps a completed ticket out of an older reconnect response', async () => {
  const prepared = deferResponse(() => new Response(null, { status: 201 }))
  const reconnectOrders = deferResponse(() => Response.json([ana, {
    id: ben.id,
    customerName: ben.customer,
    items: ben.orderItems,
    orderPlacedAt: ben.orderPlacedAt,
    version: ben.version,
  }]))
  let isReconnecting = false
  const getOrders = vi.fn(() => isReconnecting ? reconnectOrders.respond() : Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(ticket).not.toBeInTheDocument())
  getOrders.mockClear()
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await waitFor(() => expect(getOrders).toHaveBeenCalledOnce())
  prepared.release()
  await screen.findByText("Ana's order is ready")
  reconnectOrders.release()

  expect(await screen.findByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})
