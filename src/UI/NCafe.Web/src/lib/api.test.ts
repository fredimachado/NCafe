import { afterEach, expect, test, vi } from 'vitest'
import { ApiError, apiFetch, isVersionConflict, versionConflictType } from './api'

const baseAddress = 'http://localhost:5010'

afterEach(() => vi.unstubAllGlobals())

test('throws an ApiError with the response status for a server error', async () => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 500 })))

  const request = apiFetch(baseAddress, '/products')
  await expect(request).rejects.toBeInstanceOf(ApiError)
  await expect(request).rejects.toHaveProperty('status', 500)
  await expect(request).rejects.toHaveProperty('message', 'GET /products failed (500)')
})

test('uses the problem detail as the error message', async () => {
  const detail = "Cannot place order 'o-1' when status is not New."
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json({ title: 'Conflict', status: 409, detail }, {
    status: 409,
    headers: { 'Content-Type': 'application/problem+json' },
  })))

  const request = apiFetch(baseAddress, '/products')
  await expect(request).rejects.toBeInstanceOf(ApiError)
  await expect(request).rejects.toMatchObject({ status: 409, message: detail })
})

test.each([
  { title: 'Internal Server Error', status: 500 },
  { detail: null, title: 'Conflict', status: 409 },
])('falls back to the problem title when there is no detail ($status)', async (problem) => {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json(problem, {
    status: problem.status,
    headers: { 'Content-Type': 'application/problem+json' },
  })))

  await expect(apiFetch(baseAddress, '/orders')).rejects.toHaveProperty('message', problem.title)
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

function problemResponse(status: number, problem: object) {
  return Response.json({ status, ...problem }, { status, headers: { 'Content-Type': 'application/problem+json' } })
}

async function failure(response: Response) {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response))
  return apiFetch(baseAddress, '/orders/place', { body: {} }).catch((error: unknown) => error)
}

test('marks a version conflict', async () => {
  const detail = "Order 'o-1' was changed by someone else."
  const error = await failure(problemResponse(409, { type: versionConflictType, title: 'Conflict', detail }))

  expect(isVersionConflict(error)).toBe(true)
  expect(error).toHaveProperty('message', detail)
})

test('does not treat a domain conflict as a version conflict', async () => {
  const detail = "Cannot place order 'o-1' when item list is empty."
  const error = await failure(problemResponse(409, {
    type: 'https://tools.ietf.org/html/rfc9110#section-15.5.10', title: 'Conflict', detail,
  }))

  expect(isVersionConflict(error)).toBe(false)
  expect(error).toHaveProperty('message', detail)
})

test.each([
  ['a 400 problem', () => problemResponse(400, { type: versionConflictType, title: 'Bad Request' })],
  ['a 500 problem', () => problemResponse(500, { type: versionConflictType, title: 'Internal Server Error' })],
  ['a 409 without a body', () => new Response(null, { status: 409 })],
])('does not treat %s as a version conflict', async (_, response) => {
  expect(isVersionConflict(await failure(response()))).toBe(false)
})

test('does not treat an error that is not from the API as a version conflict', () => {
  expect(isVersionConflict(new Error(versionConflictType))).toBe(false)
})
