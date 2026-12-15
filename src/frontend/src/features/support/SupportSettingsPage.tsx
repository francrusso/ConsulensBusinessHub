import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router'
import { RiAddLine, RiDeleteBinLine, RiMoreFill } from '@remixicon/react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, PageHeader, StatusChip, TintedButton, Toolbar } from '@/components/common/PageHeader'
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
import {
  cannedVariables, dayLabels, supportKeys, useCannedResponses, useCategories, useMailboxes, useSupportSettings, useTags, variableLabels,
  type CannedResponse, type Category, type DayOfWeek, type Holiday, type Mailbox, type SupportSettings, type Tag,
} from './api'

type Section = 'canned' | 'categories' | 'hours' | 'email'

/** Configurazione assistenza (REQ-SUP-003, 007, 009, 010; D-038, D-102): canned responses, categories and tags, hours and SLA. */
export function SupportSettingsPage() {
  const [params, setParams] = useSearchParams()
  const outcome = params.get('casella')
  const [section, setSection] = useState<Section>(outcome ? 'email' : 'canned')
  // Back from the Google consent: the outcome is in the mailbox list; the address only says how it went.
  useEffect(() => {
    if (!outcome) return
    if (outcome === 'autorizzata') toast.success('Casella autorizzata: il Hub inizia a leggerla entro un minuto.')
    else toast.error('Autorizzazione non riuscita: il motivo è indicato sotto la casella.')
    setParams({}, { replace: true })
  }, [outcome, setParams])
  return (
    <>
      <PageHeader title="Configurazione assistenza" />
      <FilterTabs label="Sezione" value={section} onChange={setSection} tabs={[
        { id: 'canned', label: 'Risposte predefinite' }, { id: 'categories', label: 'Categorie e tag' }, { id: 'hours', label: 'Orari e tempi di risposta' },
        { id: 'email', label: 'Caselle email' },
      ]} />
      {section === 'canned' && <CannedSection />}
      {section === 'categories' && <CategoriesSection />}
      {section === 'hours' && <HoursSection />}
      {section === 'email' && <MailboxesSection />}
    </>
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

  const columns: HubColumn<CannedResponse>[] = [
    { id: 'title', header: 'Titolo', accessorFn: (r) => r.title, cell: ({ row }) => <span className="font-medium">{row.original.title}</span> },
    { id: 'body', header: 'Testo', enableSorting: false, cell: ({ row }) => <span className="line-clamp-2 text-foreground">{row.original.body}</span> },
    {
      id: 'updated', header: 'Ultima modifica', accessorFn: (r) => r.updatedAt,
      cell: ({ row }) => <span className="text-muted-foreground">{formatDateTime(row.original.updatedAt)}{row.original.updatedByName && ` · ${row.original.updatedByName}`}</span>,
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => (
        <DropdownMenu>
          <DropdownMenuTrigger asChild><Button variant="ghost" size="icon" aria-label={`Azioni per ${row.original.title}`}><RiMoreFill /></Button></DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            <DropdownMenuItem onSelect={() => setEditing(row.original)}>Modifica</DropdownMenuItem>
            <DropdownMenuItem onSelect={() => setDeleting(row.original)}>Elimina</DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      ),
    },
  ]

  return (
    <>
      <Toolbar search={search} onSearch={setSearch} placeholder="Cerca una risposta">
        <TintedButton onClick={() => setEditing('new')}><RiAddLine aria-hidden /> Nuova risposta</TintedButton>
      </Toolbar>
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : <DataTable label="Risposte predefinite" data={rows} columns={columns}
              empty={q ? 'Nessuna risposta corrisponde alla ricerca.' : 'Nessuna risposta predefinita: tutti gli operatori possono crearne.'} />}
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
    { id: 'order', header: 'Ordine', accessorFn: (c) => c.sortOrder, cell: ({ row }) => <span className="text-muted-foreground">{row.original.sortOrder}</span> },
    { id: 'name', header: 'Categoria', accessorFn: (c) => c.name, cell: ({ row }) => <span className="font-medium">{row.original.name}</span> },
    {
      id: 'route', header: 'Gestita di solito da', enableSorting: false,
      cell: ({ row }) => <span className="text-foreground">{row.original.routeToCustomerMicroTeam ? 'Micro team del cliente (domanda fiscale)'
        : row.original.defaultTeamId ? teamNames.get(row.original.defaultTeamId) ?? '…' : 'Supporto'}</span>,
    },
    {
      id: 'status', header: 'Stato', accessorFn: (c) => (c.isActive ? 1 : 0),
      cell: ({ row }) => <StatusChip tone={row.original.isActive ? 'success' : 'neutral'}>{row.original.isActive ? 'Attiva' : 'Disattivata'}</StatusChip>,
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => canConfigure && (
        <Button variant="ghost" size="sm" onClick={() => setEditing(row.original)}>Modifica</Button>
      ),
    },
  ]

  return (
    <div className="grid gap-6 pb-8">
      <section aria-labelledby="categories-title">
        <div className="flex flex-wrap items-center gap-x-3 gap-y-1 px-5 pt-4 pb-2">
          <h2 id="categories-title" className="text-[18px] font-medium text-title">Categorie</h2>
          <p className="text-[13px] text-muted-foreground">Chi gestisce di solito una categoria è un suggerimento: chiunque può prendere qualsiasi conversazione (D-038).</p>
          {canConfigure && <div className="ml-auto whitespace-nowrap"><TintedButton onClick={() => setEditing('new')}><RiAddLine aria-hidden /> Nuova categoria</TintedButton></div>}
        </div>
        {categories.isPending ? <ListMessage>Caricamento…</ListMessage>
          : <DataTable label="Categorie" data={categories.data ?? []} columns={columns} empty="Nessuna categoria." />}
      </section>
      <section aria-labelledby="tags-title" className="px-5">
        <h2 id="tags-title" className="text-[18px] font-medium text-title">Tag</h2>
        <p className="mb-3 text-[13px] text-muted-foreground">Un tag disattivato resta sulle conversazioni passate ma non si può più scegliere.</p>
        <form className="mb-3 flex max-w-md gap-2" onSubmit={(e) => { e.preventDefault(); if (newTag.trim()) createTag.mutate(undefined) }}>
          <Input value={newTag} maxLength={50} onChange={(e) => setNewTag(e.target.value)} placeholder="Nuovo tag" aria-label="Nome del nuovo tag" />
          <Button type="submit" variant="outline" disabled={!newTag.trim() || createTag.isPending}><RiAddLine aria-hidden /> Aggiungi</Button>
        </form>
        {tags.isPending ? <ListMessage>Caricamento…</ListMessage>
          : (tags.data ?? []).length === 0 ? <p className="text-[14px] text-muted-foreground">Nessun tag.</p>
            : (
              <ul className="flex flex-wrap gap-2">
                {(tags.data ?? []).map((t) => (
                  <li key={t.id} className="flex items-center gap-1.5 rounded-full border bg-white py-1 pr-1 pl-3 text-[14px]">
                    <span className={t.isActive ? 'text-title' : 'text-muted-foreground line-through'}>{t.name}</span>
                    {canConfigure && (
                      <button type="button" onClick={() => toggleTag.mutate(t)} disabled={toggleTag.isPending}
                        className="rounded-full px-2 py-0.5 text-[12px] text-primary hover:bg-[#e2edfc]">{t.isActive ? 'Disattiva' : 'Riattiva'}</button>
                    )}
                  </li>
                ))}
              </ul>
            )}
      </section>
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
  const numberField = (id: string, label: string, unit: string, value: string, set: (v: string) => void, min: number, max: number) => (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <div className="flex items-center gap-2">
        <Input id={id} type="number" required min={min} max={max} value={value} disabled={disabled} onChange={(e) => set(e.target.value)} className="w-24" />
        <span className="text-[14px] text-muted-foreground">{unit}</span>
      </div>
    </div>
  )

  return (
    <form className="grid max-w-3xl gap-8 px-5 py-5" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
      {!isSuperAdmin && (
        <p role="note" className="rounded-md border bg-[#f4f7fb] px-3 py-2 text-[14px] text-foreground">
          Questi valori li cambia solo un Super Amministratore (D-038).
        </p>
      )}
      <fieldset className="grid gap-3" disabled={disabled}>
        <legend className="mb-1 text-[18px] font-medium text-title">Orari di apertura</legend>
        <p className="text-[13px] text-muted-foreground">Oggi: {settings.hoursDescription}. Fuori orario il cliente riceve la risposta automatica e la chat diventa un ticket.</p>
        <ul className="grid gap-2">
          {days.map((d) => {
            const h = hours.get(d)
            return (
              <li key={d} className="flex flex-wrap items-center gap-3">
                <Label className="flex w-36 items-center gap-2.5 font-normal">
                  <Checkbox checked={!!h} onCheckedChange={(v) => setDay(d, v === true ? { opensAt: '09:00', closesAt: '17:30' } : null)} /> {dayLabels[d]}
                </Label>
                {h ? (
                  <>
                    <Input type="time" aria-label={`${dayLabels[d]}: apertura`} value={h.opensAt} className="w-32" required
                      onChange={(e) => setDay(d, { ...h, opensAt: e.target.value })} />
                    <span className="text-muted-foreground">–</span>
                    <Input type="time" aria-label={`${dayLabels[d]}: chiusura`} value={h.closesAt} className="w-32" required
                      onChange={(e) => setDay(d, { ...h, closesAt: e.target.value })} />
                  </>
                ) : <span className="text-[14px] text-muted-foreground">Chiuso</span>}
              </li>
            )
          })}
        </ul>
      </fieldset>

      <fieldset className="grid gap-3" disabled={disabled}>
        <legend className="mb-1 text-[18px] font-medium text-title">Festività</legend>
        <p className="text-[13px] text-muted-foreground">Nei giorni di festività l'assistenza è chiusa e i tempi di risposta non corrono.</p>
        {holidays.length === 0 ? <p className="text-[14px] text-muted-foreground">Nessuna festività.</p> : (
          <ul className="grid gap-1">
            {holidays.map((h) => (
              <li key={h.date} className="flex items-center gap-3 text-[15px]">
                <span className="w-28 text-foreground">{new Date(`${h.date}T12:00:00`).toLocaleDateString('it-IT')}</span>
                <span className="text-title">{h.name}</span>
                {!disabled && (
                  <Button type="button" variant="ghost" size="icon" aria-label={`Togli ${h.name}`}
                    onClick={() => setHolidays(holidays.filter((x) => x.date !== h.date))}><RiDeleteBinLine /></Button>
                )}
              </li>
            ))}
          </ul>
        )}
        {!disabled && (
          <div className="flex flex-wrap items-end gap-2">
            <div className="grid gap-1.5">
              <Label htmlFor="holiday-date">Data</Label>
              <Input id="holiday-date" type="date" value={holidayDate} onChange={(e) => setHolidayDate(e.target.value)} className="w-44" />
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="holiday-name">Nome</Label>
              <Input id="holiday-name" maxLength={100} value={holidayName} onChange={(e) => setHolidayName(e.target.value)} placeholder="es. Natale" className="w-56" />
            </div>
            <Button type="button" variant="outline" onClick={addHoliday} disabled={!holidayDate || !holidayName.trim()}><RiAddLine aria-hidden /> Aggiungi</Button>
          </div>
        )}
      </fieldset>

      <fieldset className="grid gap-4" disabled={disabled}>
        <legend className="mb-1 text-[18px] font-medium text-title">Tempi di risposta (SLA)</legend>
        <p className="text-[13px] text-muted-foreground">
          Misurati solo in orario di apertura e mostrati in coda, mai bloccanti (D-036). Mentre si attende il cliente non corrono.
          Al superamento: chat evidenziata in coda; ticket notificato al team Marketing e Supporto; domanda fiscale al micro team assegnato.
        </p>
        <div className="flex flex-wrap gap-6">
          {numberField('sla-chat', 'Chat: prima risposta', 'minuti', chat, setChat, 1, 240)}
          {numberField('sla-ticket', 'Ticket ed email: prima risposta', 'ore lavorative', ticket, setTicket, 1, 200)}
          {numberField('sla-fiscal', 'Domanda fiscale: risposta', 'giorni lavorativi', fiscal, setFiscal, 1, 30)}
        </div>
      </fieldset>

      <fieldset className="grid gap-3" disabled={disabled}>
        <legend className="mb-1 text-[18px] font-medium text-title">Chiusura automatica</legend>
        {numberField('auto-close', 'Una conversazione risolta si chiude dopo', 'giorni senza messaggi del cliente', autoClose, setAutoClose, 1, 90)}
      </fieldset>

      <FormError error={save.error} />
      {isSuperAdmin && <div><Button type="submit" disabled={save.isPending}>Salva le impostazioni</Button></div>}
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

  const columns: HubColumn<Mailbox>[] = [
    {
      id: 'address', header: 'Casella', accessorFn: (m) => m.address,
      cell: ({ row }) => (
        <div className="flex flex-col">
          <span className="font-medium text-title">{row.original.displayName}</span>
          <span className="text-muted-foreground">{row.original.address}</span>
        </div>
      ),
    },
    {
      id: 'state', header: 'Stato', enableSorting: false,
      cell: ({ row }) => {
        const m = row.original
        return (
          <div className="flex flex-wrap items-center gap-1.5">
            {!m.isActive ? <StatusChip>Disattivata</StatusChip>
              : !m.isAuthorized ? <StatusChip tone="danger">Da autorizzare</StatusChip>
                : m.lastError ? <StatusChip tone="danger">Errore</StatusChip>
                  : <StatusChip tone="success">Attiva</StatusChip>}
            {m.isDefault && <StatusChip tone="primary">Predefinita</StatusChip>}
          </div>
        )
      },
    },
    {
      id: 'sync', header: 'Ultima lettura', enableSorting: false,
      cell: ({ row }) => {
        const m = row.original
        return (
          <div className="flex max-w-md flex-col">
            <span className="text-muted-foreground">{m.lastSyncAt ? formatDateTime(m.lastSyncAt) : m.isAuthorized ? 'Entro un minuto' : '—'}</span>
            {m.lastError && <span className="text-[13px] text-danger-foreground">{m.lastError}</span>}
            {m.isAuthorized && m.authorizedAt && (
              <span className="text-[12px] text-muted-foreground">Autorizzata il {formatDateTime(m.authorizedAt)}{m.authorizedBy && ` da ${m.authorizedBy}`}</span>
            )}
          </div>
        )
      },
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => {
        const m = row.original
        if (!isSuperAdmin) return null
        return (
          <DropdownMenu>
            <DropdownMenuTrigger asChild><Button variant="ghost" size="icon" aria-label={`Azioni per ${m.address}`}><RiMoreFill /></Button></DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuItem onSelect={() => authorize.mutate(m)}>{m.isAuthorized ? 'Autorizza di nuovo' : 'Autorizza con Google'}</DropdownMenuItem>
              <DropdownMenuItem onSelect={() => setRenaming(m)}>Rinomina</DropdownMenuItem>
              {!m.isDefault && <DropdownMenuItem onSelect={() => update.mutate({ m, change: { isDefault: true } })}>Usa come predefinita</DropdownMenuItem>}
              <DropdownMenuItem onSelect={() => update.mutate({ m, change: { isActive: !m.isActive } })}>{m.isActive ? 'Disattiva' : 'Riattiva'}</DropdownMenuItem>
              {m.isAuthorized && <DropdownMenuItem onSelect={() => setDisconnecting(m)}>Scollega</DropdownMenuItem>}
            </DropdownMenuContent>
          </DropdownMenu>
        )
      },
    },
  ]

  return (
    <>
      <div className="flex flex-col gap-2 px-5 pt-4 text-[14px] text-muted-foreground">
        <p>
          Il Hub legge ogni minuto le caselle attive: ogni email nuova diventa un ticket, le risposte tornano al ticket da cui partono.
          La casella <strong className="font-medium text-title">predefinita</strong> invia anche le risposte della chat che il cliente non ha letto entro 2 minuti.
        </p>
        <p>Ogni casella si autorizza una volta, accedendo a Google con l'account della casella stessa: l'accesso vale solo per quella casella.</p>
        {list.data && !list.data.configured && (
          <p role="status" className="rounded-md border border-[#f5c6cc] bg-[#fdf2f2] px-3 py-2 text-danger-foreground">
            Il client Google per le caselle non è ancora configurato sul server: le caselle si possono aggiungere ma non autorizzare.
          </p>
        )}
      </div>
      {isSuperAdmin && (
        <div className="flex justify-end px-5 py-4">
          <TintedButton onClick={() => setAdding(true)}><RiAddLine aria-hidden /> Collega casella</TintedButton>
        </div>
      )}
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : <DataTable label="Caselle email" data={list.data.items} columns={columns}
              empty={isSuperAdmin ? 'Nessuna casella collegata: collega assistenza@ per ricevere i ticket via email.' : 'Nessuna casella collegata.'} />}
      {adding && <MailboxDialog onClose={() => setAdding(false)} />}
      {renaming && <MailboxDialog mailbox={renaming} onClose={() => setRenaming(null)} />}
      <ConfirmDialog open={!!disconnecting} onOpenChange={(o) => !o && setDisconnecting(null)} title="Scollegare la casella?"
        description={`Il Hub smette di leggere ${disconnecting?.address} e di inviare da lì; l'autorizzazione viene revocata anche su Google. I ticket già arrivati restano.`}
        confirmLabel="Scollega" pending={disconnect.isPending} onConfirm={() => disconnecting && disconnect.mutate(disconnecting)} />
    </>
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

