import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import {
  RiAddLine, RiArrowLeftLine, RiArrowRightSLine, RiChat3Line, RiCheckLine, RiCloseLine, RiErrorWarningLine, RiFileTextLine, RiFilter3Line, RiLayoutRightLine,
  RiLink, RiMailAddLine, RiMailCheckLine, RiMailLine, RiNotification3Line, RiPriceTag3Line, RiSendPlaneLine, RiSettings3Line, RiTaskLine,
  RiTeamLine, RiTimerLine, RiUserAddLine, RiUserLine,
} from '@remixicon/react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { MobileMenuButton } from '@/app/AppShell'
import { useOpenMobileMenu } from '@/app/MobileMenu'
import { ListMessage, Pill, SearchBox, Tag, type TabDot } from '@/components/common/PageHeader'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import {
  DropdownMenu, DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem,
  DropdownMenuSeparator, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { FormError } from '@/features/admin/FormError'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { formatDateTime, useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { Avatar } from '@/features/customers/Avatar'
import { formatDate, useCustomerHeader } from '@/features/customers/api'
import { NewTaskDialog } from '@/features/tasks/NewTaskDialog'
import { formatDue, statusLabels as taskStatusLabels, useTasks } from '@/features/tasks/api'
import { MentionPicker } from '@/features/customers/Timeline'
import { ApiError, apiDelete, apiGet, apiPatch, apiPost, apiUpload, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import {
  channelLabels, slaKindLabels, statusLabels, supportKeys, unfilledVariables, useCannedResponses, useCategories, useConversation,
  tagTone, useConversations, useMailboxes, useMessages, useTags, variableLabels, waited, workingTime,
  type Attachment, type Channel, type ConversationSummary as Summary, type EmailDelivery, type ConversationDetail, type ConversationSummary, type LinkOption,
  type RenderedCannedResponse, type Sla, type Status, type SupportMessage, type View,
} from './api'
import { AttachButton, AttachmentList, DraftChips } from './Attachments'
import { useAttachmentDrafts } from './attachmentDrafts'
import { DetailsSection, IconButton, InfoRows } from './ui'
import { useSupportRealtime } from './useSupportRealtime'

const statusDot: Record<Status, TabDot> = { New: 'gray', Assigned: 'blue', WaitingOnCustomer: 'yellow', Resolved: 'green', Closed: 'gray' }
const dotColor: Record<TabDot, string> = {
  green: 'bg-[#1f9d6b]', red: 'bg-[#d93c4a]', yellow: 'bg-[#f0a020]', blue: 'bg-primary', gray: 'bg-[#8496ab]', violet: 'bg-[#8b5cf6]', orange: 'bg-[#f97316]',
}

const slaText: Record<Sla['state'], string> = { Ok: 'text-[#1f9d6b]', Warning: 'text-[#c2410c]', Breached: 'text-[#d93c4a]' }
const slaChip: Record<Sla['state'], string> = {
  Ok: 'border-[#bde5d2] bg-[#eaf7f1] text-[#16794f]', Warning: 'border-[#f5d9a8] bg-[#fff4e5] text-[#9a3412]', Breached: 'border-[#f5c6cc] bg-[#fdf2f2] text-[#b42318]',
}
const slaBar: Record<Sla['state'], string> = { Ok: 'bg-[#1f9d6b]', Warning: 'bg-[#f0a020]', Breached: 'bg-[#d93c4a]' }

const slaTitle = (sla: Sla) =>
  `Obiettivo ${slaKindLabels[sla.kind]}: ${workingTime(sla.targetMinutes)} lavorativi · trascorsi ${workingTime(sla.elapsedMinutes)}` +
  (sla.state === 'Breached' ? ' (superato)' : '')

/** Time the customer has waited, coloured against the target (D-036): green, orange from 75%, red when passed. */
function SlaBadge({ sla, chip }: { sla: Sla; chip?: boolean }) {
  return (
    <span title={slaTitle(sla)}
      className={cn('inline-flex shrink-0 items-center gap-1 font-medium whitespace-nowrap [&_svg]:size-3',
        chip ? `rounded-[6px] border px-2 py-0.5 text-[12px] leading-[18px] ${slaChip[sla.state]}` : `text-[11px] leading-4 ${slaText[sla.state]}`)}>
      <RiTimerLine aria-hidden />
      {workingTime(sla.elapsedMinutes)}
      <span className="sr-only"> — {slaTitle(sla)}</span>
    </span>
  )
}

/** Round avatar with the channel in a small badge (Figma "Avatar" + "Canale"). */
function ChannelAvatar({ name, channel, size = 44 }: { name: string; channel: Channel; size?: number }) {
  const Icon = channel === 'Email' ? RiMailLine : RiChat3Line
  return (
    <span className="relative shrink-0" style={{ width: size, height: size }}>
      <Avatar name={name} size={size} />
      <span aria-hidden className={cn('absolute right-[-3px] bottom-[-3px] flex size-[18px] items-center justify-center rounded-full border-2 border-white text-white',
        channel === 'Email' ? 'bg-[#627793]' : 'bg-primary')}>
        <Icon className="size-2.5" />
      </span>
    </span>
  )
}

/** "10:44" today, "ieri", otherwise "12/12". */
function shortWhen(iso: string) {
  const d = new Date(iso)
  const today = new Date()
  const yesterday = new Date(today); yesterday.setDate(today.getDate() - 1)
  if (d.toDateString() === today.toDateString()) return d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' })
  if (d.toDateString() === yesterday.toDateString()) return 'ieri'
  return d.toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit' })
}

const timeOf = (iso: string) => new Date(iso).toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' })
const dayOf = (iso: string) => {
  const s = new Date(iso).toLocaleDateString('it-IT', { weekday: 'long', day: 'numeric', month: 'long' })
  return s.charAt(0).toUpperCase() + s.slice(1)
}

function ConversationRow({ c, active }: { c: ConversationSummary; active: boolean }) {
  const fresh = c.status === 'New'
  return (
    <li>
      <Link to={`/assistenza/${c.id}`} aria-current={active ? 'page' : undefined}
        className={cn('flex gap-3 border-b border-line px-4 py-3.5 no-underline hover:bg-[#f7faff]', active && 'bg-[#eef3fb] hover:bg-[#eef3fb]')}>
        <ChannelAvatar name={c.requesterName} channel={c.channel} />
        <div className="flex min-w-0 flex-1 flex-col gap-1">
          <div className="flex items-center gap-1.5">
            <span className="min-w-0 flex-1 truncate text-[15px] leading-[22px] font-medium text-title">{c.requesterName}</span>
            <span className="shrink-0 text-[12px] leading-[18px] text-subtle" title={formatDateTime(c.lastActivityAt)}>{shortWhen(c.lastActivityAt)}</span>
          </div>
          <div className="flex items-center gap-1.5">
            <span className={cn('min-w-0 flex-1 truncate text-[12px] leading-[18px]', c.assigneeName ? 'text-muted-foreground' : 'text-subtle')}>
              {c.assigneeName ?? 'Non assegnata'}
            </span>
            {c.sla ? <SlaBadge sla={c.sla} />
              : c.waitingSince && <span className="shrink-0 text-[11px] text-muted-foreground" title="Il cliente attende da">{waited(c.waitingSince)}</span>}
          </div>
          <p className={cn('truncate text-[13px] leading-5', fresh ? 'font-medium text-title' : 'text-muted-foreground')}>
            {c.lastMessagePreview ?? c.subject ?? '—'}
          </p>
          <div className="flex flex-wrap gap-1.5">
            {c.customerId && <Tag tone="success">Cliente</Tag>}
            {c.categoryName && <Tag tone={tagTone(c.categoryName)}>{c.categoryName}</Tag>}
            {(c.status === 'WaitingOnCustomer' || c.status === 'Resolved' || c.status === 'Closed') && <Tag>{statusLabels[c.status]}</Tag>}
            <span className="sr-only">#{c.id} · {channelLabels[c.channel]} · {statusLabels[c.status]}</span>
          </div>
        </div>
      </Link>
    </li>
  )
}

const uploadAttachment = (file: File) => apiUpload<Attachment>('/support/attachments', file)

function MessageBubble({ m, names, customerName }: { m: SupportMessage; names: Map<string, string>; customerName: string }) {
  if (m.kind === 'System')
    return (
      <li className="flex justify-center">
        <span className="max-w-[80%] rounded-[10px] bg-canvas px-3 py-1.5 text-center text-[12px] leading-[18px] text-muted-foreground">{m.body}</span>
      </li>
    )
  const note = m.kind === 'InternalNote'
  const fromCustomer = m.kind === 'Customer'
  const author = fromCustomer ? customerName : m.authorName ?? 'Personale'
  return (
    <li className={cn('flex w-full gap-2', fromCustomer ? 'justify-start' : 'justify-end')}>
      {fromCustomer && <Avatar name={customerName} size={26} />}
      <div className={cn('flex max-w-[min(85%,440px)] flex-col gap-1', fromCustomer ? 'items-start' : 'items-end')}>
        <span className="sr-only">{fromCustomer ? 'Cliente' : author}{note && ', nota interna'}:</span>
        <div className={cn('flex flex-col gap-1.5 rounded-[14px] px-3.5 py-2.5 text-[14px] leading-[22px] break-words whitespace-pre-wrap text-title',
          fromCustomer && 'bg-canvas', m.kind === 'Agent' && 'bg-[#e4edff]', note && 'border border-[#f5d9a8] bg-[#fff7e6]', !m.body && !note && 'hidden')}>
          {note && <span className="text-[11px] leading-4 font-medium text-[#9a3412]">Nota interna · il cliente non la vede</span>}
          {m.body}
        </div>
        <AttachmentList files={m.attachments ?? []} alignEnd={!fromCustomer} />
        {m.mentions.length > 0 && <span className="text-[12px] text-secondary">{m.mentions.map((id) => `@${names.get(id) ?? '…'}`).join(' ')}</span>}
        <span className="flex flex-wrap items-center gap-1 text-[11px] leading-4 text-subtle">
          {m.kind === 'Agent' && <RiCheckLine className="size-3" aria-hidden />}
          <time dateTime={m.createdAt} title={formatDateTime(m.createdAt)}>{timeOf(m.createdAt)}</time>
          {!fromCustomer && <span>· {author}</span>}
          {m.email && <EmailState email={m.email} />}
        </span>
      </div>
    </li>
  )
}

/** What happened to the email of a staff reply (API_SPECIFICATION §6, D-093). */
function EmailState({ email }: { email: EmailDelivery }) {
  const text = {
    Pending: email.reason === 'UnreadChat' ? 'arriva anche via email se non letta entro 2 min' : `email in invio a ${email.toAddress}`,
    Sent: `inviata via email a ${email.toAddress}${email.sentAt ? ` · ${formatDateTime(email.sentAt)}` : ''}`,
    Failed: `email non inviata${email.error ? `: ${email.error}` : ''}`,
    Cancelled: email.reason === 'UnreadChat' ? 'letta in chat: email non necessaria' : 'email annullata',
  }[email.status]
  const Icon = email.status === 'Failed' ? RiErrorWarningLine : email.status === 'Sent' ? RiMailCheckLine : null
  return (
    <span className={cn('inline-flex items-center gap-1', email.status === 'Failed' && 'text-danger-foreground')}>
      · {Icon && <Icon className="size-3" aria-hidden />} {text}
    </span>
  )
}

/** Canned responses (REQ-SUP-009): search, then the text with the variables filled from this conversation. */
function CannedPicker({ conversationId, onPick, onClose }: {
  conversationId: number; onPick: (r: RenderedCannedResponse) => void; onClose: () => void
}) {
  const list = useCannedResponses()
  const [q, setQ] = useState('')
  const render = useMutation({
    mutationFn: (id: string) => apiPost<RenderedCannedResponse>(`/support/canned-responses/${id}/render?conversationId=${conversationId}`),
    onSuccess: (r) => { onPick(r); onClose() },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const text = q.trim().toLowerCase()
  const items = (list.data ?? []).filter((r) => !text || r.title.toLowerCase().includes(text) || r.body.toLowerCase().includes(text))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Risposte predefinite</DialogTitle>
          <DialogDescription>Le variabili si riempiono con i dati di questa conversazione.</DialogDescription>
        </DialogHeader>
        <input type="search" autoFocus value={q} onChange={(e) => setQ(e.target.value)} placeholder="Cerca per titolo o testo" aria-label="Cerca una risposta predefinita"
          className="h-9 w-full rounded-[10px] bg-[#f2f5fa] px-3 text-[14px] outline-none focus-visible:ring-2 focus-visible:ring-ring/40" />
        <ul className="-mx-2 max-h-[50vh] overflow-y-auto">
          {list.isPending ? <ListMessage>Caricamento…</ListMessage>
            : items.length === 0 ? <ListMessage>{text ? 'Nessuna risposta corrisponde alla ricerca.' : <>Nessuna risposta predefinita: si creano in <Link className="text-primary hover:underline" to="/amministrazione/assistenza">Configurazione assistenza</Link>.</>}</ListMessage>
              : items.map((r) => (
                <li key={r.id}>
                  <button type="button" disabled={render.isPending} onClick={() => render.mutate(r.id)}
                    className="block w-full rounded-[10px] px-2 py-2 text-left hover:bg-[#f0f7ff] disabled:opacity-60">
                    <span className="block text-[15px] font-medium text-title">{r.title}</span>
                    <span className="line-clamp-2 text-[13px] text-muted-foreground">{r.body}</span>
                  </button>
                </li>
              ))}
        </ul>
      </DialogContent>
    </Dialog>
  )
}

function Composer({ conversationId, closed, onTyping }: { conversationId: number; closed: boolean; onTyping: () => void }) {
  const [mode, setMode] = useState<'reply' | 'note'>('reply')
  const [text, setText] = useState('')
  const [picking, setPicking] = useState(false)
  const [confirmUnfilled, setConfirmUnfilled] = useState(false)
  const [mentions, setMentions] = useState<string[]>([])
  const [key, setKey] = useState(() => crypto.randomUUID())
  const queryClient = useQueryClient()
  const files = useAttachmentDrafts(uploadAttachment, errorMessage)
  const send = useMutation({
    mutationFn: () => apiPost(`/support/conversations/${conversationId}/messages`,
      { kind: mode, body: text, mentions: mode === 'note' ? mentions : [], attachmentIds: files.ids }, { idempotencyKey: key }),
    onSuccess: () => {
      setText(''); setMentions([]); setKey(crypto.randomUUID()); files.clear()
      void queryClient.invalidateQueries({ queryKey: supportKeys.messages(conversationId) })
      void queryClient.invalidateQueries({ queryKey: supportKeys.detail(conversationId) })
      void queryClient.invalidateQueries({ queryKey: ['support', 'list'] })
    },
    onError: (e) => toast.error(errorMessage(e)),
  })
  if (closed)
    return <p className="border-t border-line px-[18px] py-4 text-[14px] text-muted-foreground">Conversazione chiusa: se il cliente scrive di nuovo si apre un nuovo ticket collegato.</p>
  const note = mode === 'note'
  const unfilled = note ? [] : unfilledVariables(text)
  // D-102: with variables still unfilled the operator is warned and confirms before the customer receives the text.
  const canSend = (!!text.trim() || files.ids.length > 0) && !files.uploading && !files.problems
  const submit = () => {
    if (!canSend || send.isPending) return
    if (unfilled.length > 0) setConfirmUnfilled(true)
    else send.mutate()
  }
  const insert = (r: RenderedCannedResponse) => {
    setText((t) => (t.trim() ? `${t.trimEnd()}\n\n${r.body}` : r.body))
    if (r.missing.length > 0) toast.warning(`Dati mancanti: ${r.missing.map((m) => variableLabels[m] ?? m).join(', ')}. Completa il testo prima di inviare.`)
    if (!note) onTyping()
  }
  return (
    <form className="px-[18px] py-3.5" onSubmit={(e) => { e.preventDefault(); submit() }}>
      <div className={cn('flex flex-col gap-2.5 rounded-[14px] border px-3.5 py-3', note && 'border-[#f5d9a8] bg-[#fffcf2]')}>
        <div role="tablist" aria-label="Tipo di messaggio" className="flex flex-wrap gap-1.5">
          <Pill role="tab" selected={!note} onClick={() => setMode('reply')}>Rispondi al cliente</Pill>
          <Pill role="tab" selected={note} onClick={() => setMode('note')}>Nota interna</Pill>
        </div>
        <textarea value={text} rows={2} maxLength={20000} aria-label={note ? 'Nota interna' : 'Risposta al cliente'}
          placeholder={note ? 'Nota interna: il cliente non la vede mai' : 'Scrivi un messaggio, usa "/" per le risposte predefinite'}
          className="max-h-60 min-h-11 w-full resize-y bg-transparent text-[14px] leading-[22px] text-title outline-none placeholder:text-subtle"
          onChange={(e) => {
            // "/" at the start of an empty message opens the canned responses (Figma).
            if (e.target.value === '/' && !text) { setPicking(true); return }
            setText(e.target.value); if (!note) onTyping()
          }}
          onKeyDown={(e) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); submit() } }} />
        {unfilled.length > 0 && (
          <p role="status" className="flex items-center gap-1.5 text-[13px] text-[#c2410c]">
            <RiErrorWarningLine size={15} aria-hidden />
            Nel testo restano {unfilled.map((v) => `{${v}}`).join(', ')}: il dato non è disponibile, scrivilo tu prima di inviare.
          </p>
        )}
        <DraftChips drafts={files.drafts} onRemove={files.remove} />
        {files.problems && <p role="status" className="text-[13px] text-[#b42318]">Togli i file segnati in rosso per poter inviare.</p>}
        <div className="flex flex-wrap items-center gap-1.5">
          <AttachButton compact onFiles={files.add} />
          <IconButton label="Risposte predefinite" outline={false} onClick={() => setPicking(true)}><RiFileTextLine aria-hidden /></IconButton>
          {note && <MentionPicker selected={mentions} onChange={setMentions} />}
          <div className="flex-1" />
          <button type="submit" disabled={!canSend || send.isPending} aria-label={note ? 'Aggiungi nota' : 'Invia'} title={note ? 'Aggiungi nota (Ctrl+Invio)' : 'Invia (Ctrl+Invio)'}
            className="flex size-10 items-center justify-center rounded-[10px] bg-primary text-white hover:bg-[#1d5cf0] disabled:opacity-50">
            <RiSendPlaneLine className="size-4" aria-hidden />
          </button>
        </div>
      </div>
      {picking && <CannedPicker conversationId={conversationId} onPick={insert} onClose={() => setPicking(false)} />}
      <ConfirmDialog open={confirmUnfilled} onOpenChange={setConfirmUnfilled} title="Inviare con dati mancanti?"
        description={`Il cliente riceverebbe il testo con ${unfilled.map((v) => `{${v}}`).join(', ')} non sostituiti.`}
        confirmLabel="Invia comunque" pending={send.isPending}
        onConfirm={() => { setConfirmUnfilled(false); send.mutate() }} />
    </form>
  )
}

/** The open conversation: the chat card and, when shown, the details card on its right (Figma "chat aperta" / "dettagli chiusi"). */
function ConversationPanel({ id, typingName, onTyping, detailsOpen, onDetails }: {
  id: number; typingName?: string; onTyping: () => void; detailsOpen: boolean; onDetails: (open: boolean) => void
}) {
  const detail = useConversation(id)
  const messages = useMessages(id)
  const staff = useStaff().data ?? []
  const me = useCurrentUser().data
  const queryClient = useQueryClient()
  const names = new Map(staff.map((s) => [s.id, s.displayName]))
  const bottom = useRef<HTMLLIElement>(null)
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: supportKeys.detail(id) })
    void queryClient.invalidateQueries({ queryKey: ['support', 'list'] })
  }
  const take = useMutation({
    mutationFn: (force: boolean) => apiPost(`/support/conversations/${id}/take${force ? '?force=true' : ''}`),
    onSuccess: refresh,
    onError: (e) => {
      if (e instanceof ApiError && e.status === 409)
        toast.error(errorMessage(e), { action: { label: 'Prendi comunque', onClick: () => take.mutate(true) } })
      else toast.error(errorMessage(e))
    },
  })
  const update = useMutation({
    mutationFn: (body: object) => apiPatch(`/support/conversations/${id}`, body, detail.data!.conversation.version),
    onSuccess: refresh,
    onError: (e) => { toast.error(errorMessage(e)); refresh() },
  })

  useEffect(() => { bottom.current?.scrollIntoView({ block: 'end' }) }, [messages.data])

  const card = 'flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden rounded-2xl border bg-card'
  if (detail.isPending) return <section className={card}><ListMessage>Caricamento…</ListMessage></section>
  if (detail.isError) return <section className={card}><ListMessage error>{errorMessage(detail.error)}</ListMessage></section>
  const c = detail.data.conversation
  const closed = c.status === 'Closed'
  const mine = c.assigneeStaffUserId === me?.id
  const items = messages.data?.items ?? []

  return (
    <>
      <section aria-label={`Conversazione #${c.id}`} className={card}>
        <header className="flex flex-wrap items-center gap-3 border-b border-line px-[18px] py-3.5">
          <Link to="/assistenza" className="text-muted-foreground lg:hidden" aria-label="Torna alla coda"><RiArrowLeftLine /></Link>
          <ChannelAvatar name={c.requesterName} channel={c.channel} />
          <div className="flex min-w-0 flex-1 flex-col gap-0.5">
            <h2 className="truncate text-[18px] leading-[26px] font-medium text-title">{c.requesterName}</h2>
            <div className="flex flex-wrap items-center gap-1.5 text-[13px] leading-5 text-muted-foreground">
              <RiTeamLine className="size-3.5" aria-hidden />
              <span>{c.assigneeName ?? 'Non assegnata'}</span>
              {c.sla && <SlaBadge sla={c.sla} chip />}
            </div>
          </div>
          <div className="flex items-center gap-2">
            <StatusMenu status={c.status} disabled={closed || update.isPending} onChange={(s) => update.mutate({ status: s })} />
            {!closed && c.status !== 'Resolved' && (
              <IconButton size={36} label="Segna come risolta" disabled={update.isPending} onClick={() => update.mutate({ status: 'resolved' })}>
                <RiCheckLine aria-hidden />
              </IconButton>
            )}
            {!closed && (
              <AssignMenu conversation={c} mine={mine} pending={take.isPending || update.isPending} onTake={() => take.mutate(false)}
                onAssign={(staffUserId) => update.mutate({ assignee: { staffUserId, microTeamId: c.assigneeMicroTeamId } })} />
            )}
            <IconButton size={36} label={detailsOpen ? 'Nascondi i dettagli cliente' : 'Mostra i dettagli cliente'} active={detailsOpen}
              aria-pressed={detailsOpen} onClick={() => onDetails(!detailsOpen)}>
              <RiLayoutRightLine aria-hidden />
            </IconButton>
          </div>
        </header>
        <ol className="flex min-h-0 flex-1 flex-col gap-[18px] overflow-y-auto p-5">
          {messages.isPending && <ListMessage>Caricamento…</ListMessage>}
          {items.map((m, i) => (
            <MessageGroup key={m.id} m={m} newDay={i === 0 || dayOf(items[i - 1].createdAt) !== dayOf(m.createdAt)}>
              <MessageBubble m={m} names={names} customerName={c.requesterName} />
            </MessageGroup>
          ))}
          {typingName && <li className="self-end text-[12px] text-muted-foreground">{typingName} sta rispondendo…</li>}
          <li ref={bottom} aria-hidden />
        </ol>
        <Composer conversationId={c.id} closed={closed} onTyping={onTyping} />
      </section>
      {detailsOpen && (
        <DetailsPanel detail={detail.data} onClose={() => onDetails(false)} onChanged={refresh}
          onUpdate={(body) => update.mutate(body)} updating={update.isPending}
          canLink={!!me && (me.isSuperAdmin || me.permissions.includes('customers.taxProfile'))} />
      )}
    </>
  )
}

