import { useState } from 'react'
import { RiAddLine, RiMoreFill } from '@remixicon/react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, PageHeader, StatStrip, StatusChip, Toolbar, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from '@/components/ui/dialog'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { apiPatch, apiPost } from '@/lib/api'
import { type Staff, formatDateTime, initials, staffStatus, useStaff } from './api'
import { FormError } from './FormError'
import { useAdminMutation } from './useAdminMutation'

type Pending =
  | { kind: 'create' }
  | { kind: 'edit'; staff: Staff }
  | { kind: 'deactivate'; staff: Staff }
  | { kind: 'leave'; staff: Staff }
  | null

type StaffFilter = 'all' | 'active' | 'inactive' | 'left'

/** Personale (REQ-ORG-001, D-077): who can sign in to the Hub. */
export function StaffPage() {
  const staff = useStaff()
  const me = useCurrentUser().data
  const [pending, setPending] = useState<Pending>(null)
  const [filter, setFilter] = useState<StaffFilter>('all')
  const [search, setSearch] = useState('')
  const close = () => setPending(null)

  const reactivate = useAdminMutation((s: Staff) => apiPatch(`/staff/${s.id}`, { isActive: true }, s.version), 'Persona riattivata.')
  const deactivate = useAdminMutation((s: Staff) => apiPatch(`/staff/${s.id}`, { isActive: false }, s.version), 'Persona disattivata: perde l\'accesso entro un minuto.', close)
  const leave = useAdminMutation((s: Staff) => apiPatch(`/staff/${s.id}`, { hasLeft: true }, s.version), 'Uscita registrata.', close)

  const all = staff.data ?? []
  const groups: Record<StaffFilter, Staff[]> = {
    all,
    active: all.filter((s) => s.isActive),
    inactive: all.filter((s) => !s.isActive && !s.leftAt),
    left: all.filter((s) => s.leftAt),
  }
  const q = search.trim().toLowerCase()
  const rows = groups[filter].filter((s) => !q || s.displayName.toLowerCase().includes(q) || s.email.includes(q))

  const columns: HubColumn<Staff>[] = [
    {
      id: 'name', header: 'Persona', accessorFn: (s) => s.displayName,
      cell: ({ row }) => (
        <div className="flex items-center gap-3">
          <span aria-hidden className="flex size-8 shrink-0 items-center justify-center rounded-full bg-[#3864a0] text-[11px] font-semibold text-white">
            {initials(row.original.displayName)}
          </span>
          <span className="font-medium">{row.original.displayName}</span>
        </div>
      ),
    },
    { id: 'email', header: 'Email', accessorFn: (s) => s.email, cell: ({ row }) => <span className="text-foreground">{row.original.email}</span> },
    {
      id: 'status', header: 'Stato', accessorFn: (s) => staffStatus(s).label,
      cell: ({ row }) => {
        const status = staffStatus(row.original)
        return <StatusChip tone={status.variant === 'success' ? 'success' : status.variant === 'danger' ? 'danger' : 'neutral'}>{status.label}</StatusChip>
      },
    },
    {
      id: 'role', header: 'Ruolo', accessorFn: (s) => (s.isSuperAdmin ? 1 : 0),
      cell: ({ row }) => (row.original.isSuperAdmin ? <StatusChip tone="primary">Super Admin</StatusChip> : <span className="text-muted-foreground">Personale</span>),
    },
    {
      id: 'lastLogin', header: 'Ultimo accesso', accessorFn: (s) => s.lastLoginAt ?? '',
      cell: ({ row }) => <span className="whitespace-nowrap text-foreground">{formatDateTime(row.original.lastLoginAt)}</span>,
    },
    {
      id: 'actions', header: () => <span className="sr-only">Azioni</span>, enableSorting: false,
      cell: ({ row }) => {
        const s = row.original
        if (s.leftAt) return null
        return (
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <Button variant="ghost" size="icon" aria-label={`Azioni per ${s.displayName}`}><RiMoreFill /></Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuItem onSelect={() => setPending({ kind: 'edit', staff: s })}>Modifica</DropdownMenuItem>
              {s.isActive
                ? <DropdownMenuItem onSelect={() => setPending({ kind: 'deactivate', staff: s })}>Disattiva</DropdownMenuItem>
                : <DropdownMenuItem onSelect={() => reactivate.mutate(s)}>Riattiva</DropdownMenuItem>}
              <DropdownMenuSeparator />
              <DropdownMenuItem variant="destructive" onSelect={() => setPending({ kind: 'leave', staff: s })}>Registra uscita</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        )
      },
    },
  ]

  return (
    <>
      <PageHeader title="Personale" count={staff.data?.length} />
      <StatStrip stats={[
        { label: 'Persone attive', value: groups.active.length, hint: 'possono accedere' },
        { label: 'Super Amministratori', value: all.filter((s) => s.isActive && s.isSuperAdmin).length },
        { label: 'Disattivate', value: groups.inactive.length },
        { label: 'Uscite', value: groups.left.length, hint: 'storico conservato' },
      ]} />
      <FilterTabs label="Filtra il personale" value={filter} onChange={setFilter} tabs={[
        { id: 'all', label: 'Tutti' }, { id: 'active', label: 'Attivi' },
        { id: 'inactive', label: 'Disattivati' }, { id: 'left', label: 'Usciti' },
      ]} />
      <Toolbar search={search} onSearch={setSearch} placeholder="Cerca per nome o email">
        <TintedButton onClick={() => setPending({ kind: 'create' })}><RiAddLine aria-hidden /> Abilita persona</TintedButton>
      </Toolbar>
      {staff.isPending ? <ListMessage>Caricamento…</ListMessage>
        : staff.isError ? <ListMessage error>Impossibile caricare il personale.</ListMessage>
          : <DataTable label="Personale" data={rows} columns={columns} empty={q ? 'Nessuna persona corrisponde alla ricerca.' : 'Nessuna persona in questo elenco.'} />}

      {(pending?.kind === 'create' || pending?.kind === 'edit') && (
        <StaffDialog staff={pending.kind === 'edit' ? pending.staff : undefined} canGrantSuperAdmin={!!me?.isSuperAdmin} onClose={close} />
      )}
      <ConfirmDialog
        open={pending?.kind === 'deactivate'} onOpenChange={(o) => !o && close()}
        title="Disattivare la persona?"
        description="Non potrà più accedere al Business Hub (entro un minuto) e lascerà i micro team di cui è tax analyst. Potrai riattivarla in seguito."
        confirmLabel="Disattiva" pending={deactivate.isPending}
        onConfirm={() => pending?.kind === 'deactivate' && deactivate.mutate(pending.staff, { onError: close })}
      />
      <ConfirmDialog
        open={pending?.kind === 'leave'} onOpenChange={(o) => !o && close()}
        title="Registrare l'uscita?"
        description="La persona perde l'accesso e lascia team e micro team. Note, attività e storico restano a suo nome. L'uscita non si annulla."
        confirmLabel="Registra uscita" pending={leave.isPending}
        onConfirm={() => pending?.kind === 'leave' && leave.mutate(pending.staff, { onError: close })}
      />
    </>
  )
}

