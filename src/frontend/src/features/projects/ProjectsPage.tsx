import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { RiAddLine, RiFolder3Line, RiFolderAddLine } from '@remixicon/react'
import { FilterTabs, ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPost, apiPut, errorMessage } from '@/lib/api'
import { type Folder, type ProjectDetail, type ProjectState, type ProjectSummary, projectStateLabels, useFolders, useProjectMutation, useProjects, useSpaces, useTemplates } from './api'

type StateFilter = 'open' | ProjectState

/** Progetti (REQ-PRJ-001, 002): the projects of every space, grouped by space, with their progress. */
export function ProjectsPage() {
  const [spaceId, setSpaceId] = useState<string>('all')
  const [state, setState] = useState<StateFilter>('open')
  const [creating, setCreating] = useState(false)
  const [newFolder, setNewFolder] = useState<string | null>(null)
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
                        <Link to={`/spazi/${g.space.id}/dashboard`} className="ml-auto text-[12px] font-normal tracking-normal normal-case">Dashboard</Link>
                      </h2>
                      <SpaceProjects items={g.items} />
                      {canWrite && (
                        <button type="button" onClick={() => setNewFolder(g.space.id)}
                          className="flex items-center gap-1.5 px-5 py-2 text-[13px] text-muted-foreground hover:text-primary">
                          <RiFolderAddLine className="size-4" aria-hidden /> Nuova cartella in {g.space.name}
                        </button>
                      )}
                    </section>
                  ))}
                </div>
              )}
      {newFolder && <NewFolderDialog spaceId={newFolder} onClose={() => setNewFolder(null)} />}
      {creating && <NewProjectDialog onClose={() => setCreating(false)} defaultSpace={spaceId === 'all' ? openSpaces[0]?.id : spaceId} />}
    </>
  )
}

/** Inside a space: projects in folders first (REQ-PRJ-101), then those directly in the space. */
function SpaceProjects({ items }: { items: ProjectSummary[] }) {
  const folders = [...new Map(items.filter((p) => p.folderId).map((p) => [p.folderId!, p.folderName ?? ''])).entries()]
    .sort((a, b) => a[1].localeCompare(b[1], 'it'))
  const loose = items.filter((p) => !p.folderId)
  return (
    <>
      {folders.map(([id, name]) => (
        <div key={id}>
          <h3 className="flex items-center gap-1.5 border-b px-5 py-1.5 text-[13px] font-medium text-title"><RiFolder3Line className="size-4 text-muted-foreground" aria-hidden />{name}</h3>
          <ul className="pl-5">{items.filter((p) => p.folderId === id).map((p) => <ProjectRow key={p.id} project={p} />)}</ul>
        </div>
      ))}
      <ul>{loose.map((p) => <ProjectRow key={p.id} project={p} />)}</ul>
    </>
  )
}

function NewFolderDialog({ spaceId, onClose }: { spaceId: string; onClose: () => void }) {
  const [name, setName] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const save = useProjectMutation(() => apiPost<Folder>(`/spaces/${spaceId}/folders`, { name }, { idempotencyKey: key }), 'Cartella creata', onClose)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-md">
        <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuova cartella</DialogTitle>
            <DialogDescription>Raggruppa i progetti dello spazio. Le cartelle dei micro team si creano da sole.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="folder-name">Nome</Label>
            <Input id="folder-name" required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!name.trim() || save.isPending}>Crea cartella</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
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
  const [folderId, setFolderId] = useState('none')
  const [templateId, setTemplateId] = useState('none')
  const folders = useFolders(spaceId || null)
  const templates = useTemplates('Project', spaceId || null)
  const [key] = useState(() => crypto.randomUUID())
  const save = useProjectMutation(
    async () => {
      const body = { spaceId, name, description: description || null, ownerStaffUserId: owner || null, startDate: startDate || null, dueDate: dueDate || null }
      const created = templateId === 'none'
        ? await apiPost<ProjectDetail>('/projects', body, { idempotencyKey: key })
        : await apiPost<ProjectDetail>(`/project-templates/${templateId}/instantiate`, body, { idempotencyKey: key })
      if (folderId !== 'none') await apiPut(`/projects/${created.project.id}/folder`, { folderId }, created.project.version)
      return created
    },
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
            <Select value={spaceId} onValueChange={(v) => { setSpaceId(v); setFolderId('none'); setTemplateId('none') }}>
              <SelectTrigger id="project-space" className="w-full"><SelectValue placeholder="Scegli lo spazio" /></SelectTrigger>
              <SelectContent>{(spaces.data ?? []).filter((s) => !s.isArchived).map((s) => <SelectItem key={s.id} value={s.id}>{s.name}</SelectItem>)}</SelectContent>
            </Select>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-1.5">
              <Label htmlFor="project-folder">Cartella</Label>
              <Select value={folderId} onValueChange={setFolderId}>
                <SelectTrigger id="project-folder" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="none">Nessuna (direttamente nello spazio)</SelectItem>
                  {(folders.data ?? []).filter((f) => !f.isArchived).map((f) => <SelectItem key={f.id} value={f.id}>{f.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="project-template">Modello</Label>
              <Select value={templateId} onValueChange={setTemplateId}>
                <SelectTrigger id="project-template" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="none">Nessuno</SelectItem>
                  {(templates.data ?? []).map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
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
