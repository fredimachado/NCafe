import { afterEach, expect, test, vi } from 'vitest'
import { ApiError, apiFetch } from './api'

const baseAddress = 'http://localhost:5010'

afterEach(() => vi.unstubAllGlobals())

test('throws an ApiError with the response status for a server error', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 500 })))

  const request = apiFetch(baseAddress, '/products')
  await expect(request).rejects.toBeInstanceOf(ApiError)
  await expect(request).rejects.toHaveProperty('status', 500)
})

test('returns undefined for a 202 response with an empty body', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('', { status: 202 })))

  await expect(apiFetch(baseAddress, '/products')).resolves.toBeUndefined()
})

test('posts a JSON body when the caller supplies a body', async () => {
  const fetch = vi.fn().mockResolvedValue(new Response(null, { status: 202 }))
  vi.stubGlobal('fetch', fetch)

  const body = { name: 'Flat white', price: 4.5 }
  await apiFetch(baseAddress, '/products', { body })

  expect(fetch).toHaveBeenCalledWith(`${baseAddress}/products`, expect.objectContaining({
    method: 'POST',
    body: JSON.stringify(body),
    headers: { 'Content-Type': 'application/json' },
  }))
})
