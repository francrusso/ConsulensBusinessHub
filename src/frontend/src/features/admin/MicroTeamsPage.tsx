import { useState } from 'react'
import { RiAddLine, RiMoreFill } from '@remixicon/react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, PageHeader, StatStrip, StatusChip, Toolbar, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { apiPatch, apiPost, apiPut } from '@/lib/api'
import { type MicroTeam, type Staff, useMicroTeams, useStaff } from './api'
import { StaffPicker } from './StaffPicker'
import { FormError } from './FormError'
import { useAdminMutation } from './useAdminMutation'

type Pending =
  | { kind: 'create' }
  | { kind: 'rename'; team: MicroTeam }
  | { kind: 'members'; team: MicroTeam }
  | { kind: 'deactivate'; team: MicroTeam }
  | null

type ActiveFilter = 'all' | 'active' | 'inactive'

/**
 * Micro team (REQ-ORG-003, D-020…D-022): a commercialista and their tax analysts.
 * The Hub is the source; every change is queued for the Platform, which extends client visibility.
 */
export function MicroTeamsPage() {
  const microTeams = useMicroTeams()
  const staff = useStaff()
  const [pending, setPending] = useState<Pending>(null)
  const [filter, setFilter] = useState<ActiveFilter>('all')
  const [search, setSearch] = useState('')
  const close = () => setPending(null)
  const names = new Map((staff.data ?? []).map((s) => [s.id, s.displayName]))

  const deactivate = useAdminMutation(
    (t: MicroTeam) => apiPatch(`/micro-teams/${t.id}`, { isActive: false }, t.version),
    'Micro team disattivato: la Piattaforma revoca la visibilità ai tax analyst.',
    close,
  )

  const all = microTeams.data ?? []
  const groups: Record<ActiveFilter, MicroTeam[]> = { all, active: all.filter((t) => t.isActive), inactive: all.filter((t) => !t.isActive) }
  const q = search.trim().toLowerCase()
  const rows = groups[filter].filter((t) => !q || t.name.toLowerCase().includes(q) || (names.get(t.advisorStaffUserId) ?? '').toLowerCase().includes(q))
  const analysts = new Set(groups.active.flatMap((t) => t.taxAnalystStaffUserIds))

  const columns: HubColumn<MicroTeam>[] = [
    { id: 'name', header: 'Micro team', accessorFn: (t) => t.name, cell: ({ row }) => <span className="font-medium">{row.original.name}</span> },
    { id: 'advisor', header: 'Commercialista', accessorFn: (t) => names.get(t.advisorStaffUserId) ?? '', cell: ({ row }) => <span>{names.get(row.original.advisorStaffUserId) ?? '…'}</span> },
    { id: 'platformId', header: 'ID Piattaforma', accessorFn: (t) => t.advisorPlatformUserId, cell: ({ row }) => <span className="text-foreground">{row.original.advisorPlatformUserId}</span> },
    {
      id: 'analysts', header: 'Tax analyst', accessorFn: (t) => t.taxAnalystStaffUserIds.length,
      cell: ({ row }) => {
        const ids = row.original.taxAnalystStaffUserIds
        return ids.length === 0
          ? <span className="text-muted-foreground">Nessuno</span>
          : <span className="text-foreground">{ids.map((id) => names.get(id) ?? '…').sort((a, b) => a.localeCompare(b, 'it')).join(', ')}</span>
      },
    },
    {
      id: 'status', header: 'Stato', accessorFn: (t) => (t.isActive ? 1 : 0),
      cell: ({ row }) => <StatusChip tone={row.original.isActive ? 'success' : 'neutral'}>{row.original.isActive ? 'Attivo' : 'Disattivato'}</StatusChip>,
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => {
        const t = row.original
        return (
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <Button variant="ghost" size="icon" aria-label={`Azioni per ${t.name}`}><RiMoreFill /></Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              {t.isActive && <DropdownMenuItem onSelect={() => setPending({ kind: 'members', team: t })}>Tax analyst</DropdownMenuItem>}
              <DropdownMenuItem onSelect={() => setPending({ kind: 'rename', team: t })}>Rinomina</DropdownMenuItem>
              {t.isActive && (
                <>
                  <DropdownMenuSeparator />
                  <DropdownMenuItem variant="destructive" onSelect={() => setPending({ kind: 'deactivate', team: t })}>Disattiva</DropdownMenuItem>
                </>
              )}
            </DropdownMenuContent>
          </DropdownMenu>
        )
      },
    },
  ]

  return (
    <>
      <PageHeader title="Micro team" count={microTeams.data?.length} />
      <StatStrip stats={[
        { label: 'Micro team attivi', value: groups.active.length },
        { label: 'Commercialisti', value: new Set(groups.active.map((t) => t.advisorStaffUserId)).size },
        { label: 'Tax analyst assegnati', value: analysts.size },
        { label: 'Disattivati', value: groups.inactive.length },
      ]} />
      <FilterTabs label="Filtra i micro team" value={filter} onChange={setFilter} tabs={[
        { id: 'all', label: 'Tutti' }, { id: 'active', label: 'Attivi' }, { id: 'inactive', label: 'Disattivati' },
      ]} />
      <Toolbar search={search} onSearch={setSearch} placeholder="Cerca per nome o commercialista">
        <TintedButton onClick={() => setPending({ kind: 'create' })}><RiAddLine aria-hidden /> Nuovo micro team</TintedButton>
      </Toolbar>
      {microTeams.isPending ? <ListMessage>Caricamento…</ListMessage>
        : microTeams.isError ? <ListMessage error>Impossibile caricare i micro team.</ListMessage>
          : <DataTable label="Micro team" data={rows} columns={columns} empty={q ? 'Nessun micro team corrisponde alla ricerca.' : 'Nessun micro team in questo elenco.'} />}

      {pending?.kind === 'create' && <CreateDialog staff={staff.data ?? []} onClose={close} />}
      {pending?.kind === 'rename' && <RenameDialog team={pending.team} onClose={close} />}
      {pending?.kind === 'members' && <AnalystsDialog team={pending.team} staff={staff.data ?? []} onClose={close} />}
      <ConfirmDialog
        open={pending?.kind === 'deactivate'} onOpenChange={(o) => !o && close()}
        title="Disattivare il micro team?"
        description="I tax analyst perdono subito la visibilità dei clienti nella Piattaforma. Un micro team disattivato non si riattiva: se serve, se ne crea uno nuovo."
        confirmLabel="Disattiva" pending={deactivate.isPending}
        onConfirm={() => pending?.kind === 'deactivate' && deactivate.mutate(pending.team, { onError: close })}
      />
    </>
  )
}

