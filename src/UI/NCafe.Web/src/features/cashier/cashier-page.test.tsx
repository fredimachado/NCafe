import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { toast } from 'sonner'
import { afterEach, expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { formatCurrency } from '@/lib/format'
import { CashierPage } from './cashier-page'

const cashier = 'http://cashier'
const products = [
  { id: 'latte', name: 'Latte', description: 'Espresso and steamed milk', price: 4.9, isDeleted: false },
  { id: 'mocha', name: 'Mocha', description: '', price: 5.4, isDeleted: false },
]
const ana = {
  id: 'order-1',
  version: 3,
  customerName: 'Ana',
  items: [{ productId: 'latte', name: 'Latte', quantity: 2, unitPrice: 4.9 }],
  total: 9.8,
  status: 'Placed',
  payment: 'Unpaid',
  paymentDeclineReason: null,
  refundFailureReason: null,
  remake: 0,
  placedAt: '2026-12-03T10:00:00+10:00',
}

// Testing Library collapses whitespace in the DOM, including the non-breaking space some locales put after "USD".
const money = (amount: number) => formatCurrency(amount).replace(/\s+/g, ' ')

type Call = { method: string; path: string; body: unknown }
type Override = (call: Call) => Response | Promise<Response> | undefined

afterEach(() => {
  vi.unstubAllGlobals()
  // Sonner replays toasts that are still active to the next test's Toaster, and several tests show the same text.
  toast.dismiss()
})

/**
 * A Cashier API: POST /orders creates order-1, order-2, … at version 0. Writes answer the next version. Adds
 * use menu prices, place totals the item calls, and pay approves. An override answers a request if it returns a response.
 */
function stubApi(overrides: Record<string, Override> = {}) {
  const calls: Call[] = []
  const versions = new Map<string, number>()
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    const path = url.slice(cashier.length)
    const call = { method, path, body: init?.body ? JSON.parse(String(init.body)) : undefined }
    calls.push(call)

    const override = overrides[`${method} ${path}`]?.(call)
    if (override) return override
    if (method === 'GET' && path === '/products') return new Response(JSON.stringify(products))
    if (method === 'GET' && path === '/orders') return Response.json([])
    if (method === 'POST' && path === '/orders') {
      const id = `order-${versions.size + 1}`
      versions.set(id, 0)
      return Response.json({ id, version: 0 }, { status: 201 })
    }
    if (method === 'POST' && path === '/orders/place') {
      const { orderId, version } = call.body as { orderId: string; version: number }
      const total = calls.reduce((sum, item) => {
        if (item.method !== 'POST' || (item.path !== '/orders/add-item' && item.path !== '/orders/remove-item')) return sum
        const body = item.body as { orderId: string; productId: string; quantity: number }
        if (body.orderId !== orderId) return sum
        const price = products.find(({ id }) => id === body.productId)?.price ?? 0
        const amount = body.quantity * price
        return sum + (item.path === '/orders/add-item' ? amount : -amount)
      }, 0)
      return Response.json({ version: version + 1, total }, { status: 202 })
    }
    if (method === 'POST' && path === '/orders/pay') {
      const { version } = call.body as { version: number }
      return paid(version + 1)
    }
    if (method === 'POST' && (path === '/orders/add-item' || path === '/orders/remove-item')) {
      const { orderId, productId } = call.body as { orderId: string; productId: string }
      const version = (versions.get(orderId) ?? 0) + 1
      versions.set(orderId, version)
      const product = products.find(({ id }) => id === productId)
      return path === '/orders/add-item' && product
        ? addedLine(version, product.name, product.price)
        : Response.json({ version }, { status: 202 })
    }
    return new Response(null, { status: 202 })
  }))
  return {
    writes: () => calls.filter((call) => call.method !== 'GET'),
    ofPath: (path: string) => calls.filter((call) => call.path === path),
  }
}

/** An add-item answer: the order's new version and the line as the order stores it. */
const addedLine = (version: number, name: string, unitPrice: number) =>
  Response.json({ version, name, unitPrice }, { status: 202 })

/** Holds one response until the test releases it with the response it chooses. */
function deferWrite() {
  let release: (response: Response) => void = () => { throw new Error('The write has not been sent') }
  const response = new Promise<Response>((resolve) => { release = resolve })
  return { respond: () => response, release: (answer: Response) => release(answer) }
}

