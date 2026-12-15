/** Client of the widget API (API_SPECIFICATION §4): its own bearer token, never the staff cookie. */
import type { Attachment } from '../features/support/attachmentDrafts'

export type WidgetMessage = {
  id: number; kind: 'customer' | 'agent' | 'system'; authorName: string | null; body: string; createdAt: string; attachments: Attachment[]
}
export type WidgetConversation = {
  id: number; status: 'New' | 'Assigned' | 'WaitingOnCustomer' | 'Resolved' | 'Closed'; createdAt: string; lastActivityAt: string
  lastMessagePreview: string | null; canRate: boolean; rating: number | null
}
export type WidgetStatus = { open: boolean; closedMessage: string | null; consentTextVersion: string; hoursDescription: string }

const TOKEN_KEY = 'consulens-chat-session'
const EMAIL_KEY = 'consulens-chat-email'

export const session = {
  get: () => { try { return localStorage.getItem(TOKEN_KEY) } catch { return null } },
  /** The email the session was opened with: another person on the same browser must not see these conversations. */
  email: () => { try { return localStorage.getItem(EMAIL_KEY) } catch { return null } },
  set: (token: string, email: string) => {
    try { localStorage.setItem(TOKEN_KEY, token); localStorage.setItem(EMAIL_KEY, email.trim().toLowerCase()) } catch { /* storage blocked: session lasts this page */ }
  },
  clear: () => { try { localStorage.removeItem(TOKEN_KEY); localStorage.removeItem(EMAIL_KEY) } catch { /* nothing to clear */ } },
}

export class WidgetError extends Error {
  readonly status: number
  constructor(message: string, status: number) { super(message); this.status = status }
}

export async function call<T>(method: string, path: string, body?: unknown, token = session.get()): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (token) headers.Authorization = `Bearer ${token}`
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  let response: Response
  try {
    response = await fetch(`/api/support/v1/widget${path}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), credentials: 'omit' })
  } catch {
    throw new WidgetError('Connessione non riuscita. Riprova tra poco.', 0)
  }
  if (!response.ok) {
    const problem = await response.json().catch(() => ({})) as { title?: string; detail?: string }
    const message = response.status === 429 ? 'Troppi messaggi in poco tempo: riprova tra qualche minuto.'
      : problem.detail ?? problem.title ?? 'Qualcosa non ha funzionato. Riprova.'
    throw new WidgetError(message, response.status)
  }
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T)
}

/** Uploads a file of the customer (REQ-SUP-015): it is sent later with the message. */
export async function uploadFile(file: File): Promise<Attachment> {
  const form = new FormData()
  form.append('file', file)
  const token = session.get()
  let response: Response
  try {
    response = await fetch('/api/support/v1/widget/attachments', {
      method: 'POST', body: form, credentials: 'omit', headers: token ? { Authorization: `Bearer ${token}` } : {},
    })
  } catch {
    throw new WidgetError('Connessione non riuscita. Riprova tra poco.', 0)
  }
  if (!response.ok) {
    const problem = await response.json().catch(() => ({})) as { title?: string; detail?: string }
    throw new WidgetError(response.status === 429 ? 'Troppi file in poco tempo: riprova tra qualche minuto.'
      : response.status === 413 ? 'Il file supera i 25 MB.' : problem.detail ?? problem.title ?? 'File non caricato.', response.status)
  }
  return (await response.json()) as Attachment
}

/**
 * A file the customer may see, as a temporary local address. The chat session is a token, not a cookie,
 * so the file is fetched with it and handed to the browser as a download (or shown, for a verified image).
 */
export async function fileUrl(id: string, preview = false): Promise<string> {
  const token = session.get()
  const response = await fetch(`/api/support/v1/widget/attachments/${id}${preview ? '?preview=true' : ''}`, {
    credentials: 'omit', headers: token ? { Authorization: `Bearer ${token}` } : {},
  })
  if (!response.ok) {
    const problem = await response.json().catch(() => ({})) as { title?: string; detail?: string }
    throw new WidgetError(problem.detail ?? problem.title ?? 'File non disponibile.', response.status)
  }
  return URL.createObjectURL(await response.blob())
}

