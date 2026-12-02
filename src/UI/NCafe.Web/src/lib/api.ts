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

  if (!response.ok) throw new ApiError(response.status, `${method} ${endpoint} failed (${response.status})`)
  if (response.status === 204 || response.headers.get('content-length') === '0') return undefined as T

  const text = await response.text()
  return text === '' ? undefined as T : JSON.parse(text)
}
