import { useCallback, useEffect, useRef, useState } from 'react'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { RiArrowLeftLine, RiSendPlane2Line, RiStarFill, RiStarLine } from '@remixicon/react'
import { useAttachmentDrafts } from '../features/support/attachmentDrafts'
import { call, session, uploadFile, WidgetError, type WidgetConversation, type WidgetMessage, type WidgetStatus } from './api'
import { WidgetAttach, WidgetDrafts, WidgetFiles } from './WidgetFiles'

const uploadError = (e: unknown) => (e instanceof WidgetError ? e.message : 'File non caricato.')

/**
 * Whether the customer can see the chat now: the page that embeds it says when it is opened or closed (embed.js), and the tab
 * must be in front. Only then the replies count as read; otherwise they also go by email after 2 minutes (D-093).
 */
function useChatVisible() {
  const embedded = window.parent !== window
  const [open, setOpen] = useState(!embedded)
  const [front, setFront] = useState(document.visibilityState === 'visible')
  useEffect(() => {
    const onMessage = (e: MessageEvent) => {
      if (e.source !== window.parent || typeof e.data !== 'object' || e.data === null || !('consulensChat' in e.data)) return
      setOpen((e.data as { consulensChat: string }).consulensChat === 'open')
    }
    const onVisibility = () => setFront(document.visibilityState === 'visible')
    window.addEventListener('message', onMessage)
    document.addEventListener('visibilitychange', onVisibility)
    return () => {
      window.removeEventListener('message', onMessage)
      document.removeEventListener('visibilitychange', onVisibility)
    }
  }, [])
  return open && front
}

const params = new URLSearchParams(window.location.search)
/** The privacy page of the site that embeds the widget (set by the embed script). */
const privacyUrl = (() => {
  const raw = params.get('privacy')
  try { return raw && new URL(raw).protocol === 'https:' ? raw : null } catch { return null }
})()

/**
 * Name and email of the signed-in customer when the chat is in the Platform (D-108), from the URL fragment set by the
 * embed script. Not verified identity: the Hub links the chat to the customer by email only (D-095).
 */
const prefill = (() => {
  const hash = new URLSearchParams(window.location.hash.slice(1))
  const value = { name: (hash.get('name') ?? '').trim().slice(0, 200), email: (hash.get('email') ?? '').trim().slice(0, 320) }
  if (window.location.hash) history.replaceState(null, '', window.location.pathname + window.location.search)
  return value
})()
// Someone else signed in to the Platform on this browser: the previous person's chat session is not theirs.
if (prefill.email && session.get() && session.email() !== prefill.email.toLowerCase()) session.clear()

const time = (iso: string) => new Date(iso).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
const input = 'w-full rounded-md border bg-white px-3 py-2 text-[15px] text-title outline-none focus-visible:ring-2 focus-visible:ring-ring'

