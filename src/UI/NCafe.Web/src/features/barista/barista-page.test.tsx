import { StrictMode } from 'react'
import { HttpTransportType, type IHttpConnectionOptions } from '@microsoft/signalr'
import {
  focusManager, onlineManager, QueryClient, QueryClientProvider, type QueryFunction, type QueryFunctionContext,
} from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { toast } from 'sonner'
import { afterEach, expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { routes } from '@/router'
import { fetchResult, keepNewest, ordersReconcileInterval, type HubOrder, type OrdersData } from './orders'

const hub = vi.hoisted(() => ({
  withUrl: vi.fn<(url: string, options: IHttpConnectionOptions) => void>(),
  on: vi.fn<(name: string, handler: (payload: unknown) => void) => void>(),
  onreconnected: vi.fn<(handler: () => void) => void>(),
  onclose: vi.fn<(handler: () => void) => void>(),
  start: vi.fn(async () => {}),
}))

vi.mock('@microsoft/signalr', async () => ({
  HttpTransportType: (await vi.importActual<typeof import('@microsoft/signalr')>('@microsoft/signalr')).HttpTransportType,
  HubConnectionBuilder: class {
    withUrl(url: string, options: IHttpConnectionOptions) {
      hub.withUrl(url, options)
      return this
    }
    withAutomaticReconnect() { return this }
    build() {
      return {
        on: hub.on,
        onreconnecting() {},
        onreconnected: hub.onreconnected,
        onclose: hub.onclose,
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
  remake: 0,
  preparationStartedAt: null,
}
const ben: HubOrder = {
  id: 'ben-order',
  customer: 'Ben',
  orderItems: [{ name: 'Mocha', quantity: 1 }],
  orderPlacedAt: '2026-12-02T00:01:00Z',
  version: 0,
  remake: 0,
  preparationStartedAt: null,
}
const anaHub: HubOrder = {
  id: ana.id,
  customer: ana.customerName,
  orderItems: ana.items,
  orderPlacedAt: ana.orderPlacedAt,
  version: ana.version,
  remake: ana.remake,
  preparationStartedAt: null,
}
const cleo = { ...ana, id: 'cleo-order', customerName: 'Cleo', orderPlacedAt: '2026-12-02T00:02:00Z', version: 1 }
const benOrder = {
  id: ben.id,
  customerName: ben.customer,
  items: ben.orderItems,
  orderPlacedAt: ben.orderPlacedAt,
  version: ben.version,
  remake: ben.remake,
  preparationStartedAt: null,
}
const anaStartedElsewhere = { ...ana, version: 5, preparationStartedAt: '2026-12-02T00:03:00Z' }
const baristaBaseAddress = 'http://c'
const ordersKey = ['barista', 'orders']

function renderBarista(queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })) {
  return render(
    <StrictMode>
      <ConfigProvider value={{ adminBaseAddress: 'http://a', cashierBaseAddress: 'http://b', baristaBaseAddress }}>
        <QueryClientProvider client={queryClient}>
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

function cancelOrder(id: string) {
  const handler = hub.on.mock.calls.findLast(([name]) => name === 'OrderCanceled')?.[1]
  act(() => handler?.({ id }))
}

/** Another tab started the ticket: the hub sends its copy at the start's version. */
function startElsewhere(order: HubOrder) {
  const handler = hub.on.mock.calls.findLast(([name]) => name === 'OrderStarted')?.[1]
  act(() => handler?.(order))
}

/** Another tab completed the ticket: `version` is the revision OrderPrepared was stored at. */
function completeElsewhere(completed: { id: string; version: number }) {
  const handler = hub.on.mock.calls.findLast(([name]) => name === 'OrderCompleted')?.[1]
  act(() => handler?.(completed))
}

function reconnect() {
  act(() => hub.onreconnected.mock.lastCall?.[0]())
}

/** The hub connection closed for good: SignalR's automatic reconnect gave up. */
function closeConnection() {
  act(() => hub.onclose.mock.lastCall?.[0]())
}

// Installed before render, so the page's reconcile interval runs on the fake clock.
const useReconcileTimers = () => vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
const advance = (ms: number) => act(() => vi.advanceTimersByTimeAsync(ms))

/**
 * The titles of the toasts raised so far. Sonner adds each toast on a later task, in order, so once a marker toast
 * shows, every toast raised before it shows too.
 */
async function shownToasts() {
  const marker = 'Every earlier toast is shown'
  act(() => void toast(marker))
  await screen.findByText(marker)
  return [...document.querySelectorAll('[data-sonner-toast] [data-title]')]
    .map(({ textContent }) => textContent)
    .filter((title) => title !== marker)
}

function versionConflict() {
  return Response.json(
    { type: '/problems/version-conflict', title: 'Conflict', status: 409, detail: "BaristaOrder 'ana-order' was changed by someone else." },
    { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function deferResponse(makeResponse: () => Response) {
  let release: () => void = () => { throw new Error('Response is missing a resolver') }
  const pending = new Promise<void>((resolve) => { release = resolve })
  return { respond: () => pending.then(makeResponse), release }
}

afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
  onlineManager.setOnline(true)
  focusManager.setFocused(undefined)
  // Sonner replays active toasts to the next test's Toaster.
  toast.dismiss()
  hub.withUrl.mockClear()
  hub.on.mockClear()
  hub.onreconnected.mockClear()
  hub.onclose.mockClear()
  hub.start.mockClear()
})

test('connects to the order hub over WebSockets without negotiation', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Response.json([ana])))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })

  expect(hub.withUrl).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orderHub`,
    expect.objectContaining({ skipNegotiation: true, transport: HttpTransportType.WebSockets }),
  )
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

test('a remade order comes back with a Remake mark and a toast after this page completed it', async () => {
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order is ready")
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()

  const remade = { ...anaHub, version: 6, remake: 1 }
  receiveOrder(remade)

  const shown = await screen.findByRole('article', { name: 'Ana' })
  expect(within(shown).getByText('Remake')).toBeInTheDocument()
  expect(within(shown).queryByText('Preparing')).not.toBeInTheDocument()
  expect(within(shown).getByRole('button', { name: 'Start' })).toBeInTheDocument()
  expect(await screen.findByText('Remake · Ana')).toBeInTheDocument()

  receiveOrder(remade)
  expect(screen.getAllByText('Remake · Ana')).toHaveLength(1)
})

test('a canceled order leaves the screen with a warning', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Response.json([ana, cleo])))
  renderBarista()
  const ticket = await screen.findByRole('article', { name: 'Ana' })

  cancelOrder(ana.id)

  expect(await screen.findByText("Ana's order was canceled")).toBeInTheDocument()
  expect(screen.getByText('Stop preparing it.')).toBeInTheDocument()
  expect(ticket).not.toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Cleo' })).toBeInTheDocument()

  cancelOrder(ana.id)
  expect(screen.getAllByText("Ana's order was canceled")).toHaveLength(1)
})

test('a cancel for an order not shown shows no toast', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Response.json([ana])))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })

  cancelOrder(ben.id)
  cancelOrder(ana.id)

  expect(await screen.findByText('Stop preparing it.')).toBeInTheDocument()
  expect(screen.getByText("Ana's order was canceled")).toBeInTheDocument()
  expect(screen.queryByText("Ben's order was canceled")).not.toBeInTheDocument()
  expect(screen.getAllByText('Stop preparing it.')).toHaveLength(1)
})

test('a cancel that arrives before the order’s announcement keeps it off the screen', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Response.json([])))
  renderBarista()
  await screen.findByText('No open orders')

  cancelOrder(ben.id)
  receiveOrder(ben)
  receiveOrder({ ...ben, id: cleo.id, customer: cleo.customerName })

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ben' })).not.toBeInTheDocument()
  expect(screen.queryByText('New order · Ben')).not.toBeInTheDocument()
})

test('suppresses the ready toast when cancellation arrives before the Complete response', async () => {
  const prepared = deferResponse(() => new Response(null, { status: 201 }))
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const queryClient = new QueryClient()
  const user = userEvent.setup()
  renderBarista(queryClient)

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`, expect.objectContaining({ method: 'POST' }),
  ))

  cancelOrder(ana.id)
  expect(await screen.findByText("Ana's order was canceled")).toBeInTheDocument()
  expect(screen.getByText('Stop preparing it.')).toBeInTheDocument()

  prepared.release()
  await waitFor(() => expect(queryClient.isMutating()).toBe(0))

  expect(screen.queryByText("Ana's order is ready")).not.toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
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
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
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
  expect(screen.getByRole('status', { name: 'Loading orders' })).toBeInTheDocument()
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
    remake: ben.remake,
    preparationStartedAt: null,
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

test('starts a ticket, then completes it with the version the start returned', async () => {
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/started`) return Response.json({ version: 5 }, { status: 202 })
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))

  expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/started`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":4}' }),
  )
  expect(await within(ticket).findByText('Preparing')).toBeInTheDocument()
  expect(within(ticket).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()

  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":5}' }),
  ))
})

