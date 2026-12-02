import { z } from 'zod'

const problemText = z.string().optional().catch(undefined)
const problemSchema = z.object({ title: problemText, detail: problemText })

async function problemMessage(response: Response): Promise<string | undefined> {
  if (!response.headers.get('content-type')?.includes('json')) return undefined

  const problem = problemSchema.safeParse(await response.json().catch(() => undefined))
  return problem.success ? problem.data.detail ?? problem.data.title : undefined
}

export class ApiError extends Error {
  readonly status: number

  constructor(status: number, message: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

export async function apiFetch<T>(
  baseAddress: string,
  path: string,
  init?: { method?: string; body?: unknown; signal?: AbortSignal },
): Promise<T> {
  const endpoint = `/${path.replace(/^\/+/, '')}`
  const hasBody = init?.body !== undefined
  const method = init?.method ?? (hasBody ? 'POST' : 'GET')
  const response = await fetch(`${baseAddress}${endpoint}`, {
    method,
    signal: init?.signal,
    ...(hasBody && {
      body: JSON.stringify(init.body),
      headers: { 'Content-Type': 'application/json' },
    }),
  })

  if (!response.ok) {
    const message = await problemMessage(response) ?? `${method} ${endpoint} failed (${response.status})`
    throw new ApiError(response.status, message)
  }
  if (response.status === 204 || response.headers.get('content-length') === '0') return undefined as T

  const text = await response.text()
  return text === '' ? undefined as T : JSON.parse(text)
}
