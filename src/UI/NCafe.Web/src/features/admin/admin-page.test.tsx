import { StrictMode } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { toast } from 'sonner'
import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { ThemeProvider } from '@/components/theme-provider'
import { Toaster } from '@/components/ui/sonner'
import { ConfigProvider } from '@/lib/config-context'
import { routes } from '@/router'
import { productsKey } from './products'

const productsUrl = 'http://a/products'
const latte = { id: 'a', name: 'Latte', description: 'Espresso and steamed milk', price: 4.9, version: 3 }
const americano = { id: 'b', name: 'Americano', description: '', price: 3.5, version: 0 }
const mocha = { id: 'c', name: 'Mocha', description: 'Chocolate and espresso', price: 5.4, version: 1 }
const versionConflict = () => Response.json(
  { type: '/problems/version-conflict', title: 'Conflict', status: 409, detail: "Product 'a' was changed by someone else." },
  { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
)

function stubProducts(
  getProducts: () => (typeof latte)[],
  deleteLatte = () => Promise.resolve(new Response(null, { status: 204 })),
  changeLatte = () => Promise.resolve(Response.json({ version: latte.version + 1 })),
) {
  const fetch = vi.fn(async (url: string, { method }: RequestInit = {}) => {
    if (url === productsUrl && method === 'GET') return Response.json(getProducts())
    if (url === productsUrl && method === 'POST') return new Response(null, { status: 201 })
    if (url === `${productsUrl}/${latte.id}?version=${latte.version}` && method === 'DELETE') return deleteLatte()
    if (url === `${productsUrl}/${latte.id}` && method === 'PUT') return changeLatte()
    throw new Error(`Unexpected request ${method} ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  return fetch
}

function renderApp(path = '/admin', queryClient = new QueryClient()) {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  render(
    <StrictMode>
      <ConfigProvider value={{
        adminBaseAddress: 'http://a',
        cashierBaseAddress: 'http://b',
        baristaBaseAddress: 'http://c',
      }}>
        <QueryClientProvider client={queryClient}>
          <ThemeProvider>
            <RouterProvider router={router} />
            <Toaster richColors />
          </ThemeProvider>
        </QueryClientProvider>
      </ConfigProvider>
    </StrictMode>,
  )
  return router
}

beforeEach(() => {
  // Radix measures the tooltip in browsers. jsdom does not provide ResizeObserver.
  vi.stubGlobal('ResizeObserver', class {
    observe() {}
    unobserve() {}
    disconnect() {}
  })
})

afterEach(() => {
  vi.unstubAllGlobals()
  vi.useRealTimers()
  // Sonner replays active toasts to the next test's Toaster.
  toast.dismiss()
})

test('lists products sorted by name and toggles sort', async () => {
  stubProducts(() => [latte, americano, mocha])
  const user = userEvent.setup()
  renderApp()

  await screen.findByRole('cell', { name: 'Latte' })
  const rowNames = () => within(screen.getByRole('table')).getAllByRole('row').slice(1)
    .map((row) => within(row).getAllByRole('cell')[0].textContent)
  expect(rowNames()).toEqual(['Americano', 'Latte', 'Mocha'])
  const nameHeader = screen.getByRole('columnheader', { name: 'Name' })
  expect(nameHeader).toHaveAttribute('aria-sort', 'ascending')

  await user.click(within(nameHeader).getByRole('button', { name: 'Name' }))
  expect(rowNames()).toEqual(['Mocha', 'Latte', 'Americano'])
  expect(nameHeader).toHaveAttribute('aria-sort', 'descending')
})

test('deletes only after confirmation', async () => {
  const fetch = stubProducts(() => [latte, americano])
  const user = userEvent.setup()
  renderApp()

  await user.click(await screen.findByRole('button', { name: 'Delete Latte' }))
  const deleteCalls = () => fetch.mock.calls.filter(([, init]) => init?.method === 'DELETE')
  expect(deleteCalls()).toHaveLength(0)
  const confirmation = screen.getByRole('alertdialog', { name: 'Delete Latte?' })

  await user.click(within(confirmation).getByRole('button', { name: 'Delete' }))
  await waitFor(() => expect(deleteCalls()).toEqual([
    [`${productsUrl}/${latte.id}?version=3`, expect.objectContaining({ method: 'DELETE' })],
  ]))
  await waitFor(() => expect(screen.queryByRole('cell', { name: 'Latte' })).not.toBeInTheDocument())
  expect(screen.getByRole('cell', { name: 'Americano' })).toBeInTheDocument()
})

test('a version conflict reloads the menu, says so, and does not retry', async () => {
  // Mocha is only in the reads after the DELETE, so seeing it proves the menu was reloaded.
  const deleted = () => fetch.mock.calls.some(([, init]) => init?.method === 'DELETE')
  const fetch = stubProducts(() => (deleted() ? [americano, mocha] : [latte, americano]), async () => versionConflict())
  const user = userEvent.setup()
  renderApp()

  await user.click(await screen.findByRole('button', { name: 'Delete Latte' }))
  await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))

  expect(await screen.findByRole('cell', { name: 'Mocha' })).toBeInTheDocument()
  expect(screen.queryByRole('cell', { name: 'Latte' })).not.toBeInTheDocument()
  expect(await screen.findByText('Latte was changed elsewhere')).toBeInTheDocument()
  const methods = fetch.mock.calls.map(([, init]) => init?.method)
  expect(methods.filter((method) => method === 'DELETE')).toHaveLength(1)
  expect(methods.lastIndexOf('GET')).toBeGreaterThan(methods.indexOf('DELETE'))
})

test('a delete that cancels a conflict reload still leaves the menu reloaded', async () => {
  // The conflict reload is held and never answered: the Americano delete cancels it. Only a later read shows Mocha.
  let reloads = 0
  const deletedLatte = () => fetch.mock.calls.some(([url, init]) => init?.method === 'DELETE' && String(url).includes(`/${latte.id}?`))
  const fetch = vi.fn(async (url: string, { method }: RequestInit = {}) => {
    if (url === productsUrl && method === 'GET') {
      if (!deletedLatte()) return Response.json([latte, americano])
      reloads += 1
      return reloads === 1 ? new Promise<Response>(() => {}) : Response.json([mocha])
    }
    if (url === `${productsUrl}/${latte.id}?version=${latte.version}` && method === 'DELETE') return versionConflict()
    if (url === `${productsUrl}/${americano.id}?version=${americano.version}` && method === 'DELETE') {
      return new Response(null, { status: 204 })
    }
    throw new Error(`Unexpected request ${method} ${url}`)
  })
  vi.stubGlobal('fetch', fetch)
  const user = userEvent.setup()
  renderApp()

  await user.click(await screen.findByRole('button', { name: 'Delete Latte' }))
  await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
  expect(await screen.findByText('Latte was changed elsewhere')).toBeInTheDocument()
  await waitFor(() => expect(reloads).toBe(1))

  await user.click(screen.getByRole('button', { name: 'Delete Americano' }))
  await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))

  expect(await screen.findByRole('cell', { name: 'Mocha' })).toBeInTheDocument()
  expect(screen.queryByRole('cell', { name: 'Latte' })).not.toBeInTheDocument()
  expect(screen.queryByRole('cell', { name: 'Americano' })).not.toBeInTheDocument()
  const requests = fetch.mock.calls.map(([url, init]) => `${init?.method} ${url}`)
  expect(requests.lastIndexOf(`GET ${productsUrl}`))
    .toBeGreaterThan(requests.indexOf(`DELETE ${productsUrl}/${americano.id}?version=${americano.version}`))
})

test('keeps a pending deletion hidden through a refresh and restores it on failure', async () => {
  let failDeletion: () => void = () => { throw new Error('DELETE request has not started') }
  let projectedMenu = [latte]
  stubProducts(() => projectedMenu, () => new Promise((resolve) => {
    failDeletion = () => resolve(new Response(null, { status: 500 }))
  }))
  const client = new QueryClient()
  const user = userEvent.setup()
  renderApp('/admin', client)

  await user.click(await screen.findByRole('button', { name: 'Delete Latte' }))
  await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
  await waitFor(() => expect(screen.queryByRole('cell', { name: 'Latte' })).not.toBeInTheDocument())

  projectedMenu = [latte, americano]
  await act(async () => client.refetchQueries({ queryKey: productsKey }))
  expect(await screen.findByRole('cell', { name: 'Americano' })).toBeInTheDocument()
  expect(screen.queryByRole('cell', { name: 'Latte' })).not.toBeInTheDocument()

  failDeletion()
  expect(await screen.findByRole('cell', { name: 'Latte' })).toBeInTheDocument()
  expect(screen.getByRole('cell', { name: 'Americano' })).toBeInTheDocument()
})

test('validates the create form', async () => {
  const fetch = stubProducts(() => [latte])
  const user = userEvent.setup()
  const router = renderApp()

  await user.click(screen.getByRole('button', { name: 'New product' }))
  expect(router.state.location.pathname).toBe('/admin/create-product')
  const dialog = screen.getByRole('dialog', { name: 'Create product' })
  await user.type(within(dialog).getByRole('spinbutton', { name: 'Price' }), '4.90')
  await user.click(within(dialog).getByRole('button', { name: 'Create product' }))

  expect(await within(dialog).findByRole('alert')).toHaveTextContent('Enter a product name.')
  expect(fetch.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false)
})

test('waits for the newly created product even when the name already exists', async () => {
  let projectedReads = 0
  const fetch = stubProducts(() => {
    if (fetch.mock.calls.some(([, init]) => init?.method === 'POST')) projectedReads += 1
    return projectedReads >= 2 ? [latte, { ...latte, id: 'new-latte' }] : [latte]
  })
  const user = userEvent.setup()
  const router = renderApp()
  await screen.findByRole('cell', { name: 'Latte' })
  await user.click(screen.getByRole('button', { name: 'New product' }))
  const dialog = screen.getByRole('dialog', { name: 'Create product' })
  await user.type(within(dialog).getByRole('textbox', { name: 'Name' }), '  Latte  ')
  await user.type(within(dialog).getByRole('spinbutton', { name: 'Price' }), '4.90')

  // Run user-event on real timers and advance the projection polling timer explicitly.
  const submit = within(dialog).getByRole('button', { name: 'Create product' })
  vi.useFakeTimers()
  await act(async () => {
    submit.click()
    await vi.advanceTimersByTimeAsync(0)
  })
  expect(router.state.location.pathname).toBe('/admin')
  expect(fetch).toHaveBeenCalledWith(productsUrl, expect.objectContaining({
    method: 'POST', body: JSON.stringify({ name: 'Latte', description: '', price: 4.9 }),
  }))
  expect(projectedReads).toBe(1)
  expect(screen.getAllByRole('cell', { name: 'Latte' })).toHaveLength(1)

  await act(async () => vi.advanceTimersByTimeAsync(599))
  expect(projectedReads).toBe(1)
  await act(async () => vi.advanceTimersByTimeAsync(6))
  expect(screen.getAllByRole('cell', { name: 'Latte' })).toHaveLength(2)
  expect(projectedReads).toBe(2)

  await act(async () => vi.advanceTimersByTimeAsync(3_000))
  expect(projectedReads).toBe(2)
})

test('opens the create dialog from the deep link', () => {
  stubProducts(() => [latte])
  renderApp('/admin/create-product')

  expect(screen.getByRole('dialog', { name: 'Create product' })).toBeVisible()
})

test('retries a failed menu load and shows the empty menu action', async () => {
  let apiOffline = true
  stubProducts(() => {
    if (apiOffline) throw new TypeError('Failed to fetch')
    return []
  })
  const user = userEvent.setup()
  renderApp()

  const alert = await screen.findByRole('alert')
  expect(alert).toHaveTextContent('Couldn’t load products')
  expect(alert).toHaveTextContent('Failed to fetch')

  apiOffline = false
  await user.click(within(alert).getByRole('button', { name: 'Retry' }))
  const create = await screen.findByRole('button', { name: 'Create your first product' })
  expect(screen.getByText('No products yet')).toBeVisible()

  await user.click(create)
  expect(screen.getByRole('dialog', { name: 'Create product' })).toBeVisible()
})

test('creates with a description and shows it in the table', async () => {
  const flatWhite = { id: 'd', name: 'Flat white', description: 'Velvet milk', price: 4.2, version: 0 }
  const fetch = stubProducts(() => (fetch.mock.calls.some(([, init]) => init?.method === 'POST') ? [latte, flatWhite] : [latte]))
  const user = userEvent.setup()
  renderApp()
  expect(await screen.findByRole('cell', { name: 'Espresso and steamed milk' })).toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'New product' }))
  const dialog = screen.getByRole('dialog', { name: 'Create product' })
  await user.type(within(dialog).getByRole('textbox', { name: 'Name' }), 'Flat white')
  await user.type(within(dialog).getByRole('textbox', { name: 'Description' }), ' Velvet milk ')
  await user.type(within(dialog).getByRole('spinbutton', { name: 'Price' }), '4.20')
  await user.click(within(dialog).getByRole('button', { name: 'Create product' }))

  expect(await screen.findByRole('cell', { name: 'Velvet milk' })).toBeInTheDocument()
  expect(fetch).toHaveBeenCalledWith(productsUrl, expect.objectContaining({
    method: 'POST', body: JSON.stringify({ name: 'Flat white', description: 'Velvet milk', price: 4.2 }),
  }))
})

test('Save stays disabled until a field changes', async () => {
  stubProducts(() => [latte])
  const user = userEvent.setup()
  renderApp()

  await user.click(await screen.findByRole('button', { name: 'Edit Latte' }))
  const dialog = screen.getByRole('dialog', { name: 'Edit product' })
  const name = within(dialog).getByRole('textbox', { name: 'Name' })
  expect(name).toHaveValue('Latte')
  expect(within(dialog).getByRole('textbox', { name: 'Description' })).toHaveValue('Espresso and steamed milk')
  expect(within(dialog).getByRole('spinbutton', { name: 'Price' })).toHaveValue(4.9)
  const save = within(dialog).getByRole('button', { name: 'Save changes' })
  expect(save).toBeDisabled()

  await user.type(name, 's')
  expect(save).toBeEnabled()
  await user.type(name, '{Backspace}')
  expect(save).toBeDisabled()

  await user.keyboard('{Escape}')
  expect(screen.queryByRole('dialog', { name: 'Edit product' })).not.toBeInTheDocument()
  expect(screen.getByRole('button', { name: 'Edit Latte' })).toHaveFocus()
})

test('edits a product and waits for the projection to show the new version', async () => {
  const flatWhite = { ...latte, name: 'Flat white', description: 'Velvet milk', price: 4.2, version: 4 }
  let projectedReads = 0
  const fetch = stubProducts(() => {
    if (fetch.mock.calls.some(([, init]) => init?.method === 'PUT')) projectedReads += 1
    return projectedReads >= 2 ? [flatWhite] : [latte]
  })
  const user = userEvent.setup()
  renderApp()
  await user.click(await screen.findByRole('button', { name: 'Edit Latte' }))
  const dialog = screen.getByRole('dialog', { name: 'Edit product' })
  const name = within(dialog).getByRole('textbox', { name: 'Name' })
  await user.clear(name)
  await user.type(name, 'Flat white')
  const description = within(dialog).getByRole('textbox', { name: 'Description' })
  await user.clear(description)
  await user.type(description, 'Velvet milk')
  const price = within(dialog).getByRole('spinbutton', { name: 'Price' })
  await user.clear(price)
  await user.type(price, '4.20')

  // Run user-event on real timers and advance the projection polling timer explicitly.
  const save = within(dialog).getByRole('button', { name: 'Save changes' })
  vi.useFakeTimers()
  await act(async () => {
    save.click()
    await vi.advanceTimersByTimeAsync(0)
  })
  expect(fetch).toHaveBeenCalledWith(`${productsUrl}/${latte.id}`, expect.objectContaining({
    method: 'PUT', body: JSON.stringify({ name: 'Flat white', description: 'Velvet milk', price: 4.2, version: 3 }),
  }))
  expect(screen.queryByRole('dialog', { name: 'Edit product' })).not.toBeInTheDocument()
  expect(screen.getByText('Flat white saved')).toBeInTheDocument()
  expect(projectedReads).toBe(1)
  expect(screen.getByRole('cell', { name: 'Latte' })).toBeInTheDocument()

  await act(async () => vi.advanceTimersByTimeAsync(605))
  expect(projectedReads).toBe(2)
  expect(screen.getByRole('cell', { name: 'Flat white' })).toBeInTheDocument()
  expect(screen.getByRole('cell', { name: 'Velvet milk' })).toBeInTheDocument()

  await act(async () => vi.advanceTimersByTimeAsync(3_000))
  expect(projectedReads).toBe(2)
})

test('after an edit whose poll gives up, returning to the tab loads the new revision', async () => {
  const flatWhite = { ...latte, name: 'Flat white', version: 4 }
  let caughtUp = false
  stubProducts(() => (caughtUp ? [flatWhite] : [latte]))
  const user = userEvent.setup()
  renderApp()
  await user.click(await screen.findByRole('button', { name: 'Edit Latte' }))
  const dialog = screen.getByRole('dialog', { name: 'Edit product' })
  const name = within(dialog).getByRole('textbox', { name: 'Name' })
  await user.clear(name)
  await user.type(name, 'Flat white')

  // The projection lags behind every read of the poll.
  const save = within(dialog).getByRole('button', { name: 'Save changes' })
  vi.useFakeTimers()
  await act(async () => {
    save.click()
    await vi.advanceTimersByTimeAsync(0)
  })
  expect(screen.getByText('Flat white saved')).toBeInTheDocument()
  await act(async () => vi.advanceTimersByTimeAsync(5_000))
  expect(screen.getByRole('cell', { name: 'Latte' })).toBeInTheDocument()

  caughtUp = true
  await act(async () => {
    window.dispatchEvent(new Event('visibilitychange'))
    await vi.advanceTimersByTimeAsync(0)
  })
  expect(screen.getByRole('cell', { name: 'Flat white' })).toBeInTheDocument()
})

test('an edit version conflict closes the dialog, says so and reloads the menu', async () => {
  // Mocha is only in the reads after the PUT, so seeing it proves the menu was reloaded.
  const changed = () => fetch.mock.calls.some(([, init]) => init?.method === 'PUT')
  const fetch = stubProducts(() => (changed() ? [{ ...latte, price: 4.6, version: 4 }, mocha] : [latte]), undefined,
    async () => versionConflict())
  const user = userEvent.setup()
  renderApp()

  await user.click(await screen.findByRole('button', { name: 'Edit Latte' }))
  const dialog = screen.getByRole('dialog', { name: 'Edit product' })
  const price = within(dialog).getByRole('spinbutton', { name: 'Price' })
  await user.clear(price)
  await user.type(price, '9.99')
  await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

  expect(await screen.findByText('Latte was changed elsewhere')).toBeInTheDocument()
  expect(await screen.findByRole('cell', { name: 'Mocha' })).toBeInTheDocument()
  expect(screen.getByRole('cell', { name: /4\.60/ })).toBeInTheDocument()
  expect(screen.queryByRole('dialog', { name: 'Edit product' })).not.toBeInTheDocument()
  const methods = fetch.mock.calls.map(([, init]) => init?.method)
  expect(methods.filter((method) => method === 'PUT')).toHaveLength(1)
})

test('validates the description length', async () => {
  const fetch = stubProducts(() => [latte])
  const user = userEvent.setup()
  renderApp()

  await user.click(await screen.findByRole('button', { name: 'Edit Latte' }))
  const dialog = screen.getByRole('dialog', { name: 'Edit product' })
  const description = within(dialog).getByRole('textbox', { name: 'Description' })
  await user.clear(description)
  await user.click(description)
  await user.paste('x'.repeat(201))
  await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

  expect(await within(dialog).findByRole('alert')).toHaveTextContent('Use 200 characters or fewer.')
  expect(description).toHaveAccessibleDescription('Use 200 characters or fewer.')
  expect(fetch.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)
})
