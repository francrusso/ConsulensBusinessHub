import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router'
import { RiAddLine, RiBarChartBoxLine, RiLayoutColumnLine, RiListUnordered, RiTimeLine } from '@remixicon/react'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { useCan } from '@/features/auth/useCurrentUser'
import { daysAgo } from '@/features/cases/api'
import { formatDate } from '@/features/customers/api'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPost, errorMessage } from '@/lib/api'
import {
  type Channel, type Filters, type Opportunity, type OpportunityDetail, type TaxRegime, channelLabels, formatEuro, lostReasonLabels, regimeLabels,
  stageLabels, stageTone, useBoard, useCrmMutation, useCrmStats, useOpportunities,
} from './api'

type View = 'board' | 'list' | 'stats'

/** Vendite (REQ-CRM-001, 005, 009): board by stage, list with filters, base statistics. */
export function OpportunitiesPage() {
  const [view, setView] = useState<View>('board')
  const [owner, setOwner] = useState<Filters['owner']>('anyone')
  const [regime, setRegime] = useState<TaxRegime | 'all'>('all')
  const [channel, setChannel] = useState<Channel | 'all'>('all')
  const [q, setQ] = useState('')
  const [creating, setCreating] = useState(false)
  const canWrite = useCan('crm.write')
  const filters: Filters = { owner, regime: regime === 'all' ? undefined : regime, channel: channel === 'all' ? undefined : channel, q }

  return (
    <>
      <PageHeader title="Vendite" actions={canWrite && (
        <TintedButton onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuovo lead</TintedButton>
      )} />
      <div className="flex flex-wrap items-center gap-3 px-5 py-3">
        {view !== 'stats' && (
          <>
            <Input aria-label="Cerca per nome, email, telefono o numero" placeholder="Cerca nome, email, OP-…" value={q} onChange={(e) => setQ(e.target.value)}
              className="w-[240px]" />
            <label className="flex items-center gap-2 text-[15px]">
              <Checkbox checked={owner === 'me'} onCheckedChange={(v) => setOwner(v === true ? 'me' : 'anyone')} /> Solo le mie
            </label>
            <label className="flex items-center gap-2 text-[15px]">
              <Checkbox checked={owner === 'unassigned'} onCheckedChange={(v) => setOwner(v === true ? 'unassigned' : 'anyone')} /> Senza commerciale
            </label>
            <Select value={regime} onValueChange={(v) => setRegime(v as TaxRegime | 'all')}>
              <SelectTrigger aria-label="Regime" className="w-[160px]"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="all">Tutti i regimi</SelectItem>
                {Object.entries(regimeLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
              </SelectContent>
            </Select>
            <Select value={channel} onValueChange={(v) => setChannel(v as Channel | 'all')}>
              <SelectTrigger aria-label="Fonte" className="w-[200px]"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="all">Tutte le fonti</SelectItem>
                {Object.entries(channelLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
              </SelectContent>
            </Select>
          </>
        )}
        <div className="flex-1" />
        <div role="group" aria-label="Vista" className="flex rounded-[9px] border p-0.5">
          <ViewButton current={view} value="board" onClick={setView} label="Bacheca" icon={<RiLayoutColumnLine aria-hidden />} />
          <ViewButton current={view} value="list" onClick={setView} label="Elenco" icon={<RiListUnordered aria-hidden />} />
          <ViewButton current={view} value="stats" onClick={setView} label="Statistiche" icon={<RiBarChartBoxLine aria-hidden />} />
        </div>
      </div>
      {view === 'board' ? <Board filters={filters} /> : view === 'list' ? <OpportunityList filters={filters} /> : <StatsView />}
      {creating && <NewOpportunityDialog onClose={() => setCreating(false)} />}
    </>
  )
}

function ViewButton({ current, value, onClick, label, icon }: { current: View; value: View; onClick: (v: View) => void; label: string; icon: ReactNode }) {
  const selected = current === value
  return (
    <button type="button" aria-pressed={selected} onClick={() => onClick(value)}
      className={`flex h-8 items-center gap-1.5 rounded-[7px] px-3 text-sm [&_svg]:size-4 ${selected ? 'bg-[#e2edfc] font-medium text-primary' : 'text-foreground hover:text-title'}`}>
      {icon}{label}
    </button>
  )
}

function Board({ filters }: { filters: Filters }) {
  const board = useBoard(filters)
  if (board.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (board.isError) return <ListMessage error>{errorMessage(board.error)}</ListMessage>
  return (
    <div className="flex min-h-0 flex-1 gap-3 overflow-x-auto border-t bg-muted/40 px-5 py-4">
      {board.data.columns.map((col) => (
        <section key={col.stage} aria-label={stageLabels[col.stage]} className="flex w-[290px] shrink-0 flex-col rounded-[12px] bg-[#eef3fa]">
          <header className="flex items-center gap-2 px-3 pt-3 pb-2">
            <h2 className="text-[14px] font-medium text-title">{stageLabels[col.stage]}</h2>
            <span className="text-[13px] text-muted-foreground">{col.total}</span>
            {(col.stage === 'Won' || col.stage === 'Lost') && <span className="ml-auto text-[11px] text-muted-foreground">ultimi 30 giorni</span>}
          </header>
          <div className="flex flex-col gap-2 overflow-y-auto px-2 pb-3">
            {col.items.length === 0 && <p className="px-2 py-4 text-center text-[13px] text-muted-foreground">Nessuna opportunità</p>}
            {col.items.map((o) => <OpportunityCard key={o.id} o={o} />)}
            {col.total > col.items.length && <p className="px-2 text-center text-[12px] text-muted-foreground">Le altre {col.total - col.items.length} sono nell'elenco</p>}
          </div>
        </section>
      ))}
    </div>
  )
}

function OpportunityCard({ o }: { o: Opportunity }) {
  const open = o.stage === 'ToContact' || o.stage === 'InContact'
  const warn = open && o.inactiveDays >= 30
  return (
    <Link to={`/vendite/${o.id}`}
      className={`block rounded-[10px] border bg-card p-3 no-underline shadow-[0_1px_2px_rgba(29,45,68,.06)] hover:border-primary/40 ${warn ? 'border-l-4 border-l-[#e0a526]' : ''}`}>
      <div className="flex items-center gap-2 text-[12px] text-muted-foreground">
        <span className="font-medium text-secondary">{o.number}</span>
        {o.taxRegime && <span>· {regimeLabels[o.taxRegime]}</span>}
        <span className="ml-auto">{daysAgo(o.openedAt)}</span>
      </div>
      <div className="mt-1 text-[14px] font-medium text-title">{o.contact.name}</div>
      <div className="truncate text-[13px] text-foreground">{o.source.campaign ?? channelLabels[o.source.channel]}</div>
      <div className="mt-2 flex flex-wrap items-center gap-1.5 text-[12px] text-muted-foreground">
        {o.owner ? <span>{o.owner.name}</span> : <span className="text-danger-foreground">Senza commerciale</span>}
        {o.value !== null && <span>· {formatEuro(o.value)}</span>}
        {o.stage === 'Lost' && o.lostReason && <span>· {lostReasonLabels[o.lostReason]}</span>}
      </div>
      {warn && (
        <div className="mt-2 flex items-center gap-1 text-[12px] text-[#8a5a00]">
          <RiTimeLine className="size-3.5" aria-hidden /> Nessuna attività da {o.inactiveDays} giorni
        </div>
      )}
    </Link>
  )
}

const listColumns: HubColumn<Opportunity>[] = [
  { id: 'number', header: 'Opportunità', accessorFn: (o) => o.id, cell: ({ row }) => <Link to={`/vendite/${row.original.id}`} className="font-medium text-secondary">{row.original.number}</Link> },
  { id: 'contact', header: 'Lead', accessorFn: (o) => o.contact.name, cell: ({ row }) => <span>{row.original.contact.name}<span className="block text-[12px] text-muted-foreground">{row.original.contact.email}</span></span> },
  { id: 'stage', header: 'Fase', accessorFn: (o) => o.stage, cell: ({ row }) => <StatusChip tone={stageTone(row.original.stage)}>{stageLabels[row.original.stage]}</StatusChip> },
  { id: 'regime', header: 'Regime', accessorFn: (o) => o.taxRegime ?? '', cell: ({ row }) => <span>{row.original.taxRegime ? regimeLabels[row.original.taxRegime] : '—'}</span> },
  { id: 'source', header: 'Fonte', accessorFn: (o) => o.source.campaign ?? o.source.channel, cell: ({ row }) => <span className="text-muted-foreground">{row.original.source.campaign ?? channelLabels[row.original.source.channel]}</span> },
  { id: 'owner', header: 'Commerciale', accessorFn: (o) => o.owner?.name ?? '', cell: ({ row }) => <span>{row.original.owner?.name ?? '—'}</span> },
  { id: 'activity', header: 'Ultima attività', accessorFn: (o) => o.lastActivityAt, cell: ({ row }) => <span className="whitespace-nowrap">{daysAgo(row.original.lastActivityAt)}</span> },
  { id: 'opened', header: 'Aperta il', accessorFn: (o) => o.openedAt, cell: ({ row }) => <span className="whitespace-nowrap">{formatDate(row.original.openedAt)}</span> },
]

function OpportunityList({ filters }: { filters: Filters }) {
  const [stage, setStage] = useState<'open' | 'closed' | 'all'>('open')
  const list = useOpportunities(filters, stage)
  return (
    <div className="border-t">
      <FilterTabs label="Stato" value={stage} onChange={setStage}
        tabs={[{ id: 'open', label: 'Aperte' }, { id: 'closed', label: 'Chiuse' }, { id: 'all', label: 'Tutte' }]} />
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : <DataTable label="Opportunità" data={list.data.items} columns={listColumns} empty="Nessuna opportunità in questo elenco." />}
    </div>
  )
}

const isoDay = (d: Date) => d.toISOString().slice(0, 10)

function StatsView() {
  const [from, setFrom] = useState(() => isoDay(new Date(Date.now() - 29 * 86_400_000)))
  const [to, setTo] = useState(() => isoDay(new Date()))
  const stats = useCrmStats(from, to)
  return (
    <div className="border-t px-5 py-4">
      <div className="mb-4 flex flex-wrap items-end gap-3">
        <div className="grid gap-1.5"><Label htmlFor="stats-from">Dal</Label><Input id="stats-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></div>
        <div className="grid gap-1.5"><Label htmlFor="stats-to">Al</Label><Input id="stats-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></div>
      </div>
      {stats.isPending ? <ListMessage>Caricamento…</ListMessage>
        : stats.isError ? <ListMessage error>{errorMessage(stats.error)}</ListMessage>
          : (
            <>
              <p className="mb-4 text-[15px]"><strong className="text-[22px] font-medium text-title">{stats.data.newLeads}</strong> nuovi lead nel periodo</p>
              <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
                <CountPanel title="Nuovi lead per fonte" rows={stats.data.newBySource} />
                <CountPanel title="Nuovi lead per campagna" rows={stats.data.newByCampaign} />
                <CountPanel title="Nuovi lead per commerciale" rows={stats.data.newByOwner} />
                <CountPanel title="Vinte per commerciale" rows={stats.data.wonByOwner} />
                <CountPanel title="Perse per commerciale" rows={stats.data.lostByOwner} />
                <CountPanel title="Perse per motivo" rows={stats.data.lostByReason} />
              </div>
            </>
          )}
    </div>
  )
}

function CountPanel({ title, rows }: { title: string; rows: { key: string; label: string; count: number }[] }) {
  const max = Math.max(1, ...rows.map((r) => r.count))
  return (
    <section className="rounded-[12px] border p-4">
      <h3 className="mb-3 text-[15px] font-medium text-title">{title}</h3>
      {rows.length === 0 ? <p className="text-sm text-muted-foreground">Nessun dato.</p> : (
        <ul className="flex flex-col gap-2">
          {rows.map((r) => (
            <li key={r.key} className="grid grid-cols-[1fr_auto] items-center gap-x-3 gap-y-1 text-sm">
              <span className="truncate">{r.label}</span>
              <span className="font-medium text-title tabular-nums">{r.count}</span>
              <span className="col-span-2 h-1.5 rounded-full bg-[#e2edfc]" aria-hidden>
                <span className="block h-full rounded-full bg-primary" style={{ width: `${(r.count / max) * 100}%` }} />
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

/** New lead by hand (REQ-CRM-003): the round robin picks the salesperson unless one is chosen. */
export function NewOpportunityDialog({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate()
  const staff = useStaff()
  const [email, setEmail] = useState('')
  const [firstName, setFirstName] = useState('')
  const [lastName, setLastName] = useState('')
  const [phone, setPhone] = useState('')
  const [regime, setRegime] = useState<TaxRegime | 'none'>('none')
  const [channel, setChannel] = useState<Channel>('Manual')
  const [campaign, setCampaign] = useState('')
  const [owner, setOwner] = useState('auto')
  const [note, setNote] = useState('')
  const [consent, setConsent] = useState(false)
  const [key] = useState(() => crypto.randomUUID())
  const save = useCrmMutation(
    () => apiPost<OpportunityDetail>('/opportunities', {
      email, firstName: firstName || null, lastName: lastName || null, phone: phone || null, taxRegime: regime === 'none' ? null : regime,
      sourceChannel: channel, sourceCampaign: campaign || null, ownerStaffUserId: owner === 'auto' ? null : owner, note: note || null,
      marketingConsent: consent ? true : null,
    }, { idempotencyKey: key }),
    'Lead creato',
    (d) => { onClose(); navigate(`/vendite/${d.opportunity.id}`) },
  )
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuovo lead</DialogTitle>
            <DialogDescription>Se l'email è già nota, l'opportunità si aggiunge allo stesso contatto. I lead del sito arrivano da soli.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="lead-email">Email</Label>
            <Input id="lead-email" type="email" required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} />
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-1.5"><Label htmlFor="lead-first">Nome</Label><Input id="lead-first" maxLength={100} value={firstName} onChange={(e) => setFirstName(e.target.value)} /></div>
            <div className="grid gap-1.5"><Label htmlFor="lead-last">Cognome</Label><Input id="lead-last" maxLength={100} value={lastName} onChange={(e) => setLastName(e.target.value)} /></div>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-1.5"><Label htmlFor="lead-phone">Telefono</Label><Input id="lead-phone" type="tel" maxLength={40} value={phone} onChange={(e) => setPhone(e.target.value)} /></div>
            <div className="grid gap-1.5">
              <Label htmlFor="lead-regime">Regime</Label>
              <Select value={regime} onValueChange={(v) => setRegime(v as TaxRegime | 'none')}>
                <SelectTrigger id="lead-regime" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="none">Non indicato</SelectItem>
                  {Object.entries(regimeLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-1.5">
              <Label htmlFor="lead-channel">Fonte</Label>
              <Select value={channel} onValueChange={(v) => setChannel(v as Channel)}>
                <SelectTrigger id="lead-channel" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  {(['Manual', 'Partner', 'MetaAds', 'WebsiteForm', 'Other'] as Channel[]).map((c) => <SelectItem key={c} value={c}>{channelLabels[c]}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
            <div className="grid gap-1.5"><Label htmlFor="lead-campaign">Campagna (facoltativa)</Label><Input id="lead-campaign" maxLength={200} value={campaign} onChange={(e) => setCampaign(e.target.value)} /></div>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="lead-owner">Commerciale</Label>
            <Select value={owner} onValueChange={setOwner}>
              <SelectTrigger id="lead-owner" className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="auto">A turno tra i commerciali disponibili</SelectItem>
                {(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
              </SelectContent>
            </Select>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="lead-note">Nota (facoltativa)</Label>
            <textarea id="lead-note" className={textareaClass} maxLength={10000} value={note} onChange={(e) => setNote(e.target.value)} />
          </div>
          <label className="flex items-start gap-2 text-sm">
            <Checkbox checked={consent} onCheckedChange={(v) => setConsent(v === true)} className="mt-0.5" />
            <span>La persona ha dato il consenso a ricevere offerte (ne resta traccia con data e fonte)</span>
          </label>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!email.trim() || save.isPending}>{save.isPending ? 'Creazione…' : 'Crea lead'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
