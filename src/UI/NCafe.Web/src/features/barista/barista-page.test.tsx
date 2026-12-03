import { StrictMode } from 'react'
import { QueryClient, QueryClientProvider, type QueryFunction, type QueryFunctionContext } from '@tanstack/react-query'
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
  preparationStartedAt: null,
}
const ben: HubOrder = {
  id: 'ben-order',
  customer: 'Ben',
  orderItems: [{ name: 'Mocha', quantity: 1 }],
  orderPlacedAt: '2026-12-02T00:01:00Z',
  version: 0,
}
const cleo = { ...ana, id: 'cleo-order', customerName: 'Cleo', orderPlacedAt: '2026-12-02T00:02:00Z', version: 1 }
const benOrder = {
  id: ben.id,
  customerName: ben.customer,
  items: ben.orderItems,
  orderPlacedAt: ben.orderPlacedAt,
  version: ben.version,
  preparationStartedAt: null,
}
const baristaBaseAddress = 'http://c'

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
  receiveOrder({ id: ana.id, customer: 'Ana', orderItems: ana.items, orderPlacedAt: ana.orderPlacedAt, version: 0 })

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
  receiveOrder({ id: ana.id, customer: 'Ana', orderItems: ana.items, orderPlacedAt: ana.orderPlacedAt, version: 0 })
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

test('keeps a way to reload while a conflict is unresolved after a hub write clears the load error', async () => {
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

  const alert = screen.getByRole('alert')
  expect(within(alert).getByText('Orders may be out of date')).toBeInTheDocument()
  retried = true
  await user.click(within(alert).getByRole('button', { name: 'Retry' }))

  const reloaded = await screen.findByRole('article', { name: 'Ana' })
  expect(within(reloaded).getByText('Preparing')).toBeInTheDocument()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

function signal() {
  let release: () => void = () => { throw new Error('Signal is missing a resolver') }
  const reached = new Promise<void>((resolve) => { release = resolve })
  return { reached, release }
}
