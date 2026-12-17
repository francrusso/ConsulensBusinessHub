import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { RiAddLine, RiAlarmWarningLine, RiLayoutColumnLine, RiListUnordered } from '@remixicon/react'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { CustomerPicker, type PickedCustomer } from '@/components/common/CustomerPicker'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useMicroTeams } from '@/features/admin/api'
import { useCan } from '@/features/auth/useCurrentUser'
import { formatDate } from '@/features/customers/api'
import { ViewSwitch } from '@/features/tasks/ViewSwitch'
import { apiPost, errorMessage } from '@/lib/api'
import {
  type BoardFilters, type CaseSummary, type CaseType, type Stage, daysAgo, slaLabel, slaTone, sourceLabels, useCaseBoard, useCaseList, useCaseMutation,
  useCaseTypes,
} from './api'

type View = 'board' | 'list'
type Status = 'open' | 'closed' | 'all'

/** Pratiche (REQ-PRA-005, 009): board by stage of a type, or list; "mine" = my micro teams and me as responsible. */
export function CasesPage() {
  const types = useCaseTypes()
  const teams = useMicroTeams()
  const [typeId, setTypeId] = useState<string>()
  const [view, setView] = useState<View>('board')
  const [mine, setMine] = useState(false)
  const [late, setLate] = useState(false)
  const [microTeamId, setMicroTeamId] = useState<string>()
  const [status, setStatus] = useState<Status>('open')
  const [creating, setCreating] = useState(false)
  const canWrite = useCan('cases.write')
  const activeType = types.data?.find((t) => t.id === typeId) ?? types.data?.[0]
  const filters: BoardFilters = { mine, late, microTeamId }

  return (
    <Page>
      <PageHeader title="Pratiche" actions={canWrite && (
        <Button onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova pratica</Button>
      )} />
      {types.isPending ? <ListMessage>Caricamento…</ListMessage>
        : types.isError ? <ListMessage error>{errorMessage(types.error)}</ListMessage>
          : activeType && (
            <>
              <FilterTabs label="Tipo di pratica" value={activeType.id} onChange={setTypeId}
                tabs={(types.data ?? []).map((t) => ({ id: t.id, label: t.name }))} />
              <div className="flex flex-wrap items-center gap-2.5 px-[22px] py-4">
                <Select value={mine ? 'mine' : 'all'} onValueChange={(v) => setMine(v === 'mine')}>
                  <SelectTrigger aria-label="Di chi" className="w-[170px]"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    <SelectItem value="mine">Le mie pratiche</SelectItem>
                    <SelectItem value="all">Tutte le pratiche</SelectItem>
                  </SelectContent>
                </Select>
                {view === 'list' && (
                  <Select value={status} onValueChange={(v) => setStatus(v as Status)}>
                    <SelectTrigger aria-label="Stato" className="w-[160px]"><SelectValue /></SelectTrigger>
                    <SelectContent>
                      <SelectItem value="open">Aperte</SelectItem>
                      <SelectItem value="closed">Evase</SelectItem>
                      <SelectItem value="all">Tutti gli stati</SelectItem>
                    </SelectContent>
                  </Select>
                )}
                <Select value={microTeamId ?? 'all'} onValueChange={(v) => setMicroTeamId(v === 'all' ? undefined : v)}>
                  <SelectTrigger aria-label="Micro team" className="w-[180px]"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    <SelectItem value="all">Tutti i micro team</SelectItem>
                    {(teams.data ?? []).filter((t) => t.isActive || t.id === microTeamId).map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
                  </SelectContent>
                </Select>
                <label className="flex items-center gap-2 pl-1 text-[15px] text-foreground">
                  <Checkbox checked={late} onCheckedChange={(v) => setLate(v === true)} /> In ritardo
                </label>
                <div className="flex-1" />
                <ViewSwitch label="Vista" value={view} onChange={setView} options={[
                  { id: 'board', label: 'Bacheca', icon: <RiLayoutColumnLine aria-hidden /> },
                  { id: 'list', label: 'Elenco', icon: <RiListUnordered aria-hidden /> },
                ]} />
              </div>
              {view === 'board' ? <Board type={activeType} filters={filters} /> : <CaseList type={activeType} filters={filters} status={status} />}
            </>
          )}
      {creating && types.data && <NewCaseDialog types={types.data} defaultTypeId={activeType?.id} onClose={() => setCreating(false)} />}
    </Page>
  )
}

/** Colour of a stage column: the stages have none of their own, so one from the Figma palette by position; the final one is green. */
const stagePalette = ['#2c6bff', '#8b5cf6', '#f97316', '#0ea5e9', '#d946ef', '#eab308', '#64748b']
const stageColor = (s: Stage, i: number) => s.isFinal ? '#1f9d6b' : stagePalette[i % stagePalette.length]

function Board({ type, filters }: { type: CaseType; filters: BoardFilters }) {
  const board = useCaseBoard(type.id, filters)
  if (board.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (board.isError) return <ListMessage error>{errorMessage(board.error)}</ListMessage>
  return (
    <div className="flex min-h-[420px] flex-1 gap-3 overflow-x-auto border-t border-line px-[22px] py-4">
      {board.data.columns.map((col, i) => (
        <section key={col.stage.id} aria-label={col.stage.name}
          className="relative flex min-w-[218px] flex-[1_0_218px] flex-col overflow-hidden rounded-[14px] bg-[#f6f8fc]">
          <span aria-hidden className="absolute inset-x-0 top-0 h-[3px]" style={{ backgroundColor: stageColor(col.stage, i) }} />
          <header className="flex items-center gap-2 px-3 pt-3 pb-2">
            <span aria-hidden className="size-2 shrink-0 rounded-full" style={{ backgroundColor: stageColor(col.stage, i) }} />
            <h2 className="min-w-0 truncate font-sans text-[14px] leading-[21px] font-medium text-title">{col.stage.name}</h2>
            <span className="text-[13px] text-muted-foreground">{col.cases.length}</span>
          </header>
          {col.stage.waitingOnCustomer && (
            <span className="mx-2 self-start rounded-[6px] bg-[#fff4e5] px-2 py-0.5 text-[11px] leading-4 font-medium text-[#9a3412]">In attesa del cliente</span>
          )}
          <div className="flex flex-col gap-2 overflow-y-auto px-2 pt-1 pb-3">
            {col.cases.length === 0 && <p className="px-2 py-4 text-center text-[13px] text-muted-foreground">Nessuna pratica</p>}
            {col.cases.map((c) => <CaseCard key={c.id} c={c} />)}
          </div>
        </section>
      ))}
    </div>
  )
}

function CaseCard({ c }: { c: CaseSummary }) {
  const tone = slaTone(c.sla)
  return (
    <Link to={`/pratiche/${c.id}`}
      className={`block rounded-[10px] border bg-card p-3 no-underline shadow-[0_1px_1px_rgba(29,45,68,.06)] hover:border-primary/40 ${
        tone === 'danger' ? 'border-l-4 border-l-[#d64550]' : tone === 'warning' ? 'border-l-4 border-l-[#e0a526]' : ''}`}>
      <div className="flex items-center gap-2 text-[12px] leading-[18px] text-muted-foreground">
        <span className="font-medium text-secondary">{c.number}</span>
        {c.taxYear && <span>· {c.taxYear}</span>}
        <span className="ml-auto">{daysAgo(c.stageEnteredAt)}</span>
      </div>
      <div className="pt-1 text-[14px] leading-[21px] font-medium text-title">{c.customer.name}</div>
      <div className="truncate text-[13px] leading-[19.5px] text-foreground">{c.serviceName}</div>
      <div className="flex flex-wrap items-center gap-1.5 pt-2 text-[12px] leading-[18px] text-muted-foreground">
        {c.microTeam ? <span>{c.microTeam.name}</span> : <span className="text-[#b12a38]">Senza micro team</span>}
        {c.responsible && <span>· {c.responsible.name}</span>}
      </div>
      {c.sla && c.sla.state !== 'Ok' && (
        <div className={`mt-2 flex items-center gap-1 text-[12px] ${tone === 'danger' ? 'text-danger-foreground' : 'text-[#8a5a00]'}`}>
          <RiAlarmWarningLine className="size-3.5" aria-hidden /> {slaLabel(c.sla)}
        </div>
      )}
    </Link>
  )
}

const listColumns: HubColumn<CaseSummary>[] = [
  { id: 'number', header: 'Pratica', accessorFn: (c) => c.id, cell: ({ row }) => <Link to={`/pratiche/${row.original.id}`} className="font-medium text-secondary">{row.original.number}</Link> },
  { id: 'customer', header: 'Cliente', accessorFn: (c) => c.customer.name, cell: ({ row }) => <Link to={`/clienti/${row.original.customer.customerId}`} className="text-title">{row.original.customer.name}</Link> },
  { id: 'service', header: 'Servizio', accessorFn: (c) => c.serviceName, cell: ({ row }) => <span>{row.original.serviceName}{row.original.taxYear ? ` ${row.original.taxYear}` : ''}</span> },
  { id: 'stage', header: 'Fase', accessorFn: (c) => c.stageName, cell: ({ row }) => <StatusChip tone={row.original.closedAt ? 'success' : 'primary'}>{row.original.stageName}</StatusChip> },
  { id: 'team', header: 'Micro team', accessorFn: (c) => c.microTeam?.name ?? '', cell: ({ row }) => row.original.microTeam ? <span>{row.original.microTeam.name}</span> : <span className="text-[#b12a38]">Senza micro team</span> },
  {
    id: 'sla', header: 'SLA', accessorFn: (c) => c.sla?.elapsedDays ?? -1,
    cell: ({ row }) => row.original.sla && row.original.sla.state !== 'Ok'
      ? <StatusChip tone={slaTone(row.original.sla) === 'danger' ? 'danger' : 'warning'}>{row.original.sla.elapsedDays} gg</StatusChip>
      : <span className="text-muted-foreground">—</span>,
  },
  { id: 'source', header: 'Origine', accessorFn: (c) => c.source, cell: ({ row }) => <span className="text-muted-foreground">{sourceLabels[row.original.source]}</span> },
  { id: 'opened', header: 'Aperta il', accessorFn: (c) => c.openedAt, cell: ({ row }) => <span className="whitespace-nowrap">{formatDate(row.original.openedAt)}</span> },
]

function CaseList({ type, filters, status }: { type: CaseType; filters: BoardFilters; status: Status }) {
  const params = new URLSearchParams({ typeId: type.id, status, limit: '100' })
  if (filters.mine) params.set('mine', 'true')
  if (filters.late) params.set('late', 'true')
  if (filters.microTeamId) params.set('microTeamId', filters.microTeamId)
  const list = useCaseList(params)
  return (
    <div className="border-t border-line">
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : <DataTable label="Pratiche" data={list.data.items} columns={listColumns} empty="Nessuna pratica in questo elenco." />}
    </div>
  )
}

function NewCaseDialog({ types, defaultTypeId, onClose, customer: fixedCustomer }: {
  types: CaseType[]; defaultTypeId?: string; onClose: () => void; customer?: PickedCustomer
}) {
  const navigate = useNavigate()
  const [typeId, setTypeId] = useState(defaultTypeId ?? types[0]?.id ?? '')
  const [customer, setCustomer] = useState<PickedCustomer | null>(fixedCustomer ?? null)
  const type = types.find((t) => t.id === typeId)
  const isTaxReturn = type?.code === 'TaxReturn'
  const namedByType = isTaxReturn || !!type?.code.startsWith('Activation') // the service is the type itself (D-162: one per regime)
  const [service, setService] = useState('')
  const [taxYear, setTaxYear] = useState(() => String(new Date().getFullYear() - 1))
  const [key] = useState(() => crypto.randomUUID())
  const save = useCaseMutation(
    () => apiPost<CaseSummary>('/cases', {
      customerId: customer?.customerId, caseTypeId: typeId, serviceName: namedByType && !service.trim() ? type?.name : service,
      taxYear: isTaxReturn ? Number(taxYear) : null,
    }, { idempotencyKey: key }),
    'Pratica creata',
    (c) => { onClose(); navigate(`/pratiche/${c.id}`) },
  )
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuova pratica</DialogTitle>
            <DialogDescription>Per i casi non automatici: le pratiche dei servizi plus nascono dagli ordini pagati, le dichiarazioni dalla Piattaforma.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="case-type">Tipo</Label>
            <Select value={typeId} onValueChange={setTypeId}>
              <SelectTrigger id="case-type" className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>{types.map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}</SelectContent>
            </Select>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="case-customer">Cliente</Label>
            <CustomerPicker id="case-customer" value={customer} onChange={setCustomer} disabled={!!fixedCustomer} />
          </div>
          <div className="grid gap-4 sm:grid-cols-[1fr_120px]">
            <div className="grid gap-1.5">
              <Label htmlFor="case-service">Servizio</Label>
              <Input id="case-service" value={service} onChange={(e) => setService(e.target.value)} required={!namedByType} maxLength={200}
                placeholder={namedByType ? type?.name : 'es. Rateizzazione cartella'} />
            </div>
            {isTaxReturn && (
              <div className="grid gap-1.5">
                <Label htmlFor="case-year">Anno d'imposta</Label>
                <Input id="case-year" inputMode="numeric" pattern="[0-9]{4}" value={taxYear} onChange={(e) => setTaxYear(e.target.value)} required />
              </div>
            )}
          </div>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!customer || save.isPending}>{save.isPending ? 'Creazione…' : 'Crea pratica'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export { NewCaseDialog }
