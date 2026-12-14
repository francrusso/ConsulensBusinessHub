import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ListMessage, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { apiGet, apiPut } from '@/lib/api'
import { FormError } from './FormError'
import { adminKeys, usePermissionCatalogue, type Permission } from './api'
import { useAdminMutation } from './useAdminMutation'

type Role = { id: string; name: string; description: string | null; isDefault: boolean; permissions: string[]; memberCount: number; version: number }

const useRoles = () => useQuery({ queryKey: adminKeys.roles, queryFn: ({ signal }) => apiGet<Role[]>('/roles', signal) })

function RoleCard({ role, catalogue, editable }: { role: Role; catalogue: Permission[]; editable: boolean }) {
  const [selected, setSelected] = useState(role.permissions)
  const save = useAdminMutation(() => apiPut(`/roles/${role.id}/permissions`, { permissions: selected }, role.version),
    'Permessi salvati: valgono per tutti entro un minuto.', undefined, { inlineErrors: true })
  const changed = selected.length !== role.permissions.length || selected.some((p) => !role.permissions.includes(p))
  const groups = [...new Set(catalogue.map((p) => p.group))]

  return (
    <section aria-label={`Ruolo ${role.name}`} className="border-b px-5 py-5">
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <h2 className="text-[18px] font-medium text-title">{role.name}</h2>
        {role.isDefault && <StatusChip tone="primary">Tutto il personale</StatusChip>}
        <span className="text-[13px] text-muted-foreground">{role.memberCount} {role.memberCount === 1 ? 'persona' : 'persone'}</span>
      </div>
      {role.description && <p className="mb-4 text-[15px] text-foreground">{role.description}</p>}
      <div className="grid gap-5 md:grid-cols-2">
        {groups.map((group) => (
          <fieldset key={group} className="grid gap-2">
            <legend className="mb-1 text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase">{group}</legend>
            {catalogue.filter((p) => p.group === group).map((p) => (
              <Label key={p.code} className="flex items-start gap-2.5 font-normal">
                <Checkbox className="mt-0.5" checked={selected.includes(p.code)} disabled={!editable}
                  onCheckedChange={(on) => setSelected((s) => (on === true ? [...s, p.code] : s.filter((x) => x !== p.code)))} />
                <span className="text-[15px] text-title">{p.label}</span>
              </Label>
            ))}
          </fieldset>
        ))}
      </div>
      {editable && (
        <div className="mt-4 grid gap-3">
          <FormError error={save.error} />
          <div className="flex gap-2">
            <Button disabled={!changed || save.isPending} onClick={() => save.mutate(undefined)}>{save.isPending ? 'Salvataggio…' : 'Salva permessi'}</Button>
            {changed && <Button variant="outline" onClick={() => { setSelected(role.permissions); save.reset() }}>Annulla</Button>}
          </div>
        </div>
      )}
    </section>
  )
}

/** Ruoli e permessi (REQ-ORG-004, 005, D-025): open today; only a Super Administrator changes them. */
export function RolesPage() {
  const roles = useRoles()
  const catalogue = usePermissionCatalogue()
  const me = useCurrentUser().data

  return (
    <>
      <PageHeader title="Ruoli e permessi" count={roles.data?.length} />
      <p className="border-b px-5 py-4 text-[15px] text-foreground">
        Oggi tutto il personale vede e può fare tutto (D-024, D-025): i permessi esistono per poterli restringere in futuro senza sviluppo.
        I Super Amministratori hanno sempre tutti i permessi.
        {!me?.isSuperAdmin && ' Solo un Super Amministratore può modificarli.'}
      </p>
      {roles.isPending || catalogue.isPending ? <ListMessage>Caricamento…</ListMessage>
        : roles.isError || catalogue.isError ? <ListMessage error>Impossibile caricare ruoli e permessi.</ListMessage>
          : roles.data.map((r) => <RoleCard key={`${r.id}-${r.version}`} role={r} catalogue={catalogue.data} editable={!!me?.isSuperAdmin} />)}
    </>
  )
}