const versionConflict = () => Response.json(
  { type: '/problems/version-conflict', title: 'Conflict', status: 409, detail: "Order 'order-1' was changed by someone else." },
  { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
)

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
const orders = () => within(screen.getByRole('region', { name: 'Orders' }))
const latteLine = () => within(order()).getByRole('listitem')
const menuButton = async (name: RegExp) =>
  within(await screen.findByRole('region', { name: 'Menu' })).findByRole('button', { name })
const addItem = (productId: string, version: number, orderId = 'order-1') =>
  ({ method: 'POST', path: '/orders/add-item', body: { orderId, productId, quantity: 1, version } })
const createOrder = { method: 'POST', path: '/orders', body: { createdBy: 'cashier-1' } }
const lineOf = (name: string) =>
  within(order()).queryAllByRole('listitem').find((item) => within(item).queryByText(name)) ?? null
const productNotFound = (productId: string) => Response.json(
  { title: 'Not Found', status: 404, detail: `Product '${productId}' was not found.` },
  { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
)

async function addLattes(count: number, api: ReturnType<typeof stubApi>) {
  const user = userEvent.setup()
  const latte = await menuButton(/Latte/)
  for (let i = 0; i < count; i++) await user.click(latte)
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(count))
  return user
}

async function expectConflictEmptiedTheCart() {
  expect(await screen.findByText('This order was changed elsewhere')).toBeInTheDocument()
  expect(within(order()).getByText('Tap a product to start an order')).toBeInTheDocument()
}

async function placeForAna(user: ReturnType<typeof userEvent.setup>) {
  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  await screen.findByRole('dialog', { name: 'Place order' })
  await user.keyboard('Ana{Enter}')
}

const takePayment = () => screen.findByRole('dialog', { name: 'Take payment' })
const charge = (dialog: HTMLElement, total = ana.total) =>
  within(dialog).getByRole('button', { name: `Charge ${formatCurrency(total)}` })
const paid = (version: number) => Response.json({ version, payment: 'Paid', declineReason: null }, { status: 202 })
const declineReason = 'Card declined (test card).'

async function openPaymentFromList(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Take payment from Ana' }))
  return takePayment()
}

test('placing an order opens Take payment for the total the order stored, and Charge closes it with a paid toast', async () => {
  const total = 5.2
  const api = stubApi({ 'POST /orders/place': () => Response.json({ version: 4, total }, { status: 202 }) })
  renderPage()
  const user = await addLattes(1, api)
  await placeForAna(user)

  expect(await screen.findByText('Order placed for Ana')).toBeInTheDocument()
  const dialog = await takePayment()
  expect(dialog).toHaveAccessibleDescription('Ana · Demo payments use a test card; no money moves.')
  expect(screen.queryByRole('region', { name: 'Current order' })).not.toBeInTheDocument()
  expect(within(dialog).getByText(money(total))).toBeInTheDocument()
  expect(charge(dialog, total)).toHaveFocus()
  await user.click(charge(dialog, total))

  expect(await screen.findByText(`Ana paid ${money(total)}`)).toBeInTheDocument()
  expect(api.ofPath('/orders/pay')).toEqual([
    { method: 'POST', path: '/orders/pay', body: { orderId: 'order-1', version: 4, paymentToken: 'tok_approve' } },
  ])
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
})

test('the declining test card keeps the dialog with the reason, and Charge then sends the version the decline returned', async () => {
  let attempts = 0
  const api = stubApi({
    'GET /orders': () => Response.json([ana]),
    'POST /orders/pay': () => ++attempts === 1
      ? Response.json({ version: 4, payment: 'Declined', declineReason }, { status: 202 })
      : paid(5),
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  await user.click(within(dialog).getByRole('button', { name: 'Use declining test card' }))
  expect(await within(dialog).findByRole('alert')).toHaveTextContent(`Declined: ${declineReason}`)
  await user.click(charge(dialog))

  expect(await screen.findByText(`Ana paid ${money(ana.total)}`)).toBeInTheDocument()
  expect(api.ofPath('/orders/pay').map(({ body }) => body)).toEqual([
    { orderId: ana.id, version: 3, paymentToken: 'tok_decline' },
    { orderId: ana.id, version: 4, paymentToken: 'tok_approve' },
  ])
})

test("the Orders list shows each order's payment beside its progress, with the reason and Take payment only for unpaid orders", async () => {
  stubApi({
    'GET /orders': () => Response.json([
      ana,
      { ...ana, id: 'order-2', customerName: 'Ben', status: 'Preparing', payment: 'Declined', paymentDeclineReason: declineReason },
      { ...ana, id: 'order-3', customerName: 'Cy', status: 'Completed', payment: 'Paid' },
    ]),
  })
  renderPage()

  const rows = await orders().findAllByRole('listitem')
  expect(rows).toHaveLength(3)
  const [unpaid, declined, settled] = rows.map((row) => within(row))
  expect(unpaid.getByText('Unpaid')).toBeInTheDocument()
  expect(unpaid.getByText('Placed')).toBeInTheDocument()
  expect(unpaid.getByRole('button', { name: 'Take payment from Ana' })).toBeInTheDocument()
  expect(declined.getByText('Payment declined')).toBeInTheDocument()
  expect(declined.getByText('Preparing')).toBeInTheDocument()
  expect(declined.getByText(declineReason)).toBeInTheDocument()
  expect(declined.getByRole('button', { name: 'Take payment from Ben' })).toBeInTheDocument()
  expect(settled.getByText('Paid')).toBeInTheDocument()
  expect(settled.getByText('Completed')).toBeInTheDocument()
  expect(settled.queryByRole('button', { name: 'Take payment from Cy' })).not.toBeInTheDocument()
})

test('Take payment from the Orders list sends the version the list shows', async () => {
  const api = stubApi({ 'GET /orders': () => Response.json([{ ...ana, version: 8 }]) })
  const user = userEvent.setup()
  renderPage()
  await user.click(charge(await openPaymentFromList(user)))

  await waitFor(() => expect(api.ofPath('/orders/pay').map(({ body }) => body)).toEqual([
    { orderId: ana.id, version: 8, paymentToken: 'tok_approve' },
  ]))
})

test('a version conflict on pay closes the dialog, says so and reloads the orders', async () => {
  const api = stubApi({ 'GET /orders': () => Response.json([ana]), 'POST /orders/pay': versionConflict })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  expect(api.ofPath('/orders')).toHaveLength(1)
  await user.click(charge(dialog))

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(screen.getByText('Reloading the orders.')).toBeInTheDocument()
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
  expect(api.ofPath('/orders')).toHaveLength(2)
})

test('a double click on Charge sends one payment', async () => {
  const payment = deferWrite()
  const api = stubApi({ 'GET /orders': () => Response.json([ana]), 'POST /orders/pay': payment.respond })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  await user.dblClick(charge(dialog))

  expect(api.ofPath('/orders/pay')).toHaveLength(1)
  for (const button of within(dialog).getAllByRole('button')) expect(button).toBeDisabled()
  await user.keyboard('{Escape}')
  expect(dialog).toBeInTheDocument()
  payment.release(paid(4))
  expect(await screen.findByText(`Ana paid ${money(ana.total)}`)).toBeInTheDocument()
})

test("a refused payment keeps the dialog and gives the server's reason", async () => {
  const detail = "Cannot take payment for order 'order-1' when it is not placed."
  stubApi({
    'GET /orders': () => Response.json([ana]),
    'POST /orders/pay': () => Response.json(
      { type: 'https://tools.ietf.org/html/rfc9110#section-15.5.10', title: 'Conflict', status: 409, detail },
      { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
    ),
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  await user.click(charge(dialog))

  expect(await screen.findByText('Couldn’t take payment from Ana')).toBeInTheDocument()
  expect(screen.getByText(detail)).toBeInTheDocument()
  expect(dialog).toBeInTheDocument()
})

test('a server error closes the payment dialog and reloads the orders, so the next payment sends the current version', async () => {
  let failed = false
  const api = stubApi({
    'GET /orders': () => Response.json([failed ? { ...ana, version: 4 } : ana]),
    'POST /orders/pay': () => {
      failed = true
      return Response.json(
        { title: 'Internal Server Error', status: 500 },
        { status: 500, headers: { 'Content-Type': 'application/problem+json' } },
      )
    },
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  await user.click(within(dialog).getByRole('button', { name: 'Use unreachable test card' }))

  expect(await screen.findByText('Couldn’t take payment from Ana')).toBeInTheDocument()
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
  await waitFor(() => expect(api.ofPath('/orders')).toHaveLength(2))
})

test('an order paid before the list showed it shows Paid when the list first shows it at an older version', async () => {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
  try {
    let paymentSent = false
    const api = stubApi({
      'GET /orders': () => Response.json(paymentSent ? [{ ...ana, version: 4 }] : []),
      'POST /orders/place': () => Response.json({ version: 4, total: ana.total }, { status: 202 }),
      'POST /orders/pay': () => {
        paymentSent = true
        return paid(5)
      },
    })
    renderPage()
    expect(await orders().findByText('No orders yet')).toBeInTheDocument()
    const user = await addLattes(1, api)
    await placeForAna(user)
    await user.click(charge(await takePayment()))
    expect(await screen.findByText(`Ana paid ${money(ana.total)}`)).toBeInTheDocument()

    await act(() => vi.advanceTimersByTimeAsync(3_000))
    expect(api.ofPath('/orders').filter(({ method }) => method === 'GET')).toHaveLength(2)
    const row = within(await orders().findByRole('listitem'))
    expect(row.getByText('Paid')).toBeInTheDocument()
    expect(row.queryByRole('button', { name: 'Take payment from Ana' })).not.toBeInTheDocument()
  } finally {
    vi.useRealTimers()
  }
})

test('a paid order stays Paid while a listed row has not caught up', async () => {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
  try {
    let row = { ...ana, version: 4 }
    const api = stubApi({ 'GET /orders': () => Response.json([row]), 'POST /orders/pay': () => paid(5) })
    const user = userEvent.setup()
    renderPage()
    await user.click(charge(await openPaymentFromList(user)))
    expect(await orders().findByText('Paid')).toBeInTheDocument()

    row = { ...row, status: 'Preparing' }
    await act(() => vi.advanceTimersByTimeAsync(3_000))
    expect(api.ofPath('/orders')).toHaveLength(2)
    expect(await orders().findByText('Preparing')).toBeInTheDocument()
    expect(orders().getByText('Paid')).toBeInTheDocument()

    row = { ...row, version: 5, status: 'Completed', payment: 'Paid' }
    await act(() => vi.advanceTimersByTimeAsync(3_000))
    expect(api.ofPath('/orders')).toHaveLength(3)
    expect(await orders().findByText('Completed')).toBeInTheDocument()
    expect(orders().getByText('Paid')).toBeInTheDocument()
  } finally {
    vi.useRealTimers()
  }
})

test('a place answer that fails the schema still ends the order and opens no payment dialog', async () => {
  const api = stubApi({ 'POST /orders/place': () => Response.json({ version: 4 }, { status: 202 }) })
  renderPage()
  const user = await addLattes(1, api)
  await placeForAna(user)

  expect(await screen.findByText('Order placed for Ana')).toBeInTheDocument()
  expect(screen.queryByRole('dialog', { name: 'Take payment' })).not.toBeInTheDocument()
  expect(within(order()).getByText('Tap a product to start an order')).toBeInTheDocument()
})

test('an order moves to Preparing and then Completed without a reload', async () => {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
  try {
    let status = 'Placed'
    const api = stubApi({ 'GET /orders': () => Response.json([{ ...ana, status }]) })
    renderPage()

    expect(await orders().findByText('Placed')).toBeInTheDocument()
    expect(document.visibilityState).toBe('visible')
    expect(api.ofPath('/orders')).toHaveLength(1)

    status = 'Preparing'
    await act(() => vi.advanceTimersByTimeAsync(3_000))
    expect(api.ofPath('/orders')).toHaveLength(2)
    expect(await orders().findByText('Preparing')).toBeInTheDocument()
    expect(orders().queryByText('Placed')).not.toBeInTheDocument()

    status = 'Completed'
    await act(() => vi.advanceTimersByTimeAsync(3_000))
    expect(api.ofPath('/orders')).toHaveLength(3)
    expect(await orders().findByText('Completed')).toBeInTheDocument()
    expect(orders().queryByText('Preparing')).not.toBeInTheDocument()
  } finally {
    vi.useRealTimers()
  }
})

test('lists placed orders as the view returns them, with items, total and status', async () => {
  const ben = {
    id: 'order-2',
    version: 3,
    customerName: 'Ben',
    items: [{ productId: 'mocha', name: 'Mocha', quantity: 1, unitPrice: 5.4 }],
    total: 5.4,
    status: 'Preparing',
    payment: 'Unpaid',
    paymentDeclineReason: null,
    refundFailureReason: null,
    remake: 0,
    placedAt: '2026-12-03T10:01:00+10:00',
  }
  stubApi({ 'GET /orders': () => Response.json([ben, ana]) })
  renderPage()

  const rows = await orders().findAllByRole('listitem')
  expect(rows).toHaveLength(2)
  expect(within(rows[0]).getByText('Ben')).toBeInTheDocument()
  expect(within(rows[0]).getByText('1 × Mocha')).toBeInTheDocument()
  expect(within(rows[0]).getByText(money(5.4))).toBeInTheDocument()
  expect(within(rows[0]).getByText('Preparing')).toBeInTheDocument()
  expect(within(rows[1]).getByText('Ana')).toBeInTheDocument()
  expect(within(rows[1]).getByText('2 × Latte')).toBeInTheDocument()
  expect(within(rows[1]).getByText(money(9.8))).toBeInTheDocument()
  expect(within(rows[1]).getByText('Placed')).toBeInTheDocument()
})

test('shows a handed-over order as Handed over', async () => {
  stubApi({ 'GET /orders': () => Response.json([{ ...ana, status: 'HandedOver' }]) })
  renderPage()

  expect(await orders().findByText('Handed over')).toBeInTheDocument()
  expect(orders().getByText('Ana')).toBeInTheDocument()
})

test('says so when no order has been placed', async () => {
  stubApi()
  renderPage()

  expect(await orders().findByText('No orders yet')).toBeInTheDocument()
  expect(orders().getByText('Placed orders and their progress appear here.')).toBeInTheDocument()
})

test('keeps the list when a refresh fails and says it is not up to date', async () => {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
  try {
    let reads = 0
    stubApi({
      'GET /orders': () => (++reads === 1 ? Response.json([ana]) : new Response(null, { status: 500 })),
    })
    renderPage()
    expect(await orders().findByText('Ana')).toBeInTheDocument()

    await act(() => vi.advanceTimersByTimeAsync(3_000))
    await waitFor(() => {
      expect(orders().getByText('Ana')).toBeInTheDocument()
      expect(orders().getByRole('status')).toHaveTextContent('Not up to date, retrying')
    })
  } finally {
    vi.useRealTimers()
  }
})

test('shows why orders could not load, and Retry loads them', async () => {
  let reads = 0
  const api = stubApi({
    'GET /orders': () => (++reads === 1 ? Response.json(
      { title: 'Internal Server Error', status: 500, detail: 'Redis is down' },
      { status: 500, headers: { 'Content-Type': 'application/problem+json' } },
    ) : undefined),
  })
  const user = userEvent.setup()
  renderPage()

  const alert = await orders().findByRole('alert')
  expect(alert).toHaveTextContent('Couldn’t load orders')
  expect(alert).toHaveTextContent('Redis is down')
  await user.click(orders().getByRole('button', { name: 'Retry' }))

  expect(await orders().findByText('No orders yet')).toBeInTheDocument()
  expect(api.ofPath('/orders')).toHaveLength(2)
})

test('a fast double click creates one order and then adds the item twice', async () => {
  const api = stubApi()
  renderPage()
  const latte = await menuButton(/Latte/)

  fireEvent.click(latte)
  fireEvent.click(latte)

  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))
  expect(api.writes()).toEqual([createOrder, addItem('latte', 0), addItem('latte', 1)])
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
  await user.click(within(await takePayment()).getByRole('button', { name: 'Pay later' }))
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Take payment' })).not.toBeInTheDocument())
  expect(api.writes().slice(3)).toEqual([
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 1, version: 2 } },
    { method: 'POST', path: '/orders/place', body: { orderId: 'order-1', customer: { name: 'Ana' }, version: 3 } },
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
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 3, version: 3 } },
  ])
  expect(within(latteLine()).getByText('3')).toBeInTheDocument()
})

test('two refused adds on an existing line undo only their own increments', async () => {
  let adds = 0
  const api = stubApi({ 'POST /orders/add-item': () => (++adds === 1 ? undefined : productNotFound('latte')) })
  renderPage()
  await addLattes(1, api)
  const latte = within(menu()).getByRole('button', { name: /Latte/ })

  fireEvent.click(latte)
  fireEvent.click(latte)

  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(3))
  await waitFor(() => expect(screen.getAllByText('Couldn’t add Latte')).toHaveLength(2))
  await waitFor(() => expect(within(latteLine()).getByText('1')).toBeInTheDocument())
  expect(screen.getByRole('button', { name: /^View order/ })).toHaveTextContent(`View order · 1 item · ${money(4.9)}`)
})

test('a line cannot be decremented or removed while an add on it is pending, and removal then sends the settled quantity', async () => {
  const held = deferWrite()
  let adds = 0
  const api = stubApi({ 'POST /orders/add-item': () => (++adds === 3 ? held.respond() : undefined) })
  renderPage()
  const user = userEvent.setup()
  await user.click(await menuButton(/Mocha/))
  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))

  await user.click(await menuButton(/Latte/))

  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(3))
  expect(within(lineOf('Latte')!).getByText('2')).toBeInTheDocument()
  expect(within(order()).getByRole('button', { name: 'Remove one Latte' })).toBeDisabled()
  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  const confirm = await screen.findByRole('alertdialog', { name: 'Remove Latte?' })
  expect(within(confirm).getByRole('button', { name: 'Remove' })).toBeDisabled()

  held.release(productNotFound('latte'))

  expect(await screen.findByText('Couldn’t add Latte')).toBeInTheDocument()
  await waitFor(() => expect(within(confirm).getByRole('button', { name: 'Remove' })).toBeEnabled())
  expect(within(confirm).getByText('1 × Latte will be taken off this order.')).toBeInTheDocument()
  await user.click(within(confirm).getByRole('button', { name: 'Remove' }))

  await waitFor(() => expect(api.ofPath('/orders/remove-item')).toHaveLength(1))
  expect(lineOf('Latte')).toBeNull()
  expect(api.ofPath('/orders/remove-item')).toEqual([
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 1, version: 2 } },
  ])
  expect(screen.getByRole('button', { name: /^View order/ })).toHaveTextContent(`View order · 1 item · ${money(5.4)}`)
})

