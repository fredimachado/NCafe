import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { toast } from 'sonner'
import { afterEach, expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { PickupPage } from './pickup-page'
import { readyOrdersKey } from './ready-orders'

const cashier = 'http://cashier'
const readyPath = '/orders/ready'
const handOverPath = '/orders/hand-over'
const ana = {
  id: 'order-1',
  version: 5,
  customerName: 'Ana',
  items: [{ productId: 'latte', name: 'Latte', quantity: 2, unitPrice: 4.9 }],
  total: 9.8,
  status: 'Completed',
  placedAt: '2026-12-03T10:00:00+10:00',
  completedAt: '2026-12-03T10:03:00+10:00',
}
const ben = { ...ana, id: 'order-2', customerName: 'Ben', completedAt: '2026-12-03T10:04:00+10:00' }

type Call = { method: string; path: string; body: unknown; signal: RequestInit['signal'] }
type Override = () => Response | Promise<Response>

afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
  // Sonner replays active toasts to the next test's Toaster.
  toast.dismiss()
})

function stubApi(overrides: Record<string, Override> = {}) {
  const calls: Call[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    const path = url.slice(cashier.length)
    const call = { method, path, body: init?.body ? JSON.parse(String(init.body)) : undefined, signal: init?.signal }
    calls.push(call)

    const override = overrides[`${method} ${path}`]
    if (override) return override()
    if (method === 'GET' && path === readyPath) return Response.json([ana, ben])
    if (method === 'POST' && path === handOverPath) return new Response(null, { status: 202 })
    throw new Error(`Unexpected request: ${method} ${path}`)
  }))
  return {
    reads: () => calls.filter(({ method, path }) => method === 'GET' && path === readyPath),
    writes: () => calls.filter(({ method }) => method !== 'GET'),
  }
}

function deferWrite() {
  let release: (response: Response) => void = () => { throw new Error('The response is not pending') }
  const response = new Promise<Response>((resolve) => { release = resolve })
  return { respond: () => response, release: (answer: Response) => release(answer) }
}

const versionConflict = () => Response.json(
  { type: '/problems/version-conflict', title: 'Conflict', status: 409, detail: "Order 'order-1' was changed by someone else." },
  { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
)

function renderPage() {
  const router = createMemoryRouter([
    { path: '/pickup', element: <PickupPage /> },
    { path: '/elsewhere', element: <p>Elsewhere</p> },
  ], { initialEntries: ['/pickup'] })
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <ConfigProvider value={{ adminBaseAddress: 'http://admin', cashierBaseAddress: cashier, baristaBaseAddress: 'http://barista' }}>
      <QueryClientProvider client={queryClient}>
        <ThemeProvider>
          <RouterProvider router={router} />
          <Toaster />
        </ThemeProvider>
      </QueryClientProvider>
    </ConfigProvider>,
  )
  return { router, queryClient }
}

const board = () => within(screen.getByRole('region', { name: 'Ready for pickup' }))
const handOverAna = () => board().findByRole('button', { name: 'Hand over to Ana' })
const usePollTimers = () => vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
const poll = () => act(() => vi.advanceTimersByTimeAsync(3_000))

test('lists ready orders by customer name in the order the board returns them, with their items', async () => {
  stubApi()
  renderPage()

  const [first, second] = await board().findAllByRole('article')
  expect(first).toHaveAccessibleName('Ana')
  expect(second).toHaveAccessibleName('Ben')
  expect(within(first).getByText('2 × Latte')).toBeInTheDocument()
  expect(screen.getByText('2 ready')).toBeInTheDocument()
})

test('says so when no order is ready', async () => {
  stubApi({ 'GET /orders/ready': () => Response.json([]) })
  renderPage()

  expect(await board().findByText('No orders ready')).toBeInTheDocument()
  expect(board().getByText("Prepared and paid orders appear here with the customer's name.")).toBeInTheDocument()
})

