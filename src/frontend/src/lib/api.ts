/**
 * Minimal client for the Hub API (docs/API_SPECIFICATION.md).
 * Same origin: in development Vite forwards /api to the backend; in production the API serves the SPA.
 * The session lives in an HttpOnly cookie; requests that change data carry the anti-CSRF token.
 * Errors come back as RFC 9457 problem details.
 */
export type ProblemDetails = {
  type?: string
  title?: string
  status?: number
  detail?: string
  traceId?: string
}

export class ApiError extends Error {
  readonly problem: ProblemDetails
  readonly status: number

  constructor(problem: ProblemDetails, status: number) {
    super(problem.title ?? `Errore ${status}`)
    this.problem = problem
    this.status = status
  }
}

function readCookie(name: string): string | undefined {
  return document.cookie
    .split('; ')
    .find((c) => c.startsWith(`${name}=`))
    ?.slice(name.length + 1)
}

type RequestOptions = {
  /** Version the user edited: sent as If-Match (412 if someone changed it meanwhile). */
  version?: number
  /** Same key on a retry = the operation happens once (API_SPECIFICATION "Idempotenza"). */
  idempotencyKey?: string
  signal?: AbortSignal
}

async function request<T>(method: string, path: string, body?: unknown, options: RequestOptions = {}): Promise<T> {
  const { version, idempotencyKey, signal } = options
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (version !== undefined) headers['If-Match'] = `"${version}"`
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey
  if (method !== 'GET') {
    const token = readCookie('XSRF-TOKEN')
    if (token) headers['X-XSRF-TOKEN'] = decodeURIComponent(token)
  }
  if (body !== undefined) headers['Content-Type'] = 'application/json'

  const response = await fetch(`/api/v1${path}`, {
    method,
    credentials: 'same-origin',
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    signal,
  })
  if (!response.ok) {
    const problem: ProblemDetails = await response.json().catch(() => ({}))
    throw new ApiError(problem, response.status)
  }
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T)
}

export const apiGet = <T,>(path: string, signal?: AbortSignal) => request<T>('GET', path, undefined, { signal })
export const apiPost = <T,>(path: string, body?: unknown, options?: RequestOptions) => request<T>('POST', path, body, options)
export const apiPatch = <T,>(path: string, body: unknown, version?: number) => request<T>('PATCH', path, body, { version })
export const apiDelete = (path: string, version?: number) => request<void>('DELETE', path, undefined, { version })
export const apiPut = <T,>(path: string, body: unknown, version?: number) => request<T>('PUT', path, body, { version })

/** Uploads one file as multipart/form-data (field "file"), with the anti-CSRF token like any other change. */
export async function apiUpload<T>(path: string, file: File, signal?: AbortSignal): Promise<T> {
  const form = new FormData()
  form.append('file', file)
  const headers: Record<string, string> = { Accept: 'application/json' }
  const token = readCookie('XSRF-TOKEN')
  if (token) headers['X-XSRF-TOKEN'] = decodeURIComponent(token)
  const response = await fetch(`/api/v1${path}`, { method: 'POST', credentials: 'same-origin', headers, body: form, signal })
  if (!response.ok) {
    const problem: ProblemDetails = await response.json().catch(() => ({}))
    throw new ApiError(problem, response.status)
  }
  return (await response.json()) as T
}

/** Message to show the user: the API detail is already in Italian. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 412) return "Il dato è stato modificato da un'altra persona: ho ricaricato l'elenco, riprova."
    return error.problem.detail ?? error.problem.title ?? `Errore ${error.status}`
  }
  return 'Il Business Hub non è raggiungibile. Riprova tra poco.'
}