function CreateDialog({ staff, onClose }: { staff: Staff[]; onClose: () => void }) {
  const [name, setName] = useState('')
  const [advisor, setAdvisor] = useState('')
  const [platformId, setPlatformId] = useState('')
  const [analysts, setAnalysts] = useState<string[]>([])
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const active = staff.filter((s) => s.isActive).sort((a, b) => a.displayName.localeCompare(b.displayName, 'it'))

  const save = useAdminMutation(
    () => apiPost('/micro-teams', {
      name, advisorStaffUserId: advisor, advisorPlatformUserId: Number(platformId), taxAnalystStaffUserIds: analysts,
    }, { idempotencyKey }),
    'Micro team creato e inviato alla Piattaforma.',
    onClose,
    { inlineErrors: true },
  )

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuovo micro team</DialogTitle>
            <DialogDescription>Un commercialista e i tax analyst che lavorano con lui.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="mt-name">Nome</Label>
            <Input id="mt-name" required placeholder="es. Team Conti" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="grid gap-3 sm:grid-cols-[1fr_160px]">
            <div className="grid gap-1.5">
              <Label htmlFor="mt-advisor">Commercialista</Label>
              <Select value={advisor} onValueChange={(v) => { setAdvisor(v); setAnalysts((a) => a.filter((x) => x !== v)) }} required>
                <SelectTrigger id="mt-advisor" className="w-full"><SelectValue placeholder="Scegli la persona" /></SelectTrigger>
                <SelectContent>
                  {active.map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="mt-platform">ID nella Piattaforma</Label>
              <Input id="mt-platform" required inputMode="numeric" pattern="[0-9]+" value={platformId}
                onChange={(e) => setPlatformId(e.target.value)} aria-describedby="mt-platform-help" />
            </div>
          </div>
          <p id="mt-platform-help" className="-mt-2 text-xs text-muted-foreground">
            Numero dell'utente commercialista nella Piattaforma. Sarà scelto da un elenco quando il Hub leggerà i dati della Piattaforma.
          </p>
          <StaffPicker label="Tax analyst" staff={staff} selected={analysts} onChange={setAnalysts} exclude={advisor ? [advisor] : []} />
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending || !advisor}>Crea micro team</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function RenameDialog({ team, onClose }: { team: MicroTeam; onClose: () => void }) {
  const [name, setName] = useState(team.name)
  const save = useAdminMutation(() => apiPatch(`/micro-teams/${team.id}`, { name }, team.version), 'Micro team rinominato.', onClose, { inlineErrors: true })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Rinomina micro team</DialogTitle>
            <DialogDescription>Il nome è visibile solo nel Hub.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="mt-rename">Nome</Label>
            <Input id="mt-rename" required value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending}>Salva</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function AnalystsDialog({ team, staff, onClose }: { team: MicroTeam; staff: Staff[]; onClose: () => void }) {
  const [selected, setSelected] = useState(team.taxAnalystStaffUserIds)
  const save = useAdminMutation(
    () => apiPut(`/micro-teams/${team.id}/members`, { taxAnalystStaffUserIds: selected }, team.version),
    'Tax analyst aggiornati e inviati alla Piattaforma.',
    onClose,
    { inlineErrors: true },
  )
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Tax analyst di {team.name}</DialogTitle>
          <DialogDescription>Chi viene tolto perde subito la visibilità dei clienti nella Piattaforma.</DialogDescription>
        </DialogHeader>
        <StaffPicker label="Tax analyst" staff={staff} selected={selected} onChange={setSelected} exclude={[team.advisorStaffUserId]} />
        <FormError error={save.error} />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button disabled={save.isPending} onClick={() => save.mutate(undefined)}>Salva</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