test('a newly ready order appears on the next refresh', async () => {
  usePollTimers()
  let ready = [ana]
  const api = stubApi({ 'GET /orders/ready': () => Response.json(ready) })
  renderPage()

  expect(await board().findByRole('article', { name: 'Ana' })).toBeInTheDocument()
  expect(board().queryByRole('article', { name: 'Ben' })).not.toBeInTheDocument()
  ready = [ana, ben]
  await poll()

  expect(await board().findByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(api.reads()).toHaveLength(2)
})

test('handing over sends the version shown and takes the name off the board', async () => {
  const api = stubApi()
  renderPage()

  await userEvent.click(await handOverAna())

  expect(await screen.findByText('Handed over to Ana')).toBeInTheDocument()
  expect(api.writes()).toEqual([{ method: 'POST', path: handOverPath, body: { orderId: 'order-1', version: 5 }, signal: undefined }])
  await waitFor(() => expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument())
  expect(board().getByRole('article', { name: 'Ben' })).toBeInTheDocument()
})

test('a refresh that has not caught up does not bring a handed-over name back', async () => {
  usePollTimers()
  let ready = [ana]
  const api = stubApi({ 'GET /orders/ready': () => Response.json(ready) })
  const { queryClient } = renderPage()
  await userEvent.click(await handOverAna())
  expect(await board().findByText('No orders ready')).toBeInTheDocument()

  await poll()
  expect(api.reads()).toHaveLength(2)
  await waitFor(() => expect(queryClient.isFetching({ queryKey: readyOrdersKey })).toBe(0))
  expect(board().getByText('No orders ready')).toBeInTheDocument()

  ready = [{ ...ana, version: 6 }]
  await poll()
  expect(await board().findByRole('article', { name: 'Ana' })).toBeInTheDocument()
})

test('leaving Pickup and coming back does not bring a handed-over name back', async () => {
  const api = stubApi()
  const { router, queryClient } = renderPage()
  await userEvent.click(await handOverAna())
  await waitFor(() => expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument())

  await act(() => router.navigate('/elsewhere'))
  await act(() => router.navigate('/pickup'))

  expect(api.reads()).toHaveLength(2)
  await waitFor(() => expect(queryClient.isFetching({ queryKey: readyOrdersKey })).toBe(0))
  expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  expect(board().getByRole('article', { name: 'Ben' })).toBeInTheDocument()
})

test('a handed-over name stays hidden when Pickup reopens after longer than the default gcTime', async () => {
  const api = stubApi()
  const { router, queryClient } = renderPage()
  await userEvent.click(await handOverAna())
  await waitFor(() => expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument())

  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
  await act(() => router.navigate('/elsewhere'))
  vi.advanceTimersByTime(5 * 60_000 + 1_000)
  const whileClosed = queryClient.getQueryCache().find({ queryKey: readyOrdersKey })
  vi.useRealTimers()
  await act(() => router.navigate('/pickup'))

  expect(api.reads()).toHaveLength(2)
  expect(await board().findByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
  expect(whileClosed).toBeDefined()
})

test('a hand-over still in flight when Pickup is left hides the name once it succeeds', async () => {
  const held = deferWrite()
  const api = stubApi({ 'POST /orders/hand-over': held.respond })
  const { router } = renderPage()

  await userEvent.click(await handOverAna())
  await waitFor(() => expect(api.writes()).toHaveLength(1))
  await act(() => router.navigate('/elsewhere'))
  held.release(new Response(null, { status: 202 }))
  expect(await screen.findByText('Handed over to Ana')).toBeInTheDocument()
  await act(() => router.navigate('/pickup'))

  expect(await board().findByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test('a version conflict does not cancel a refresh in flight, and the next refresh follows it', async () => {
  usePollTimers()
  const held = deferWrite()
  let reads = 0
  const api = stubApi({
    'GET /orders/ready': () => (++reads === 2 ? held.respond() : Response.json([ana])),
    'POST /orders/hand-over': versionConflict,
  })
  const { queryClient } = renderPage()
  const button = await handOverAna()
  await poll()
  expect(api.reads()).toHaveLength(2)
  const signal = api.reads()[1].signal

  await userEvent.click(button)

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(signal?.aborted).toBe(false)
  expect(api.reads()).toHaveLength(2)
  await act(async () => held.release(Response.json([ana])))
  await waitFor(() => expect(queryClient.isFetching({ queryKey: readyOrdersKey })).toBe(0))
  expect(await board().findByText('No orders ready')).toBeInTheDocument()

  await poll()
  expect(api.reads()).toHaveLength(3)
})

test('reopening Pickup shows the new list even when an abandoned refresh answers late', async () => {
  usePollTimers()
  const held = deferWrite()
  let reads = 0
  const api = stubApi({
    'GET /orders/ready': () => {
      reads++
      if (reads === 1) return Response.json([ana])
      if (reads === 2) return held.respond()
      return Response.json([ben])
    },
  })
  const { router } = renderPage()
  await handOverAna()
  await poll()
  expect(api.reads()).toHaveLength(2)
  const signal = api.reads()[1].signal

  await act(() => router.navigate('/elsewhere'))
  expect(signal?.aborted).toBe(true)
  await act(() => router.navigate('/pickup'))
  expect(api.reads()).toHaveLength(3)
  expect(await board().findByRole('article', { name: 'Ben' })).toBeInTheDocument()

  // The stub still answers after abort, so the query must discard the late result.
  await act(async () => held.release(Response.json([ana])))
  expect(board().getByRole('article', { name: 'Ben' })).toBeInTheDocument()
  expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test('a version conflict with no refresh in flight reloads at once', async () => {
  const api = stubApi({ 'POST /orders/hand-over': versionConflict })
  renderPage()
  const button = await handOverAna()
  expect(api.reads()).toHaveLength(1)

  await userEvent.click(button)

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(api.reads()).toHaveLength(2)
  expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument()
})

test('Retry after a failed first load does not cancel and loads the board', async () => {
  const held = deferWrite()
  let reads = 0
  const api = stubApi({
    'GET /orders/ready': () => (++reads === 1 ? new Response(null, { status: 500 }) : held.respond()),
  })
  const { queryClient } = renderPage()
  expect(await board().findByRole('alert')).toHaveTextContent("Couldn't load ready orders")
  const retry = board().getByRole('button', { name: 'Retry' })
  expect(queryClient.isFetching({ queryKey: readyOrdersKey })).toBe(0)

  await userEvent.click(retry)

  expect(api.reads()).toHaveLength(2)
  expect(board().queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument()
  const signal = api.reads()[1].signal
  expect(signal?.aborted).toBe(false)
  held.release(Response.json([ana]))
  expect(await board().findByRole('article', { name: 'Ana' })).toBeInTheDocument()
  expect(signal?.aborted).toBe(false)
  expect(api.reads()).toHaveLength(2)
})

test('a double click sends one hand-over', async () => {
  const held = deferWrite()
  const api = stubApi({ 'POST /orders/hand-over': held.respond })
  renderPage()
  const button = await handOverAna()

  await userEvent.dblClick(button)

  await waitFor(() => expect(api.writes()).toHaveLength(1))
  expect(button).toBeDisabled()
  expect(button).toHaveAttribute('aria-busy', 'true')
  held.release(new Response(null, { status: 202 }))
  expect(await screen.findByText('Handed over to Ana')).toBeInTheDocument()
})

test('a refused hand-over keeps the name and gives the reason', async () => {
  const detail = "Cannot hand over order 'order-1' before it is ready."
  stubApi({
    'POST /orders/hand-over': () => Response.json(
      { type: 'https://tools.ietf.org/html/rfc9110#section-15.5.10', title: 'Conflict', status: 409, detail },
      { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
    ),
  })
  renderPage()
  const button = await handOverAna()

  fireEvent.click(button)

  expect(await screen.findByText(detail)).toBeInTheDocument()
  expect(screen.getByText("Could not hand over Ana's order")).toBeInTheDocument()
  expect(board().getByRole('article', { name: 'Ana' })).toBeInTheDocument()
  await waitFor(() => expect(button).toBeEnabled())
})

test('keeps the board when a refresh fails and says it is not up to date', async () => {
  usePollTimers()
  let reads = 0
  stubApi({ 'GET /orders/ready': () => (++reads === 1 ? Response.json([ana]) : new Response(null, { status: 500 })) })
  renderPage()
  await handOverAna()

  await poll()

  expect(await board().findByRole('status')).toHaveTextContent('Not up to date, retrying')
  expect(board().getByRole('article', { name: 'Ana' })).toBeInTheDocument()
})

test('a hand-over while the board is not up to date keeps the note until a refresh succeeds', async () => {
  vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
  const nextRefresh = deferWrite()
  let reads = 0
  const api = stubApi({
    'GET /orders/ready': () => {
      reads++
      if (reads === 1) return Response.json([ana, ben])
      if (reads === 2) return new Response(null, { status: 500 })
      return nextRefresh.respond()
    },
  })
  renderPage()
  const anaButton = await handOverAna()
  const benButton = board().getByRole('button', { name: 'Hand over to Ben' })

  await poll()
  expect(await board().findByRole('status')).toHaveTextContent('Not up to date, retrying')

  await userEvent.click(anaButton)
  await waitFor(() => expect(board().queryByRole('article', { name: 'Ana' })).not.toBeInTheDocument())
  expect(board().getByRole('status')).toHaveTextContent('Not up to date, retrying')

  await userEvent.click(benButton)
  expect(await board().findByText('No orders ready')).toBeInTheDocument()
  expect(board().getByRole('status')).toHaveTextContent('Not up to date, retrying')

  await poll()
  expect(api.reads()).toHaveLength(3)
  expect(board().getByRole('status')).toHaveTextContent('Not up to date, retrying')
  await act(async () => nextRefresh.release(Response.json([])))
  await waitFor(() => expect(board().queryByRole('status')).not.toBeInTheDocument())
  expect(board().getByText('No orders ready')).toBeInTheDocument()
})
