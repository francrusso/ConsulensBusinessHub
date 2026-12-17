import { useEffect, useState, type ReactNode } from 'react'
import { useSearchParams } from 'react-router'
import { RiAddLine, RiDeleteBinLine, RiFileTextLine, RiFilter3Line, RiLink, RiMailLine, RiMoreFill, RiPencilLine, RiTimerLine } from '@remixicon/react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { ListMessage, PageHeader, SearchBox, StatusChip, Tag as TagChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { FormError } from '@/features/admin/FormError'
import { formatDateTime, useTeams } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { ApiError, apiDelete, apiPatch, apiPost, apiPut, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import {
  cannedVariables, dayLabels, supportKeys, tagTone, useCannedResponses, useCategories, useMailboxes, useSupportSettings, useTags, variableLabels,
  type CannedResponse, type Category, type DayOfWeek, type Holiday, type Mailbox, type SupportSettings, type Tag,
} from './api'
import { HighlightVariables, IconButton, SubCard, Switch } from './ui'

type Section = 'canned' | 'categories' | 'hours' | 'email'

const sections: Record<Section, { title: string; subtitle: string; icon: ReactNode }> = {
  canned: {
    title: 'Risposte predefinite', icon: <RiFileTextLine aria-hidden />,
    subtitle: 'Testi pronti da inserire in chat con "/". Le variabili tra graffe si compilano da sole.',
  },
  categories: {
    title: 'Categorie e tag', icon: <RiFilter3Line aria-hidden />,
    subtitle: 'Le categorie smistano le richieste; i tag le etichettano per ritrovarle.',
  },
  hours: {
    title: 'Orari e tempi di risposta', icon: <RiTimerLine aria-hidden />,
    subtitle: 'I tempi di risposta si contano solo in orario di apertura.',
  },
  email: {
    title: 'Caselle email', icon: <RiMailLine aria-hidden />,
    subtitle: 'Ogni email nuova diventa un ticket; le risposte tornano al ticket da cui partono.',
  },
}

/**
 * Configurazione assistenza (REQ-SUP-003, 007, 009, 010; D-038, D-102; layout D-163): the sections as a menu in the left card,
 * the chosen section in the right card.
 */
export function SupportSettingsPage() {
  const [params, setParams] = useSearchParams()
  const outcome = params.get('casella')
  const [section, setSection] = useState<Section>(outcome ? 'email' : 'canned')
  const canned = useCannedResponses()
  const settings = useSupportSettings()
  // Back from the Google consent: the outcome is in the mailbox list; the address only says how it went.
  useEffect(() => {
    if (!outcome) return
    if (outcome === 'autorizzata') toast.success('Casella autorizzata: il Hub inizia a leggerla entro un minuto.')
    else toast.error('Autorizzazione non riuscita: il motivo è indicato sotto la casella.')
    setParams({}, { replace: true })
  }, [outcome, setParams])
  const summaries: Record<Section, string> = {
    canned: canned.data ? `${canned.data.length} ${canned.data.length === 1 ? 'risposta' : 'risposte'}` : 'Testi pronti per la chat',
    categories: 'Argomenti e obiettivi di risposta',
    hours: settings.data?.hoursDescription || 'Orari, festività e obiettivi',
    email: 'Indirizzi collegati ai ticket',
  }
  const current = sections[section]
  return (
    <div className="flex min-h-[calc(100vh-24px)] flex-col gap-3 lg:flex-row">
      <nav aria-label="Configurazione dell'assistenza" className="shrink-0 overflow-hidden rounded-2xl border bg-card lg:w-[290px]">
        <div className="flex flex-col gap-1 p-[18px]">
          <p className="text-[20px] leading-7 font-medium text-title">Configurazione</p>
          <p className="text-[12px] leading-[18px] text-subtle">Come lavora l&apos;assistenza: testi, tag, orari e caselle.</p>
        </div>
        <ul className="flex flex-col gap-1 px-2.5 pt-1 pb-3">
          {(Object.keys(sections) as Section[]).map((id) => {
            const active = id === section
            return (
              <li key={id}>
                <button type="button" aria-current={active ? 'page' : undefined} onClick={() => setSection(id)}
                  className={cn('flex w-full items-center gap-3 rounded-[12px] px-3 py-2.5 text-left transition-colors', active ? 'bg-[#eef3fb]' : 'hover:bg-[#f7faff]')}>
                  <span className={cn('flex size-9 shrink-0 items-center justify-center rounded-[10px] [&_svg]:size-[18px]',
                    active ? 'bg-[#dce9ff] text-primary' : 'bg-canvas text-foreground')}>{sections[id].icon}</span>
                  <span className="flex min-w-0 flex-1 flex-col">
                    <span className={cn('text-[14px] leading-5 font-medium', active ? 'text-secondary' : 'text-title')}>{sections[id].title}</span>
                    <span className="truncate text-[12px] leading-[18px] text-subtle">{summaries[id]}</span>
                  </span>
                </button>
              </li>
            )
          })}
        </ul>
      </nav>
      <div className="flex min-w-0 flex-1 flex-col overflow-hidden rounded-2xl border bg-card">
        <PageHeader title={current.title} subtitle={current.subtitle} />
        {section === 'canned' && <CannedSection />}
        {section === 'categories' && <CategoriesSection />}
        {section === 'hours' && <HoursSection />}
        {section === 'email' && <MailboxesSection />}
      </div>
    </div>
  )
}

/** A change to the support configuration: refresh, confirm; errors inline in dialogs, as toasts elsewhere. */
function useSupportMutation<TVars>(fn: (vars: TVars) => Promise<unknown>, success: string, onDone?: () => void, inline = false) {
  const queryClient = useQueryClient()
  const refresh = () => queryClient.invalidateQueries({ queryKey: supportKeys.all })
  return useMutation({
    mutationFn: fn,
    onSuccess: async () => { await refresh(); toast.success(success); onDone?.() },
    onError: async (e) => {
      if (e instanceof ApiError && e.status === 412) await refresh()
      if (!inline) toast.error(errorMessage(e))
    },
  })
}

// ---------- Canned responses ----------

function CannedSection() {
  const list = useCannedResponses()
  const [search, setSearch] = useState('')
  const [editing, setEditing] = useState<CannedResponse | 'new' | null>(null)
  const [deleting, setDeleting] = useState<CannedResponse | null>(null)
  const remove = useSupportMutation((r: CannedResponse) => apiDelete(`/support/canned-responses/${r.id}`, r.version), 'Risposta eliminata.',
    () => setDeleting(null))
  const q = search.trim().toLowerCase()
  const rows = (list.data ?? []).filter((r) => !q || r.title.toLowerCase().includes(q) || r.body.toLowerCase().includes(q))

  return (
    <>
      <div className="flex flex-wrap items-center gap-2.5 px-[22px] py-3.5">
        <SearchBox value={search} onChange={setSearch} placeholder="Cerca una risposta" />
        <Button onClick={() => setEditing('new')}><RiAddLine aria-hidden /> Nuova risposta</Button>
      </div>
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : rows.length === 0 ? <ListMessage>{q ? 'Nessuna risposta corrisponde alla ricerca.' : 'Nessuna risposta predefinita: tutti gli operatori possono crearne.'}</ListMessage>
            : (
              <ul aria-label="Risposte predefinite" className="flex flex-col gap-2.5 px-[22px] pt-1 pb-5">
                {rows.map((r) => (
                  <li key={r.id} className="flex flex-col gap-2 rounded-[14px] border px-4 py-3.5">
                    <div className="flex items-center gap-2">
                      <h2 className="min-w-0 flex-1 truncate text-[15px] leading-[22px] font-medium text-title">{r.title}</h2>
                      <IconButton outline={false} label={`Modifica ${r.title}`} onClick={() => setEditing(r)}><RiPencilLine aria-hidden /></IconButton>
                      <IconButton outline={false} label={`Elimina ${r.title}`} onClick={() => setDeleting(r)}><RiDeleteBinLine aria-hidden /></IconButton>
                    </div>
                    <p className="line-clamp-4 text-[14px] leading-[22px] whitespace-pre-wrap text-foreground"><HighlightVariables text={r.body} /></p>
                    <p className="text-[12px] leading-[18px] text-subtle">
                      Ultima modifica {formatDateTime(r.updatedAt)}{r.updatedByName && ` · ${r.updatedByName}`}
                    </p>
                  </li>
                ))}
              </ul>
            )}
      {editing && <CannedDialog response={editing === 'new' ? undefined : editing} onClose={() => setEditing(null)} />}
      <ConfirmDialog open={!!deleting} onOpenChange={(o) => !o && setDeleting(null)} title="Eliminare la risposta predefinita?"
        description={`"${deleting?.title}" non sarà più disponibile per gli operatori. Resta nel registro delle modifiche.`}
        confirmLabel="Elimina" pending={remove.isPending} onConfirm={() => deleting && remove.mutate(deleting)} />
    </>
  )
}