test('an add dropped with its ended order does not hold back the same line in the next order', async () => {
  const mochaAdd = deferWrite()
  const nextLatteAdd = deferWrite()
  let latteAdds = 0
  const api = stubApi({
    'POST /orders/add-item': ({ body }) => (body as { productId: string }).productId === 'mocha'
      ? mochaAdd.respond()
      : ++latteAdds === 2 ? nextLatteAdd.respond() : undefined,
  })
  renderPage()
  const user = await addLattes(1, api)
  // Back to back, so Latte's add is queued behind Mocha's and is dropped when Mocha's conflict ends the order.
  fireEvent.click(await menuButton(/Mocha/))
  fireEvent.click(await menuButton(/Latte/))
  expect(within(order()).getByRole('button', { name: 'Remove one Latte' })).toBeDisabled()

  mochaAdd.release(versionConflict())
  await expectConflictEmptiedTheCart()

  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(3))
  expect(within(order()).getByRole('button', { name: 'Remove one Latte' })).toBeDisabled()
  nextLatteAdd.release(addedLine(1, 'Latte', 4.9))

  await waitFor(() => expect(within(order()).getByRole('button', { name: 'Remove one Latte' })).toBeEnabled())
  expect(api.writes().slice(3)).toEqual([createOrder, addItem('latte', 0, 'order-2')])
})

