/**
 * Minimal client for the Hub API (docs/API_SPECIFICATION.md).
 * Same origin: in development Vite forwards /api to the backend; in production the API serves the SPA.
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

  constructor(problem: ProblemDetails) {
    super(problem.title ?? `Errore ${problem.status ?? ''}`.trim())
    this.problem = problem
  }
}

export async function apiGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(`/api/v1${path}`, {
    credentials: 'same-origin',
    headers: { Accept: 'application/json' },
    signal,
  })
  if (!response.ok) {
    const problem: ProblemDetails = await response.json().catch(() => ({ status: response.status }))
    throw new ApiError(problem)
  }
  return (await response.json()) as T
}