function CannedDialog({ response, onClose }: { response?: CannedResponse; onClose: () => void }) {
  const [title, setTitle] = useState(response?.title ?? '')
  const [body, setBody] = useState(response?.body ?? '')
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const save = useSupportMutation(
    () => response
      ? apiPatch(`/support/canned-responses/${response.id}`, { title, body }, response.version)
      : apiPost('/support/canned-responses', { title, body }, { idempotencyKey }),
    response ? 'Risposta aggiornata.' : 'Risposta creata.', onClose, true)
  const addVariable = (v: string) => setBody((b) => `${b}{${v}}`)

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-2xl">
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>{response ? 'Modifica risposta predefinita' : 'Nuova risposta predefinita'}</DialogTitle>
            <DialogDescription>Le variabili tra graffe si sostituiscono con i dati della conversazione; se un dato manca, l'operatore viene avvisato prima di inviare.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="canned-title">Titolo</Label>
            <Input id="canned-title" required maxLength={100} value={title} onChange={(e) => setTitle(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="canned-body">Testo</Label>
            <textarea id="canned-body" required rows={8} maxLength={5000} value={body} onChange={(e) => setBody(e.target.value)}
              className="w-full resize-y rounded-md border bg-white px-3 py-2 text-[15px] outline-none focus-visible:ring-2 focus-visible:ring-ring" />
            <div className="flex flex-wrap items-center gap-1.5 text-[13px] text-muted-foreground">
              Inserisci:
              {cannedVariables.map((v) => (
                <button key={v} type="button" onClick={() => addVariable(v)} title={variableLabels[v]}
                  className="rounded border bg-[#f4f7fb] px-1.5 py-0.5 font-mono text-[12px] text-title hover:bg-[#e2edfc]">{`{${v}}`}</button>
              ))}
            </div>
            <p className="text-[12px] text-muted-foreground">Abbonamento e rinnovo saranno disponibili quando il Hub leggerà gli abbonamenti dalla Piattaforma (D-081).</p>
          </div>
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending}>{response ? 'Salva' : 'Crea risposta'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Categories and tags ----------

function CategoriesSection() {
  const categories = useCategories()
  const tags = useTags()
  const teams = useTeams()
  const canConfigure = useCan('support.configure')
  const [editing, setEditing] = useState<Category | 'new' | null>(null)
  const [newTag, setNewTag] = useState('')
  const teamNames = new Map((teams.data ?? []).map((t) => [t.id, t.name]))
  const createTag = useSupportMutation(() => apiPost('/support/tags', { name: newTag }), 'Tag creato.', () => setNewTag(''))
  const toggleTag = useSupportMutation((t: Tag) => apiPatch(`/support/tags/${t.id}`, { isActive: !t.isActive }, 0), 'Tag aggiornato.')

  const columns: HubColumn<Category>[] = [
    { id: 'order', header: '#', accessorFn: (c) => c.sortOrder, cell: ({ row }) => <span className="text-muted-foreground">{row.original.sortOrder}</span> },
    { id: 'name', header: 'Categoria', accessorFn: (c) => c.name, cell: ({ row }) => <span className="font-medium">{row.original.name}</span> },
    {
      id: 'route', header: 'Gestita di solito da', enableSorting: false,
      cell: ({ row }) => <span className="text-foreground">{row.original.routeToCustomerMicroTeam ? 'Micro team del cliente'
        : row.original.defaultTeamId ? teamNames.get(row.original.defaultTeamId) ?? '…' : 'Supporto'}</span>,
    },
    {
      id: 'status', header: 'Stato', accessorFn: (c) => (c.isActive ? 1 : 0),
      cell: ({ row }) => <StatusChip tone={row.original.isActive ? 'success' : 'neutral'}>{row.original.isActive ? 'Attiva' : 'Disattivata'}</StatusChip>,
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => canConfigure && (
        <IconButton outline={false} label={`Modifica ${row.original.name}`} onClick={() => setEditing(row.original)}><RiPencilLine aria-hidden /></IconButton>
      ),
    },
  ]

  return (
    <div className="flex flex-col gap-3 px-[22px] py-3.5">
      <SubCard labelledBy="categories-title" title="Categorie"
        text="Chi gestisce di solito una categoria è un suggerimento: chiunque può prendere qualsiasi conversazione (D-038)."
        actions={canConfigure && <Button variant="outline" size="sm" onClick={() => setEditing('new')}><RiAddLine aria-hidden /> Nuova categoria</Button>}>
        {categories.isPending ? <ListMessage>Caricamento…</ListMessage>
          : <div className="-mx-4 -mb-4"><DataTable label="Categorie" data={categories.data ?? []} columns={columns} empty="Nessuna categoria." /></div>}
      </SubCard>
      <SubCard labelledBy="tags-title" title="Tag" text="Un tag disattivato resta sulle conversazioni passate ma non si può più scegliere.">
        <form className="flex max-w-md gap-2" onSubmit={(e) => { e.preventDefault(); if (newTag.trim()) createTag.mutate(undefined) }}>
          <Input value={newTag} maxLength={50} onChange={(e) => setNewTag(e.target.value)} placeholder="Nuovo tag" aria-label="Nome del nuovo tag" />
          <Button type="submit" variant="tinted" disabled={!newTag.trim() || createTag.isPending}><RiAddLine aria-hidden /> Aggiungi</Button>
        </form>
        {tags.isPending ? <ListMessage>Caricamento…</ListMessage>
          : (tags.data ?? []).length === 0 ? <p className="text-[14px] text-muted-foreground">Nessun tag.</p>
            : (
              <ul className="flex flex-wrap gap-2">
                {(tags.data ?? []).map((t) => (
                  <li key={t.id} className={t.isActive ? undefined : 'opacity-70'}>
                    <TagChip tone={t.isActive ? tagTone(t.name) : 'neutral'}>
                      <span className="text-[13px] leading-5">{t.name}{!t.isActive && <span className="sr-only"> (disattivato)</span>}</span>
                      {canConfigure && (
                        <button type="button" onClick={() => toggleTag.mutate(t)} disabled={toggleTag.isPending}
                          className="ml-2 rounded px-0.5 text-[12px] font-normal text-primary hover:underline">{t.isActive ? 'Disattiva' : 'Riattiva'}</button>
                      )}
                    </TagChip>
                  </li>
                ))}
              </ul>
            )}
      </SubCard>
      {editing && <CategoryDialog category={editing === 'new' ? undefined : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function CategoryDialog({ category, onClose }: { category?: Category; onClose: () => void }) {
  const teams = useTeams()
  const [name, setName] = useState(category?.name ?? '')
  const [microTeam, setMicroTeam] = useState(category?.routeToCustomerMicroTeam ?? false)
  const [teamId, setTeamId] = useState(category?.defaultTeamId ?? 'none')
  const [order, setOrder] = useState(String(category?.sortOrder ?? ''))
  const [active, setActive] = useState(category?.isActive ?? true)
  const defaultTeam = teamId === 'none' ? null : teamId
  const save = useSupportMutation(
    () => category
      ? apiPatch(`/support/categories/${category.id}`, {
        name, routeToCustomerMicroTeam: microTeam, defaultTeamId: defaultTeam, clearDefaultTeam: defaultTeam === null,
        sortOrder: order ? Number(order) : undefined, isActive: active,
      }, category.version)
      : apiPost('/support/categories', { name, routeToCustomerMicroTeam: microTeam, defaultTeamId: defaultTeam }),
    category ? 'Categoria aggiornata.' : 'Categoria creata.', onClose, true)

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>{category ? 'Modifica categoria' : 'Nuova categoria'}</DialogTitle>
            <DialogDescription>Le categorie per il micro team usano l'obiettivo delle domande fiscali.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="category-name">Nome</Label>
            <Input id="category-name" required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <Label className="flex items-center gap-2.5 font-normal">
            <Checkbox checked={microTeam} onCheckedChange={(v) => setMicroTeam(v === true)} /> Gestita dal micro team del cliente (domanda fiscale)
          </Label>
          {!microTeam && (
            <div className="grid gap-1.5">
              <Label htmlFor="category-team">Team che la gestisce di solito</Label>
              <Select value={teamId} onValueChange={setTeamId}>
                <SelectTrigger id="category-team" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="none">Supporto (nessun team indicato)</SelectItem>
                  {(teams.data ?? []).filter((t) => t.isActive).map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
          )}
          {category && (
            <>
              <div className="grid gap-1.5">
                <Label htmlFor="category-order">Posizione nell'elenco</Label>
                <Input id="category-order" type="number" min={0} max={1000} value={order} onChange={(e) => setOrder(e.target.value)} className="w-28" />
              </div>
              <Label className="flex items-center gap-2.5 font-normal">
                <Checkbox checked={active} onCheckedChange={(v) => setActive(v === true)} /> Categoria attiva
              </Label>
            </>
          )}
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending}>{category ? 'Salva' : 'Crea categoria'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Hours, holidays, closing, SLA ----------

const days: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday']
const hhmm = (t: string) => t.slice(0, 5)

function HoursSection() {
  const settings = useSupportSettings()
  if (settings.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (settings.isError) return <ListMessage error>{errorMessage(settings.error)}</ListMessage>
  return <HoursForm key={settings.data.revision} settings={settings.data} />
}

function HoursForm({ settings }: { settings: SupportSettings }) {
  const isSuperAdmin = useCurrentUser().data?.isSuperAdmin ?? false
  const [hours, setHours] = useState(() => new Map(settings.hours.map((h) => [h.dayOfWeek, { opensAt: hhmm(h.opensAt), closesAt: hhmm(h.closesAt) }])))
  const [holidays, setHolidays] = useState<Holiday[]>(settings.holidays)
  const [autoClose, setAutoClose] = useState(String(settings.autoCloseDays))
  const [chat, setChat] = useState(String(settings.sla.chatFirstResponseMinutes))
  const [ticket, setTicket] = useState(String(settings.sla.ticketFirstResponseHours))
  const [fiscal, setFiscal] = useState(String(settings.sla.fiscalResponseDays))
  const [holidayDate, setHolidayDate] = useState('')
  const [holidayName, setHolidayName] = useState('')
  const save = useSupportMutation(() => apiPut('/support/settings', {
    autoCloseDays: Number(autoClose),
    sla: { chatFirstResponseMinutes: Number(chat), ticketFirstResponseHours: Number(ticket), fiscalResponseDays: Number(fiscal) },
    hours: days.filter((d) => hours.has(d)).map((d) => ({ dayOfWeek: d, ...hours.get(d)! })),
    holidays,
  }, settings.revision), 'Impostazioni salvate.', undefined, true)
  const disabled = !isSuperAdmin
  const setDay = (d: DayOfWeek, value: { opensAt: string; closesAt: string } | null) =>
    setHours((m) => { const next = new Map(m); if (value) next.set(d, value); else next.delete(d); return next })
  const addHoliday = () => {
    if (!holidayDate || !holidayName.trim() || holidays.some((h) => h.date === holidayDate)) return
    setHolidays([...holidays, { date: holidayDate, name: holidayName.trim() }].sort((a, b) => a.date.localeCompare(b.date)))
    setHolidayDate(''); setHolidayName('')
  }
  const target = (id: string, dot: string, title: string, text: string, unit: string, value: string, set: (v: string) => void, min: number, max: number) => (
    <div className="flex items-start gap-3 rounded-[12px] bg-canvas px-4 py-3">
      <span aria-hidden className={cn('mt-[7px] size-2 shrink-0 rounded-full', dot)} />
      <div className="min-w-0 flex-1">
        <Label htmlFor={id} className="text-[14px] leading-5 font-medium text-title">{title}</Label>
        <p className="text-[12px] leading-[18px] text-subtle">{text}</p>
      </div>
      <div className="flex shrink-0 items-center gap-2">
        <Input id={id} type="number" required min={min} max={max} value={value} onChange={(e) => set(e.target.value)} className="w-16 bg-white" />
        <span className="w-[72px] text-[12px] leading-[18px] text-muted-foreground">{unit}</span>
      </div>
    </div>
  )

  return (
    <form className="flex flex-col gap-3 px-[22px] py-3.5" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
      {!isSuperAdmin && (
        <p role="note" className="rounded-[12px] border border-[#c9daf8] bg-[#eef4ff] px-4 py-2.5 text-[13px] text-secondary">
          Questi valori li cambia solo un Super Amministratore (D-038).
        </p>
      )}
      <fieldset disabled={disabled} className="grid min-w-0 gap-3 lg:grid-cols-2">
        <div className="flex min-w-0 flex-col gap-3">
          <SubCard labelledBy="hours-title" title="Orari di apertura"
            text={<>Oggi: {settings.hoursDescription}. Fuori orario il cliente riceve la risposta automatica e la chat diventa un ticket.</>}>
            <ul className="flex flex-col gap-2.5">
              {days.map((d) => {
                const h = hours.get(d)
                return (
                  <li key={d} className="flex min-h-9 items-center gap-2.5">
                    <Switch checked={!!h} label={`${dayLabels[d]} aperto`} disabled={disabled}
                      onChange={(on) => setDay(d, on ? { opensAt: '09:00', closesAt: '17:30' } : null)} />
                    <span className={cn('w-[84px] shrink-0 text-[14px] leading-5', h ? 'font-medium text-title' : 'text-subtle')}>{dayLabels[d]}</span>
                    {h ? (
                      <>
                        <Input type="time" aria-label={`${dayLabels[d]}: apertura`} value={h.opensAt} className="w-[96px] min-w-0 px-2" required
                          onChange={(e) => setDay(d, { ...h, opensAt: e.target.value })} />
                        <span className="text-subtle" aria-hidden>–</span>
                        <Input type="time" aria-label={`${dayLabels[d]}: chiusura`} value={h.closesAt} className="w-[96px] min-w-0 px-2" required
                          onChange={(e) => setDay(d, { ...h, closesAt: e.target.value })} />
                      </>
                    ) : <span className="text-[14px] text-subtle">Chiuso</span>}
                  </li>
                )
              })}
            </ul>
          </SubCard>
          <SubCard labelledBy="holidays-title" title="Festività" text="Nei giorni di festività l'assistenza è chiusa e i tempi di risposta non corrono.">
            {holidays.length === 0 ? <p className="text-[14px] text-muted-foreground">Nessuna festività.</p> : (
              <ul className="flex flex-col gap-2">
                {holidays.map((h) => (
                  <li key={h.date} className="flex items-center gap-3 rounded-[8px] bg-canvas py-1 pr-1 pl-3 text-[13px] leading-5">
                    <span className="w-24 font-medium text-title">{new Date(`${h.date}T12:00:00`).toLocaleDateString('it-IT')}</span>
                    <span className="min-w-0 flex-1 truncate text-foreground">{h.name}</span>
                    {!disabled && (
                      <IconButton outline={false} label={`Togli ${h.name}`} onClick={() => setHolidays(holidays.filter((x) => x.date !== h.date))}>
                        <RiDeleteBinLine aria-hidden />
                      </IconButton>
                    )}
                  </li>
                ))}
              </ul>
            )}
            {!disabled && (
              <div className="flex flex-wrap items-center gap-2">
                <Input type="date" aria-label="Data della festività" value={holidayDate} onChange={(e) => setHolidayDate(e.target.value)} className="w-40" />
                <Input aria-label="Nome della festività" maxLength={100} value={holidayName} onChange={(e) => setHolidayName(e.target.value)} placeholder="es. Natale"
                  className="min-w-32 flex-1" />
                <Button type="button" variant="tinted" onClick={addHoliday} disabled={!holidayDate || !holidayName.trim()}><RiAddLine aria-hidden /> Aggiungi</Button>
              </div>
            )}
          </SubCard>
        </div>
        <div className="flex min-w-0 flex-col gap-3">
          <SubCard labelledBy="sla-title" title="Tempi di risposta"
            text="Misurati solo in orario di apertura e mostrati in coda, mai bloccanti (D-036). Mentre si attende il cliente non corrono.">
            <div className="flex flex-col gap-2.5">
              {target('sla-chat', 'bg-primary', 'Chat', 'Prima risposta. Al superamento la chat si evidenzia in coda.', 'minuti', chat, setChat, 1, 240)}
              {target('sla-ticket', 'bg-[#8b5cf6]', 'Ticket ed email', 'Prima risposta. Al superamento si avvisa il team Marketing e Supporto.',
                'ore lavorative', ticket, setTicket, 1, 200)}
              {target('sla-fiscal', 'bg-[#f97316]', 'Domanda fiscale', 'Risposta. Al superamento si avvisa il micro team assegnato.',
                'giorni lavorativi', fiscal, setFiscal, 1, 30)}
            </div>
          </SubCard>
          <SubCard labelledBy="autoclose-title" title="Chiusura automatica">
            <p className="flex flex-wrap items-center gap-2 text-[14px] leading-[22px] text-foreground">
              <Label htmlFor="auto-close" className="font-normal text-foreground">Una conversazione risolta si chiude dopo</Label>
              <Input id="auto-close" type="number" required min={1} max={90} value={autoClose} onChange={(e) => setAutoClose(e.target.value)} className="w-16" />
              <span>giorni senza messaggi del cliente</span>
            </p>
          </SubCard>
          <FormError error={save.error} />
          {isSuperAdmin && <div className="flex justify-end"><Button type="submit" disabled={save.isPending}>Salva le impostazioni</Button></div>}
        </div>
      </fieldset>
    </form>
  )
}

// ---------- Mailboxes (D-097, D-100) ----------

function MailboxesSection() {
  const list = useMailboxes()
  const isSuperAdmin = !!useCurrentUser().data?.isSuperAdmin
  const [adding, setAdding] = useState(false)
  const [renaming, setRenaming] = useState<Mailbox | null>(null)
  const [disconnecting, setDisconnecting] = useState<Mailbox | null>(null)
  const update = useSupportMutation((v: { m: Mailbox; change: Partial<Pick<Mailbox, 'isActive' | 'isDefault'>> }) =>
    apiPatch(`/support/mailboxes/${v.m.id}`, v.change, v.m.version), 'Casella aggiornata.')
  const disconnect = useSupportMutation((m: Mailbox) => apiPost(`/support/mailboxes/${m.id}/disconnect`, {}), 'Casella scollegata.',
    () => setDisconnecting(null))
  const authorize = useMutation({
    mutationFn: (m: Mailbox) => apiPost<{ url: string }>(`/support/mailboxes/${m.id}/authorize`, {}),
    onSuccess: ({ url }) => { window.location.assign(url) },
    onError: (e) => toast.error(errorMessage(e)),
  })

  return (
    <div className="flex flex-col gap-3 px-[22px] py-3.5">
      <div className="flex gap-3 rounded-[14px] border border-[#c9daf8] bg-[#eef4ff] px-4 py-3.5 text-[13px] leading-5 text-secondary">
        <RiMailLine className="mt-0.5 size-4 shrink-0" aria-hidden />
        <div className="flex flex-col gap-1">
          <p>
            Il Hub legge ogni minuto le caselle attive. La casella <strong className="font-medium">predefinita</strong> invia anche le risposte
            della chat che il cliente non ha letto entro 2 minuti.
          </p>
          <p>Ogni casella si autorizza una volta, accedendo a Google con l&apos;account della casella stessa: l&apos;accesso vale solo per quella casella.</p>
        </div>
      </div>
      {list.data && !list.data.configured && (
        <p role="status" className="rounded-[12px] border border-[#f5c6cc] bg-[#fdf2f2] px-4 py-2.5 text-[13px] text-danger-foreground">
          Il client Google per le caselle non è ancora configurato sul server: le caselle si possono aggiungere ma non autorizzare.
        </p>
      )}
      {isSuperAdmin && (
        <div className="flex justify-end">
          <Button onClick={() => setAdding(true)}><RiAddLine aria-hidden /> Collega casella</Button>
        </div>
      )}
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : list.data.items.length === 0
            ? <ListMessage>{isSuperAdmin ? 'Nessuna casella collegata: collega assistenza@ per ricevere i ticket via email.' : 'Nessuna casella collegata.'}</ListMessage>
            : (
              <ul aria-label="Caselle email" className="flex flex-col gap-2.5">
                {list.data.items.map((m) => {
                  const broken = m.isActive && m.isAuthorized && !!m.lastError
                  return (
                    <li key={m.id} className="flex flex-wrap items-center gap-3 rounded-[14px] border px-4 py-3.5">
                      <span className="flex size-[34px] shrink-0 items-center justify-center rounded-[10px] bg-canvas text-foreground">
                        <RiMailLine className="size-4" aria-hidden />
                      </span>
                      <div className="flex min-w-0 flex-1 flex-col gap-0.5">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="min-w-0 truncate text-[15px] leading-[22px] font-medium text-title">{m.address}</span>
                          {!m.isActive ? <StatusChip>Disattivata</StatusChip>
                            : !m.isAuthorized ? <StatusChip tone="danger">Da autorizzare</StatusChip>
                              : m.lastError ? <StatusChip tone="danger">Errore</StatusChip>
                                : <StatusChip tone="success">Attiva</StatusChip>}
                          {m.isDefault && <StatusChip tone="primary">Predefinita</StatusChip>}
                        </div>
                        <p className={cn('text-[12px] leading-[18px]', broken ? 'text-danger-foreground' : 'text-subtle')}>
                          {m.displayName} · {m.lastSyncAt ? `Ultima lettura ${formatDateTime(m.lastSyncAt)}` : m.isAuthorized ? 'Prima lettura entro un minuto' : 'Mai letta'}
                          {m.lastError && ` · ${m.lastError}`}
                        </p>
                        {m.isAuthorized && m.authorizedAt && (
                          <p className="text-[12px] leading-[18px] text-subtle">Autorizzata il {formatDateTime(m.authorizedAt)}{m.authorizedBy && ` da ${m.authorizedBy}`}</p>
                        )}
                      </div>
                      {isSuperAdmin && (
                        <div className="flex items-center gap-1">
                          <Button variant="outline" size="sm" disabled={authorize.isPending} onClick={() => authorize.mutate(m)}>
                            <RiLink aria-hidden /> {m.isAuthorized ? 'Autorizza di nuovo' : 'Autorizza con Google'}
                          </Button>
                          <IconButton outline={false} label={`Rinomina ${m.address}`} onClick={() => setRenaming(m)}><RiPencilLine aria-hidden /></IconButton>
                          <DropdownMenu>
                            <DropdownMenuTrigger asChild>
                              <IconButton outline={false} label={`Altre azioni per ${m.address}`}><RiMoreFill aria-hidden /></IconButton>
                            </DropdownMenuTrigger>
                            <DropdownMenuContent align="end">
                              {!m.isDefault && <DropdownMenuItem onSelect={() => update.mutate({ m, change: { isDefault: true } })}>Usa come predefinita</DropdownMenuItem>}
                              <DropdownMenuItem onSelect={() => update.mutate({ m, change: { isActive: !m.isActive } })}>{m.isActive ? 'Disattiva' : 'Riattiva'}</DropdownMenuItem>
                              {m.isAuthorized && <DropdownMenuItem onSelect={() => setDisconnecting(m)}>Scollega</DropdownMenuItem>}
                            </DropdownMenuContent>
                          </DropdownMenu>
                        </div>
                      )}
                    </li>
                  )
                })}
              </ul>
            )}
      {adding && <MailboxDialog onClose={() => setAdding(false)} />}
      {renaming && <MailboxDialog mailbox={renaming} onClose={() => setRenaming(null)} />}
      <ConfirmDialog open={!!disconnecting} onOpenChange={(o) => !o && setDisconnecting(null)} title="Scollegare la casella?"
        description={`Il Hub smette di leggere ${disconnecting?.address} e di inviare da lì; l'autorizzazione viene revocata anche su Google. I ticket già arrivati restano.`}
        confirmLabel="Scollega" pending={disconnect.isPending} onConfirm={() => disconnecting && disconnect.mutate(disconnecting)} />
    </div>
  )
}

function MailboxDialog({ mailbox, onClose }: { mailbox?: Mailbox; onClose: () => void }) {
  const [address, setAddress] = useState(mailbox?.address ?? '')
  const [name, setName] = useState(mailbox?.displayName ?? '')
  const save = useSupportMutation(
    () => mailbox
      ? apiPatch(`/support/mailboxes/${mailbox.id}`, { displayName: name }, mailbox.version)
      : apiPost('/support/mailboxes', { address, displayName: name }),
    mailbox ? 'Casella rinominata.' : 'Casella aggiunta: ora autorizzala con Google.', onClose, true)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>{mailbox ? 'Rinomina casella' : 'Collega una casella'}</DialogTitle>
            <DialogDescription>
              {mailbox ? 'Il nome compare come mittente nelle email ai clienti.' : 'Una casella Google Workspace dell\'azienda. Dopo averla aggiunta, autorizzala con il suo account.'}
            </DialogDescription>
          </DialogHeader>
          {!mailbox && (
            <div className="grid gap-1.5">
              <Label htmlFor="mailbox-address">Indirizzo</Label>
              <Input id="mailbox-address" type="email" required maxLength={320} placeholder="assistenza@consulens.online" value={address}
                onChange={(e) => setAddress(e.target.value)} />
            </div>
          )}
          <div className="grid gap-1.5">
            <Label htmlFor="mailbox-name">Nome del mittente</Label>
            <Input id="mailbox-name" maxLength={100} placeholder="Assistenza Consulens" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending}>{mailbox ? 'Salva' : 'Aggiungi'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