test('a refused decrement puts back only its own unit, after an add that settled behind it', async () => {
  const decrement = deferWrite()
  let removes = 0
  const api = stubApi({ 'POST /orders/remove-item': () => (++removes === 1 ? decrement.respond() : undefined) })
  renderPage()
  const user = await addLattes(3, api)

  await user.click(within(order()).getByRole('button', { name: 'Remove one Latte' }))
  await waitFor(() => expect(api.ofPath('/orders/remove-item')).toHaveLength(1))
  await user.click(await menuButton(/Latte/))
  expect(within(latteLine()).getByText('3')).toBeInTheDocument()
  decrement.release(new Response(null, { status: 500 }))

  expect(await screen.findByText('Couldn’t update Latte')).toBeInTheDocument()
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(4))
  await waitFor(() => expect(within(order()).getByRole('button', { name: 'Remove one Latte' })).toBeEnabled())
  expect(within(latteLine()).getByText('4')).toBeInTheDocument()

  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove' }))

  await waitFor(() => expect(api.ofPath('/orders/remove-item')).toHaveLength(2))
  expect(api.ofPath('/orders/remove-item')[1]).toEqual(
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 4, version: 4 } },
  )
})

test('a removal confirmed behind a decrement that is refused sends the shown units and leaves what the server has', async () => {
  const decrement = deferWrite()
  let removes = 0
  const api = stubApi({ 'POST /orders/remove-item': () => (++removes === 1 ? decrement.respond() : undefined) })
  renderPage()
  const user = await addLattes(3, api)

  await user.click(within(order()).getByRole('button', { name: 'Remove one Latte' }))
  await waitFor(() => expect(api.ofPath('/orders/remove-item')).toHaveLength(1))
  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  const confirm = await screen.findByRole('alertdialog', { name: 'Remove Latte?' })
  expect(within(confirm).getByText('2 × Latte will be taken off this order.')).toBeInTheDocument()
  await user.click(within(confirm).getByRole('button', { name: 'Remove' }))
  decrement.release(new Response(null, { status: 500 }))

  expect(await screen.findByText('Couldn’t update Latte')).toBeInTheDocument()
  await waitFor(() => expect(api.ofPath('/orders/remove-item')).toHaveLength(2))
  // The server had 3 after the refused decrement and the removal took 2.
  expect(api.ofPath('/orders/remove-item')[1]).toEqual(
    { method: 'POST', path: '/orders/remove-item', body: { orderId: 'order-1', productId: 'latte', quantity: 2, version: 3 } },
  )
  await waitFor(() => expect(within(latteLine()).getByText('1')).toBeInTheDocument())
  expect(screen.queryByText('Couldn’t remove Latte')).not.toBeInTheDocument()
})

