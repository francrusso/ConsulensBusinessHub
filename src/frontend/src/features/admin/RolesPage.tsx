import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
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

  const setGroup = (codes: string[], on: boolean) =>
    setSelected((s) => (on ? [...new Set([...s, ...codes])] : s.filter((x) => !codes.includes(x))))

  return (
    <section aria-labelledby={`role-${role.id}`} className="border-b border-line px-[22px] py-5">
      <div className="flex flex-wrap items-center gap-2">
        <h2 id={`role-${role.id}`} className="text-[18px] leading-[27px] font-medium text-title">{role.name}</h2>
        {role.isDefault && <StatusChip tone="primary">Tutto il personale</StatusChip>}
        <span className="text-[13px] text-muted-foreground">{role.memberCount} {role.memberCount === 1 ? 'persona' : 'persone'}</span>
      </div>
      {role.description && <p className="pt-3 text-[15px] leading-[22.5px] text-foreground">{role.description}</p>}
      <div className="grid gap-3.5 pt-4 md:grid-cols-2">
        {groups.map((group, gi) => {
          const codes = catalogue.filter((p) => p.group === group).map((p) => p.code)
          return (
            <div key={group} role="group" aria-labelledby={`perm-${role.id}-${gi}`} className="flex min-w-0 flex-col gap-2.5 rounded-[12px] border bg-card px-4 pt-3.5 pb-4">
              <div className="flex items-center gap-3">
                <h3 id={`perm-${role.id}-${gi}`} className="flex-1 font-sans text-[15px] leading-[18px] font-medium text-title">{group}</h3>
                {editable && (
                  <div className="flex items-center gap-1.5 text-[12px] font-medium whitespace-nowrap">
                    <button type="button" className="text-primary hover:underline" aria-label={`Seleziona tutto: ${group}`} onClick={() => setGroup(codes, true)}>Seleziona tutto</button>
                    <span aria-hidden className="font-normal text-[#c9d6ea]">·</span>
                    <button type="button" className="text-primary hover:underline" aria-label={`Deseleziona tutto: ${group}`} onClick={() => setGroup(codes, false)}>Deseleziona tutto</button>
                  </div>
                )}
              </div>
              <div className="flex flex-col gap-2">
                {catalogue.filter((p) => p.group === group).map((p) => (
                  <Label key={p.code} className="flex items-center gap-3 rounded-[10px] bg-[#f6f8fc] px-3 py-2.5 font-normal">
                    <Checkbox className="size-[18px] rounded-[5px]" checked={selected.includes(p.code)} disabled={!editable}
                      onCheckedChange={(on) => setSelected((s) => (on === true ? [...s, p.code] : s.filter((x) => x !== p.code)))} />
                    <span className="text-[15px] leading-[18px] text-title">{p.label}</span>
                  </Label>
                ))}
              </div>
            </div>
          )
        })}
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
    <Page>
      <PageHeader title="Ruoli e permessi" count={roles.data?.length} />
      <p className="border-b border-line px-[22px] py-4 text-[15px] leading-[22.5px] text-foreground">
        Oggi tutto il personale vede e può fare tutto (D-024, D-025): i permessi esistono per poterli restringere in futuro senza sviluppo.
        I Super Amministratori hanno sempre tutti i permessi.
        {!me?.isSuperAdmin && ' Solo un Super Amministratore può modificarli.'}
      </p>
      {roles.isPending || catalogue.isPending ? <ListMessage>Caricamento…</ListMessage>
        : roles.isError || catalogue.isError ? <ListMessage error>Impossibile caricare ruoli e permessi.</ListMessage>
          : roles.data.map((r) => <RoleCard key={`${r.id}-${r.version}`} role={r} catalogue={catalogue.data} editable={!!me?.isSuperAdmin} />)}
    </Page>
  )
}