function StartForm({ status, onStarted }: { status: WidgetStatus; onStarted: () => void }) {
  const [name, setName] = useState(prefill.name)
  const [email, setEmail] = useState(prefill.email)
  const known = !!prefill.email
  const [consent, setConsent] = useState(false)
  const [website, setWebsite] = useState('') // hidden: only bots fill it (D-095)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  return (
    <form className="grid gap-3 p-4" onSubmit={async (e) => {
      e.preventDefault()
      setBusy(true); setError(null)
      try {
        const started = await call<{ token: string }>('POST', '/sessions/visitor',
          { name, email, consent, consentTextVersion: status.consentTextVersion, website }, null)
        session.set(started.token, email)
        onStarted()
      } catch (err) {
        setError(err instanceof WidgetError ? err.message : 'Qualcosa non ha funzionato. Riprova.')
      } finally {
        setBusy(false)
      }
    }}>
      {known
        ? <p className="text-[15px] text-title">Ciao{prefill.name ? ` ${prefill.name.split(' ')[0]}` : ''}! Ti risponderemo qui e, se chiudi la pagina, anche via email a <strong>{email}</strong>.</p>
        : <p className="text-[15px] text-title">Ciao! Lasciaci nome ed email: così possiamo risponderti anche se chiudi la pagina.</p>}
      <label className={known && name ? 'sr-only' : 'grid gap-1 text-[13px] text-muted-foreground'}>Nome
        <input className={input} value={name} onChange={(e) => setName(e.target.value)} required maxLength={200} autoComplete="name" />
      </label>
      <label className={known ? 'sr-only' : 'grid gap-1 text-[13px] text-muted-foreground'}>Email
        <input className={input} type="email" value={email} readOnly={known} onChange={(e) => setEmail(e.target.value)} required maxLength={320} autoComplete="email" />
      </label>
      <label className="sr-only" aria-hidden>Sito web<input tabIndex={-1} autoComplete="off" value={website} onChange={(e) => setWebsite(e.target.value)} /></label>
      <label className="flex items-start gap-2 text-[13px] text-foreground">
        <input type="checkbox" className="mt-0.5" checked={consent} onChange={(e) => setConsent(e.target.checked)} required />
        <span>Ho letto l&apos;{privacyUrl ? <a href={privacyUrl} target="_blank" rel="noopener noreferrer" className="text-primary underline">informativa privacy</a> : 'informativa privacy'} e acconsento al trattamento dei miei dati per ricevere risposta.</span>
      </label>
      {error && <p role="alert" className="text-[13px] text-destructive">{error}</p>}
      <button type="submit" disabled={busy} className="h-10 rounded-md bg-primary text-[15px] font-medium text-primary-foreground disabled:opacity-60">
        {busy ? 'Un momento…' : 'Inizia la chat'}
      </button>
    </form>
  )
}

function Rating({ conversationId, onDone }: { conversationId: number; onDone: () => void }) {
  const [score, setScore] = useState(0)
  const [comment, setComment] = useState('')
  const [error, setError] = useState<string | null>(null)
  return (
    <div className="grid gap-2 border-t bg-[#f7fbff] p-3">
      <p className="text-[14px] text-title">Ti abbiamo aiutato? Dacci un voto (facoltativo)</p>
      <div className="flex gap-1" role="radiogroup" aria-label="Voto da 1 a 5">
        {[1, 2, 3, 4, 5].map((n) => (
          <button key={n} type="button" role="radio" aria-checked={score === n} aria-label={`${n} su 5`} onClick={() => setScore(n)}
            className="text-[#f5a524]">{n <= score ? <RiStarFill size={26} /> : <RiStarLine size={26} />}</button>
        ))}
      </div>
      {score > 0 && <textarea className={input} rows={2} maxLength={1000} placeholder="Vuoi aggiungere un commento?" value={comment} onChange={(e) => setComment(e.target.value)} />}
      {error && <p role="alert" className="text-[13px] text-destructive">{error}</p>}
      {score > 0 && (
        <button type="button" className="h-9 rounded-md bg-primary text-[14px] text-primary-foreground" onClick={async () => {
          try { await call('POST', `/conversations/${conversationId}/rating`, { score, comment }); onDone() }
          catch (e) { setError(e instanceof WidgetError ? e.message : 'Voto non inviato.') }
        }}>Invia il voto</button>
      )}
    </div>
  )
}