test('a Remove dialog closes when a refused first add takes its line away, and nothing is removed', async () => {
  const add = deferWrite()
  let adds = 0
  const api = stubApi({ 'POST /orders/add-item': () => (++adds === 1 ? add.respond() : undefined) })
  renderPage()
  const user = userEvent.setup()
  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(1))
  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  await screen.findByRole('alertdialog', { name: 'Remove Latte?' })

  add.release(productNotFound('latte'))

  expect(await screen.findByText('Couldn’t add Latte')).toBeInTheDocument()
  await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument())
  expect(lineOf('Latte')).toBeNull()

  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))
  expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  expect(api.ofPath('/orders/remove-item')).toEqual([])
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

test('a version conflict empties the cart, says so, and drops the writes queued behind it', async () => {
  const api = stubApi({
    'POST /orders/add-item': ({ body }) => (body as { productId: string }).productId === 'mocha' ? versionConflict() : undefined,
  })
  renderPage()
  await addLattes(1, api)
  const [mocha, latte] = [await menuButton(/Mocha/), await menuButton(/Latte/)]

  // Back to back, so Latte is queued behind Mocha's add before it fails.
  fireEvent.click(mocha)
  fireEvent.click(latte)

  await expectConflictEmptiedTheCart()
  expect(api.writes()).toEqual([createOrder, addItem('latte', 0), addItem('mocha', 1)])
})

test('after a version conflict the next product starts a new order', async () => {
  const api = stubApi({
    'POST /orders/add-item': ({ body }) => (body as { productId: string }).productId === 'mocha' ? versionConflict() : undefined,
  })
  renderPage()
  const user = await addLattes(1, api)
  await user.click(await menuButton(/Mocha/))
  await expectConflictEmptiedTheCart()

  await user.click(await menuButton(/Latte/))

  await waitFor(() => expect(api.writes()).toHaveLength(5))
  expect(api.writes().slice(3)).toEqual([createOrder, addItem('latte', 0, 'order-2')])
})

test('a version conflict closes an open Place dialog and nothing is sent for it', async () => {
  const add = deferWrite()
  const api = stubApi({ 'POST /orders/add-item': () => add.respond() })
  renderPage()
  const user = userEvent.setup()
  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(1))

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  await screen.findByRole('dialog', { name: 'Place order' })
  await user.keyboard('Ana')
  const sent = api.writes().length
  add.release(versionConflict())

  await expectConflictEmptiedTheCart()
  expect(screen.queryByRole('dialog', { name: 'Place order' })).not.toBeInTheDocument()
  await user.keyboard('{Enter}')
  expect(api.writes().slice(sent)).toEqual([])
})

test('a version conflict closes an open Remove dialog and nothing is sent for it', async () => {
  const add = deferWrite()
  let adds = 0
  const api = stubApi({ 'POST /orders/add-item': () => (++adds === 2 ? add.respond() : undefined) })
  renderPage()
  const user = await addLattes(1, api)
  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))

  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  await screen.findByRole('alertdialog', { name: 'Remove Latte?' })
  const sent = api.writes().length
  add.release(versionConflict())

  await expectConflictEmptiedTheCart()
  expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  expect(api.writes().slice(sent)).toEqual([])
})

test('a domain conflict on place keeps the dialog, the lines and the order', async () => {
  const detail = "Cannot place order 'order-1' when item list is empty."
  const api = stubApi({
    'POST /orders/place': () => Response.json(
      { type: 'https://tools.ietf.org/html/rfc9110#section-15.5.10', title: 'Conflict', status: 409, detail },
      { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
    ),
  })
  renderPage()
  const user = await addLattes(1, api)

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  const dialog = await screen.findByRole('dialog', { name: 'Place order' })
  await user.keyboard('Ana{Enter}')

  expect(await screen.findByText('Couldn’t place the order')).toBeInTheDocument()
  expect(await screen.findByText(detail)).toBeInTheDocument()
  expect(screen.queryByText('Order placed for Ana')).not.toBeInTheDocument()
  expect(dialog).toBeInTheDocument()

  await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Place order' })).not.toBeInTheDocument())
  expect(within(latteLine()).getByText('1')).toBeInTheDocument()
  await user.click(await menuButton(/Latte/))

  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))
  expect(api.ofPath('/orders/add-item')[1]).toEqual(addItem('latte', 1))
  expect(api.writes().filter(({ path }) => path === '/orders')).toHaveLength(1)
})

test('a failed create ends the order: the dialog closes and queued writes are dropped', async () => {
  const create = deferWrite()
  let creates = 0
  const api = stubApi({ 'POST /orders': () => (++creates === 1 ? create.respond() : undefined) })
  renderPage()
  const user = userEvent.setup()
  await user.click(await menuButton(/Latte/))
  await user.click(await menuButton(/Latte/))
  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  await screen.findByRole('dialog', { name: 'Place order' })

  create.release(new Response(null, { status: 500 }))

  expect(await screen.findByText('Couldn’t add Latte')).toBeInTheDocument()
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Place order' })).not.toBeInTheDocument())
  expect(within(order()).getByText('Tap a product to start an order')).toBeInTheDocument()
  expect(api.writes()).toEqual([createOrder])

  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.writes()).toHaveLength(3))
  expect(api.writes().slice(1)).toEqual([createOrder, addItem('latte', 0)])
})