/** A message, preceded by the day when it changes ("Mercoledì 16 dicembre"). */
function MessageGroup({ m, newDay, children }: { m: SupportMessage; newDay: boolean; children: ReactNode }) {
  return (
    <>
      {newDay && (
        <li className="flex justify-center" aria-hidden>
          <span className="rounded-full bg-canvas px-2.5 py-[3px] text-[11px] leading-4 font-medium text-subtle">{dayOf(m.createdAt)}</span>
        </li>
      )}
      {children}
    </>
  )
}

/** Status pill with its menu (Figma "Stato (menu)"): the API can resolve or reopen. */
function StatusMenu({ status, disabled, onChange }: { status: Status; disabled: boolean; onChange: (s: 'open' | 'resolved') => void }) {
  const pill = (
    <span className="inline-flex h-9 items-center gap-1.5 rounded-[10px] border border-[#c9daf8] bg-[#eef4ff] px-3 text-[13px] leading-5 font-medium text-secondary">
      <span aria-hidden className={cn('size-2 rounded-full', dotColor[statusDot[status]])} />
      {statusLabels[status]}
      {!disabled && <RiArrowRightSLine className="size-4 rotate-90" aria-hidden />}
    </span>
  )
  if (disabled) return <span aria-label={`Stato: ${statusLabels[status]}`}>{pill}</span>
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <button type="button" aria-label={`Stato: ${statusLabels[status]}. Cambia stato`} className="rounded-[10px] focus-visible:ring-2 focus-visible:ring-ring/50 focus-visible:outline-none">
          {pill}
        </button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        {status === 'Resolved'
          ? <DropdownMenuItem onSelect={() => onChange('open')}>Riapri</DropdownMenuItem>
          : <DropdownMenuItem onSelect={() => onChange('resolved')}><RiCheckLine aria-hidden /> Segna come risolta</DropdownMenuItem>}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** "Trasferisci" (Figma): take it, or hand it to someone else. */
function AssignMenu({ conversation: c, mine, pending, onTake, onAssign }: {
  conversation: ConversationSummary; mine: boolean; pending: boolean; onTake: () => void; onAssign: (staffUserId: string | null) => void
}) {
  const staff = (useStaff().data ?? []).filter((s) => s.isActive)
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <IconButton size={36} label="Prendi in carico o assegna" disabled={pending}><RiUserAddLine aria-hidden /></IconButton>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="max-h-80 min-w-56 overflow-y-auto">
        {!mine && <DropdownMenuItem onSelect={onTake}><RiUserLine aria-hidden /> Prendi in carico</DropdownMenuItem>}
        {!mine && <DropdownMenuSeparator />}
        <DropdownMenuLabel>Assegnata a</DropdownMenuLabel>
        <DropdownMenuRadioGroup value={c.assigneeStaffUserId ?? 'none'} onValueChange={(v) => onAssign(v === 'none' ? null : v)}>
          <DropdownMenuRadioItem value="none">Nessuno (in coda)</DropdownMenuRadioItem>
          {staff.map((s) => <DropdownMenuRadioItem key={s.id} value={s.id}>{s.displayName}</DropdownMenuRadioItem>)}
        </DropdownMenuRadioGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** Right card: who is writing, the customer's data, links and tasks, category and tags, response time (Figma "Dettagli contatto"). */
function DetailsPanel({ detail, onClose, onChanged, onUpdate, updating, canLink }: {
  detail: ConversationDetail; onClose: () => void; onChanged: () => void; onUpdate: (body: object) => void; updating: boolean; canLink: boolean
}) {
  const c = detail.conversation
  const closed = c.status === 'Closed'
  const ChannelIcon = c.channel === 'Email' ? RiMailLine : RiChat3Line
  const contactRows: [string, ReactNode, string?][] = []
  if (c.customerId) contactRows.push(['Codice', c.customerId])
  if (c.requesterEmail) contactRows.push(['Email', c.requesterEmail])
  if (detail.mailboxAddress) contactRows.push(['Casella', detail.mailboxAddress])
  if (c.customerId) contactRows.push(c.identityVerified ? ['Identità', 'Verificata'] : ['Identità', 'Non verificata (abbinata per email)', 'text-[#c2410c]'])
  if (c.rating) contactRows.push(['Voto', `${c.rating}/5${detail.ratingComment ? ` — “${detail.ratingComment}”` : ''}`])
  return (
    <aside aria-label="Dettagli cliente"
      className="flex min-h-0 w-[300px] shrink-0 flex-col overflow-y-auto rounded-2xl border bg-card max-xl:fixed max-xl:top-3 max-xl:right-3 max-xl:bottom-3 max-xl:z-30 max-xl:shadow-xl">
      <div className="flex items-center gap-2 pt-3 pr-3 pl-[18px]">
        <h2 className="flex-1 text-[13px] leading-5 font-medium text-subtle">Dettagli cliente</h2>
        <IconButton label="Chiudi i dettagli" outline={false} onClick={onClose}><RiCloseLine aria-hidden /></IconButton>
      </div>
      <div className="flex flex-col items-center gap-2.5 border-b border-line px-[18px] pt-1 pb-5">
        <Avatar name={c.requesterName} size={64} />
        <p className="text-center text-[17px] leading-6 font-medium text-title">{c.requesterName}</p>
        <p className="flex items-center gap-1.5 text-[13px] leading-5 text-muted-foreground">
          <ChannelIcon className="size-3.5" aria-hidden /> {channelLabels[c.channel]} · #{c.id}
        </p>
        {contactRows.length > 0 && <div className="w-full"><InfoRows rows={contactRows} /></div>}
        {c.customerId
          ? <Button variant="outline" size="sm" className="w-full" asChild><Link to={`/clienti/${c.customerId}`}>Apri la scheda cliente</Link></Button>
          : <p className="text-[12px] text-subtle">Non collegato a un cliente</p>}
      </div>
      {c.customerId && <CustomerInfo customerId={c.customerId} />}
      <DetailsSection icon={<RiLink aria-hidden />} title="Collegamenti">
        <LinksAndTasks detail={detail} canLink={canLink} onChanged={onChanged} />
      </DetailsSection>
      <DetailsSection icon={<RiPriceTag3Line aria-hidden />} title="Categoria e tag">
        <CategoryAndTags detail={detail} closed={closed} updating={updating} onUpdate={onUpdate} />
      </DetailsSection>
      {c.sla && (
        <DetailsSection icon={<RiTimerLine aria-hidden />} title="Tempo di risposta">
          <p className="text-[12px] leading-[18px] text-muted-foreground">
            {slaKindLabels[c.sla.kind].charAt(0).toUpperCase() + slaKindLabels[c.sla.kind].slice(1)}: obiettivo {workingTime(c.sla.targetMinutes)} lavorative ·
            trascorse {workingTime(c.sla.elapsedMinutes)}{c.sla.state === 'Breached' && ' (superato)'}
          </p>
          <div className="h-1.5 overflow-hidden rounded-full bg-[#e8eef7]" role="progressbar" aria-label="Tempo trascorso rispetto all'obiettivo"
            aria-valuemin={0} aria-valuemax={c.sla.targetMinutes} aria-valuenow={Math.min(c.sla.elapsedMinutes, c.sla.targetMinutes)}>
            <div className={cn('h-full rounded-full', slaBar[c.sla.state])}
              style={{ width: `${Math.min(100, (c.sla.elapsedMinutes / Math.max(1, c.sla.targetMinutes)) * 100)}%` }} />
          </div>
        </DetailsSection>
      )}
    </aside>
  )
}

/** Advisor, micro team and customer since: only for who can read customers (the header the customer page uses). */
function CustomerInfo({ customerId }: { customerId: number }) {
  const canRead = useCan('customers.read')
  const header = useCustomerHeader(canRead ? customerId : Number.NaN)
  if (!canRead || header.isError) return null
  const h = header.data
  return (
    <DetailsSection icon={<RiTeamLine aria-hidden />} title="Informazioni">
      {!h ? <p className="text-[12px] text-subtle">Caricamento…</p> : (
        <InfoRows labelWidth="w-[98px]" rows={[
          ['Commercialista', h.advisor?.name ?? '—'],
          ['Micro team', h.microTeam?.name ?? '—'],
          ['Cliente dal', h.acquiredAt ? formatDate(h.acquiredAt) : '—'],
        ]} />
      )}
    </DetailsSection>
  )
}

/**
 * Links (REQ-SUP-008, D-110) and tasks (REQ-SUP-006, D-034) of the conversation. Choosing a delegation shows tax data, so it needs
 * the tax-profile permission; the chips (a copy of the label taken when linking) are visible to everyone in support. A task is only
 * for work with a deadline and inherits the ticket's customer.
 */
function LinksAndTasks({ detail, canLink, onChanged }: { detail: ConversationDetail; canLink: boolean; onChanged: () => void }) {
  const c = detail.conversation
  const closed = c.status === 'Closed'
  const canReadTasks = useCan('tasks.read')
  const canWriteTasks = useCan('tasks.write')
  const tasks = useTasks({ assignee: 'anyone', status: 'all', conversationId: c.id })
  const [linking, setLinking] = useState(false)
  const [creatingTask, setCreatingTask] = useState(false)
  const [removing, setRemoving] = useState<{ id: string; label: string } | null>(null)
  const remove = useMutation({
    mutationFn: (linkId: string) => apiDelete(`/support/conversations/${c.id}/links/${linkId}`, c.version),
    onSuccess: () => { toast.success('Collegamento rimosso'); onChanged() },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const linkable = canLink && !!c.customerId && !closed
  const taskItems = canReadTasks ? tasks.data?.items ?? [] : []
  const empty = detail.links.length === 0 && taskItems.length === 0
  return (
    <div className="flex flex-col gap-1.5">
      {empty && <p className="text-[12px] text-subtle">{canReadTasks && tasks.isPending ? 'Caricamento…' : 'Nessun collegamento.'}</p>}
      {detail.links.map((l) => (
        <span key={l.id} className="flex items-center gap-1 rounded-[8px] bg-canvas py-1.5 pr-1 pl-2.5 text-[12px] leading-[18px] font-medium text-foreground"
          title={`Collegata da ${l.createdBy ?? 'un operatore'} il ${formatDateTime(l.createdAt)}`}>
          <span className="min-w-0 flex-1 break-words">{l.label}</span>
          <button type="button" aria-label={`Scollega ${l.label}`} onClick={() => setRemoving({ id: l.id, label: l.label })}
            className="grid size-5 shrink-0 place-items-center rounded-full text-muted-foreground hover:bg-white hover:text-title">
            <RiCloseLine size={14} aria-hidden />
          </button>
        </span>
      ))}
      {taskItems.map((t) => (
        <Link key={t.id} to={`/attivita/${t.id}`} title={`${taskStatusLabels[t.status]}${t.dueDate ? ` · ${formatDue(t)}` : ''}`}
          className={cn('flex items-center gap-1.5 rounded-[8px] bg-canvas px-2.5 py-1.5 text-[12px] leading-[18px] font-medium no-underline hover:bg-accent',
            t.status === 'Done' ? 'text-muted-foreground line-through' : t.overdue ? 'text-[#b42318]' : 'text-foreground')}>
          <RiTaskLine className="size-3.5 shrink-0" aria-hidden /> <span className="min-w-0 truncate">{t.title}</span>
        </Link>
      ))}
      {(linkable || (canReadTasks && canWriteTasks && !closed)) && (
        <div className="flex flex-wrap gap-1.5">
          {linkable && <Button size="sm" variant="ghost" onClick={() => setLinking(true)}><RiAddLine aria-hidden /> Collega delega</Button>}
          {canReadTasks && canWriteTasks && !closed && <Button size="sm" variant="ghost" onClick={() => setCreatingTask(true)}><RiAddLine aria-hidden /> Crea attività</Button>}
        </div>
      )}
      {linking && <LinkDelegationDialog conversationId={c.id} onClose={() => setLinking(false)} onLinked={onChanged} />}
      {creatingTask && <NewTaskDialog conversationId={c.id} defaultTitle={c.subject ?? ''} onClose={() => setCreatingTask(false)} />}
      <ConfirmDialog open={removing !== null} onOpenChange={(o) => !o && setRemoving(null)} title="Scollegare la delega?"
        description={removing ? `“${removing.label}” non sarà più collegata a questa conversazione. Resta traccia nella cronologia.` : ''}
        confirmLabel="Scollega" onConfirm={() => { if (removing) remove.mutate(removing.id); setRemoving(null) }} />
    </div>
  )
}

/** Category (routing and response time) and tags (to find conversations again) of the conversation. */
function CategoryAndTags({ detail, closed, updating, onUpdate }: { detail: ConversationDetail; closed: boolean; updating: boolean; onUpdate: (body: object) => void }) {
  const c = detail.conversation
  const categories = useCategories()
  const allTags = useTags()
  const current = new Set(detail.tags.map((t) => t.id))
  const choosable = (allTags.data ?? []).filter((t) => t.isActive || current.has(t.id))
  const setTags = (ids: string[]) => onUpdate({ tagIds: ids })
  return (
    <div className="flex flex-col gap-2.5">
      {closed ? (
        <p className="text-[12px] text-muted-foreground">Categoria: <span className="text-title">{c.categoryName ?? 'Senza categoria'}</span></p>
      ) : (
        <Select value={c.categoryId ?? 'none'} disabled={updating}
          onValueChange={(v) => onUpdate({ classification: { categoryId: v === 'none' ? null : v, subject: c.subject } })}>
          <SelectTrigger size="sm" className="w-full" aria-label="Categoria"><SelectValue placeholder="Categoria" /></SelectTrigger>
          <SelectContent>
            <SelectItem value="none">Senza categoria</SelectItem>
            {(categories.data ?? []).filter((x) => x.isActive || x.id === c.categoryId).map((x) => <SelectItem key={x.id} value={x.id}>{x.name}</SelectItem>)}
          </SelectContent>
        </Select>
      )}
      <ul aria-label="Tag" className="flex flex-wrap gap-1.5">
        {c.customerId && <li><Tag tone="success">Cliente</Tag></li>}
        {detail.tags.map((t) => <li key={t.id}><Tag tone={tagTone(t.name)}>{t.name}</Tag></li>)}
        {!closed && choosable.length > 0 && (
          <li>
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <button type="button" disabled={updating}
                  className="inline-flex items-center gap-0.5 rounded-[6px] border bg-white px-2 py-0.5 text-[11px] leading-4 font-medium text-foreground hover:bg-accent">
                  <RiAddLine className="size-3" aria-hidden /> {detail.tags.length > 0 ? 'Modifica' : 'Aggiungi'}
                </button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="start" className="max-h-72 min-w-48 overflow-y-auto">
                <DropdownMenuLabel>Tag della conversazione</DropdownMenuLabel>
                {choosable.map((t) => (
                  <DropdownMenuCheckboxItem key={t.id} checked={current.has(t.id)} disabled={!t.isActive && !current.has(t.id)}
                    onCheckedChange={(on) => setTags(on ? [...current, t.id] : [...current].filter((x) => x !== t.id))}>
                    {t.name}
                  </DropdownMenuCheckboxItem>
                ))}
              </DropdownMenuContent>
            </DropdownMenu>
          </li>
        )}
      </ul>
    </div>
  )
}

function LinkDelegationDialog({ conversationId, onClose, onLinked }: { conversationId: number; onClose: () => void; onLinked: () => void }) {
  const options = useQuery({
    queryKey: ['support', 'link-options', conversationId],
    queryFn: ({ signal }) => apiGet<LinkOption[]>(`/support/conversations/${conversationId}/link-options?type=Delegation`, signal),
    gcTime: 0, // tax data: read again (and logged) each time the dialog opens
  })
  const link = useMutation({
    mutationFn: (o: LinkOption) => apiPost(`/support/conversations/${conversationId}/links`, { targetType: o.targetType, targetId: o.targetId },
      { idempotencyKey: crypto.randomUUID() }),
    onSuccess: () => { toast.success('Delega collegata'); onLinked(); onClose() },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Collega una delega</DialogTitle>
          <DialogDescription>Deleghe del cliente collegato alla conversazione, lette dalla Piattaforma. L&apos;accesso è registrato.</DialogDescription>
        </DialogHeader>
        {options.isPending ? <p className="text-[14px] text-muted-foreground">Caricamento…</p>
          : options.isError ? <p role="alert" className="text-[14px] text-destructive">{errorMessage(options.error)}</p>
            : options.data.length === 0 ? <p className="text-[14px] text-muted-foreground">Il cliente non ha deleghe in Piattaforma.</p>
              : (
                <ul className="grid gap-2">
                  {options.data.map((o) => (
                    <li key={o.targetId} className="flex items-center gap-3 rounded-[10px] border px-3 py-2">
                      <span className="min-w-0 flex-1 text-[14px] text-title">{o.label}
                        {!o.isActive && <span className="ml-2 text-[12px] text-muted-foreground">non attiva</span>}
                      </span>
                      {o.linked
                        ? <span className="text-[13px] text-muted-foreground">già collegata</span>
                        : <Button size="sm" variant="outline" disabled={link.isPending} onClick={() => link.mutate(o)}>Collega</Button>}
                    </li>
                  ))}
                </ul>
              )}
      </DialogContent>
    </Dialog>
  )
}

/** Mailboxes that can send a new ticket (REQ-SUP-001). */
function useSendingMailboxes() {
  const mailboxes = useMailboxes()
  return (mailboxes.data?.items ?? []).filter((m) => m.isActive && m.isAuthorized)
}

function NewTicketDialog({ mailboxes, onClose, onCreated }: {
  mailboxes: { id: string; address: string; displayName: string; isDefault: boolean }[]; onClose: () => void; onCreated: (id: number) => void
}) {
  const [mailboxId, setMailboxId] = useState((mailboxes.find((m) => m.isDefault) ?? mailboxes[0]).id)
  const [toEmail, setToEmail] = useState('')
  const [toName, setToName] = useState('')
  const [subject, setSubject] = useState('')
  const [body, setBody] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const queryClient = useQueryClient()
  const create = useMutation({
    mutationFn: () => apiPost<Summary>('/support/conversations', { mailboxId, toEmail, toName, subject, body }, { idempotencyKey: key }),
    onSuccess: async (c) => {
      await queryClient.invalidateQueries({ queryKey: supportKeys.all })
      toast.success(`Ticket #${c.id} creato: l'email parte tra pochi secondi.`)
      onClose()
      onCreated(c.id)
    },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-xl">
        <form onSubmit={(e) => { e.preventDefault(); create.mutate() }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuovo ticket email</DialogTitle>
            <DialogDescription>Scrivi a un cliente o a un contatto: la sua risposta torna in questo ticket.</DialogDescription>
          </DialogHeader>
          {mailboxes.length > 1 && (
            <div className="grid gap-1.5">
              <Label htmlFor="ticket-from">Da</Label>
              <Select value={mailboxId} onValueChange={setMailboxId}>
                <SelectTrigger id="ticket-from"><SelectValue /></SelectTrigger>
                <SelectContent>{mailboxes.map((m) => <SelectItem key={m.id} value={m.id}>{m.displayName} · {m.address}</SelectItem>)}</SelectContent>
              </Select>
            </div>
          )}
          <div className="grid gap-3 sm:grid-cols-2">
            <div className="grid gap-1.5">
              <Label htmlFor="ticket-to">Email del destinatario</Label>
              <Input id="ticket-to" type="email" required maxLength={320} value={toEmail} onChange={(e) => setToEmail(e.target.value)} />
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="ticket-name">Nome (facoltativo)</Label>
              <Input id="ticket-name" maxLength={200} value={toName} onChange={(e) => setToName(e.target.value)} />
            </div>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="ticket-subject">Oggetto</Label>
            <Input id="ticket-subject" required maxLength={200} value={subject} onChange={(e) => setSubject(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="ticket-body">Messaggio</Label>
            <textarea id="ticket-body" required rows={7} maxLength={20000} value={body} onChange={(e) => setBody(e.target.value)}
              className="w-full resize-y rounded-[10px] border bg-white px-3 py-2 text-[15px] outline-none focus-visible:ring-2 focus-visible:ring-ring" />
          </div>
          <FormError error={create.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={create.isPending}><RiSendPlaneLine aria-hidden /> Invia</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

type ListTab = 'all' | 'queue' | 'mine' | 'Assigned' | 'WaitingOnCustomer' | 'Resolved'
const tabView = (t: ListTab): { view: View; status?: Status } =>
  t === 'all' || t === 'queue' || t === 'mine' ? { view: t } : { view: 'all', status: t }

const detailsKey = 'hub.support.details'

/** Assistenza (Fase 2, REQ-SUP-002…005, 017, 018): conversations on the left, the open chat in the middle, the customer's details on the right. */
export function SupportPage() {
  const { conversationId } = useParams()
  const selected = conversationId ? Number(conversationId) : null
  const [tab, setTab] = useState<ListTab>('queue')
  const [channel, setChannel] = useState<Channel | 'all'>('all')
  const [q, setQ] = useState('')
  const { view, status } = tabView(tab)
  const list = useConversations(view, q, { status, channel: channel === 'all' ? undefined : channel })
  const queue = useConversations('queue', '')
  const { typing, connected, notifyTyping } = useSupportRealtime(true)
  const navigate = useNavigate()
  const openMenu = useOpenMobileMenu()
  const mailboxes = useSendingMailboxes()
  const [newTicket, setNewTicket] = useState(false)
  const [permission, setPermission] = useState(() => ('Notification' in window ? Notification.permission : 'denied'))
  const [detailsOpen, setDetailsOpen] = useState(() => {
    const saved = localStorage.getItem(detailsKey)
    return saved === null ? window.innerWidth >= 1280 : saved === '1'
  })
  const tabsRef = useRef<HTMLDivElement>(null)
  const items = list.data?.pages.flatMap((p) => p.items ?? []) ?? []
  const queueCount = queue.data?.pages[0]?.items?.length

  useEffect(() => {
    if (selected !== null && Number.isNaN(selected)) navigate('/assistenza', { replace: true })
  }, [selected, navigate])

  const toggleDetails = (open: boolean) => { setDetailsOpen(open); localStorage.setItem(detailsKey, open ? '1' : '0') }
  const tabs: { id: ListTab; label: string; dot?: TabDot }[] = [
    { id: 'all', label: 'Tutte' },
    { id: 'queue', label: `Coda${queueCount ? ` (${queueCount})` : ''}`, dot: 'gray' },
    { id: 'mine', label: 'Le mie', dot: 'violet' },
    { id: 'Assigned', label: 'Aperte', dot: 'blue' },
    { id: 'WaitingOnCustomer', label: 'In attesa del cliente', dot: 'yellow' },
    { id: 'Resolved', label: 'Risolte', dot: 'green' },
  ]
  const newTicketButton = mailboxes.length > 0 && (
    <Button variant="outline" onClick={() => setNewTicket(true)}><RiMailAddLine aria-hidden /> Nuovo ticket email</Button>
  )

  return (
    <div className="flex h-[calc(100dvh-24px)] min-h-0 gap-3">
      <aside aria-label="Conversazioni"
        className={cn('flex min-h-0 w-full flex-col overflow-hidden rounded-2xl border bg-card lg:w-[330px] lg:shrink-0', selected && 'hidden lg:flex')}>
        <div className="flex items-center gap-2 px-4 pt-4 pb-2.5">
          <MobileMenuButton onOpen={openMenu} />
          <h1 className="flex-1 font-sans text-[20px] leading-7 font-medium">Conversazioni</h1>
          {permission === 'default' && (
            <IconButton label="Attiva gli avvisi sul computer" onClick={() => void Notification.requestPermission().then(setPermission)}>
              <RiNotification3Line aria-hidden />
            </IconButton>
          )}
          {mailboxes.length > 0 && <IconButton label="Nuovo ticket email" onClick={() => setNewTicket(true)}><RiMailAddLine aria-hidden /></IconButton>}
          <Link to="/amministrazione/assistenza" aria-label="Configurazione dell'assistenza" title="Configurazione dell'assistenza"
            className="inline-flex size-8 items-center justify-center rounded-[10px] border bg-white text-foreground hover:bg-[#eef3fb]">
            <RiSettings3Line className="size-4" aria-hidden />
          </Link>
        </div>
        <div className="flex items-center gap-2 px-4">
          <SearchBox value={q} onChange={setQ} placeholder="Cerca" className="min-w-0 flex-1" />
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <IconButton size={38} label={channel === 'all' ? 'Filtra per canale' : `Canale: ${channelLabels[channel]}`} active={channel !== 'all'}>
                <RiFilter3Line aria-hidden />
              </IconButton>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuLabel>Canale</DropdownMenuLabel>
              <DropdownMenuRadioGroup value={channel} onValueChange={(v) => setChannel(v as Channel | 'all')}>
                <DropdownMenuRadioItem value="all">Tutti i canali</DropdownMenuRadioItem>
                {(Object.keys(channelLabels) as Channel[]).map((ch) => <DropdownMenuRadioItem key={ch} value={ch}>{channelLabels[ch]}</DropdownMenuRadioItem>)}
              </DropdownMenuRadioGroup>
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
        <div className="flex items-center gap-1.5 border-b border-line px-4 py-3">
          <div ref={tabsRef} role="tablist" aria-label="Vista" className="flex min-w-0 flex-1 gap-1.5 overflow-x-auto [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
            {tabs.map((t) => (
              <Pill key={t.id} role="tab" selected={tab === t.id} dot={t.dot} onClick={() => setTab(t.id)}>{t.label}</Pill>
            ))}
          </div>
          <IconButton size={28} outline={false} label="Altre schede" onClick={() => tabsRef.current?.scrollBy({ left: 160, behavior: 'smooth' })}>
            <RiArrowRightSLine aria-hidden />
          </IconButton>
        </div>
        {!connected && <p role="status" className="border-b border-line bg-[#fff8e6] px-4 py-1.5 text-[12px] text-title">Aggiornamento in tempo reale non attivo: riconnessione in corso…</p>}
        <ul className="min-h-0 flex-1 overflow-y-auto">
          {list.isPending ? <ListMessage>Caricamento…</ListMessage>
            : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
              : items.length === 0 ? <ListMessage>{tab === 'queue' ? 'Nessuna conversazione in attesa.' : 'Nessuna conversazione.'}</ListMessage>
                : items.map((c) => <ConversationRow key={c.id} c={c} active={c.id === selected} />)}
          {list.hasNextPage && <li className="p-2"><Button variant="ghost" className="w-full" onClick={() => list.fetchNextPage()}>Mostra altre</Button></li>}
        </ul>
      </aside>
      {selected && !Number.isNaN(selected) ? (
        <div className="flex min-h-0 min-w-0 flex-1 gap-3">
          <ConversationPanel key={selected} id={selected} typingName={typing.find((t) => t.conversationId === selected)?.name}
            onTyping={() => notifyTyping(selected)} detailsOpen={detailsOpen} onDetails={toggleDetails} />
        </div>
      ) : (
        <section aria-label="Nessuna conversazione aperta" className="hidden min-h-0 min-w-0 flex-1 flex-col items-center justify-center gap-2.5 rounded-2xl border bg-card p-10 text-center lg:flex">
          <div className="flex size-[72px] items-center justify-center rounded-full bg-[#eef4ff] text-primary"><RiChat3Line className="size-6" aria-hidden /></div>
          <p className="mt-2 text-[17px] leading-6 font-medium text-title">Scegli una conversazione</p>
          <p className="max-w-[340px] text-[14px] leading-[22px] text-muted-foreground">
            Le nuove richieste arrivano nella Coda: prendine una in carico per rispondere al cliente.
          </p>
          {newTicketButton && <div className="mt-2">{newTicketButton}</div>}
        </section>
      )}
      {newTicket && mailboxes.length > 0 && (
        <NewTicketDialog mailboxes={mailboxes} onClose={() => setNewTicket(false)} onCreated={(id) => navigate(`/assistenza/${id}`)} />
      )}
    </div>
  )
}