test('shows an order the server reports as started as preparing', async () => {
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      return Response.json([{ ...ana, preparationStartedAt: '2026-12-02T00:03:00.1234567+00:00' }])
    }
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  expect(within(ticket).getByText('Preparing')).toBeInTheDocument()
  expect(within(ticket).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  expect(within(ticket).getByRole('button', { name: 'Complete' })).toBeInTheDocument()
})

test('a version conflict on start reloads the orders and does not retry', async () => {
  // Cleo is only in the reload after the POST, so seeing her proves the orders were reloaded. The reload is held
  // so the test can see that the stale ticket is hidden while it is pending.
  const reload = deferResponse(() => Response.json([cleo]))
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/started`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return posted() ? reload.respond() : Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/started`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  reload.release()
  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  const urls = fetch.mock.calls.map(([url]) => url)
  expect(urls.filter((url) => url === `${baristaBaseAddress}/orders/started`)).toHaveLength(1)
  expect(urls.lastIndexOf(`${baristaBaseAddress}/orders`))
    .toBeGreaterThan(urls.indexOf(`${baristaBaseAddress}/orders/started`))
})

test("shows the server's reason when starting an order fails", async () => {
  const detail = "Cannot start preparing order 'ana-order' when it is completed."
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/started`) {
      return Response.json({ title: 'Conflict', status: 409, detail }, {
        status: 409,
        headers: { 'Content-Type': 'application/problem+json' },
      })
    }
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))

  expect(await screen.findByText(detail)).toBeInTheDocument()
  expect(screen.getByText("Could not start Ana's order")).toBeInTheDocument()
  expect(within(ticket).getByRole('button', { name: 'Start' })).toBeInTheDocument()
})

test('keeps a started ticket when an older reconnect response arrives', async () => {
  // Barista's projection has not applied the start yet: the reload still has Ana at version 4, not started. Cleo is
  // only in the reload, so seeing her proves it was applied.
  let isReconnecting = false
  const getOrders = vi.fn(() => Response.json(isReconnecting ? [ana, cleo] : [ana]))
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    if (url === `${baristaBaseAddress}/orders/started`) return Response.json({ version: 5 }, { status: 202 })
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  await within(ticket).findByText('Preparing')
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  const reloaded = screen.getByRole('article', { name: 'Ana' })
  expect(within(reloaded).getByText('Preparing')).toBeInTheDocument()
  expect(within(reloaded).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  await user.click(within(reloaded).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":5}' }),
  ))
})

test('keeps a started ticket when the placement announcement arrives late', async () => {
  const placed = { ...ana, version: 0 }
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([placed])
    if (url === `${baristaBaseAddress}/orders/started`) return Response.json({ version: 1 }, { status: 202 })
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  await within(ticket).findByText('Preparing')
  receiveOrder({ ...anaHub, version: 0 })

  const shown = screen.getByRole('article', { name: 'Ana' })
  expect(within(shown).getByText('Preparing')).toBeInTheDocument()
  expect(within(shown).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  await user.click(within(shown).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":1}' }),
  ))
})

test('keeps a started ticket when the start is confirmed after a reload is computed but before it is shown', async () => {
  // The persister runs around the page's queryFn, so the reload's result is computed (Ana at version 4, not started)
  // and then held until the start has been confirmed. Cleo is only in the reload, so seeing her proves it was applied.
  const computed = signal()
  const commit = signal()
  let holdReload = false
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: {
        retry: false,
        persister: async (queryFn: QueryFunction, context: QueryFunctionContext) => {
          const result = await queryFn(context)
          if (holdReload) {
            computed.release()
            await commit.reached
          }
          return result
        },
      },
    },
  })
  let isReconnecting = false
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(isReconnecting ? [ana, cleo] : [ana])
    if (url === `${baristaBaseAddress}/orders/started`) return Response.json({ version: 5 }, { status: 202 })
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista(queryClient)

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  holdReload = true
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await act(() => computed.reached)
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  await within(ticket).findByText('Preparing')
  await act(async () => commit.release())

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  const reloaded = screen.getByRole('article', { name: 'Ana' })
  expect(within(reloaded).getByText('Preparing')).toBeInTheDocument()
  expect(within(reloaded).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  await user.click(within(reloaded).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":5}' }),
  ))
})

test('a completion during a conflict reload does not cancel the reload', async () => {
  // The reload read the projection before Ben's completion, so it still lists him; another screen started Ana.
  const reload = deferResponse(() => Response.json([
    { ...ana, version: 5, preparationStartedAt: '2026-12-02T00:03:00Z' }, benOrder,
  ]))
  const reloadSent = signal()
  let reloadSignal: AbortSignal | null | undefined
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string, init?: RequestInit) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (!posted()) return Response.json([ana, benOrder])
      reloadSignal ??= init?.signal
      reloadSent.release()
      return reload.respond()
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) {
      return JSON.parse(String(init?.body)).orderId === ana.id ? versionConflict() : new Response(null, { status: 201 })
    }
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")
  await act(() => reloadSent.reached)
  await user.click(within(screen.getByRole('article', { name: 'Ben' })).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ben's order is ready")
  reload.release()

  const reloaded = await screen.findByRole('article', { name: 'Ana' })
  expect(within(reloaded).getByText('Preparing')).toBeInTheDocument()
  expect(within(reloaded).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ben' })).not.toBeInTheDocument()
  expect(reloadSignal?.aborted).toBe(false)
})

test('a failed completion shows the started ticket after a late placement announcement', async () => {
  const prepared = deferResponse(() => new Response(null, { status: 500 }))
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/started`) return Response.json({ version: 5 }, { status: 202 })
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  await within(ticket).findByText('Preparing')
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(ticket).not.toBeInTheDocument())
  receiveOrder({ ...anaHub, version: 0 })
  prepared.release()
  await screen.findByText("Could not complete Ana's order")

  const shown = await screen.findByRole('article', { name: 'Ana' })
  expect(within(shown).getByText('Preparing')).toBeInTheDocument()
  expect(within(shown).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  await user.click(within(shown).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenLastCalledWith(
    `${baristaBaseAddress}/orders/prepared`,
    expect.objectContaining({ method: 'POST', body: '{"orderId":"ana-order","version":5}' }),
  ))
})