test('a version conflict on place ends the order without a success toast', async () => {
  const api = stubApi({ 'POST /orders/place': () => versionConflict() })
  renderPage()
  const user = await addLattes(1, api)

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  await screen.findByRole('dialog', { name: 'Place order' })
  await user.keyboard('Ana{Enter}')

  await expectConflictEmptiedTheCart()
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Place order' })).not.toBeInTheDocument())
  expect(screen.queryByText('Order placed for Ana')).not.toBeInTheDocument()
  expect(api.writes()).toEqual([
    createOrder,
    addItem('latte', 0),
    { method: 'POST', path: '/orders/place', body: { orderId: 'order-1', customer: { name: 'Ana' }, version: 1 } },
  ])
})

test('shows an empty state linking to Admin when there are no products', async () => {
  stubApi({ 'GET /products': () => new Response('[]') })
  renderPage()

  expect(await screen.findByText('No products yet')).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'Go to Admin' })).toHaveAttribute('href', '/admin')
})

test('shows each product’s description', async () => {
  stubApi()
  renderPage()

  expect(await menuButton(/Latte/)).toHaveAccessibleDescription('Espresso and steamed milk')
  const mocha = await menuButton(/Mocha/)
  expect(mocha).toHaveAccessibleDescription('')
  expect(mocha).not.toHaveAttribute('aria-describedby')
})

test('an add from a stale menu shows the price the order stored, and a second add keeps it', async () => {
  // The menu says 4.90; the order stores the line at 5.20 (its price when the line was first added).
  const api = stubApi({
    'POST /orders/add-item': ({ body }) => addedLine((body as { version: number }).version + 1, 'Latte', 5.2),
  })
  renderPage()
  const user = await addLattes(1, api)

  await waitFor(() => expect(within(latteLine()).getByText(`${money(5.2)} each`)).toBeInTheDocument())
  expect(screen.getByRole('button', { name: /^View order/ })).toHaveTextContent(`View order · 1 item · ${money(5.2)}`)

  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))
  await waitFor(() => expect(within(latteLine()).getByText(money(10.4))).toBeInTheDocument())
  expect(within(latteLine()).getByText(`${money(5.2)} each`)).toBeInTheDocument()

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  const dialog = await screen.findByRole('dialog', { name: 'Place order' })
  expect(within(dialog).getByText(money(10.4))).toBeInTheDocument()
})

test('Place waits for a pending add, then the dialog shows the total the order stored', async () => {
  // The menu says 4.90; the order stores the line at 5.20.
  const pendingAdd = deferWrite()
  const api = stubApi({ 'POST /orders/add-item': pendingAdd.respond })
  renderPage()
  const user = await addLattes(1, api)

  await user.click(within(order()).getByRole('button', { name: 'Place order' }))
  const dialog = await screen.findByRole('dialog', { name: 'Place order' })
  await user.type(within(dialog).getByLabelText('Customer name'), 'Ana')
  const place = within(dialog).getByRole('button', { name: 'Place order' })
  expect(place).toBeDisabled()
  expect(within(dialog).getByRole('status')).toHaveTextContent('Confirming prices with the order…')
  await user.keyboard('{Enter}')
  expect(api.ofPath('/orders/place')).toHaveLength(0)

  pendingAdd.release(addedLine(1, 'Latte', 5.2))

  await waitFor(() => expect(place).toBeEnabled())
  expect(within(dialog).getByText(money(5.2))).toBeInTheDocument()
  expect(within(dialog).getByRole('status')).toBeEmptyDOMElement()
  await user.click(place)
  expect(await screen.findByText('Order placed for Ana')).toBeInTheDocument()
  expect(api.ofPath('/orders/place')).toEqual([
    { method: 'POST', path: '/orders/place', body: { orderId: 'order-1', customer: { name: 'Ana' }, version: 1 } },
  ])
})

test('a refused removal and a refused re-add from a newer menu leave the line the order stores', async () => {
  // The order stores the Latte line at 4.60; the menu says 4.90.
  const pendingRemove = deferWrite()
  let adds = 0
  const api = stubApi({
    'POST /orders/add-item': () => (++adds === 1 ? addedLine(1, 'Latte', 4.6) : new Response(null, { status: 500 })),
    'POST /orders/remove-item': pendingRemove.respond,
  })
  renderPage()
  const user = await addLattes(1, api)
  await waitFor(() => expect(within(latteLine()).getByText(`${money(4.6)} each`)).toBeInTheDocument())

  await user.click(within(order()).getByRole('button', { name: 'Remove Latte' }))
  await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove' }))
  await waitFor(() => expect(api.ofPath('/orders/remove-item')).toHaveLength(1))
  await user.click(await menuButton(/Latte/))
  expect(within(latteLine()).getByText(`${money(4.9)} each`)).toBeInTheDocument()

  pendingRemove.release(new Response(null, { status: 500 }))

  await waitFor(() => expect(api.ofPath('/orders/add-item')).toHaveLength(2))
  expect(await screen.findByText('Couldn’t add Latte')).toBeInTheDocument()
  await waitFor(() => expect(within(latteLine()).getByText('1')).toBeInTheDocument())
  expect(within(latteLine()).getByText(`${money(4.6)} each`)).toBeInTheDocument()
  expect(screen.getByRole('button', { name: /^View order/ })).toHaveTextContent(`View order · 1 item · ${money(4.6)}`)
})

const cancellation = (version: number, payment = 'Unpaid', refundFailureReason: string | null = null) =>
  Response.json({ version, payment, refundFailureReason }, { status: 202 })

async function openCartCancel(user: ReturnType<typeof userEvent.setup>) {
  await user.click(within(order()).getByRole('button', { name: 'Cancel order' }))
  return screen.findByRole('alertdialog', { name: 'Cancel this order?' })
}

async function openPlacedCancel(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await orders().findByRole('button', { name: "Cancel Ana's order" }))
  return screen.findByRole('alertdialog', { name: "Cancel Ana's order?" })
}

const confirmCancel = (dialog: HTMLElement) => within(dialog).getByRole('button', { name: 'Cancel order' })

test('canceling the cart asks first, sends the order’s version to /orders/cancel and empties the cart', async () => {
  const api = stubApi({ 'POST /orders/cancel': () => cancellation(2) })
  renderPage()
  expect(within(order()).getByRole('button', { name: 'Cancel order' })).toBeDisabled()
  const user = await addLattes(1, api)
  const dialog = await openCartCancel(user)
  expect(dialog).toHaveAccessibleDescription('1 item will be discarded.')
  expect(api.ofPath('/orders/cancel')).toEqual([])
  await user.click(within(dialog).getByRole('button', { name: 'Keep order' }))
  expect(api.ofPath('/orders/cancel')).toEqual([])
  await user.click(confirmCancel(await openCartCancel(user)))

  expect(await screen.findByText('Order canceled')).toBeInTheDocument()
  expect(within(order()).getByText('Tap a product to start an order')).toBeInTheDocument()
  expect(api.ofPath('/orders/cancel')).toEqual([
    { method: 'POST', path: '/orders/cancel', body: { orderId: 'order-1', version: 1 } },
  ])
})

