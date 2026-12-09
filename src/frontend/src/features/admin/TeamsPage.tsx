import { useState } from 'react'
import { RiAddLine, RiMoreFill } from '@remixicon/react'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, PageHeader, StatStrip, StatusChip, Toolbar, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { apiPatch, apiPost, apiPut } from '@/lib/api'
import { type Staff, type Team, type TeamKind, teamKindLabels, useStaff, useTeams } from './api'
import { StaffPicker } from './StaffPicker'
import { FormError } from './FormError'
import { useAdminMutation } from './useAdminMutation'

type Pending = { kind: 'create' } | { kind: 'edit'; team: Team } | { kind: 'members'; team: Team } | null

type ActiveFilter = 'all' | 'active' | 'inactive'

/** Team (REQ-ORG-002, D-018): operational groups; membership history is kept. */
export function TeamsPage() {
  const teams = useTeams()
  const staff = useStaff()
  const [pending, setPending] = useState<Pending>(null)
  const [filter, setFilter] = useState<ActiveFilter>('all')
  const [search, setSearch] = useState('')
  const close = () => setPending(null)
  const names = new Map((staff.data ?? []).map((s) => [s.id, s.displayName]))

  const all = teams.data ?? []
  const groups: Record<ActiveFilter, Team[]> = { all, active: all.filter((t) => t.isActive), inactive: all.filter((t) => !t.isActive) }
  const q = search.trim().toLowerCase()
  const rows = groups[filter].filter((t) => !q || t.name.toLowerCase().includes(q))
  const people = new Set(groups.active.flatMap((t) => t.memberStaffUserIds))

  const columns: HubColumn<Team>[] = [
    { id: 'name', header: 'Team', accessorFn: (t) => t.name, cell: ({ row }) => <span className="font-medium">{row.original.name}</span> },
    { id: 'kind', header: 'Tipo', accessorFn: (t) => teamKindLabels[t.kind], cell: ({ row }) => <span className="text-foreground">{teamKindLabels[row.original.kind]}</span> },
    {
      id: 'members', header: 'Componenti', accessorFn: (t) => t.memberStaffUserIds.length,
      cell: ({ row }) => {
        const ids = row.original.memberStaffUserIds
        if (ids.length === 0) return <span className="text-muted-foreground">Nessuno</span>
        return <span className="text-foreground">{ids.map((id) => names.get(id) ?? '…').sort((a, b) => a.localeCompare(b, 'it')).join(', ')}</span>
      },
    },
    {
      id: 'status', header: 'Stato', accessorFn: (t) => (t.isActive ? 1 : 0),
      cell: ({ row }) => <StatusChip tone={row.original.isActive ? 'success' : 'neutral'}>{row.original.isActive ? 'Attivo' : 'Disattivato'}</StatusChip>,
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => (
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <Button variant="ghost" size="icon" aria-label={`Azioni per ${row.original.name}`}><RiMoreFill /></Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            <DropdownMenuItem onSelect={() => setPending({ kind: 'members', team: row.original })}>Componenti</DropdownMenuItem>
            <DropdownMenuItem onSelect={() => setPending({ kind: 'edit', team: row.original })}>Modifica</DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      ),
    },
  ]

  return (
    <>
      <PageHeader title="Team" count={teams.data?.length} />
      <StatStrip stats={[
        { label: 'Team attivi', value: groups.active.length },
        { label: 'Persone nei team', value: people.size },
        { label: 'Team disattivati', value: groups.inactive.length },
        { label: 'Tipi di team', value: new Set(groups.active.map((t) => t.kind)).size },
      ]} />
      <FilterTabs label="Filtra i team" value={filter} onChange={setFilter} tabs={[
        { id: 'all', label: 'Tutti' }, { id: 'active', label: 'Attivi' }, { id: 'inactive', label: 'Disattivati' },
      ]} />
      <Toolbar search={search} onSearch={setSearch} placeholder="Cerca un team">
        <TintedButton onClick={() => setPending({ kind: 'create' })}><RiAddLine aria-hidden /> Nuovo team</TintedButton>
      </Toolbar>
      {teams.isPending ? <ListMessage>Caricamento…</ListMessage>
        : teams.isError ? <ListMessage error>Impossibile caricare i team.</ListMessage>
          : <DataTable label="Team" data={rows} columns={columns} empty={q ? 'Nessun team corrisponde alla ricerca.' : 'Nessun team in questo elenco.'} />}

      {(pending?.kind === 'create' || pending?.kind === 'edit') && (
        <TeamDialog team={pending.kind === 'edit' ? pending.team : undefined} onClose={close} />
      )}
      {pending?.kind === 'members' && <MembersDialog team={pending.team} staff={staff.data ?? []} onClose={close} />}
    </>
  )
}

function TeamDialog({ team, onClose }: { team?: Team; onClose: () => void }) {
  const [name, setName] = useState(team?.name ?? '')
  const [kind, setKind] = useState<TeamKind>(team?.kind ?? 'Operational')
  const [active, setActive] = useState(team?.isActive ?? true)
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const save = useAdminMutation(
    () => team
      ? apiPatch(`/teams/${team.id}`, { name, isActive: active }, team.version)
      : apiPost('/teams', { name, kind }, { idempotencyKey }),
    team ? 'Team aggiornato.' : 'Team creato.',
    onClose,
    { inlineErrors: true },
  )

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>{team ? 'Modifica team' : 'Nuovo team'}</DialogTitle>
            <DialogDescription>{team ? teamKindLabels[team.kind] : 'I componenti si aggiungono dopo la creazione.'}</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="team-name">Nome</Label>
            <Input id="team-name" required value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          {!team && (
            <div className="grid gap-1.5">
              <Label htmlFor="team-kind">Tipo</Label>
              <Select value={kind} onValueChange={(v) => setKind(v as TeamKind)}>
                <SelectTrigger id="team-kind" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  {Object.entries(teamKindLabels).map(([value, label]) => <SelectItem key={value} value={value}>{label}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
          )}
          {team && (
            <Label className="flex items-center gap-2.5 font-normal">
              <Checkbox checked={active} onCheckedChange={(v) => setActive(v === true)} /> Team attivo
            </Label>
          )}
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending}>{team ? 'Salva' : 'Crea team'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function MembersDialog({ team, staff, onClose }: { team: Team; staff: Staff[]; onClose: () => void }) {
  const [selected, setSelected] = useState(team.memberStaffUserIds)
  const save = useAdminMutation(
    () => apiPut(`/teams/${team.id}/members`, { staffUserIds: selected }, team.version),
    'Componenti aggiornati.',
    onClose,
    { inlineErrors: true },
  )
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Componenti di {team.name}</DialogTitle>
          <DialogDescription>Chi esce dal team resta nello storico con le date.</DialogDescription>
        </DialogHeader>
        <StaffPicker label="Persone" staff={staff} selected={selected} onChange={setSelected} />
        <FormError error={save.error} />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button disabled={save.isPending} onClick={() => save.mutate(undefined)}>Salva componenti</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