test('a start confirmed during a reload does not bring back an order the reload no longer lists', async () => {
  // Ana was completed elsewhere before the reconnect reload read the projection; Cleo is only in the reload.
  const started = deferResponse(() => Response.json({ version: 5 }, { status: 202 }))
  const reload = deferResponse(() => Response.json([cleo]))
  const reloadSent = signal()
  let isReconnecting = false
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (!isReconnecting) return Response.json([ana])
      reloadSent.release()
      return reload.respond()
    }
    if (url === `${baristaBaseAddress}/orders/started`) return started.respond()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await act(() => reloadSent.reached)
  started.release()
  await within(ticket).findByText('Preparing')
  reload.release()

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test('keeps a completed ticket hidden when the page is opened again', async () => {
  // The projection lags behind the completion: every GET after it still lists Ana. Cleo is only in those GETs.
  const completed = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(completed() ? [ana, cleo] : [ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) return new Response(null, { status: 201 })
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const { unmount } = renderBarista(queryClient)

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order is ready")
  unmount()
  renderBarista(queryClient)

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test('a failed completion brings back an announced ticket that a reload sent meanwhile does not list', async () => {
  // Ben's placement is not projected yet when the reconnect reload reads the projection; Cleo is only in the reload.
  const prepared = deferResponse(() => new Response(null, { status: 500 }))
  const reload = deferResponse(() => Response.json([ana, cleo]))
  const reloadSent = signal()
  let isReconnecting = false
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (!isReconnecting) return Response.json([ana])
      reloadSent.release()
      return reload.respond()
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  await screen.findByRole('article', { name: 'Ana' })
  receiveOrder(ben)
  const ticket = await screen.findByRole('article', { name: 'Ben' })
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await act(() => reloadSent.reached)
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(ticket).not.toBeInTheDocument())
  prepared.release()
  await screen.findByText("Could not complete Ben's order")
  reload.release()

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Ben' })).toBeInTheDocument()
})

test("keeps the load alert and its Retry through a hub write while a conflict's reload has failed", async () => {
  let retried = false
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (!posted()) return Response.json([ana])
      if (!retried) return new Response(null, { status: 500 })
      return Response.json([{ ...ana, version: 5, preparationStartedAt: '2026-12-02T00:03:00Z' }])
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")
  await screen.findByText('Could not load orders')
  receiveOrder(ben)
  await screen.findByRole('article', { name: 'Ben' })
  // The conflict's reload is sent once; the next comes from the reconcile tick or Retry.
  const urls = fetch.mock.calls.map(([url]) => url)
  const urlsAfterPost = urls.slice(urls.indexOf(`${baristaBaseAddress}/orders/prepared`) + 1)
  expect(urlsAfterPost).toEqual([`${baristaBaseAddress}/orders`])

  // The hub write is applied (Ben is shown) but says nothing about the server: the last GET failed.
  const alert = screen.getByRole('alert')
  expect(within(alert).getByText('Could not load orders')).toBeInTheDocument()
  retried = true
  await user.click(within(alert).getByRole('button', { name: 'Retry' }))

  const reloaded = await screen.findByRole('article', { name: 'Ana' })
  expect(within(reloaded).getByText('Preparing')).toBeInTheDocument()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

test('a version conflict during a reload neither cancels it nor shows its stale copy, then reloads again', async () => {
  // The reconnect reload read the projection before another screen started Ana; the reload after the conflict did not.
  const reload = deferResponse(() => Response.json([ana, benOrder]))
  const reloadSent = signal()
  let reloadSignal: AbortSignal | null | undefined
  let isReconnecting = false
  const getsAfterReconnect = vi.fn((init?: RequestInit) => {
    if (getsAfterReconnect.mock.calls.length > 1) return Response.json([anaStartedElsewhere, benOrder])
    reloadSignal = init?.signal
    reloadSent.release()
    return reload.respond()
  })
  vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
    if (url === `${baristaBaseAddress}/orders`) return isReconnecting ? getsAfterReconnect(init) : Response.json([ana, benOrder])
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await act(() => reloadSent.reached)
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")
  expect(reloadSignal?.aborted).toBe(false)
  reload.release()

  const reloaded = await screen.findByRole('article', { name: 'Ana' })
  expect(within(reloaded).getByText('Preparing')).toBeInTheDocument()
  expect(getsAfterReconnect).toHaveBeenCalledTimes(2)
})

test('two version conflicts during one reload stay hidden until a reload sent after both is shown', async () => {
  const reload = deferResponse(() => Response.json([ana, benOrder, cleo]))
  const followUp = deferResponse(() => Response.json([
    anaStartedElsewhere, { ...benOrder, version: 1, preparationStartedAt: '2026-12-02T00:04:00Z' }, cleo,
  ]))
  const reloadSent = signal()
  const followUpSent = signal()
  let reloadSignal: AbortSignal | null | undefined
  let isReconnecting = false
  const getsAfterReconnect = vi.fn((init?: RequestInit) => {
    if (getsAfterReconnect.mock.calls.length > 1) {
      followUpSent.release()
      return followUp.respond()
    }
    reloadSignal = init?.signal
    reloadSent.release()
    return reload.respond()
  })
  vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
    if (url === `${baristaBaseAddress}/orders`) return isReconnecting ? getsAfterReconnect(init) : Response.json([ana, benOrder])
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const anaTicket = await screen.findByRole('article', { name: 'Ana' })
  const benTicket = screen.getByRole('article', { name: 'Ben' })
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await act(() => reloadSent.reached)
  await user.click(within(anaTicket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")
  await user.click(within(benTicket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ben's order was changed elsewhere")
  expect(reloadSignal?.aborted).toBe(false)
  reload.release()

  // Cleo is only in the reloads, so seeing her proves the held one was stored.
  await screen.findByRole('article', { name: 'Cleo' })
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ben' })).not.toBeInTheDocument()
  await act(() => followUpSent.reached)
  followUp.release()

  expect(within(await screen.findByRole('article', { name: 'Ana' })).getByText('Preparing')).toBeInTheDocument()
  expect(within(await screen.findByRole('article', { name: 'Ben' })).getByText('Preparing')).toBeInTheDocument()
  expect(getsAfterReconnect).toHaveBeenCalledTimes(2)
})

test('keeps the newer copy one reload showed when a later-sent reload read an older projection', async () => {
  // TanStack can store two overlapping GETs in either order, so the page's own queryFn is called twice and the
  // results are stored in send order. Cleo is only in the later-sent GET, so seeing her proves both were stored.
  let list: object[] = [ana]
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(list)
    throw new Error(`Unexpected URL ${url}`)
  }))
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  renderBarista(queryClient)
  await screen.findByRole('article', { name: 'Ana' })

  list = [anaStartedElsewhere]
  const earlier = sendOrdersQuery(queryClient)
  list = [ana, cleo]
  const later = sendOrdersQuery(queryClient)
  const [earlierResult, laterResult] = await Promise.all([earlier, later])
  act(() => {
    queryClient.setQueryData(ordersKey, earlierResult)
    queryClient.setQueryData(ordersKey, laterResult)
  })

  await screen.findByRole('article', { name: 'Cleo' })
  const shown = screen.getByRole('article', { name: 'Ana' })
  expect(within(shown).getByText('Preparing')).toBeInTheDocument()
  expect(within(shown).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
})

test('keeps the later-sent list when two GETs are sent within one clock tick and stored in reverse', async () => {
  // performance.now() is coarsened, so two GETs sent back to back can read the same time.
  let list: object[] = [ana]
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(list)
    throw new Error(`Unexpected URL ${url}`)
  }))
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  renderBarista(queryClient)
  await screen.findByRole('article', { name: 'Ana' })

  const now = vi.spyOn(performance, 'now').mockReturnValue(1000)
  list = [ana, benOrder]
  const earlier = sendOrdersQuery(queryClient)
  list = [cleo]
  const later = sendOrdersQuery(queryClient)
  now.mockRestore()
  const [earlierResult, laterResult] = await Promise.all([earlier, later])
  act(() => {
    queryClient.setQueryData(ordersKey, laterResult)
    queryClient.setQueryData(ordersKey, earlierResult)
  })

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ben' })).not.toBeInTheDocument()
})

test('offers Retry while the reload after a version conflict waits for the network', async () => {
  const prepared = deferResponse(versionConflict)
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(posted() ? [anaStartedElsewhere] : [ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  act(() => onlineManager.setOnline(false))
  prepared.release()
  await screen.findByText("Ana's order was changed elsewhere")

  const alert = await screen.findByRole('alert')
  expect(within(alert).getByText('Orders may be out of date')).toBeInTheDocument()
  expect(within(alert).getByRole('button', { name: 'Retry' })).toBeInTheDocument()
  act(() => onlineManager.setOnline(true))

  expect(within(await screen.findByRole('article', { name: 'Ana' })).getByText('Preparing')).toBeInTheDocument()
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
})

test('shows that a start is in progress when a reload already shows the ticket as preparing', async () => {
  const started = deferResponse(() => Response.json({ version: 5 }, { status: 202 }))
  let isReconnecting = false
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(isReconnecting ? [anaStartedElsewhere] : [ana])
    if (url === `${baristaBaseAddress}/orders/started`) return started.respond()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  isReconnecting = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await within(ticket).findByText('Preparing')

  expect(within(ticket).getByRole('status')).toHaveTextContent('Starting…')
  started.release()
  await waitFor(() => expect(within(ticket).queryByRole('status')).not.toBeInTheDocument())
})

test('a version conflict after a failed reload still reloads once by itself', async () => {
  let reconnected = false
  const getsAfterPost = () => urlsAfterPost(fetch.mock.calls).filter((url) => url === `${baristaBaseAddress}/orders`)
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (posted()) return Response.json([anaStartedElsewhere])
      return reconnected ? new Response(null, { status: 503 }) : Response.json([ana])
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  reconnected = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await screen.findByText('Could not load orders')
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")

  expect(within(await screen.findByRole('article', { name: 'Ana' })).getByText('Preparing')).toBeInTheDocument()
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
  expect(getsAfterPost()).toHaveLength(1)
})

test('a failed reload after a version conflict is sent once for that conflict, even after an earlier failure', async () => {
  // The reload after the conflict is held, so the page renders it in flight before it fails, as over a real network.
  const followUp = deferResponse(() => new Response(null, { status: 503 }))
  let reconnected = false
  let retried = false
  const getsAfterPost = () => urlsAfterPost(fetch.mock.calls).filter((url) => url === `${baristaBaseAddress}/orders`)
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (retried) return Response.json([anaStartedElsewhere])
      if (posted()) return followUp.respond()
      return reconnected ? new Response(null, { status: 503 }) : Response.json([ana])
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  reconnected = true
  act(() => hub.onreconnected.mock.lastCall?.[0]())
  await screen.findByText('Could not load orders')
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")
  await waitFor(() => expect(getsAfterPost()).toHaveLength(1))
  // The earlier failure stays on screen while the reload is in flight, with Retry disabled.
  const retry = () => within(screen.getByRole('alert')).getByRole('button', { name: 'Retry' })
  await waitFor(() => expect(retry()).toBeDisabled())
  followUp.release()
  await waitFor(() => expect(retry()).toBeEnabled())
  expect(screen.getByText('Could not load orders')).toBeInTheDocument()
  receiveOrder(ben)
  await screen.findByRole('article', { name: 'Ben' })
  expect(getsAfterPost()).toHaveLength(1)

  retried = true
  await user.click(within(screen.getByRole('alert')).getByRole('button', { name: 'Retry' }))
  expect(within(await screen.findByRole('article', { name: 'Ana' })).getByText('Preparing')).toBeInTheDocument()
  expect(getsAfterPost()).toHaveLength(2)
})

test('a version conflict that lands with the store of a reload resolving an earlier one still gets its reload', async () => {
  // Ben's 409 is released by the first GET sent after both posts (the reload for Ana's conflict), so that GET's store
  // and Ben's conflict reach the cache before React renders: the screen goes from one unresolved conflict to another
  // without an idle-to-fetching change.
  const benPrepared = deferResponse(versionConflict)
  const startedBen = { ...benOrder, version: 1, preparationStartedAt: '2026-12-02T00:04:00Z' }
  const posts: string[] = []
  let getsAfterPosts = 0
  const gets = vi.fn(() => {
    if (posts.length < 2) return Response.json([ana, benOrder])
    getsAfterPosts += 1
    if (getsAfterPosts === 1) {
      benPrepared.release()
      return Response.json([anaStartedElsewhere, benOrder])
    }
    return Response.json([anaStartedElsewhere, startedBen])
  })
  vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
    if (url === `${baristaBaseAddress}/orders`) return gets()
    if (url === `${baristaBaseAddress}/orders/prepared`) {
      const { orderId } = JSON.parse(String(init?.body))
      posts.push(orderId)
      return orderId === ana.id ? versionConflict() : benPrepared.respond()
    }
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const anaTicket = await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = gets.mock.calls.length
  await user.click(within(screen.getByRole('article', { name: 'Ben' })).getByRole('button', { name: 'Complete' }))
  await user.click(within(anaTicket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ben's order was changed elsewhere")

  expect(within(await screen.findByRole('article', { name: 'Ben' })).getByText('Preparing')).toBeInTheDocument()
  expect(gets).toHaveBeenCalledTimes(getsBefore + 2)
})

test('a page opened again with an unresolved conflict sends no reload after its own GET fails', async () => {
  // The conflict's reload failed before the page was left, so the conflict is still unresolved when it is opened again.
  // The GETs after that are held, so the page renders its mount GET in flight before it fails, as over a real network.
  const reopenedGets = deferResponse(() => new Response(null, { status: 503 }))
  let reopened = false
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) {
      if (reopened) return reopenedGets.respond()
      return posted() ? new Response(null, { status: 503 }) : Response.json([ana])
    }
    if (url === `${baristaBaseAddress}/orders/prepared`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const gets = () => fetch.mock.calls.filter(([url]) => url === `${baristaBaseAddress}/orders`).length
  const user = userEvent.setup()
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const { unmount } = renderBarista(queryClient)

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await screen.findByText("Ana's order was changed elsewhere")
  await screen.findByText('Could not load orders')
  unmount()
  reopened = true
  const getsBefore = gets()
  renderBarista(queryClient)
  await waitFor(() => expect(gets()).toBeGreaterThan(getsBefore))
  const mountGets = gets()
  reopenedGets.release()
  await waitFor(() => expect(within(screen.getByRole('alert')).getByRole('button', { name: 'Retry' })).toBeEnabled())
  receiveOrder(ben)
  await screen.findByRole('article', { name: 'Ben' })

  expect(gets()).toBe(mountGets)
  expect(within(screen.getByRole('alert')).getByText('Could not load orders')).toBeInTheDocument()
})

test('shows the load alert when a GET sent after a hub message fails and the first GET is stored after it', async () => {
  // A reconnect's cancel cannot stop a GET that has already resolved, so the first GET (sent with nothing cached) can be
  // stored after the reconnect GET was sent and failed. The page's own queryFn sends the reconnect GET here, so the test
  // chooses that order.
  const first = deferResponse(() => Response.json([ana]))
  let reconnected = false
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return reconnected ? new Response(null, { status: 503 }) : first.respond()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  renderBarista(queryClient)
  await screen.findByText('Live')
  receiveOrder(ben)
  await screen.findByRole('article', { name: 'Ben' })

  reconnected = true
  await act(() => expect(sendOrdersQuery(queryClient)).rejects.toThrow('GET /orders failed (503)'))
  first.release()

  await screen.findByRole('article', { name: 'Ana' })
  const alert = screen.getByRole('alert')
  expect(within(alert).getByText('Could not load orders')).toBeInTheDocument()
  expect(within(alert).getByText('GET /orders failed (503)')).toBeInTheDocument()
})

test('a GET sent after a hot reload outranks GETs still in flight from before it', async () => {
  // A hot reload re-evaluates barista-page.tsx while the cache keeps its GET log: two GETs sent after the stored list
  // are still in flight. Built through keepNewest, as the page's structuralSharing would store it.
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const seeded = keepNewest(undefined, fetchResult([ana], { sent: 999_999, since: 0 }))
  queryClient.setQueryData<OrdersData>(ordersKey, { ...seeded, gets: { sent: 1_000_001, since: 0, failed: null } })
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([cleo])
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista(queryClient)
  await screen.findByRole('article', { name: 'Cleo' })

  // The newest of the earlier GETs is stored last; a hub message then proves the page rendered after it.
  act(() => void queryClient.setQueryData(ordersKey, fetchResult([ana], { sent: 1_000_001, since: 0 })))
  receiveOrder(ben)
  await screen.findByRole('article', { name: 'Ben' })

  expect(screen.getByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test('reconciles a missed new order and a missed cancel at the next periodic reload, without a toast', async () => {
  // This tab missed Ben's announcement and Ana's cancel; only the next GET carries them.
  useReconcileTimers()
  let missed = false
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(missed ? [cleo, benOrder] : [ana, cleo])
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })

  missed = true
  await advance(ordersReconcileInterval)

  expect(await screen.findByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(await shownToasts()).toEqual([])
})

test('hub messages arriving faster than the interval do not postpone the periodic reload', async () => {
  useReconcileTimers()
  const getOrders = vi.fn(() => Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length

  for (const customer of ['Ben', 'Dee', 'Eve']) {
    await advance(3_000)
    receiveOrder({ ...ben, id: `${customer.toLowerCase()}-order`, customer })
    await screen.findByRole('article', { name: customer })
  }
  expect(getOrders).toHaveBeenCalledTimes(getsBefore)
  await advance(1_000)

  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1)
})

test('a periodic tick while a reload is in flight neither sends a second GET nor cancels it', async () => {
  // Cleo is only in the reconnect reload, so seeing her proves the held GET was stored.
  useReconcileTimers()
  const reload = deferResponse(() => Response.json([cleo]))
  const reloadSent = signal()
  let reloadSignal: AbortSignal | null | undefined
  let isReconnecting = false
  const getOrders = vi.fn((init?: RequestInit) => {
    if (!isReconnecting) return Response.json([ana])
    reloadSignal ??= init?.signal
    reloadSent.release()
    return reload.respond()
  })
  vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders(init)
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })

  isReconnecting = true
  reconnect()
  await act(() => reloadSent.reached)
  const getsWithReload = getOrders.mock.calls.length
  await advance(ordersReconcileInterval)

  expect(getOrders).toHaveBeenCalledTimes(getsWithReload)
  expect(reloadSignal?.aborted).toBe(false)
  reload.release()
  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()

  await advance(ordersReconcileInterval)
  expect(getOrders).toHaveBeenCalledTimes(getsWithReload + 1)
})

test('does not reload while the tab is hidden, and reloads when it is shown', async () => {
  // Cleo is in every GET after the tab was hidden, so seeing her proves one was stored.
  useReconcileTimers()
  let hidden = false
  const getOrders = vi.fn(() => Response.json(hidden ? [ana, cleo] : [ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length

  hidden = true
  act(() => focusManager.setFocused(false))
  await advance(3 * ordersReconcileInterval)
  expect(getOrders).toHaveBeenCalledTimes(getsBefore)

  act(() => focusManager.setFocused(true))
  await screen.findByRole('article', { name: 'Cleo' })
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1)
  await advance(ordersReconcileInterval)
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 2)
})

test('a reconnect reloads once even while the tab is hidden', async () => {
  const getOrders = vi.fn(() => Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length
  act(() => focusManager.setFocused(false))

  reconnect()

  await waitFor(() => expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1))
})

test('a failing periodic reload shows the load alert once, no toast, and the next reload clears it', async () => {
  useReconcileTimers()
  let answer = () => Response.json([ana])
  const getOrders = vi.fn(() => answer())
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  // The client's default retries, so the page's own query options decide.
  renderBarista(new QueryClient())
  await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length

  answer = () => new Response(null, { status: 503 })
  await advance(ordersReconcileInterval)
  const alert = await screen.findByRole('alert')
  expect(within(alert).getByText('Could not load orders')).toBeInTheDocument()
  expect(within(alert).getByText('GET /orders failed (503)')).toBeInTheDocument()
  expect(screen.getAllByRole('alert')).toHaveLength(1)
  expect(screen.getByRole('article', { name: 'Ana' })).toBeInTheDocument()
  expect(screen.getByText('1 open')).toBeInTheDocument()
  expect(await shownToasts()).toEqual([])
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1)

  // A hub message is applied, but only a GET that succeeds clears the alert.
  startElsewhere({ ...anaHub, version: 5, preparationStartedAt: anaStartedElsewhere.preparationStartedAt })
  expect(await within(screen.getByRole('article', { name: 'Ana' })).findByText('Preparing')).toBeInTheDocument()
  expect(within(screen.getByRole('alert')).getByText('Could not load orders')).toBeInTheDocument()

  answer = () => Response.json([ana])
  await advance(ordersReconcileInterval)
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 2)
})

test('keeps the load alert when the page is opened again while the network is down', async () => {
  let failing = false
  const getOrders = vi.fn(() => failing ? new Response(null, { status: 503 }) : Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const { unmount } = renderBarista(queryClient)
  await screen.findByRole('article', { name: 'Ana' })

  failing = true
  reconnect()
  await screen.findByText('Could not load orders')
  unmount()
  act(() => onlineManager.setOnline(false))
  const getsBefore = getOrders.mock.calls.length
  renderBarista(queryClient)

  await screen.findByRole('article', { name: 'Ana' })
  const alert = screen.getByRole('alert')
  expect(within(alert).getByText('Could not load orders')).toBeInTheDocument()
  expect(within(alert).getByText('GET /orders failed (503)')).toBeInTheDocument()
  expect(getOrders).toHaveBeenCalledTimes(getsBefore)

  failing = false
  act(() => onlineManager.setOnline(true))
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1)
})

test('a failed first load shows no empty board while Retry reloads', async () => {
  const reload = deferResponse(() => Response.json([]))
  let retried = false
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return retried ? reload.respond() : new Response(null, { status: 503 })
    throw new Error(`Unexpected URL ${url}`)
  }))
  const user = userEvent.setup()
  renderBarista()

  const alert = await screen.findByRole('alert')
  expect(within(alert).getByText('Could not load orders')).toBeInTheDocument()
  expect(screen.queryByText('No open orders')).not.toBeInTheDocument()
  retried = true
  await user.click(within(alert).getByRole('button', { name: 'Retry' }))
  await waitFor(() => expect(within(screen.getByRole('alert')).getByRole('button', { name: 'Retry' })).toBeDisabled())
  expect(screen.queryByText('No open orders')).not.toBeInTheDocument()
  reload.release()

  expect(await screen.findByText('No open orders')).toBeInTheDocument()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

test('a reconnect while the first GET is pending sends a GET after the connection came back, even while hidden', async () => {
  // The first GET was sent before the connection dropped: it lacks Cleo, placed meanwhile. Only a GET sent after the
  // reconnect has her, and a hidden tab gets no tick or focus reload to repair it.
  const first = deferResponse(() => Response.json([ana]))
  let reconnected = false
  const getOrders = vi.fn(() => reconnected ? Response.json([ana, cleo]) : first.respond())
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByText('Live')
  const getsBefore = getOrders.mock.calls.length
  act(() => focusManager.setFocused(false))

  reconnected = true
  reconnect()
  first.release()

  expect(await screen.findByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(screen.getByRole('article', { name: 'Ana' })).toBeInTheDocument()
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1)
})

test('restarts a closed hub connection and reloads the orders', async () => {
  const getOrders = vi.fn(() => Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })
  await screen.findByText('Live')
  const getsBefore = getOrders.mock.calls.length
  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })

  closeConnection()
  expect(screen.getByText('Offline')).toBeInTheDocument()
  await advance(5_000)

  expect(hub.start).toHaveBeenCalledTimes(2)
  expect(screen.getByText('Live')).toBeInTheDocument()
  expect(getOrders).toHaveBeenCalledTimes(getsBefore + 1)
})

test('keeps one pending restart when a failed start and a close both ask for one', async () => {
  // SignalR 11 does not call onclose after a failed start, so this pins the hook's own rule rather than a client
  // sequence. The page's queries notify through setTimeout too, so this test only watches the connection.
  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
  hub.start.mockRejectedValueOnce(new Error('The hub is down'))
  vi.stubGlobal('fetch', vi.fn(() => Response.json([ana])))
  renderBarista()
  await advance(0)
  expect(hub.start).toHaveBeenCalledTimes(1)

  closeConnection()
  await advance(5_000)

  expect(hub.start).toHaveBeenCalledTimes(2)
})

test('does not reload on the first connect', async () => {
  // The connection is held until the page has loaded, so every GET after that would be the connect's.
  const started = signal()
  hub.start.mockImplementationOnce(() => started.reached)
  const getOrders = vi.fn(() => Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length

  started.release()
  await screen.findByText('Live')

  expect(hub.start).toHaveBeenCalledTimes(1)
  expect(getOrders).toHaveBeenCalledTimes(getsBefore)
})

test('a failed completion does not bring back a later remake that a reload sent after it omits (C64-1)', async () => {
  // This tab sent Complete for v5; Cashier's remake reopened Ana at v7, another tab completed it, and the next GET
  // omits her. The Complete then fails without a conflict. Cleo is only in that GET, so seeing her proves it was stored.
  useReconcileTimers()
  const prepared = deferResponse(() => new Response(null, { status: 502 }))
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/prepared`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json(posted() ? [cleo] : [anaStartedElsewhere])
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(ticket).not.toBeInTheDocument())
  receiveOrder({ ...anaHub, version: 7, remake: 1 })
  await advance(ordersReconcileInterval)
  await screen.findByRole('article', { name: 'Cleo' })
  prepared.release()

  expect(await screen.findByText("Could not complete Ana's order")).toBeInTheDocument()
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test("another tab's start shows the ticket as preparing, with no toast and no reload", async () => {
  const getOrders = vi.fn(() => Response.json([ana]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  const ticket = await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length

  startElsewhere({ ...anaHub, version: 5, preparationStartedAt: anaStartedElsewhere.preparationStartedAt })

  expect(await within(ticket).findByText('Preparing')).toBeInTheDocument()
  expect(within(ticket).queryByRole('button', { name: 'Start' })).not.toBeInTheDocument()
  expect(getOrders).toHaveBeenCalledTimes(getsBefore)
  expect(await shownToasts()).toEqual([])
})

test("another tab's start shows an order this tab missed, already preparing", async () => {
  vi.stubGlobal('fetch', vi.fn(() => Response.json([])))
  renderBarista()
  await screen.findByText('No open orders')

  startElsewhere({ ...ben, version: 1, preparationStartedAt: '2026-12-02T00:04:00Z' })

  const ticket = await screen.findByRole('article', { name: 'Ben' })
  expect(within(ticket).getByText('Preparing')).toBeInTheDocument()
  expect(await shownToasts()).toEqual([])
})

test("another tab's completion removes the ticket with no toast", async () => {
  const getOrders = vi.fn(() => Response.json([ana, cleo]))
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return getOrders()
    throw new Error(`Unexpected URL ${url}`)
  }))
  renderBarista()
  const ticket = await screen.findByRole('article', { name: 'Ana' })
  const getsBefore = getOrders.mock.calls.length

  completeElsewhere({ id: ana.id, version: 5 })

  await waitFor(() => expect(ticket).not.toBeInTheDocument())
  expect(screen.getByRole('article', { name: 'Cleo' })).toBeInTheDocument()
  expect(getOrders).toHaveBeenCalledTimes(getsBefore)
  expect(await shownToasts()).toEqual([])
})

test("this tab's own completion shows one ready toast when its hub message arrives before the response", async () => {
  const prepared = deferResponse(() => new Response(null, { status: 201 }))
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/prepared`) return prepared.respond()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const user = userEvent.setup()
  renderBarista(queryClient)

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Complete' }))
  await waitFor(() => expect(fetch).toHaveBeenCalledWith(
    `${baristaBaseAddress}/orders/prepared`, expect.objectContaining({ method: 'POST' }),
  ))
  completeElsewhere({ id: ana.id, version: 5 })
  prepared.release()
  await waitFor(() => expect(queryClient.isMutating()).toBe(0))

  expect(await shownToasts()).toEqual(["Ana's order is ready"])
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test("another tab's start lifts a version conflict's hiding of an older copy", async () => {
  // The reload after the conflict is held, so the started copy shows before it.
  const reload = deferResponse(() => Response.json([anaStartedElsewhere]))
  const posted = () => fetch.mock.calls.some(([url]) => url === `${baristaBaseAddress}/orders/started`)
  const fetch = vi.fn((url: string) => {
    if (url === `${baristaBaseAddress}/orders`) return posted() ? reload.respond() : Response.json([ana])
    if (url === `${baristaBaseAddress}/orders/started`) return versionConflict()
    throw new Error(`Unexpected URL ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderBarista()

  const ticket = await screen.findByRole('article', { name: 'Ana' })
  await user.click(within(ticket).getByRole('button', { name: 'Start' }))
  await screen.findByText("Ana's order was changed elsewhere")
  expect(screen.queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()

  startElsewhere({ ...anaHub, version: 5, preparationStartedAt: anaStartedElsewhere.preparationStartedAt })

  expect(within(await screen.findByRole('article', { name: 'Ana' })).getByText('Preparing')).toBeInTheDocument()
  reload.release()
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
  expect(within(screen.getByRole('article', { name: 'Ana' })).getByText('Preparing')).toBeInTheDocument()
})

test('a repeated announcement of a shown ticket, now started, shows it as preparing without a toast', async () => {
  // A redelivered placement announces the ticket as it is now: another tab has started it.
  vi.stubGlobal('fetch', vi.fn(() => Response.json([benOrder])))
  renderBarista()
  const ticket = await screen.findByRole('article', { name: 'Ben' })

  receiveOrder({ ...ben, version: 1, preparationStartedAt: '2026-12-02T00:04:00Z' })

  expect(await within(ticket).findByText('Preparing')).toBeInTheDocument()
  expect(await shownToasts()).toEqual([])
})

test('an announcement of a started order this tab never saw shows it as preparing with a new-order toast', async () => {
  vi.stubGlobal('fetch', vi.fn(() => Response.json([])))
  renderBarista()
  await screen.findByText('No open orders')

  receiveOrder({ ...ben, version: 1, preparationStartedAt: '2026-12-02T00:04:00Z' })

  const ticket = await screen.findByRole('article', { name: 'Ben' })
  expect(within(ticket).getByText('Preparing')).toBeInTheDocument()
  expect(await shownToasts()).toEqual(['New order · Ben'])
})

/** The URLs requested after the first Complete was posted. */
function urlsAfterPost(calls: unknown[][]) {
  const urls = calls.map(([url]) => String(url))
  return urls.slice(urls.indexOf(`${baristaBaseAddress}/orders/prepared`) + 1)
}

/** Sends one GET through the page's own queryFn, without storing it, so a test can choose the store order. */
function sendOrdersQuery(queryClient: QueryClient) {
  const queryFn = queryClient.getQueryCache().find({ queryKey: ordersKey })?.options.queryFn as QueryFunction
  const context = { client: queryClient, signal: new AbortController().signal, queryKey: ordersKey, meta: undefined }
  return queryFn(context as unknown as QueryFunctionContext)
}

function signal() {
  let release: () => void = () => { throw new Error('Signal is missing a resolver') }
  const reached = new Promise<void>((resolve) => { release = resolve })
  return { reached, release }
}
