import { z } from 'zod'

// Contract with ProblemDetailsExceptionHandler.VersionConflictType in NCafe.Infrastructure.
export const versionConflictType = '/problems/version-conflict'

const problemText = z.string().optional().catch(undefined)
const problemSchema = z.object({ type: problemText, title: problemText, detail: problemText })

type Problem = { message: string | undefined; type: string | undefined }

async function readProblem(response: Response): Promise<Problem> {
  if (!response.headers.get('content-type')?.includes('json')) return { message: undefined, type: undefined }

  const problem = problemSchema.safeParse(await response.json().catch(() => undefined))
  return problem.success
    ? { message: problem.data.detail ?? problem.data.title, type: problem.data.type }
    : { message: undefined, type: undefined }
}

export class ApiError extends Error {
  readonly status: number
  /** The problem's `type`, when the body is a problem. */
  readonly problemType: string | undefined

  constructor(status: number, message: string, problemType?: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.problemType = problemType
  }
}

/** What the screen shows is out of date. Screens reload or abandon; they never re-send the write. */
export function isVersionConflict(error: unknown): error is ApiError {
  return error instanceof ApiError && error.status === 409 && error.problemType === versionConflictType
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
    const problem = await readProblem(response)
    throw new ApiError(response.status, problem.message ?? `${method} ${endpoint} failed (${response.status})`, problem.type)
  }
  if (response.status === 204 || response.headers.get('content-length') === '0') return undefined as T

  const text = await response.text()
  return text === '' ? undefined as T : JSON.parse(text)
}
