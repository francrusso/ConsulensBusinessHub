import { useState, type FormEvent } from 'react'
import { RiAddLine } from '@remixicon/react'
import { ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff, useTeams } from '@/features/admin/api'
import { FormError } from '@/features/admin/FormError'
import { StaffPicker } from '@/features/admin/StaffPicker'
import { apiPatch, apiPost, apiPut, errorMessage } from '@/lib/api'
import { type Space, useProjectMutation, useSpaces } from './api'
import { SpaceIcon } from './ui'

/** Amministrazione › Spazi (REQ-PRJ-001, D-046): one per team plus shared ones. Super Administrator only. */
export function SpacesPage() {
  const spaces = useSpaces()
  const [editing, setEditing] = useState<Space | 'new' | null>(null)
  const archive = useProjectMutation((s: Space) => apiPatch<Space>(`/spaces/${s.id}`, { isArchived: !s.isArchived }, s.version), 'Spazio aggiornato')
  const all = spaces.data ?? []
  return (
    <Page>
      <PageHeader title="Spazi" count={spaces.data?.length}
        actions={<Button onClick={() => setEditing('new')}><RiAddLine aria-hidden /> Nuovo spazio</Button>} />
      {spaces.isPending ? <ListMessage>Caricamento…</ListMessage>
        : spaces.isError ? <ListMessage error>{errorMessage(spaces.error)}</ListMessage>
          : all.length === 0 ? <ListMessage>Nessuno spazio. Di solito se ne crea uno per team, più quelli condivisi.</ListMessage>
            : (
              <ul className="flex flex-col gap-2.5 px-[22px] py-4">
                {all.map((s) => (
                  <li key={s.id} className="flex flex-wrap items-center gap-3 rounded-[12px] bg-[#f6f8fc] px-3 py-3.5">
                    <SpaceIcon color={s.color} size={28} />
                    <div className="min-w-0 flex-1">
                      <div className="text-[15px] leading-[22px] font-medium text-title">{s.name}</div>
                      <div className="text-[13px] leading-5 text-muted-foreground">
                        {s.teamName ? `Team ${s.teamName}` : 'Condiviso'} · {s.activeProjects} progetti
                        {s.members.length > 0 && ` · ${s.members.map((m) => m.name).join(', ')}`}
                      </div>
                    </div>
                    {s.isArchived && <StatusChip>Archiviato</StatusChip>}
                    <Button variant="outline" onClick={() => setEditing(s)}>Modifica</Button>
                    <Button variant="ghost" disabled={archive.isPending} onClick={() => archive.mutate(s)}>{s.isArchived ? 'Ripristina' : 'Archivia'}</Button>
                  </li>
                ))}
              </ul>
            )}
      {editing && <SpaceDialog space={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </Page>
  )
}

function SpaceDialog({ space, onClose }: { space: Space | null; onClose: () => void }) {
  const staff = useStaff()
  const teams = useTeams()
  const [name, setName] = useState(space?.name ?? '')
  const [color, setColor] = useState(space?.color ?? '#2f6fdf')
  const [teamId, setTeamId] = useState(space?.teamId ?? 'none')
  const [members, setMembers] = useState<string[]>(space?.members.map((m) => m.staffUserId) ?? [])
  const [key] = useState(() => crypto.randomUUID())
  const save = useProjectMutation(async () => {
    if (!space) return apiPost<Space>('/spaces', { name, color, teamId: teamId === 'none' ? null : teamId, members }, { idempotencyKey: key })
    const updated = await apiPatch<Space>(`/spaces/${space.id}`, { name, color }, space.version)
    return apiPut<Space>(`/spaces/${space.id}/members`, members, updated.version)
  }, space ? 'Spazio aggiornato' : 'Spazio creato', onClose)
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>{space ? 'Modifica spazio' : 'Nuovo spazio'}</DialogTitle>
            <DialogDescription>Tutti vedono tutti gli spazi; i membri lo trovano tra i propri.</DialogDescription>
          </DialogHeader>
          <div className="flex items-end gap-3">
            <div className="grid flex-1 gap-1.5">
              <Label htmlFor="space-name">Nome</Label>
              <Input id="space-name" required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
            </div>
            <input type="color" aria-label="Colore" value={color} onChange={(e) => setColor(e.target.value)} className="h-10 w-12 cursor-pointer rounded-[9px] border bg-card p-1" />
          </div>
          {!space && (
            <div className="grid gap-1.5">
              <Label htmlFor="space-team">Team</Label>
              <Select value={teamId} onValueChange={setTeamId}>
                <SelectTrigger id="space-team" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="none">Nessuno (spazio condiviso)</SelectItem>
                  {(teams.data ?? []).filter((t) => t.isActive).map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
          )}
          <StaffPicker staff={(staff.data ?? []).filter((s) => s.isActive)} selected={members} onChange={setMembers} label="Membri" />
          <FormError error={save.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!name.trim() || save.isPending}>{save.isPending ? 'Salvataggio…' : 'Salva'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