function Chat({ conversation, status, onBack, onStarted, typing, refreshKey }: {
  conversation: WidgetConversation | null; status: WidgetStatus; onBack: (() => void) | null; onStarted: (id: number) => void
  typing: boolean; refreshKey: number
}) {
  const [messages, setMessages] = useState<WidgetMessage[]>([])
  const [text, setText] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const bottom = useRef<HTMLDivElement>(null)
  const id = conversation?.id
  const files = useAttachmentDrafts(uploadFile, uploadError)
  const visible = useChatVisible()
  const lastShown = messages.at(-1)?.id
  useEffect(() => {
    if (visible && id && lastShown) void call('POST', `/conversations/${id}/read`, { messageId: lastShown }).catch(() => undefined)
  }, [visible, id, lastShown])
  const canSend = (!!text.trim() || files.ids.length > 0) && !files.uploading && !files.problems

  useEffect(() => {
    if (!id) return
    call<WidgetMessage[]>('GET', `/conversations/${id}/messages`).then(setMessages, (e) => setError(e instanceof WidgetError ? e.message : null))
  }, [id, refreshKey])
  useEffect(() => { bottom.current?.scrollIntoView({ block: 'end' }) }, [messages, typing])

  const send = async () => {
    const body = text.trim()
    if (!canSend || sending) return
    setSending(true); setError(null)
    try {
      const posted = await call<{ conversationId: number; message: WidgetMessage }>('POST', id ? `/conversations/${id}/messages` : '/conversations',
        { body, clientMessageId: crypto.randomUUID(), attachmentIds: files.ids })
      setText(''); files.clear()
      if (posted.conversationId !== id) onStarted(posted.conversationId)
      else setMessages((m) => m.some((x) => x.id === posted.message.id) ? m : [...m, posted.message])
    } catch (e) {
      setError(e instanceof WidgetError ? e.message : 'Messaggio non inviato.')
    } finally {
      setSending(false)
    }
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      {onBack && (
        <button type="button" onClick={onBack} className="flex items-center gap-1 border-b px-3 py-2 text-[13px] text-muted-foreground">
          <RiArrowLeftLine size={16} aria-hidden /> Le tue conversazioni
        </button>
      )}
      <div className="flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto p-3" aria-live="polite">
        {!id && <p className="rounded-md bg-[#f4f7fb] p-3 text-[14px] text-title">Scrivi la tua domanda: ti risponde una persona del team Consulens.</p>}
        {!status.open && !id && <p className="rounded-md bg-[#fff8e6] p-3 text-[13px] text-title">{status.closedMessage}</p>}
        {messages.map((m) => m.kind === 'system'
          ? <p key={m.id} className="mx-auto max-w-[90%] rounded-md bg-[#f4f7fb] px-3 py-2 text-center text-[13px] text-muted-foreground">{m.body}</p>
          : (
            <div key={m.id} className={`flex max-w-[85%] flex-col gap-0.5 ${m.kind === 'customer' ? 'self-end items-end' : 'self-start'}`}>
              <span className="text-[11px] text-muted-foreground">{m.kind === 'agent' ? `${m.authorName} · ` : ''}{time(m.createdAt)}</span>
              {m.body && <div className={`rounded-lg px-3 py-2 text-[14px] whitespace-pre-wrap break-words ${m.kind === 'customer' ? 'bg-primary text-primary-foreground' : 'bg-[#f4f7fb] text-title'}`}>{m.body}</div>}
              <WidgetFiles files={m.attachments ?? []} mine={m.kind === 'customer'} />
            </div>
          ))}
        {typing && <p className="text-[13px] text-muted-foreground">Consulens sta scrivendo…</p>}
        <div ref={bottom} />
      </div>
      {conversation?.canRate && <Rating conversationId={conversation.id} onDone={() => onStarted(conversation.id)} />}
      {error && <p role="alert" className="px-3 pb-1 text-[13px] text-destructive">{error}</p>}
      <div className="border-t"><WidgetDrafts drafts={files.drafts} onRemove={files.remove} /></div>
      <form className="flex items-end gap-2 p-2" onSubmit={(e) => { e.preventDefault(); void send() }}>
        <WidgetAttach onFiles={files.add} />
        <textarea className={`${input} max-h-32 resize-none`} rows={2} maxLength={20000} value={text} aria-label="Messaggio"
          placeholder={conversation?.status === 'Closed' ? 'Scrivi per aprire una nuova richiesta' : 'Scrivi un messaggio'}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); void send() } }} />
        <button type="submit" aria-label="Invia" disabled={sending || !canSend} className="grid size-10 shrink-0 place-items-center rounded-md bg-primary text-primary-foreground disabled:opacity-50">
          <RiSendPlane2Line size={18} />
        </button>
      </form>
    </div>
  )
}