test("a refused cart cancel keeps the lines and gives the server's reason", async () => {
  const detail = "Order 'order-1' cannot be canceled."
  const api = stubApi({ 'POST /orders/cancel': () => Response.json({ status: 409, detail }, {
    status: 409,
    headers: { 'Content-Type': 'application/problem+json' },
  }) })
  renderPage()
  const user = await addLattes(1, api)
  await user.click(confirmCancel(await openCartCancel(user)))

  expect(await screen.findByText('Couldn’t cancel the order')).toBeInTheDocument()
  expect(screen.getByText(detail)).toBeInTheDocument()
  expect(within(latteLine()).getByText('1')).toBeInTheDocument()
})

test('a write queued behind a cart cancel is never sent', async () => {
  const pending = deferWrite()
  const api = stubApi({
    'POST /orders/cancel': pending.respond,
    'POST /orders/add-item': ({ body }) => (body as { productId: string }).productId === 'mocha'
      ? new Response(null, { status: 500 })
      : undefined,
  })
  renderPage()
  const user = await addLattes(1, api)
  const mocha = await menuButton(/Mocha/)
  fireEvent.click(confirmCancel(await openCartCancel(user)))
  fireEvent.click(mocha)
  expect(lineOf('Mocha')).toBeInTheDocument()

  pending.release(cancellation(2))
  expect(await screen.findByText('Order canceled')).toBeInTheDocument()
  await user.click(await menuButton(/Latte/))
  await waitFor(() => expect(api.ofPath('/orders/add-item').at(-1)).toEqual(addItem('latte', 0, 'order-2')))
  expect(api.ofPath('/orders/add-item')).toEqual([addItem('latte', 0), addItem('latte', 0, 'order-2')])
})

