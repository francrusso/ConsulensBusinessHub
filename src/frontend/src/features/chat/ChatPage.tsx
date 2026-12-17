import { Fragment, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import {
  RiAddLine, RiArrowLeftLine, RiGlobalLine, RiAttachment2, RiChat3Line, RiCloseLine, RiDeleteBinLine, RiEditLine, RiHashtag, RiLock2Line, RiMore2Fill, RiNotificationOffLine,
  RiFolder3Line, RiPushpinLine, RiSearchLine, RiSendPlane2Line, RiTaskLine, RiUserAddLine,
} from '@remixicon/react'
import { toast } from 'sonner'
import { ListMessage } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { MobileMenuButton } from '@/app/AppShell'
import { useOpenMobileMenu } from '@/app/MobileMenu'
import { Avatar } from '@/features/customers/Avatar'
import { useProjects, useSpaces } from '@/features/projects/api'
import { staffColor } from '@/features/tasks/staffColor'
import { apiDelete, apiGet, apiPatch, apiPost, apiPut, apiUpload, errorMessage } from '@/lib/api'
import {
  type ChatAttachment, type ChatChannel, type ChatMessage, type ChatPerson, chatKeys, channelTitle, formatSize, fromMarkup, toMarkup, useBrowseChannels,
  useChannels, useChatSearch, useMessages, usePins, useThread,
} from './api'
import { useChatRealtime } from './useChatRealtime'

/*
 * Internal chat (REQ-PRJ-301…306, D-146): channels of spaces and projects, free channels, direct messages; in real time.
 * Private and direct conversations are read only by their members: the server checks it, the page only shows what it gets.
 */

const REACTIONS = ['👍', '❤️', '😂', '🎉', '👀', '✅']

function useInvalidateChat() {
  const queryClient = useQueryClient()
  return () => void queryClient.invalidateQueries({ queryKey: chatKeys.all })
}

function ChannelIcon({ c, spaceColor }: { c: ChatChannel; spaceColor?: string | null }) {
  if (c.kind === 'Space') {
    return (
      <span aria-hidden className="flex size-[18px] shrink-0 items-center justify-center rounded-[5px] text-white" style={{ backgroundColor: spaceColor || '#2f6fdf' }}>
        <RiFolder3Line className="size-3" />
      </span>
    )
  }
  if (c.kind === 'Direct') return <RiChat3Line className="size-4 shrink-0" aria-hidden />
  if (c.kind === 'General') return <RiGlobalLine className="size-4 shrink-0" aria-hidden />
  if (c.isPrivate) return <RiLock2Line className="size-4 shrink-0" aria-hidden />
  return <RiHashtag className="size-4 shrink-0" aria-hidden />
}

export function ChatPage() {
  const { channelId } = useParams()
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const me = useCurrentUser().data
  const channels = useChannels()
  const spaces = useSpaces()
  const openMenu = useOpenMobileMenu()
  const spaceColors = useMemo(() => new Map((spaces.data ?? []).map((sp) => [sp.id, sp.color])), [spaces.data])
  const { typing, sendTyping } = useChatRealtime(true)
  const [dialog, setDialog] = useState<'free' | 'direct' | 'browse' | null>(null)
  const [search, setSearch] = useState('')
  const [thread, setThread] = useState<{ channelId: string; id: number } | null>(null)
  const threadOf = thread && thread.channelId === channelId ? thread.id : null
  const setThreadOf = (id: number | null) => setThread(id && channelId ? { channelId, id } : null)

  // "/chat?project=12": the project's channel, created and joined on first use.
  const projectParam = params.get('project')
  useEffect(() => {
    if (!projectParam) return
    void apiGet<ChatChannel>(`/chat/projects/${projectParam}`).then((c) => navigate(`/chat/${c.id}`, { replace: true }))
      .catch((e) => toast.error(errorMessage(e)))
  }, [projectParam, navigate])

  const list = useMemo(() => channels.data ?? [], [channels.data])
  const current = list.find((c) => c.id === channelId)
  useEffect(() => { if (!channelId && !projectParam && list.length > 0 && window.matchMedia('(min-width: 768px)').matches) navigate(`/chat/${list[0].id}`, { replace: true }) }, [channelId, projectParam, list, navigate])

  const groups: [string, ChatChannel[]][] = [
    ['Tutta Consulens', list.filter((c) => c.kind === 'General')],
    ['Spazi', list.filter((c) => c.kind === 'Space')],
    ['Progetti', list.filter((c) => c.kind === 'Project')],
    ['Canali', list.filter((c) => c.kind === 'Free')],
    ['Messaggi diretti', list.filter((c) => c.kind === 'Direct')],
  ]

  return (
    <div className="relative flex h-[calc(100vh-24px)] min-h-[480px] gap-3">
      <aside className={`${channelId ? 'hidden md:flex' : 'flex'} w-full shrink-0 flex-col overflow-hidden rounded-2xl border bg-card md:w-64`}>
        <div className="flex items-center gap-2 border-b border-line p-3">
          <MobileMenuButton onOpen={openMenu} />
          <h1 className="flex-1 font-sans text-[18px] leading-[27px] font-medium text-title">Chat</h1>
          <DropdownMenu>
            <DropdownMenuTrigger aria-label="Nuova conversazione" className="flex size-8 items-center justify-center rounded-[7px] text-title hover:bg-accent"><RiAddLine className="size-5" /></DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuItem onSelect={() => setDialog('direct')}>Messaggio diretto</DropdownMenuItem>
              <DropdownMenuItem onSelect={() => setDialog('free')}>Nuovo canale</DropdownMenuItem>
              <DropdownMenuItem onSelect={() => setDialog('browse')}>Sfoglia i canali</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
        <div className="px-3 pt-3">
          <div className="relative">
            <RiSearchLine className="absolute top-2.5 left-2.5 size-4 text-muted-foreground" aria-hidden />
            <Input aria-label="Cerca nei messaggi" placeholder="Cerca nei messaggi" value={search} onChange={(e) => setSearch(e.target.value)} className="h-9 rounded-[15px] pl-8 text-[14px]" />
          </div>
        </div>
        <nav aria-label="Conversazioni" className="flex-1 overflow-y-auto px-2 py-3">
          {channels.isPending && <p className="px-2 text-sm text-muted-foreground">Caricamento…</p>}
          {groups.map(([title, items]) => items.length > 0 && (
            <div key={title} className="mb-3">
              <p className="px-2 pb-1 text-[12px] leading-[18px] font-medium tracking-[.06em] text-subtle uppercase">{title}</p>
              {items.map((c) => (
                <Link key={c.id} to={`/chat/${c.id}`} aria-current={c.id === channelId ? 'page' : undefined}
                  className={`flex h-8 items-center gap-2 rounded-[7px] px-2 text-[14px] no-underline ${c.id === channelId ? 'bg-card font-medium text-title shadow-[0_1px_3px_rgba(29,45,68,.12)]' : 'text-foreground hover:bg-[#f1f5fb]'}`}>
                  <ChannelIcon c={c} spaceColor={c.spaceId ? spaceColors.get(c.spaceId) : null} />
                  <span className={`flex-1 truncate ${c.unread > 0 && !c.muted ? 'font-semibold text-title' : ''}`}>{channelTitle(c, me?.id)}</span>
                  {c.muted && <RiNotificationOffLine className="size-3.5 text-muted-foreground" aria-label="Silenziato" />}
                  {c.unread > 0 && (!c.muted || c.mentioned) && (
                    <span className={`rounded-full px-1.5 text-[11px] font-medium text-white ${c.mentioned ? 'bg-danger-foreground' : 'bg-primary'}`}>{c.mentioned ? '@' : ''}{c.unread}</span>
                  )}
                </Link>
              ))}
            </div>
          ))}
          {!channels.isPending && list.length === 0 && <p className="px-2 text-sm text-muted-foreground">Nessuna conversazione: inizia un messaggio diretto o sfoglia i canali.</p>}
        </nav>
      </aside>

      <section className={`${channelId ? 'flex' : 'hidden md:flex'} min-w-0 flex-1 flex-col overflow-hidden rounded-2xl border bg-card`}>
        {search.trim().length >= 2 ? <SearchResults q={search} onPick={() => setSearch('')} />
          : current ? <ChannelView key={current.id} channel={current} typing={typing.filter((t) => t.channelId === current.id)} onTyping={() => sendTyping(current.id)}
            onThread={setThreadOf} spaceColor={current.spaceId ? spaceColors.get(current.spaceId) : null} />
            : channelId && !channels.isPending ? <ListMessage>Conversazione non trovata o non accessibile.</ListMessage>
              : <ListMessage>Scegli una conversazione.</ListMessage>}
      </section>

      {current && threadOf && search.trim().length < 2 && (
        <ThreadPanel channel={current} parentId={threadOf} onClose={() => setThreadOf(null)} onTyping={() => sendTyping(current.id)} />
      )}

      {dialog === 'direct' && <DirectDialog onClose={() => setDialog(null)} />}
      {dialog === 'free' && <NewChannelDialog onClose={() => setDialog(null)} />}
      {dialog === 'browse' && <BrowseDialog onClose={() => setDialog(null)} />}
    </div>
  )
}

function SearchResults({ q, onPick }: { q: string; onPick: () => void }) {
  const results = useChatSearch(q)
  const people = usePeopleMap()
  return (
    <div className="flex-1 overflow-y-auto p-5">
      <h2 className="mb-3 font-sans text-[16px] font-medium text-title">Risultati per “{q}”</h2>
      {results.isPending ? <p className="text-sm text-muted-foreground">Ricerca…</p>
        : (results.data ?? []).length === 0 ? <p className="text-sm text-muted-foreground">Nessun messaggio trovato nelle tue conversazioni.</p>
          : (results.data ?? []).map((h) => (
            <Link key={h.message.id} to={`/chat/${h.message.channelId}`} onClick={onPick} className="mb-2 block rounded-[12px] bg-[#f6f8fc] px-4 py-3 no-underline hover:bg-accent">
              <p className="text-[12px] text-muted-foreground">{h.channelName} · {h.message.author.name} · {new Date(h.message.createdAt).toLocaleString('it-IT')}</p>
              <p className="mt-1 line-clamp-2 text-sm text-foreground">{fromMarkup(h.message.body, people)}</p>
            </Link>
          ))}
    </div>
  )
}

function usePeopleMap() {
  const staff = useStaff()
  return useMemo(() => new Map((staff.data ?? []).map((s) => [s.id.toLowerCase(), s.displayName])), [staff.data])
}

/** Body as text: mentions as chips, http(s) links as links, never HTML (SECURITY §17.3). */
function MessageBody({ body, people, meId }: { body: string; people: Map<string, string>; meId?: string }) {
  const parts = body.split(/(<@[0-9a-fA-F-]{36}>|https?:\/\/[^\s<]+|@canale\b)/g)
  return (
    <p className="text-[14px] leading-[21px] break-words whitespace-pre-wrap text-title">
      {parts.map((part, i) => {
        const mention = /^<@([0-9a-fA-F-]{36})>$/.exec(part)
        if (mention) {
          const id = mention[1].toLowerCase()
          return <span key={i} className={`font-medium text-primary ${id === meId?.toLowerCase() ? 'rounded-[4px] bg-card/70 px-0.5' : ''}`}>@{people.get(id) ?? 'persona'}</span>
        }
        if (part === '@canale') return <span key={i} className="font-medium text-primary">@canale</span>
        if (/^https?:\/\//.test(part)) return <a key={i} href={part} target="_blank" rel="noopener noreferrer nofollow" className="text-primary underline">{part}</a>
        return <Fragment key={i}>{part}</Fragment>
      })}
    </p>
  )
}

function Attachments({ items }: { items: ChatAttachment[] }) {
  if (items.length === 0) return null
  return (
    <div className="mt-1 flex flex-wrap gap-2">
      {items.map((a) => a.scanStatus === 'Clean'
        ? <a key={a.id} href={`/api/v1/chat/attachments/${a.id}`} className="inline-flex items-center gap-1 rounded-[7px] border bg-card px-2 py-1 text-[13px] text-primary no-underline hover:bg-[#f7f9fc]">
            <RiAttachment2 className="size-3.5" aria-hidden />{a.fileName} <span className="text-muted-foreground">{formatSize(a.sizeBytes)}</span></a>
        : <span key={a.id} className="inline-flex items-center gap-1 rounded-[7px] border bg-card px-2 py-1 text-[13px] text-muted-foreground">
            <RiAttachment2 className="size-3.5" aria-hidden />{a.fileName} · {a.scanStatus === 'Pending' ? 'controllo antivirus…' : 'bloccato'}</span>)}
    </div>
  )
}

function MessageRow({ m, channel, people, onThread, inThread }: {
  m: ChatMessage; channel: ChatChannel; people: Map<string, string>; onThread?: (id: number) => void; inThread?: boolean
}) {
  const me = useCurrentUser().data
  const canTask = useCan('tasks.write')
  const invalidate = useInvalidateChat()
  const [editing, setEditing] = useState(false)
  const [text, setText] = useState('')
  const [toTask, setToTask] = useState(false)
  const mine = m.author.staffUserId === me?.id
  const run = useMutation({ mutationFn: (fn: () => Promise<unknown>) => fn(), onSuccess: invalidate, onError: (e) => toast.error(errorMessage(e)) })
  const react = (emoji: string, on: boolean) => run.mutate(() => on ? apiPut(`/chat/messages/${m.id}/reactions/${encodeURIComponent(emoji)}`, {}) : apiDelete(`/chat/messages/${m.id}/reactions/${encodeURIComponent(emoji)}`))

  const time = new Date(m.createdAt)
  if (m.deleted) return <div className={`text-[13px] text-muted-foreground italic ${mine ? 'text-right' : 'pl-[42px]'}`}>Messaggio eliminato</div>
  return (
    <div className={`group relative flex items-start gap-2.5 ${mine ? 'justify-end' : ''}`}>
      {!mine && <Avatar name={m.author.name} size={32} color={staffColor(m.author.name)} />}
      <div className={`flex max-w-[min(85%,600px)] min-w-0 flex-col gap-1 ${mine ? 'items-end' : 'items-start'}`}>
        {!mine && (
          <div className="flex items-center gap-1.5">
            <span className="text-[13px] font-medium text-title">{m.author.name}</span>
            {m.pinned && <RiPushpinLine className="size-3.5 text-muted-foreground" aria-label="Fissato" />}
          </div>
        )}
        {editing ? (
          <form className="flex w-[min(520px,70vw)] gap-2" onSubmit={(e) => {
            e.preventDefault()
            const picked = channel.members.length > 0 ? channel.members : [...people].map(([id, name]) => ({ staffUserId: id, name }))
            run.mutate(() => apiPatch(`/chat/messages/${m.id}`, { body: toMarkup(text, picked) }, m.version), { onSuccess: () => setEditing(false) })
          }}>
            <Input aria-label="Modifica il messaggio" value={text} onChange={(e) => setText(e.target.value)} autoFocus />
            <Button type="submit" size="sm" disabled={!text.trim() || run.isPending}>Salva</Button>
            <Button type="button" size="sm" variant="outline" onClick={() => setEditing(false)}>Annulla</Button>
          </form>
        ) : (
          <div className={`max-w-full px-3.5 py-2.5 ${mine ? 'rounded-[14px_4px_14px_14px] bg-accent' : 'rounded-[4px_14px_14px_14px] bg-[#f1f5fb]'}`}>
            <MessageBody body={m.body} people={people} meId={me?.id} />
            <Attachments items={m.attachments} />
          </div>
        )}
        {m.taskId && <Link to={`/attivita/${m.taskId}`} className="inline-flex items-center gap-1 text-[13px] text-primary"><RiTaskLine className="size-3.5" aria-hidden />Attività creata dal messaggio</Link>}
        {(m.reactions.length > 0 || (!inThread && m.replyCount > 0)) && (
          <div className="flex flex-wrap items-center gap-1">
            {m.reactions.map((r) => (
              <button key={r.emoji} type="button" onClick={() => react(r.emoji, !r.mine)} aria-pressed={r.mine}
                className={`rounded-full border px-1.5 text-[12px] ${r.mine ? 'border-primary bg-accent' : 'bg-card'}`}>{r.emoji} {r.count}</button>
            ))}
            {!inThread && m.replyCount > 0 && (
              <button type="button" onClick={() => onThread?.(m.id)} className="text-[13px] font-medium text-primary">{m.replyCount === 1 ? '1 risposta' : `${m.replyCount} risposte`}</button>
            )}
          </div>
        )}
        <p className="text-[11px] text-[#8b9fb9]">
          <time dateTime={m.createdAt} title={time.toLocaleString('it-IT')}>
            {inThread ? time.toLocaleString('it-IT', { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' }) : time.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' })}
          </time>
          {mine && ' · Tu'}
          {m.editedAt && ' · modificato'}
          {mine && m.pinned && ' · fissato'}
        </p>
      </div>
      {mine && <Avatar name={m.author.name} size={32} color={staffColor(m.author.name)} />}
      <div className={`absolute -top-3 ${mine ? 'right-12' : 'left-12'} hidden items-center gap-0.5 rounded-[7px] border bg-card p-0.5 shadow-sm group-focus-within:flex group-hover:flex`}>
        {REACTIONS.slice(0, 3).map((e) => <button key={e} type="button" aria-label={`Reagisci con ${e}`} onClick={() => react(e, true)} className="rounded px-1 hover:bg-muted">{e}</button>)}
        {!inThread && <button type="button" aria-label="Rispondi in un filo" onClick={() => onThread?.(m.id)} className="rounded p-1 hover:bg-muted"><RiChat3Line className="size-4" /></button>}
        <DropdownMenu>
          <DropdownMenuTrigger aria-label="Altre azioni" className="rounded p-1 hover:bg-muted"><RiMore2Fill className="size-4" /></DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            {REACTIONS.slice(3).map((e) => <DropdownMenuItem key={e} onSelect={() => react(e, true)}>Reagisci con {e}</DropdownMenuItem>)}
            {!inThread && <DropdownMenuItem onSelect={() => run.mutate(() => m.pinned ? apiDelete(`/chat/channels/${channel.id}/pins/${m.id}`) : apiPut(`/chat/channels/${channel.id}/pins/${m.id}`, {}))}>
              <RiPushpinLine aria-hidden /> {m.pinned ? 'Togli dai fissati' : 'Fissa nel canale'}</DropdownMenuItem>}
            {canTask && !m.taskId && <DropdownMenuItem onSelect={() => setToTask(true)}><RiTaskLine aria-hidden /> Trasforma in attività</DropdownMenuItem>}
            {mine && <DropdownMenuItem onSelect={() => { setText(fromMarkup(m.body, people)); setEditing(true) }}><RiEditLine aria-hidden /> Modifica</DropdownMenuItem>}
            {mine && <DropdownMenuItem onSelect={() => { if (window.confirm('Eliminare il messaggio?')) run.mutate(() => apiDelete(`/chat/messages/${m.id}`, m.version)) }}>
              <RiDeleteBinLine aria-hidden /> Elimina</DropdownMenuItem>}
          </DropdownMenuContent>
        </DropdownMenu>
      </div>
      {toTask && <ToTaskDialog message={m} channel={channel} people={people} onClose={() => setToTask(false)} />}
    </div>
  )
}

function ToTaskDialog({ message, channel, people, onClose }: { message: ChatMessage; channel: ChatChannel; people: Map<string, string>; onClose: () => void }) {
  const me = useCurrentUser().data
  const projects = useProjects(null, 'Active')
  const staff = useStaff()
  const invalidate = useInvalidateChat()
  const navigate = useNavigate()
  const [title, setTitle] = useState(fromMarkup(message.body, people).split('\n')[0].slice(0, 200))
  const [projectId, setProjectId] = useState(channel.projectId ? String(channel.projectId) : 'none')
  const [assignee, setAssignee] = useState(me?.id ?? '')
  const create = useMutation({
    mutationFn: () => apiPost<{ taskId: number }>(`/chat/messages/${message.id}/task`, {
      title, projectId: projectId === 'none' ? null : Number(projectId), assigneeStaffUserId: assignee || null,
    }),
    onSuccess: (r) => { invalidate(); toast.success('Attività creata.', { action: { label: 'Apri', onClick: () => navigate(`/attivita/${r.taskId}`) } }); onClose() },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Trasforma in attività</DialogTitle><DialogDescription>L'attività resta collegata al messaggio.</DialogDescription></DialogHeader>
        <div className="grid gap-3">
          <div className="grid gap-1.5"><Label htmlFor="tt-title">Titolo</Label><Input id="tt-title" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} /></div>
          <div className="grid gap-1.5"><Label>Progetto</Label>
            <Select value={projectId} onValueChange={setProjectId}>
              <SelectTrigger aria-label="Progetto"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="none">Nessun progetto</SelectItem>
                {(projects.data ?? []).map((p) => <SelectItem key={p.id} value={String(p.id)}>{p.name}</SelectItem>)}
              </SelectContent>
            </Select></div>
          <div className="grid gap-1.5"><Label>Responsabile</Label>
            <Select value={assignee} onValueChange={setAssignee}>
              <SelectTrigger aria-label="Responsabile"><SelectValue placeholder="Scegli" /></SelectTrigger>
              <SelectContent>{(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent>
            </Select></div>
        </div>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button onClick={() => create.mutate()} disabled={!title.trim() || create.isPending}>Crea attività</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Composer: "@" suggests people, files go through the antivirus before the message is sent (REQ-PRJ-303). */
function Composer({ channel, parentId, onTyping, placeholder }: { channel: ChatChannel; parentId?: number; onTyping: () => void; placeholder: string }) {
  const staff = useStaff()
  const invalidate = useInvalidateChat()
  const [text, setText] = useState('')
  const [picked, setPicked] = useState<ChatPerson[]>([])
  const [files, setFiles] = useState<ChatAttachment[]>([])
  const [uploading, setUploading] = useState(false)
  const fileInput = useRef<HTMLInputElement>(null)
  const box = useRef<HTMLTextAreaElement>(null)
  const people: ChatPerson[] = channel.members.length > 0 && (channel.kind === 'Direct' || channel.isPrivate)
    ? channel.members
    : (staff.data ?? []).filter((s) => s.isActive).map((s) => ({ staffUserId: s.id, name: s.displayName }))
  const query = /(?:^|\s)@([\p{L}' ]{0,20})$/u.exec(text)?.[1]
  const suggestions = query === undefined ? [] : [
    ...(channel.kind !== 'Direct' && 'canale'.startsWith(query.toLowerCase()) ? [{ staffUserId: 'canale', name: 'canale' }] : []),
    ...people.filter((p) => p.name.toLowerCase().startsWith(query.toLowerCase())),
  ].slice(0, 6)

  const send = useMutation({
    mutationFn: () => apiPost(`/chat/channels/${channel.id}/messages`, { body: toMarkup(text.trim(), picked), parentMessageId: parentId ?? null, attachmentIds: files.map((f) => f.id) },
      { idempotencyKey: crypto.randomUUID() }),
    onSuccess: () => { setText(''); setPicked([]); setFiles([]); invalidate() },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const pick = (p: ChatPerson) => {
    const next = text.replace(/@([\p{L}' ]{0,20})$/u, `@${p.name} `)
    setText(next)
    // Back to the text box, caret at the end, to go on typing.
    requestAnimationFrame(() => { box.current?.focus(); box.current?.setSelectionRange(next.length, next.length) })
    if (p.staffUserId !== 'canale') setPicked((all) => [...all.filter((x) => x.staffUserId !== p.staffUserId), p])
  }
  const upload = async (list: FileList | null) => {
    if (!list) return
    setUploading(true)
    try {
      for (const file of Array.from(list)) {
        if (file.size > 25 * 1024 * 1024) { toast.error(`${file.name}: supera i 25 MB.`); continue }
        const a = await apiUpload<{ id: string; fileName: string; sizeBytes: number; scanStatus: string }>('/chat/attachments', file)
        setFiles((all) => [...all, { id: a.id, fileName: a.fileName, sizeBytes: a.sizeBytes, scanStatus: a.scanStatus }])
      }
    } catch (e) { toast.error(errorMessage(e)) } finally { setUploading(false); if (fileInput.current) fileInput.current.value = '' }
  }

  if (channel.archived) return <p className="border-t border-line px-5 py-3 text-sm text-muted-foreground">Il canale è archiviato: si può solo leggere.</p>
  return (
    <form className="relative border-t border-line px-5 py-3" onSubmit={(e) => { e.preventDefault(); if (text.trim() || files.length) send.mutate() }}>
      {suggestions.length > 0 && (
        <ul role="listbox" aria-label="Persone da menzionare" className="absolute bottom-full left-5 mb-1 w-64 rounded-[9px] border bg-card p-1 shadow-md">
          {suggestions.map((p) => (
            <li key={p.staffUserId}><button type="button" role="option" aria-selected={false} onMouseDown={(e) => e.preventDefault()} onClick={() => pick(p)} className="w-full rounded-[6px] px-2 py-1 text-left text-sm hover:bg-[#e2edfc]">@{p.name}</button></li>
          ))}
        </ul>
      )}
      {files.length > 0 && (
        <div className="mb-2 flex flex-wrap gap-2">
          {files.map((f) => (
            <span key={f.id} className="inline-flex items-center gap-1 rounded-[7px] border px-2 py-0.5 text-[13px]">
              <RiAttachment2 className="size-3.5" aria-hidden />{f.fileName}
              <button type="button" aria-label={`Togli ${f.fileName}`} onClick={() => setFiles((all) => all.filter((x) => x.id !== f.id))}><RiCloseLine className="size-3.5" /></button>
            </span>
          ))}
        </div>
      )}
      <div className="flex items-end gap-2">
        <textarea ref={box} aria-label={placeholder} placeholder={placeholder} value={text} rows={Math.min(6, Math.max(1, text.split('\n').length))} maxLength={10000}
          onChange={(e) => { setText(e.target.value); onTyping() }}
          onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey && suggestions.length === 0) { e.preventDefault(); if (text.trim() || files.length) send.mutate() } }}
          className="min-h-9 flex-1 resize-none rounded-[9px] border bg-card px-3 py-2 text-[14px] leading-[21px] text-title outline-none placeholder:text-foreground/50 focus-visible:ring-2 focus-visible:ring-ring/40" />
        <input ref={fileInput} type="file" multiple className="hidden" onChange={(e) => void upload(e.target.files)} />
        <Button type="button" variant="outline" size="icon" aria-label="Allega file" disabled={uploading} onClick={() => fileInput.current?.click()}><RiAttachment2 /></Button>
        <Button type="submit" size="icon" aria-label="Invia" disabled={send.isPending || uploading || (!text.trim() && files.length === 0)}><RiSendPlane2Line /></Button>
      </div>
      <p className="pt-1 text-[12px] leading-[18px] text-muted-foreground">Invio per mandare, Maiusc+Invio per andare a capo.</p>
    </form>
  )
}

function TypingLine({ names }: { names: string[] }) {
  if (names.length === 0) return <div className="h-5" />
  return <p className="h-5 px-6 text-[12px] text-muted-foreground">{names.join(', ')} {names.length === 1 ? 'sta scrivendo…' : 'stanno scrivendo…'}</p>
}

function ChannelView({ channel, typing, onTyping, onThread, spaceColor }: {
  channel: ChatChannel; typing: { name: string }[]; onTyping: () => void; onThread: (id: number) => void; spaceColor?: string | null
}) {
  const me = useCurrentUser().data
  const people = usePeopleMap()
  const messages = useMessages(channel.id)
  const invalidate = useInvalidateChat()
  const [showPins, setShowPins] = useState(false)
  const [members, setMembers] = useState(false)
  const pins = usePins(channel.id, showPins)
  const bottom = useRef<HTMLDivElement>(null)
  const items = useMemo(() => [...(messages.data?.items ?? [])].sort((a, b) => a.id - b.id), [messages.data])
  const lastId = items.at(-1)?.id

  // Read up to the last message shown (REQ-PRJ-304).
  useEffect(() => {
    bottom.current?.scrollIntoView({ block: 'end' })
    if (lastId && channel.isMember && channel.unread > 0) void apiPut(`/chat/channels/${channel.id}/read`, { messageId: lastId }).then(invalidate).catch(() => undefined)
  }, [lastId]) // eslint-disable-line react-hooks/exhaustive-deps

  const run = useMutation({ mutationFn: (fn: () => Promise<unknown>) => fn(), onSuccess: invalidate, onError: (e) => toast.error(errorMessage(e)) })

  return (
    <>
      <header className="flex flex-wrap items-center gap-2 border-b border-line px-5 py-3">
        <Link to="/chat" aria-label="Tutte le conversazioni" className="md:hidden"><RiArrowLeftLine className="size-5" /></Link>
        <ChannelIcon c={channel} spaceColor={spaceColor} />
        <h2 className="truncate font-sans text-[17px] leading-[25.5px] font-medium text-title">{channelTitle(channel, me?.id)}</h2>
        {channel.projectId && <Link to={`/progetti/${channel.projectId}`} className="text-[13px] text-primary">Apri il progetto</Link>}
        <div className="flex-1" />
        {channel.members.length > 0 && (
          <Button variant="outline" size="sm" onClick={() => setMembers(true)}>{channel.members.length} {channel.members.length === 1 ? 'membro' : 'membri'}</Button>
        )}
        <Button variant="outline" size="sm" aria-pressed={showPins} onClick={() => setShowPins(!showPins)}><RiPushpinLine aria-hidden /> Fissati</Button>
        <Button variant="outline" size="sm" onClick={() => run.mutate(() => apiPut(`/chat/channels/${channel.id}/mute`, { muted: !channel.muted }))}>
          <RiNotificationOffLine aria-hidden /> {channel.muted ? 'Riattiva' : 'Silenzia'}</Button>
      </header>
      {showPins && (
        <div className="max-h-48 overflow-y-auto border-b border-line bg-[#fffaf0] px-5 py-2">
          {(pins.data ?? []).length === 0 ? <p className="text-sm text-muted-foreground">Nessun messaggio fissato.</p>
            : (pins.data ?? []).map((m) => <p key={m.id} className="truncate text-sm"><span className="font-medium text-title">{m.author.name}:</span> {fromMarkup(m.body, people)}</p>)}
        </div>
      )}
      <div className="flex flex-1 flex-col gap-3.5 overflow-y-auto px-6 py-4">
        {messages.isPending ? <ListMessage>Caricamento…</ListMessage>
          : messages.isError ? <ListMessage error>{errorMessage(messages.error)}</ListMessage>
            : items.length === 0 ? <ListMessage>Ancora nessun messaggio: scrivi il primo.</ListMessage>
              : items.map((m, i) => (
                <Fragment key={m.id}>
                  {(i === 0 || new Date(items[i - 1].createdAt).toDateString() !== new Date(m.createdAt).toDateString()) && (
                    <p className="self-center rounded-full bg-[#f1f5fb] px-2.5 py-[3px] text-[11px] text-muted-foreground first-letter:uppercase">{new Date(m.createdAt).toLocaleDateString('it-IT', { weekday: 'long', day: 'numeric', month: 'long' })}</p>
                  )}
                  <MessageRow m={m} channel={channel} people={people} onThread={onThread} />
                </Fragment>
              ))}
        <div ref={bottom} />
      </div>
      <TypingLine names={typing.map((t) => t.name)} />
      {channel.isMember || !channel.members.length ? <Composer channel={channel} onTyping={onTyping} placeholder={`Scrivi in ${channelTitle(channel, me?.id)}`} />
        : <p className="border-t border-line px-5 py-3 text-sm text-muted-foreground">Non partecipi a questa conversazione.</p>}
      {members && <MembersDialog channel={channel} onClose={() => setMembers(false)} />}
    </>
  )
}

function ThreadPanel({ channel, parentId, onClose, onTyping }: { channel: ChatChannel; parentId: number; onClose: () => void; onTyping: () => void }) {
  const people = usePeopleMap()
  const thread = useThread(channel.id, parentId)
  const parent = useMessages(channel.id).data?.items.find((m) => m.id === parentId)
  const replies = [...(thread.data?.items ?? [])].filter((m) => m.id !== parentId).sort((a, b) => a.id - b.id)
  return (
    <aside aria-label="Filo" className="absolute inset-y-0 right-0 z-20 flex w-full max-w-96 shrink-0 flex-col overflow-hidden rounded-2xl border bg-card shadow-xl xl:static xl:shadow-none">
      <div className="flex items-center border-b border-line px-4 py-3">
        <h2 className="flex-1 font-sans text-[16px] font-medium text-title">Filo</h2>
        <button type="button" aria-label="Chiudi il filo" onClick={onClose} className="rounded p-1 hover:bg-muted"><RiCloseLine className="size-5" /></button>
      </div>
      <div className="flex flex-1 flex-col gap-3.5 overflow-y-auto px-4 py-4">
        {parent && <div className="border-b border-line pb-3.5"><MessageRow m={parent} channel={channel} people={people} inThread /></div>}
        {replies.map((m) => <MessageRow key={m.id} m={m} channel={channel} people={people} inThread />)}
      </div>
      <Composer channel={channel} parentId={parentId} onTyping={onTyping} placeholder="Rispondi nel filo" />
    </aside>
  )
}

function PeoplePicker({ selected, onChange, exclude, max }: { selected: string[]; onChange: (ids: string[]) => void; exclude?: string[]; max?: number }) {
  const staff = useStaff()
  const [filter, setFilter] = useState('')
  const options = (staff.data ?? []).filter((s) => s.isActive && !exclude?.includes(s.id) && s.displayName.toLowerCase().includes(filter.toLowerCase()))
  return (
    <div className="grid gap-2">
      <Input aria-label="Cerca persone" placeholder="Cerca persone" value={filter} onChange={(e) => setFilter(e.target.value)} />
      <div className="max-h-60 overflow-y-auto rounded-[9px] border p-1">
        {options.map((s) => {
          const on = selected.includes(s.id)
          return (
            <label key={s.id} className="flex cursor-pointer items-center gap-2 rounded-[6px] px-2 py-1.5 text-sm hover:bg-[#f7f9fc]">
              <Checkbox checked={on} disabled={!on && max !== undefined && selected.length >= max}
                onCheckedChange={(v) => onChange(v ? [...selected, s.id] : selected.filter((x) => x !== s.id))} />
              {s.displayName}
            </label>
          )
        })}
      </div>
    </div>
  )
}

function DirectDialog({ onClose }: { onClose: () => void }) {
  const me = useCurrentUser().data
  const navigate = useNavigate()
  const invalidate = useInvalidateChat()
  const [selected, setSelected] = useState<string[]>([])
  const open = useMutation({
    mutationFn: () => apiPost<ChatChannel>('/chat/direct', { staffUserIds: selected }),
    onSuccess: (c) => { invalidate(); onClose(); navigate(`/chat/${c.id}`) },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Messaggio diretto</DialogTitle><DialogDescription>Da 1 a 8 colleghi. Lo leggono solo i partecipanti.</DialogDescription></DialogHeader>
        <PeoplePicker selected={selected} onChange={setSelected} exclude={me ? [me.id] : []} max={8} />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button onClick={() => open.mutate()} disabled={selected.length === 0 || open.isPending}>Apri la conversazione</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function NewChannelDialog({ onClose }: { onClose: () => void }) {
  const me = useCurrentUser().data
  const navigate = useNavigate()
  const invalidate = useInvalidateChat()
  const [name, setName] = useState('')
  const [isPrivate, setPrivate] = useState(false)
  const [selected, setSelected] = useState<string[]>([])
  const create = useMutation({
    mutationFn: () => apiPost<ChatChannel>('/chat/channels', { name, isPrivate, memberIds: selected }, { idempotencyKey: crypto.randomUUID() }),
    onSuccess: (c) => { invalidate(); onClose(); navigate(`/chat/${c.id}`) },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Nuovo canale</DialogTitle><DialogDescription>Un canale pubblico lo trova chiunque; uno privato lo leggono solo i membri.</DialogDescription></DialogHeader>
        <div className="grid gap-3">
          <div className="grid gap-1.5"><Label htmlFor="ch-name">Nome</Label><Input id="ch-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={80} /></div>
          <label className="flex items-center gap-2 text-sm"><Checkbox checked={isPrivate} onCheckedChange={(v) => setPrivate(v === true)} /> Privato</label>
          <div className="grid gap-1.5"><Label>Membri</Label><PeoplePicker selected={selected} onChange={setSelected} exclude={me ? [me.id] : []} /></div>
        </div>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button onClick={() => create.mutate()} disabled={!name.trim() || create.isPending}>Crea il canale</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function BrowseDialog({ onClose }: { onClose: () => void }) {
  const browse = useBrowseChannels(true)
  const me = useCurrentUser().data
  const navigate = useNavigate()
  const invalidate = useInvalidateChat()
  const join = useMutation({
    mutationFn: (c: ChatChannel) => c.kind === 'Project' ? apiGet<ChatChannel>(`/chat/projects/${c.projectId}`)
      : apiPost(`/chat/channels/${c.id}/members`, { staffUserId: me?.id }).then(() => c),
    onSuccess: (c) => { invalidate(); onClose(); navigate(`/chat/${c.id}`) },
    onError: (e) => toast.error(errorMessage(e)),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Sfoglia i canali</DialogTitle><DialogDescription>Canali pubblici a cui non partecipi ancora.</DialogDescription></DialogHeader>
        <div className="max-h-80 overflow-y-auto">
          {browse.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
            : (browse.data ?? []).length === 0 ? <p className="text-sm text-muted-foreground">Partecipi già a tutti i canali pubblici.</p>
              : (browse.data ?? []).map((c) => (
                <div key={c.id} className="flex items-center gap-2 border-b py-2 last:border-0">
                  <ChannelIcon c={c} /><span className="flex-1 truncate text-sm">{c.name}</span>
                  <Button size="sm" variant="outline" onClick={() => join.mutate(c)} disabled={join.isPending}>Entra</Button>
                </div>
              ))}
        </div>
      </DialogContent>
    </Dialog>
  )
}

function MembersDialog({ channel, onClose }: { channel: ChatChannel; onClose: () => void }) {
  const me = useCurrentUser().data
  const invalidate = useInvalidateChat()
  const [adding, setAdding] = useState<string[]>([])
  const canManage = channel.kind === 'Free' && channel.isAdmin
  const run = useMutation({ mutationFn: (fn: () => Promise<unknown>) => fn(), onSuccess: invalidate, onError: (e) => toast.error(errorMessage(e)) })
  const row = (p: ChatPerson): ReactNode => (
    <li key={p.staffUserId} className="flex items-center gap-2 py-1.5 text-sm">
      <span className="flex-1">{p.name}{p.staffUserId === me?.id ? ' (tu)' : ''}</span>
      {(canManage || p.staffUserId === me?.id) && channel.kind !== 'Direct' && (
        <Button size="sm" variant="outline" onClick={() => run.mutate(() => apiDelete(`/chat/channels/${channel.id}/members/${p.staffUserId}`))}>
          {p.staffUserId === me?.id ? 'Esci' : 'Togli'}</Button>
      )}
    </li>
  )
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Membri</DialogTitle><DialogDescription>{channel.kind === 'Direct' ? 'Una conversazione diretta non cambia partecipanti.' : 'Chi legge e scrive nel canale.'}</DialogDescription></DialogHeader>
        <ul className="max-h-60 overflow-y-auto">{channel.members.map(row)}</ul>
        {canManage && (
          <div className="grid gap-2">
            <Label className="flex items-center gap-1"><RiUserAddLine className="size-4" aria-hidden /> Aggiungi</Label>
            <PeoplePicker selected={adding} onChange={setAdding} exclude={channel.members.map((m) => m.staffUserId)} />
            <Button disabled={adding.length === 0 || run.isPending}
              onClick={() => run.mutate(async () => { for (const id of adding) await apiPost(`/chat/channels/${channel.id}/members`, { staffUserId: id }); setAdding([]) })}>
              Aggiungi {adding.length || ''}</Button>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