/** Website chat (REQ-SUP-016): details and consent first, then the visitor's own conversations. */
export function WidgetApp() {
  const [status, setStatus] = useState<WidgetStatus | null>(null)
  const [hasSession, setHasSession] = useState(() => !!session.get())
  const [conversations, setConversations] = useState<WidgetConversation[] | null>(null)
  const [openId, setOpenId] = useState<number | 'new' | null>(null)
  const [typing, setTyping] = useState<number | null>(null)
  const [refreshKey, setRefreshKey] = useState(0)

  useEffect(() => { call<WidgetStatus>('GET', '/status', undefined, null).then(setStatus, () => setStatus(null)) }, [])

  const load = useCallback(async () => {
    try {
      const list = await call<WidgetConversation[]>('GET', '/conversations')
      setConversations(list)
      setOpenId((current) => current ?? (list.find((c) => c.status !== 'Closed')?.id ?? (list.length ? null : 'new')))
    } catch (e) {
      if (e instanceof WidgetError && e.status === 401) { session.clear(); setHasSession(false) }
    }
  }, [])

  useEffect(() => {
    if (!hasSession) return
    void load()
    const token = session.get()
    const connection = new HubConnectionBuilder().withUrl('/hubs/widget', { accessTokenFactory: () => token ?? '' })
      .withAutomaticReconnect().configureLogging(LogLevel.None).build()
    connection.on('messageAdded', ({ conversationId }: { conversationId: number }) => {
      setTyping((t) => (t === conversationId ? null : t))
      setRefreshKey((k) => k + 1)
      void load()
    })
    connection.on('conversationUpdated', () => void load())
    connection.on('agentTyping', ({ conversationId }: { conversationId: number }) => {
      setTyping(conversationId)
      window.setTimeout(() => setTyping((t) => (t === conversationId ? null : t)), 6000)
    })
    connection.onreconnected(() => { setRefreshKey((k) => k + 1); void load() })
    void connection.start().catch(() => undefined)
    return () => { void connection.stop() }
  }, [hasSession, load])

  const current = typeof openId === 'number' ? conversations?.find((c) => c.id === openId) ?? null : null

  return (
    <div className="flex h-[100dvh] flex-col bg-white">
      <header className="bg-primary px-4 py-3 text-primary-foreground">
        <p className="text-[16px] font-medium">Assistenza Consulens</p>
        <p className="text-[12px] opacity-90">{status === null ? '…' : status.open ? `Siamo online: ${status.hoursDescription}` : 'Ora siamo chiusi: ti rispondiamo appena possibile'}</p>
      </header>
      {!status ? <p className="p-4 text-[14px] text-muted-foreground">Caricamento…</p>
        : !hasSession ? <StartForm status={status} onStarted={() => { setHasSession(true); setOpenId('new') }} />
          : openId === null ? (
            <div className="flex min-h-0 flex-1 flex-col">
              <ul className="min-h-0 flex-1 overflow-y-auto">
                {(conversations ?? []).map((c) => (
                  <li key={c.id}>
                    <button type="button" onClick={() => setOpenId(c.id)} className="w-full border-b px-4 py-3 text-left hover:bg-[#f7fbff]">
                      <span className="block truncate text-[14px] text-title">{c.lastMessagePreview ?? 'Conversazione'}</span>
                      <span className="text-[12px] text-muted-foreground">{time(c.lastActivityAt)} · {c.status === 'Closed' ? 'chiusa' : c.status === 'Resolved' ? 'risolta' : 'aperta'}</span>
                    </button>
                  </li>
                ))}
              </ul>
              <button type="button" onClick={() => setOpenId('new')} className="m-3 h-10 rounded-md bg-primary text-[15px] font-medium text-primary-foreground">Nuova domanda</button>
            </div>
          )
            : <Chat key={String(openId)} conversation={current} status={status} typing={typing !== null && typing === current?.id} refreshKey={refreshKey}
                onBack={(conversations?.length ?? 0) > 0 ? () => setOpenId(null) : null}
                onStarted={(id) => { setOpenId(id); void load() }} />}
    </div>
  )
}
