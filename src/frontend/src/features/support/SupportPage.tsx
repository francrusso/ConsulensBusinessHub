import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import {
  RiArrowLeftLine, RiCheckLine, RiCloseLine, RiLink, RiErrorWarningLine, RiFileTextLine, RiNotification3Line, RiSendPlane2Line, RiSettings3Line, RiTimerLine,
  RiUserReceived2Line, RiMailAddLine, RiMailCheckLine, RiMailLine, RiTaskLine, RiAddLine,
} from '@remixicon/react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { FilterTabs, ListMessage, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { FormError } from '@/features/admin/FormError'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { formatDateTime, useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { NewTaskDialog } from '@/features/tasks/NewTaskDialog'
import { formatDue, statusLabels as taskStatusLabels, useTasks } from '@/features/tasks/api'
import { MentionPicker } from '@/features/customers/Timeline'
import { ApiError, apiDelete, apiGet, apiPatch, apiPost, apiUpload, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import {
  channelLabels, slaKindLabels, statusLabels, supportKeys, unfilledVariables, useCannedResponses, useCategories, useConversation,
  useConversations, useMailboxes, useMessages, variableLabels, waited, workingTime,
  type Attachment, type ConversationSummary as Summary, type EmailDelivery, type ConversationDetail, type ConversationSummary, type LinkOption, type RenderedCannedResponse, type Sla, type Status, type SupportMessage, type View,
} from './api'
import { AttachButton, AttachmentList, DraftChips } from './Attachments'
import { useAttachmentDrafts } from './attachmentDrafts'
import { useSupportRealtime } from './useSupportRealtime'

const statusTone: Record<Status, 'neutral' | 'success' | 'danger' | 'primary'> = {
  New: 'danger', Assigned: 'primary', WaitingOnCustomer: 'neutral', Resolved: 'success', Closed: 'neutral',
}

const slaTone: Record<Sla['state'], string> = {
  Ok: 'text-muted-foreground', Warning: 'text-[#c2410c]', Breached: 'rounded bg-[#fde8e8] px-1.5 font-medium text-[#b42318]',
}

const slaTitle = (sla: Sla) =>
  `Obiettivo ${slaKindLabels[sla.kind]}: ${workingTime(sla.targetMinutes)} lavorativi · trascorsi ${workingTime(sla.elapsedMinutes)}` +
  (sla.state === 'Breached' ? ' (superato)' : '')

/** Time the customer has waited, coloured against the target (D-036): grey, orange from 75%, red when passed. */
function SlaBadge({ sla, long }: { sla: Sla; long?: boolean }) {
  return (
    <span className={cn('inline-flex shrink-0 items-center gap-1 text-[12px]', slaTone[sla.state])} title={slaTitle(sla)}>
      {long && <RiTimerLine size={14} aria-hidden />}
      {long ? slaTitle(sla) : workingTime(sla.elapsedMinutes)}
      {!long && <span className="sr-only"> — {slaTitle(sla)}</span>}
    </span>
  )
}

function ConversationRow({ c, active }: { c: ConversationSummary; active: boolean }) {
  return (
    <li>
      <Link to={`/assistenza/${c.id}`} aria-current={active ? 'page' : undefined}
        className={cn('block border-b border-[#edf2f8] px-4 py-3 hover:bg-[#f7fbff]', active && 'bg-[#eaf3ff] hover:bg-[#eaf3ff]')}>
        <div className="flex items-center gap-2">
          <span className="min-w-0 flex-1 truncate text-[15px] font-medium text-title">{c.requesterName}</span>
          {c.sla ? <SlaBadge sla={c.sla} />
            : c.waitingSince && <span className="shrink-0 text-[12px] text-muted-foreground" title="Il cliente attende da">{waited(c.waitingSince)}</span>}
        </div>
        <p className="mt-0.5 line-clamp-2 text-[14px] text-foreground">{c.lastMessagePreview ?? c.subject ?? '—'}</p>
        <div className="mt-1.5 flex flex-wrap items-center gap-1.5 text-[12px] text-muted-foreground">
          <span>#{c.id}</span><span>·</span><span>{channelLabels[c.channel]}</span>
          {c.assigneeName && <><span>·</span><span>{c.assigneeName}</span></>}
          <StatusChip tone={statusTone[c.status]}>{statusLabels[c.status]}</StatusChip>
        </div>
      </Link>
    </li>
  )
}

const uploadAttachment = (file: File) => apiUpload<Attachment>('/support/attachments', file)

function MessageBubble({ m, names }: { m: SupportMessage; names: Map<string, string> }) {
  if (m.kind === 'System')
    return <li className="mx-auto max-w-[80%] rounded-md bg-[#f4f7fb] px-3 py-2 text-center text-[13px] text-muted-foreground">{m.body}</li>
  const note = m.kind === 'InternalNote'
  const fromCustomer = m.kind === 'Customer'
  return (
    <li className={cn('flex max-w-[85%] flex-col gap-1', fromCustomer ? 'self-start' : 'self-end items-end')}>
      <span className="text-[12px] text-muted-foreground">
        {fromCustomer ? 'Cliente' : m.authorName ?? 'Personale'}{note && ' · nota interna, il cliente non la vede'} · {formatDateTime(m.createdAt)}
      </span>
      <div className={cn('rounded-lg px-3.5 py-2.5 text-[15px] whitespace-pre-wrap break-words', !m.body && 'hidden',
        fromCustomer && 'bg-[#f4f7fb] text-title', m.kind === 'Agent' && 'bg-primary text-primary-foreground',
        note && 'border border-[#f5d48a] bg-[#fff8e6] text-title')}>
        {m.body}
      </div>
      <AttachmentList files={m.attachments ?? []} alignEnd={!fromCustomer} />
      {m.email && <EmailState email={m.email} />}
      {m.mentions.length > 0 && <span className="text-[12px] text-[#4b72ab]">{m.mentions.map((id) => `@${names.get(id) ?? '…'}`).join(' ')}</span>}
    </li>
  )
}

/** What happened to the email of a staff reply (API_SPECIFICATION §6, D-093). */
function EmailState({ email }: { email: EmailDelivery }) {
  const text = {
    Pending: email.reason === 'UnreadChat' ? 'Arriva anche via email se il cliente non la legge in chat entro 2 minuti' : `Email in invio a ${email.toAddress}`,
    Sent: `Inviata via email a ${email.toAddress}${email.sentAt ? ` · ${formatDateTime(email.sentAt)}` : ''}`,
    Failed: `Email non inviata${email.error ? `: ${email.error}` : ''}`,
    Cancelled: email.reason === 'UnreadChat' ? 'Letta in chat: email non necessaria' : 'Email annullata',
  }[email.status]
  const Icon = email.status === 'Failed' ? RiErrorWarningLine : email.status === 'Sent' ? RiMailCheckLine : RiMailLine
  return (
    <span className={cn('inline-flex items-center gap-1 text-[12px]', email.status === 'Failed' ? 'text-danger-foreground' : 'text-muted-foreground')}>
      <Icon size={14} aria-hidden /> {text}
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
          className="h-9 w-full rounded-md border bg-white px-3 text-[14px] outline-none focus-visible:ring-2 focus-visible:ring-ring" />
        <ul className="-mx-2 max-h-[50vh] overflow-y-auto">
          {list.isPending ? <ListMessage>Caricamento…</ListMessage>
            : items.length === 0 ? <ListMessage>{text ? 'Nessuna risposta corrisponde alla ricerca.' : <>Nessuna risposta predefinita: si creano in <Link className="text-primary hover:underline" to="/amministrazione/assistenza">Configurazione assistenza</Link>.</>}</ListMessage>
              : items.map((r) => (
                <li key={r.id}>
                  <button type="button" disabled={render.isPending} onClick={() => render.mutate(r.id)}
                    className="block w-full rounded-md px-2 py-2 text-left hover:bg-[#f0f7ff] disabled:opacity-60">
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
  if (closed) return <p className="border-t px-5 py-4 text-[14px] text-muted-foreground">Conversazione chiusa: se il cliente scrive di nuovo si apre un nuovo ticket collegato.</p>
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
    <form className={cn('grid gap-2 border-t px-5 py-4', note && 'bg-[#fffcf2]')}
      onSubmit={(e) => { e.preventDefault(); submit() }}>
      <FilterTabs label="Tipo di messaggio" value={mode} onChange={setMode}
        tabs={[{ id: 'reply', label: 'Rispondi al cliente' }, { id: 'note', label: 'Nota interna' }]} />
      <textarea value={text} rows={3} maxLength={20000} aria-label={note ? 'Nota interna' : 'Risposta al cliente'}
        placeholder={note ? 'Nota interna: il cliente non la vede mai' : 'Scrivi la risposta… (Ctrl+Invio per inviare)'}
        className="w-full resize-y rounded-md border bg-white px-3 py-2 text-[15px] outline-none focus-visible:ring-2 focus-visible:ring-ring"
        onChange={(e) => { setText(e.target.value); if (!note) onTyping() }}
        onKeyDown={(e) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); submit() } }} />
      {unfilled.length > 0 && (
        <p role="status" className="flex items-center gap-1.5 text-[13px] text-[#c2410c]">
          <RiErrorWarningLine size={15} aria-hidden />
          Nel testo restano {unfilled.map((v) => `{${v}}`).join(', ')}: il dato non è disponibile, scrivilo tu prima di inviare.
        </p>
      )}
      <DraftChips drafts={files.drafts} onRemove={files.remove} />
      {files.problems && <p role="status" className="text-[13px] text-[#b42318]">Togli i file segnati in rosso per poter inviare.</p>}
      <div className="flex flex-wrap items-center gap-2">
        <AttachButton onFiles={files.add} />
        <Button type="button" variant="outline" size="sm" onClick={() => setPicking(true)}>
          <RiFileTextLine aria-hidden /> Risposte predefinite
        </Button>
        {note && <MentionPicker selected={mentions} onChange={setMentions} />}
        <Button type="submit" className="ml-auto" disabled={!canSend || send.isPending}>
          <RiSendPlane2Line aria-hidden /> {note ? 'Aggiungi nota' : 'Invia'}
        </Button>
      </div>
      {picking && <CannedPicker conversationId={conversationId} onPick={insert} onClose={() => setPicking(false)} />}
      <ConfirmDialog open={confirmUnfilled} onOpenChange={setConfirmUnfilled} title="Inviare con dati mancanti?"
        description={`Il cliente riceverebbe il testo con ${unfilled.map((v) => `{${v}}`).join(', ')} non sostituiti.`}
        confirmLabel="Invia comunque" pending={send.isPending}
        onConfirm={() => { setConfirmUnfilled(false); send.mutate() }} />
    </form>
  )
}

function ConversationPanel({ id, typingName, onTyping }: { id: number; typingName?: string; onTyping: () => void }) {
  const detail = useConversation(id)
  const messages = useMessages(id)
  const categories = useCategories()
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

  if (detail.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (detail.isError) return <ListMessage error>{errorMessage(detail.error)}</ListMessage>
  const c = detail.data.conversation
  const closed = c.status === 'Closed'
  const mine = c.assigneeStaffUserId === me?.id

  return (
    <section aria-label={`Conversazione #${c.id}`} className="flex min-h-0 flex-1 flex-col">
      <header className="grid gap-2 border-b px-5 py-3">
        <div className="flex flex-wrap items-center gap-2">
          <Link to="/assistenza" className="text-muted-foreground lg:hidden" aria-label="Torna alla coda"><RiArrowLeftLine /></Link>
          <h2 className="text-[18px] font-medium text-title">{c.requesterName}</h2>
          <StatusChip tone={statusTone[c.status]}>{statusLabels[c.status]}</StatusChip>
          <span className="text-[13px] text-muted-foreground">
            #{c.id} · {channelLabels[c.channel]}{c.requesterEmail && ` · ${c.requesterEmail}`}{detail.data.mailboxAddress && ` · casella ${detail.data.mailboxAddress}`}
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-2 text-[13px]">
          {c.customerId
            ? <Link to={`/clienti/${c.customerId}`} className="text-primary hover:underline">Apri la scheda cliente</Link>
            : <span className="text-muted-foreground">Non collegato a un cliente</span>}
          {c.customerId && !c.identityVerified && (
            <span className="inline-flex items-center gap-1 text-[#c2410c]"><RiErrorWarningLine size={15} aria-hidden /> identità non verificata (abbinata per email)</span>
          )}
          {c.sla && <SlaBadge sla={c.sla} long />}
          {c.rating && <span className="text-muted-foreground">Voto del cliente: {c.rating}/5{detail.data.ratingComment && ` — “${detail.data.ratingComment}”`}</span>}
        </div>
        <LinksRow detail={detail.data} canLink={!!me && (me.isSuperAdmin || me.permissions.includes('customers.taxProfile'))} onChanged={refresh} />
        <TicketTasksRow conversationId={c.id} subject={c.subject} closed={closed} />
        {!closed && (
          <div className="flex flex-wrap items-center gap-2">
            {!mine && (
              <Button size="sm" variant="outline" disabled={take.isPending} onClick={() => take.mutate(false)}>
                <RiUserReceived2Line aria-hidden /> Prendi in carico
              </Button>
            )}
            {c.status === 'Resolved'
              ? <Button size="sm" variant="outline" disabled={update.isPending} onClick={() => update.mutate({ status: 'open' })}>Riapri</Button>
              : <Button size="sm" variant="outline" disabled={update.isPending} onClick={() => update.mutate({ status: 'resolved' })}><RiCheckLine aria-hidden /> Segna come risolta</Button>}
            <Select value={c.categoryId ?? 'none'} onValueChange={(v) => update.mutate({ classification: { categoryId: v === 'none' ? null : v, subject: c.subject } })}>
              <SelectTrigger size="sm" className="w-56" aria-label="Categoria"><SelectValue placeholder="Categoria" /></SelectTrigger>
              <SelectContent>
                <SelectItem value="none">Senza categoria</SelectItem>
                {(categories.data ?? []).filter((x) => x.isActive).map((x) => <SelectItem key={x.id} value={x.id}>{x.name}</SelectItem>)}
              </SelectContent>
            </Select>
            <Select value={c.assigneeStaffUserId ?? 'none'}
              onValueChange={(v) => update.mutate({ assignee: { staffUserId: v === 'none' ? null : v, microTeamId: c.assigneeMicroTeamId } })}>
              <SelectTrigger size="sm" className="w-48" aria-label="Assegnata a"><SelectValue placeholder="Assegna" /></SelectTrigger>
              <SelectContent>
                <SelectItem value="none">Nessuno (in coda)</SelectItem>
                {staff.filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
              </SelectContent>
            </Select>
          </div>
        )}
      </header>
      <ol className="flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto px-5 py-4">
        {messages.isPending && <ListMessage>Caricamento…</ListMessage>}
        {messages.data?.items.map((m) => <MessageBubble key={m.id} m={m} names={names} />)}
        {typingName && <li className="self-end text-[13px] text-muted-foreground">{typingName} sta rispondendo…</li>}
        <li ref={bottom} aria-hidden />
      </ol>
      <Composer conversationId={c.id} closed={closed} onTyping={onTyping} />
    </section>
  )
}

/**
 * Tasks opened from this ticket (REQ-SUP-006, D-034): only when there is work with a deadline. The task inherits the ticket's
 * customer; the row lists the open and done ones so the operator sees what is already planned.
 */
function TicketTasksRow({ conversationId, subject, closed }: { conversationId: number; subject: string | null; closed: boolean }) {
  const canRead = useCan('tasks.read')
  const canWrite = useCan('tasks.write')
  const [open, setOpen] = useState(false)
  const tasks = useTasks({ assignee: 'anyone', status: 'all', conversationId })
  if (!canRead) return null
  const items = tasks.data?.items ?? []
  if (items.length === 0 && (!canWrite || closed)) return null
  return (
    <div className="flex flex-wrap items-center gap-2 text-[13px]">
      <span className="text-muted-foreground">Attività:</span>
      {tasks.isPending && <span className="text-muted-foreground">…</span>}
      {!tasks.isPending && items.length === 0 && <span className="text-muted-foreground">nessuna</span>}
      {items.map((t) => (
        <Link key={t.id} to={`/attivita/${t.id}`} title={`${taskStatusLabels[t.status]}${t.dueDate ? ` · ${formatDue(t)}` : ''}`}
          className={cn('inline-flex items-center gap-1 rounded-full border py-0.5 px-2.5 hover:bg-muted',
            t.status === 'Done' ? 'text-muted-foreground line-through' : t.overdue ? 'border-[#f3b4b4] text-[#b42318]' : 'text-title')}>
          <RiTaskLine size={14} aria-hidden /> {t.title}
        </Link>
      ))}
      {canWrite && !closed && (
        <Button size="sm" variant="ghost" className="h-7 px-2" onClick={() => setOpen(true)}><RiAddLine aria-hidden /> Crea attività</Button>
      )}
      {open && <NewTaskDialog conversationId={conversationId} defaultTitle={subject ?? ''} onClose={() => setOpen(false)} />}
    </div>
  )
}

/**
 * Links of the conversation (REQ-SUP-008, D-110): today the delegations of the linked customer. Choosing one shows tax data, so it
 * needs the tax-profile permission; the chips (a copy of the label taken when linking) are visible to everyone in support.
 */
function LinksRow({ detail, canLink, onChanged }: { detail: ConversationDetail; canLink: boolean; onChanged: () => void }) {
  const c = detail.conversation
  const [open, setOpen] = useState(false)
  const [removing, setRemoving] = useState<{ id: string; label: string } | null>(null)
  const remove = useMutation({
    mutationFn: (linkId: string) => apiDelete(`/support/conversations/${c.id}/links/${linkId}`, c.version),
    onSuccess: () => { toast.success('Collegamento rimosso'); onChanged() },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const linkable = canLink && !!c.customerId && c.status !== 'Closed'
  if (detail.links.length === 0 && !linkable) return null
  return (
    <div className="flex flex-wrap items-center gap-2 text-[13px]">
      <span className="text-muted-foreground">Collegamenti:</span>
      {detail.links.length === 0 && <span className="text-muted-foreground">nessuno</span>}
      {detail.links.map((l) => (
        <span key={l.id} className="inline-flex items-center gap-1 rounded-full border bg-[#f7fbff] py-0.5 pr-1 pl-2.5 text-title"
          title={`Collegata da ${l.createdBy ?? 'un operatore'} il ${formatDateTime(l.createdAt)}`}>
          <RiLink size={14} aria-hidden className="text-muted-foreground" /> {l.label}
          <button type="button" aria-label={`Scollega ${l.label}`} onClick={() => setRemoving({ id: l.id, label: l.label })}
            className="grid size-5 place-items-center rounded-full text-muted-foreground hover:bg-white hover:text-title">
            <RiCloseLine size={14} aria-hidden />
          </button>
        </span>
      ))}
      {linkable && (
        <Button size="sm" variant="ghost" className="h-7 px-2" onClick={() => setOpen(true)}><RiLink aria-hidden /> Collega delega</Button>
      )}
      {open && <LinkDelegationDialog conversationId={c.id} onClose={() => setOpen(false)} onLinked={onChanged} />}
      <ConfirmDialog open={removing !== null} onOpenChange={(o) => !o && setRemoving(null)} title="Scollegare la delega?"
        description={removing ? `“${removing.label}” non sarà più collegata a questa conversazione. Resta traccia nella cronologia.` : ''}
        confirmLabel="Scollega" onConfirm={() => { if (removing) remove.mutate(removing.id); setRemoving(null) }} />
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
                    <li key={o.targetId} className="flex items-center gap-3 rounded-md border px-3 py-2">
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

/** Assistenza (Fase 2, REQ-SUP-002…005, 017, 018): shared queue on the left, the conversation on the right. */
/** New ticket written by the staff and sent by email (REQ-SUP-001): only when a mailbox can send. */
function NewTicketButton({ onCreated }: { onCreated: (id: number) => void }) {
  const mailboxes = useMailboxes()
  const [open, setOpen] = useState(false)
  const usable = (mailboxes.data?.items ?? []).filter((m) => m.isActive && m.isAuthorized)
  if (usable.length === 0) return null
  return (
    <>
      <Button variant="outline" size="sm" onClick={() => setOpen(true)}><RiMailAddLine aria-hidden /> Nuovo ticket email</Button>
      {open && <NewTicketDialog mailboxes={usable} onClose={() => setOpen(false)} onCreated={onCreated} />}
    </>
  )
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
              className="w-full resize-y rounded-md border bg-white px-3 py-2 text-[15px] outline-none focus-visible:ring-2 focus-visible:ring-ring" />
          </div>
          <FormError error={create.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={create.isPending}><RiSendPlane2Line aria-hidden /> Invia</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function SupportPage() {
  const { conversationId } = useParams()
  const selected = conversationId ? Number(conversationId) : null
  const [view, setView] = useState<View>('queue')
  const [q, setQ] = useState('')
  const list = useConversations(view, q)
  const queue = useConversations('queue', '')
  const { typing, connected, notifyTyping } = useSupportRealtime(true)
  const navigate = useNavigate()
  const [permission, setPermission] = useState(() => ('Notification' in window ? Notification.permission : 'denied'))
  const items = list.data?.pages.flatMap((p) => p.items) ?? []
  const queueCount = queue.data?.pages[0]?.items.length

  useEffect(() => {
    if (selected !== null && Number.isNaN(selected)) navigate('/assistenza', { replace: true })
  }, [selected, navigate])

  return (
    <div className="flex h-[100dvh] min-h-0 flex-col">
      <PageHeader title="Assistenza" count={queueCount} actions={<>
        {permission === 'default' && (
          <Button variant="outline" size="sm" onClick={() => void Notification.requestPermission().then(setPermission)}>
            <RiNotification3Line aria-hidden /> Attiva avvisi
          </Button>
        )}
        <NewTicketButton onCreated={(id) => navigate(`/assistenza/${id}`)} />
        <Button variant="ghost" size="sm" asChild>
          <Link to="/amministrazione/assistenza"><RiSettings3Line aria-hidden /> Configurazione</Link>
        </Button>
      </>} />
      {!connected && <p role="status" className="border-b bg-[#fff8e6] px-5 py-1.5 text-[13px] text-title">Aggiornamento in tempo reale non attivo: riconnessione in corso…</p>}
      <div className="flex min-h-0 flex-1">
        <aside aria-label="Conversazioni" className={cn('flex min-h-0 w-full flex-col border-r lg:w-[380px] lg:shrink-0', selected && 'hidden lg:flex')}>
          <FilterTabs label="Vista" value={view} onChange={setView}
            tabs={[{ id: 'queue', label: `Coda${queueCount ? ` (${queueCount})` : ''}` }, { id: 'mine', label: 'Le mie' }, { id: 'all', label: 'Tutte' }]} />
          <div className="border-b px-4 py-2">
            <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Nome, email, oggetto o #numero" aria-label="Cerca nelle conversazioni"
              className="h-9 w-full rounded-md border bg-white px-3 text-[14px] outline-none focus-visible:ring-2 focus-visible:ring-ring" />
          </div>
          <ul className="min-h-0 flex-1 overflow-y-auto">
            {list.isPending ? <ListMessage>Caricamento…</ListMessage>
              : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
                : items.length === 0 ? <ListMessage>{view === 'queue' ? 'Nessuna conversazione in attesa.' : 'Nessuna conversazione.'}</ListMessage>
                  : items.map((c) => <ConversationRow key={c.id} c={c} active={c.id === selected} />)}
          </ul>
          {list.hasNextPage && <Button variant="ghost" className="m-2" onClick={() => list.fetchNextPage()}>Mostra altre</Button>}
        </aside>
        <div className={cn('flex min-h-0 flex-1 flex-col', !selected && 'hidden lg:flex')}>
          {selected && !Number.isNaN(selected)
            ? <ConversationPanel key={selected} id={selected} typingName={typing.find((t) => t.conversationId === selected)?.name}
                onTyping={() => notifyTyping(selected)} />
            : <ListMessage>Scegli una conversazione dalla coda.</ListMessage>}
        </div>
      </div>
    </div>
  )
}