test('the Orders list offers Cancel only for placed, preparing and completed orders, and Take payment never for a canceled one', async () => {
  stubApi({ 'GET /orders': () => Response.json([
    ana,
    { ...ana, id: 'order-2', customerName: 'Ben', status: 'Preparing' },
    { ...ana, id: 'order-3', customerName: 'Cy', status: 'Completed' },
    { ...ana, id: 'order-4', customerName: 'Dee', status: 'HandedOver', payment: 'Paid' },
    { ...ana, id: 'order-5', customerName: 'Eli', status: 'Canceled' },
    { ...ana, id: 'order-6', customerName: 'Flo', status: 'Canceled', payment: 'Paid' },
  ]) })
  renderPage()

  const buttons = await orders().findAllByRole('button', { name: /^Cancel .*'s order$/ })
  expect(buttons.map((button) => button.getAttribute('aria-label'))).toEqual([
    "Cancel Ana's order", "Cancel Ben's order", "Cancel Cy's order",
  ])
  expect(orders().queryByRole('button', { name: 'Take payment from Eli' })).not.toBeInTheDocument()
  expect(orders().queryByRole('button', { name: 'Take payment from Flo' })).not.toBeInTheDocument()
  expect(orders().getByText('Refund due')).toBeInTheDocument()
  expect(orders().getByRole('button', { name: 'Retry refund' })).toBeEnabled()
})

test('canceling a paid order asks first, then shows Canceled and Refunded before the list catches up', async () => {
  const pending = deferWrite()
  const api = stubApi({
    'GET /orders': () => Response.json([{ ...ana, status: 'Completed', payment: 'Paid' }]),
    'POST /orders/cancel': pending.respond,
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPlacedCancel(user)
  expect(dialog).toHaveAccessibleDescription(`The drink is ready and will be discarded. ${formatCurrency(ana.total)} is refunded to the card.`)
  expect(api.ofPath('/orders/cancel')).toEqual([])
  await user.click(confirmCancel(dialog))
  expect(dialog).toBeInTheDocument()
  expect(confirmCancel(dialog)).toBeDisabled()
  expect(api.ofPath('/orders/cancel')).toEqual([
    { method: 'POST', path: '/orders/cancel', body: { orderId: ana.id, version: 3 } },
  ])

  pending.release(cancellation(4, 'Refunded'))
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
  expect(await orders().findByText('Canceled')).toBeInTheDocument()
  expect(orders().getByText('Refunded')).toBeInTheDocument()
  expect(await screen.findByText("Ana's order is canceled")).toBeInTheDocument()
  expect(screen.getByText(`Refunded ${money(ana.total)}.`)).toBeInTheDocument()
  expect(orders().queryByRole('button', { name: 'Retry refund' })).not.toBeInTheDocument()
})

test('a failed refund shows the reason, and Retry refund refunds with the version the answer returned', async () => {
  const reason = 'Refund failed (test card).'
  const pending = deferWrite()
  const api = stubApi({
    'GET /orders': () => Response.json([ana]),
    'POST /orders/cancel': () => cancellation(5, 'RefundFailed', reason),
    'POST /orders/refund': pending.respond,
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPlacedCancel(user)
  expect(dialog).toHaveAccessibleDescription('Barista will drop it.')
  await user.click(confirmCancel(dialog))
  await waitFor(() => expect(dialog).not.toBeInTheDocument())

  expect(await orders().findByText('Refund failed')).toBeInTheDocument()
  expect(orders().getByText('Canceled')).toBeInTheDocument()
  expect(orders().getByText(reason)).toBeInTheDocument()
  expect(await screen.findByText("Ana's order is canceled, but the refund failed")).toBeInTheDocument()
  expect(screen.getByText(`${reason} Retry the refund from the Orders list.`)).toBeInTheDocument()
  const retry = orders().getByRole('button', { name: 'Retry refund' })
  await user.click(retry)
  expect(retry).toBeDisabled()
  expect(api.ofPath('/orders/refund')).toEqual([
    { method: 'POST', path: '/orders/refund', body: { orderId: ana.id, version: 5 } },
  ])

  pending.release(cancellation(6, 'Refunded'))
  expect(await orders().findByText('Refunded')).toBeInTheDocument()
  expect(orders().queryByText(reason)).not.toBeInTheDocument()
  expect(await screen.findByText(`Refunded ${money(ana.total)} to Ana`)).toBeInTheDocument()
})

test('a version conflict on cancel closes the dialog, says so and reloads the orders', async () => {
  const api = stubApi({
    'GET /orders': () => Response.json([{ ...ana, status: 'Preparing' }]),
    'POST /orders/cancel': versionConflict,
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPlacedCancel(user)
  expect(dialog).toHaveAccessibleDescription('Barista will stop preparing it.')
  expect(api.ofPath('/orders')).toHaveLength(1)
  await user.click(confirmCancel(dialog))

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(screen.getByText('Reloading the orders.')).toBeInTheDocument()
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
  expect(api.ofPath('/orders')).toHaveLength(2)
})

test('the refund-failing test card pays the order', async () => {
  const api = stubApi({ 'GET /orders': () => Response.json([ana]) })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  await user.click(within(dialog).getByRole('button', { name: 'Use refund-failing test card' }))

  expect(await orders().findByText('Paid')).toBeInTheDocument()
  expect(await screen.findByText(`Ana paid ${money(ana.total)}`)).toBeInTheDocument()
  expect(api.ofPath('/orders/pay').map(({ body }) => body)).toEqual([
    { orderId: ana.id, version: 3, paymentToken: 'tok_refund_fail' },
  ])
})

test('the unreachable test card sends its token', async () => {
  const api = stubApi({ 'GET /orders': () => Response.json([ana]) })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openPaymentFromList(user)
  await user.click(within(dialog).getByRole('button', { name: 'Use unreachable test card' }))

  expect(await orders().findByText('Paid')).toBeInTheDocument()
  expect(api.ofPath('/orders/pay').map(({ body }) => body)).toEqual([
    { orderId: ana.id, version: 3, paymentToken: 'tok_unreachable' },
  ])
})

const remade = (version: number, remake = 1) => Response.json({ version, remake }, { status: 202 })

async function openRemake(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await orders().findByRole('button', { name: "Remake Ana's order" }))
  return screen.findByRole('alertdialog', { name: "Remake Ana's order?" })
}

const confirmRemake = (dialog: HTMLElement) => within(dialog).getByRole('button', { name: 'Remake order' })

test("the Orders list offers Remake only for completed and handed-over orders, and shows each order's remake", async () => {
  stubApi({ 'GET /orders': () => Response.json([
    { ...ana, remake: 1 },
    { ...ana, id: 'order-2', customerName: 'Ben', status: 'Preparing' },
    { ...ana, id: 'order-3', customerName: 'Cy', status: 'Completed', remake: 2 },
    { ...ana, id: 'order-4', customerName: 'Dee', status: 'HandedOver', payment: 'Paid' },
    { ...ana, id: 'order-5', customerName: 'Eli', status: 'Canceled' },
  ]) })
  renderPage()

  const buttons = await orders().findAllByRole('button', { name: /^Remake .*'s order$/ })
  expect(buttons.map((button) => button.getAttribute('aria-label'))).toEqual(["Remake Cy's order", "Remake Dee's order"])
  const rows = orders().getAllByRole('listitem')
  expect(within(rows[0]).getByText('Remake')).toBeInTheDocument()
  expect(within(rows[2]).getByText('Remake 2')).toBeInTheDocument()
  expect(within(rows[1]).queryByText(/^Remake/)).not.toBeInTheDocument()
  expect(within(rows[4]).queryByText(/^Remake/)).not.toBeInTheDocument()
})

test('remaking asks first, sends the version shown, then shows Placed with a Remake mark before the list catches up', async () => {
  const pending = deferWrite()
  const api = stubApi({
    'GET /orders': () => Response.json([{ ...ana, status: 'Completed', payment: 'Paid' }]),
    'POST /orders/remake': pending.respond,
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openRemake(user)
  expect(dialog).toHaveAccessibleDescription('Barista makes it again at no charge. It leaves the pickup board until it is ready again.')
  await user.click(within(dialog).getByRole('button', { name: 'Keep order' }))
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
  expect(api.ofPath('/orders/remake')).toEqual([])

  const confirming = await openRemake(user)
  await user.click(confirmRemake(confirming))
  expect(confirmRemake(confirming)).toBeDisabled()
  // The open dialog hides the rest of the page from the accessibility tree.
  const ordersBehindDialog = within(screen.getByRole('region', { name: 'Orders', hidden: true }))
  expect(ordersBehindDialog.queryByRole('button', { name: "Remake Ana's order", hidden: true })).not.toBeInTheDocument()
  expect(api.ofPath('/orders/remake')).toEqual([
    { method: 'POST', path: '/orders/remake', body: { orderId: ana.id, version: 3 } },
  ])

  pending.release(remade(4))
  await waitFor(() => expect(confirming).not.toBeInTheDocument())
  expect(await orders().findByText('Placed')).toBeInTheDocument()
  expect(orders().getByText('Remake')).toBeInTheDocument()
  expect(orders().getByText('Paid')).toBeInTheDocument()
  expect(orders().queryByText('Completed')).not.toBeInTheDocument()
  expect(await screen.findByText("Ana's order is being remade")).toBeInTheDocument()
})

test("a refused remake keeps the dialog and gives the server's reason", async () => {
  const detail = "Cannot remake order 'order-1' before it is prepared or after it is canceled."
  stubApi({
    'GET /orders': () => Response.json([{ ...ana, status: 'Completed' }]),
    'POST /orders/remake': () => Response.json({ status: 409, detail }, {
      status: 409,
      headers: { 'Content-Type': 'application/problem+json' },
    }),
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openRemake(user)
  await user.click(confirmRemake(dialog))

  expect(await screen.findByText("Couldn’t remake Ana's order")).toBeInTheDocument()
  expect(screen.getByText(detail)).toBeInTheDocument()
  expect(dialog).toBeInTheDocument()
  expect(confirmRemake(dialog)).toBeEnabled()
  expect(within(screen.getByRole('region', { name: 'Orders', hidden: true })).getByText('Completed')).toBeInTheDocument()
})

test('a version conflict on remake closes the dialog, says so and reloads the orders', async () => {
  const api = stubApi({
    'GET /orders': () => Response.json([{ ...ana, status: 'HandedOver', payment: 'Paid' }]),
    'POST /orders/remake': versionConflict,
  })
  const user = userEvent.setup()
  renderPage()
  const dialog = await openRemake(user)
  expect(api.ofPath('/orders')).toHaveLength(1)
  await user.click(confirmRemake(dialog))

  expect(await screen.findByText("Ana's order was changed elsewhere")).toBeInTheDocument()
  expect(screen.getByText('Reloading the orders.')).toBeInTheDocument()
  await waitFor(() => expect(dialog).not.toBeInTheDocument())
  expect(api.ofPath('/orders')).toHaveLength(2)
})
