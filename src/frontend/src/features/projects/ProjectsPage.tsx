import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { RiAddLine } from '@remixicon/react'
import { FilterTabs, ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPost, errorMessage } from '@/lib/api'
import { type ProjectDetail, type ProjectState, type ProjectSummary, projectStateLabels, useProjectMutation, useProjects, useSpaces } from './api'

type StateFilter = 'open' | ProjectState

/** Progetti (REQ-PRJ-001, 002): the projects of every space, grouped by space, with their progress. */
export function ProjectsPage() {
  const [spaceId, setSpaceId] = useState<string>('all')
  const [state, setState] = useState<StateFilter>('open')
  const [creating, setCreating] = useState(false)
  const canWrite = useCan('projects.write')
  const spaces = useSpaces()
  const projects = useProjects(spaceId === 'all' ? null : spaceId, state === 'open' ? null : state)
  const openSpaces = (spaces.data ?? []).filter((s) => !s.isArchived)
  const items = projects.data ?? []
  const groups = openSpaces.map((s) => ({ space: s, items: items.filter((p) => p.spaceId === s.id) })).filter((g) => g.items.length > 0)

  return (
    <>
      <PageHeader title="Progetti" count={projects.data?.length}
        actions={canWrite && openSpaces.length > 0 && <TintedButton onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuovo progetto</TintedButton>} />
      <FilterTabs label="Stato" value={state} onChange={setState} tabs={[
        { id: 'open', label: 'In corso' }, { id: 'OnHold', label: 'In pausa' }, { id: 'Completed', label: 'Completati' }, { id: 'Archived', label: 'Archiviati' },
      ]} />
      <div className="flex items-center gap-3 px-5 py-3">
        <Label htmlFor="space-filter" className="text-sm text-muted-foreground">Spazio</Label>
        <Select value={spaceId} onValueChange={setSpaceId}>
          <SelectTrigger id="space-filter" className="w-64"><SelectValue /></SelectTrigger>
          <SelectContent>
            <SelectItem value="all">Tutti gli spazi</SelectItem>
            {openSpaces.map((s) => <SelectItem key={s.id} value={s.id}>{s.name}</SelectItem>)}
          </SelectContent>
        </Select>
      </div>
      {spaces.isPending || projects.isPending ? <ListMessage>Caricamento…</ListMessage>
        : projects.isError ? <ListMessage error>{errorMessage(projects.error)}</ListMessage>
          : openSpaces.length === 0 ? <ListMessage>Non ci sono ancora spazi. Un Super Amministratore li crea in Amministrazione › Spazi.</ListMessage>
            : groups.length === 0 ? <ListMessage>Nessun progetto.</ListMessage>
              : (
                <div className="border-t">
                  {groups.map((g) => (
                    <section key={g.space.id} aria-label={g.space.name}>
                      <h2 className="flex items-center gap-2 bg-muted/60 px-5 py-2 text-[13px] font-medium tracking-[.06em] text-muted-foreground uppercase">
                        <span className="size-2.5 rounded-full" style={{ background: g.space.color ?? '#8496ab' }} aria-hidden />
                        {g.space.name} <span className="font-normal">{g.items.length}</span>
                      </h2>
                      <ul>{g.items.map((p) => <ProjectRow key={p.id} project={p} />)}</ul>
                    </section>
                  ))}
                </div>
              )}
      {creating && <NewProjectDialog onClose={() => setCreating(false)} defaultSpace={spaceId === 'all' ? openSpaces[0]?.id : spaceId} />}
    </>
  )
}

function ProjectRow({ project: p }: { project: ProjectSummary }) {
  const pct = p.tasksTotal === 0 ? 0 : Math.round((p.tasksDone / p.tasksTotal) * 100)
  return (
    <li className="flex items-center gap-4 border-b px-5 py-3 last:border-b-0">
      <div className="min-w-0 flex-1">
        <Link to={`/progetti/${p.id}`} className="block truncate text-[15px] font-medium text-title">{p.name}</Link>
        <div className="flex flex-wrap gap-x-3 text-[13px] text-muted-foreground">
          <span>{p.number}</span>
          {p.owner && <span>{p.owner.name}</span>}
          {p.status !== 'Active' && <StatusChip tone={p.status === 'Completed' ? 'success' : 'neutral'}>{projectStateLabels[p.status]}</StatusChip>}
        </div>
      </div>
      <div className="hidden w-48 sm:block" aria-label={`Avanzamento ${p.tasksDone} su ${p.tasksTotal}`}>
        <div className="h-1.5 overflow-hidden rounded-full bg-muted"><div className="h-full rounded-full bg-success-foreground" style={{ width: `${pct}%` }} /></div>
        <div className="mt-1 text-[12px] text-muted-foreground">{p.tasksDone}/{p.tasksTotal} attività</div>
      </div>
      <span className={`w-28 text-right text-[13px] ${p.overdue ? 'font-medium text-danger-foreground' : 'text-foreground'}`}>
        {p.dueDate ? new Date(`${p.dueDate}T00:00:00`).toLocaleDateString('it-IT', { day: '2-digit', month: 'short', year: 'numeric' }) : 'Senza scadenza'}
      </span>
    </li>
  )
}

function NewProjectDialog({ onClose, defaultSpace }: { onClose: () => void; defaultSpace?: string }) {
  const me = useCurrentUser().data
  const spaces = useSpaces()
  const staff = useStaff()
  const [spaceId, setSpaceId] = useState(defaultSpace ?? '')
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [owner, setOwner] = useState(me?.id ?? '')
  const [startDate, setStartDate] = useState('')
  const [dueDate, setDueDate] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const save = useProjectMutation(
    () => apiPost<ProjectDetail>('/projects', {
      spaceId, name, description: description || null, ownerStaffUserId: owner || null, startDate: startDate || null, dueDate: dueDate || null,
    }, { idempotencyKey: key }),
    'Progetto creato', onClose,
  )
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuovo progetto</DialogTitle>
            <DialogDescription>Parte con gli stati Da fare, In corso e Fatto: si cambiano dalla pagina del progetto.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="project-space">Spazio</Label>
            <Select value={spaceId} onValueChange={setSpaceId}>
              <SelectTrigger id="project-space" className="w-full"><SelectValue placeholder="Scegli lo spazio" /></SelectTrigger>
              <SelectContent>{(spaces.data ?? []).filter((s) => !s.isArchived).map((s) => <SelectItem key={s.id} value={s.id}>{s.name}</SelectItem>)}</SelectContent>
            </Select>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="project-name">Nome</Label>
            <Input id="project-name" required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} placeholder="es. Nuovo sito" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="project-owner">Responsabile</Label>
            <Select value={owner} onValueChange={setOwner}>
              <SelectTrigger id="project-owner" className="w-full"><SelectValue placeholder="Persona" /></SelectTrigger>
              <SelectContent>{(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent>
            </Select>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-1.5">
              <Label htmlFor="project-start">Inizio</Label>
              <Input id="project-start" type="date" value={startDate} onChange={(e) => setStartDate(e.target.value)} />
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="project-due">Scadenza</Label>
              <Input id="project-due" type="date" value={dueDate} min={startDate || undefined} onChange={(e) => setDueDate(e.target.value)} />
            </div>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="project-description">Descrizione</Label>
            <textarea id="project-description" className={textareaClass} maxLength={10000} value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!name.trim() || !spaceId || save.isPending}>{save.isPending ? 'Creazione…' : 'Crea progetto'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
