import { useState } from 'react'
import { useInfiniteQuery } from '@tanstack/react-query'
import { FilterTabs, ListMessage, Page, PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { apiGet, errorMessage } from '@/lib/api'
import { formatDateTime, usePermissionCatalogue, useStaff } from './api'

type Json = null | boolean | number | string | Json[] | { [key: string]: Json }
type AuditEntry = {
  id: number; at: string; staffUserId: string | null; action: string; entityType: string; entityId: string
  before: { [key: string]: Json } | null; after: { [key: string]: Json } | null; correlationId: string | null
}
type Filter = 'all' | 'StaffUser' | 'Team' | 'MicroTeam' | 'CustomerNote' | 'CustomerContactLog' | 'Role'

const actionLabels: Record<string, string> = {
  'staff.created': 'ha abilitato una persona', 'staff.updated': 'ha modificato una persona', 'staff.left': "ha registrato l'uscita di una persona",
  'staff.bootstrap_super_admin': 'primo Super Amministratore creato alla configurazione',
  'team.created': 'ha creato un team', 'team.updated': 'ha modificato un team', 'team.members_changed': 'ha cambiato i componenti di un team',
  'microteam.created': 'ha creato un micro team', 'microteam.updated': 'ha modificato un micro team',
  'microteam.members_changed': 'ha cambiato i tax analyst di un micro team', 'microteam.deactivated': 'ha disattivato un micro team',
  'note.created': 'ha scritto una nota', 'note.edited': 'ha modificato una nota', 'note.deleted': 'ha cancellato una nota', 'note.restored': 'ha recuperato una nota',
  'contact.logged': 'ha registrato un contatto', 'role.permissions_changed': 'ha cambiato i permessi di un ruolo',
}

const fieldLabels: Record<string, string> = {
  email: 'Email', displayName: 'Nome', isActive: 'Attivo', isSuperAdmin: 'Super Amministratore', leftAt: 'Uscita', name: 'Nome', kind: 'Tipo',
  members: 'Componenti', taxAnalysts: 'Tax analyst', advisorStaffUserId: 'Commercialista', advisorPlatformUserId: 'ID Piattaforma',
  customerId: 'Cliente', body: 'Testo', mentions: 'Menzioni', deletedAt: 'Cancellata', permissions: 'Permessi', isDefault: 'Ruolo predefinito',
  reason: 'Motivo', channel: 'Canale', outcome: 'Esito', notes: 'Note',
}

/** Show a value; people's ids become names. */
function show(value: Json | undefined, names: Map<string, string>): string {
  if (value === null || value === undefined || value === '') return '—'
  if (typeof value === 'boolean') return value ? 'Sì' : 'No'
  if (Array.isArray(value)) return value.length ? value.map((v) => show(v, names)).join(', ') : 'nessuno'
  if (typeof value === 'object') return JSON.stringify(value)
  return names.get(String(value)) ?? String(value)
}

/** Permission changes read as "removed / added" with their descriptions, not as two lists of codes. */
function permissionRows(entry: AuditEntry, labels: Map<string, string>) {
  const list = (v: Json | undefined) => (Array.isArray(v) ? v.map(String) : [])
  const before = list(entry.before?.permissions)
  const after = list(entry.after?.permissions)
  const describe = (codes: string[]) => (codes.length ? codes.map((c) => labels.get(c) ?? c).join('\n') : 'nessuno')
  return [
    { k: 'removed', label: 'Permessi tolti', before: '', after: describe(before.filter((c) => !after.includes(c))) },
    { k: 'added', label: 'Permessi aggiunti', before: '', after: describe(after.filter((c) => !before.includes(c))) },
  ]
}

function Changes({ entry, names }: { entry: AuditEntry; names: Map<string, string> }) {
  const labels = new Map((usePermissionCatalogue().data ?? []).map((p) => [p.code, p.label]))
  if (entry.entityType === 'Role') {
    return (
      <dl className="grid gap-3 text-[14px]">
        {permissionRows(entry, labels).map((r) => (
          <div key={r.k}>
            <dt className="text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase">{r.label}</dt>
            <dd className="mt-1 whitespace-pre-wrap text-title">{r.after}</dd>
          </div>
        ))}
      </dl>
    )
  }
  const keys = [...new Set([...Object.keys(entry.before ?? {}), ...Object.keys(entry.after ?? {})])]
  const rows = keys
    .map((k) => ({ k, before: show(entry.before?.[k], names), after: show(entry.after?.[k], names) }))
    .filter((r) => !entry.before || r.before !== r.after)
  if (rows.length === 0) return <p className="text-[15px] text-muted-foreground">Nessun dettaglio registrato.</p>
  return (
    <table className="w-full border-collapse text-[14px]">
      <thead>
        <tr className="text-left text-[12px] tracking-[.08em] text-[#8496ab] uppercase">
          <th className="border-b py-2 pr-3 font-medium">Campo</th>
          {entry.before && <th className="border-b py-2 pr-3 font-medium">Prima</th>}
          <th className="border-b py-2 font-medium">{entry.before ? 'Dopo' : 'Valore'}</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.k} className="align-top">
            <td className="py-2 pr-3 text-muted-foreground">{fieldLabels[r.k] ?? r.k}</td>
            {entry.before && <td className="py-2 pr-3 break-words whitespace-pre-wrap text-foreground">{r.before}</td>}
            <td className="py-2 break-words whitespace-pre-wrap text-title">{r.after}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

/** Registro delle modifiche (REQ-ORG-006, D-025): read-only, newest first; nobody can change or delete it. */
export function AuditPage() {
  const [filter, setFilter] = useState<Filter>('all')
  const [open, setOpen] = useState<AuditEntry | null>(null)
  const names = new Map((useStaff().data ?? []).map((s) => [s.id, s.displayName]))
  const log = useInfiniteQuery({
    queryKey: ['admin', 'audit', filter],
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ limit: '50' })
      if (filter !== 'all') params.set('entityType', filter)
      if (pageParam) params.set('cursor', pageParam)
      return apiGet<{ items: AuditEntry[]; nextCursor: string | null }>(`/audit?${params}`, signal)
    },
    getNextPageParam: (last) => last.nextCursor,
  })
  const items = log.data?.pages.flatMap((p) => p.items) ?? []

  return (
    <Page>
      <PageHeader title="Registro delle modifiche" />
      <FilterTabs label="Filtra il registro" value={filter} onChange={setFilter} tabs={[
        { id: 'all', label: 'Tutto' }, { id: 'StaffUser', label: 'Personale' }, { id: 'Team', label: 'Team' }, { id: 'MicroTeam', label: 'Micro team' },
        { id: 'CustomerNote', label: 'Note' }, { id: 'CustomerContactLog', label: 'Contatti' }, { id: 'Role', label: 'Permessi' },
      ]} className="border-b border-line px-[22px] py-4" />
      {log.isPending ? <ListMessage>Caricamento…</ListMessage>
        : log.isError ? <ListMessage error>{errorMessage(log.error)}</ListMessage>
          : items.length === 0 ? <ListMessage>Nessuna modifica registrata.</ListMessage>
            : (
              <ol>
                {items.map((e) => (
                  <li key={e.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 border-b border-line px-[22px] py-2.5">
                    <time dateTime={e.at} className="w-full shrink-0 text-[13px] leading-5 text-muted-foreground sm:w-32">{formatDateTime(e.at)}</time>
                    <span className="min-w-0 flex-1 text-[14px] leading-5 text-foreground">
                      <span className="font-medium text-title">{e.staffUserId ? names.get(e.staffUserId) ?? 'Persona non più presente' : 'Sistema'}</span>{' '}
                      {actionLabels[e.action] ?? e.action}
                      {e.entityType === 'StaffUser' && names.get(e.entityId) && <>: <span className="font-medium text-title">{names.get(e.entityId)}</span></>}
                      {typeof e.after?.name === 'string' && <>: <span className="font-medium text-title">{e.after.name}</span></>}
                      {typeof e.after?.customerId === 'number' && <> · cliente {e.after.customerId}</>}
                    </span>
                    <Button variant="ghost" size="sm" onClick={() => setOpen(e)} aria-label={`Dettagli della modifica del ${formatDateTime(e.at)}`}>Dettagli</Button>
                  </li>
                ))}
              </ol>
            )}
      {log.hasNextPage && (
        <div className="flex justify-center py-4">
          <Button variant="outline" size="sm" onClick={() => log.fetchNextPage()} disabled={log.isFetchingNextPage}>Mostra modifiche precedenti</Button>
        </div>
      )}
      <Dialog open={!!open} onOpenChange={(o) => !o && setOpen(null)}>
        <DialogContent className="sm:max-w-xl">
          <DialogHeader>
            <DialogTitle>Dettagli della modifica</DialogTitle>
            <DialogDescription>{open && `${formatDateTime(open.at)} · ${actionLabels[open.action] ?? open.action}`}</DialogDescription>
          </DialogHeader>
          {open && <div className="max-h-[60vh] overflow-y-auto"><Changes entry={open} names={names} /></div>}
        </DialogContent>
      </Dialog>
    </Page>
  )
}