function StaffDialog({ staff, canGrantSuperAdmin, onClose }: { staff?: Staff; canGrantSuperAdmin: boolean; onClose: () => void }) {
  const [email, setEmail] = useState('')
  const [name, setName] = useState(staff?.displayName ?? '')
  const [superAdmin, setSuperAdmin] = useState(staff?.isSuperAdmin ?? false)
  const [idempotencyKey] = useState(() => crypto.randomUUID())

  const save = useAdminMutation(
    () => staff
      ? apiPatch(`/staff/${staff.id}`, {
        displayName: name,
        isSuperAdmin: superAdmin !== staff.isSuperAdmin ? superAdmin : undefined,
      }, staff.version)
      : apiPost('/staff', { email, displayName: name, isSuperAdmin: superAdmin }, { idempotencyKey }),
    staff ? 'Modifiche salvate.' : 'Persona abilitata: ora può accedere con Google.',
    onClose,
    { inlineErrors: true },
  )

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>{staff ? 'Modifica persona' : 'Abilita una persona'}</DialogTitle>
            <DialogDescription>
              {staff ? staff.email : 'Usa l\'indirizzo Google Workspace aziendale: al primo accesso l\'account viene collegato.'}
            </DialogDescription>
          </DialogHeader>
          {!staff && (
            <div className="grid gap-1.5">
              <Label htmlFor="staff-email">Email aziendale</Label>
              <Input id="staff-email" type="email" required autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} />
            </div>
          )}
          <div className="grid gap-1.5">
            <Label htmlFor="staff-name">Nome e cognome</Label>
            <Input id="staff-name" required value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          {canGrantSuperAdmin && (
            <Label className="flex items-start gap-2.5 font-normal">
              <Checkbox checked={superAdmin} onCheckedChange={(v) => setSuperAdmin(v === true)} className="mt-0.5" />
              <span>
                Super Amministratore
                <span className="block text-xs text-muted-foreground">Può assegnare ruoli e recuperare elementi cancellati.</span>
              </span>
            </Label>
          )}
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={save.isPending}>{staff ? 'Salva' : 'Abilita'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
