import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { RiAddLine, RiFolder3Line, RiFolderAddLine } from '@remixicon/react'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { Avatar } from '@/features/customers/Avatar'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPost, apiPut, errorMessage } from '@/lib/api'
import { type Folder, type ProjectDetail, type ProjectState, type ProjectSummary, projectStateLabels, useFolders, useProjectMutation, useProjects, useSpaces, useTemplates } from './api'
import { Bar, SpaceIcon } from './ui'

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
    <Page>
      <PageHeader title="Progetti" count={projects.data?.length}
        actions={canWrite && openSpaces.length > 0 && <Button onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuovo progetto</Button>} />
      <FilterTabs label="Stato" value={state} onChange={setState} className="px-[22px] pt-3" tabs={[
        { id: 'open', label: 'In corso', dot: 'blue' }, { id: 'OnHold', label: 'In pausa', dot: 'yellow' },
        { id: 'Completed', label: 'Completati', dot: 'green' }, { id: 'Archived', label: 'Archiviati', dot: 'gray' },
      ]} />
      <div className="flex items-center gap-3 border-b px-[22px] py-3">
        <Label htmlFor="space-filter" className="text-[14px] font-medium text-muted-foreground">Spazio</Label>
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
                <div className="flex flex-col gap-4 px-[22px] pt-4 pb-5">
                  {groups.map((g) => (
                    <section key={g.space.id} aria-labelledby={`space-${g.space.id}`} className="flex flex-col gap-2.5 rounded-[14px] border bg-card px-4 pt-3.5 pb-2.5">
                      <div className="flex items-center gap-2.5 pb-1">
                        <SpaceIcon color={g.space.color} />
                        <h2 id={`space-${g.space.id}`} className="text-[15px] leading-5 font-medium text-title">{g.space.name}</h2>
                        <span className="text-[13px] text-muted-foreground">{g.items.length}</span>
                        <Link to={`/spazi/${g.space.id}/dashboard`} aria-label={`Dashboard di ${g.space.name}`}
                          className="ml-auto text-[12px] text-muted-foreground no-underline hover:text-primary">Dashboard</Link>
                      </div>
                      <SpaceProjects items={g.items} />
                      {canWrite && (
                        <button type="button" onClick={() => setNewFolder(g.space.id)}
                          className="flex items-center gap-1.5 self-start px-1 py-2 text-[13px] text-muted-foreground hover:text-primary">
                          <RiFolderAddLine className="size-4" aria-hidden /> Nuova cartella in {g.space.name}
                        </button>
                      )}
                    </section>
                  ))}
                </div>
              )}
      {newFolder && <NewFolderDialog spaceId={newFolder} onClose={() => setNewFolder(null)} />}
      {creating && <NewProjectDialog onClose={() => setCreating(false)} defaultSpace={spaceId === 'all' ? openSpaces[0]?.id : spaceId} />}
    </Page>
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
        <div key={id} className="flex flex-col gap-2">
          <h3 className="flex items-center gap-1.5 pt-0.5 text-[13px] font-medium text-title"><RiFolder3Line className="size-4 text-muted-foreground" aria-hidden />{name}</h3>
          <ul className="flex flex-col gap-2">{items.filter((p) => p.folderId === id).map((p) => <ProjectRow key={p.id} project={p} />)}</ul>
        </div>
      ))}
      {loose.length > 0 && <ul className="flex flex-col gap-2">{loose.map((p) => <ProjectRow key={p.id} project={p} />)}</ul>}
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
    <li className="flex items-center gap-4 rounded-[12px] bg-[#f6f8fc] px-4 py-3.5">
      <div className="min-w-0 flex-1">
        <Link to={`/progetti/${p.id}`} className="block truncate text-[15px] leading-[22px] font-medium text-title no-underline hover:text-primary">{p.name}</Link>
        <div className="flex flex-wrap items-center gap-2 text-[13px] text-muted-foreground">
          <span>{p.number}</span>
          {p.owner && <span className="flex items-center gap-2 text-foreground"><Avatar name={p.owner.name} size={20} />{p.owner.name}</span>}
          {p.status !== 'Active' && <StatusChip tone={p.status === 'Completed' ? 'success' : 'neutral'}>{projectStateLabels[p.status]}</StatusChip>}
        </div>
      </div>
      <div className="hidden w-48 sm:block">
        <Bar value={pct} label={`Avanzamento ${p.tasksDone} su ${p.tasksTotal}`} />
        <div className="pt-1 text-[12px] text-muted-foreground">{p.tasksDone}/{p.tasksTotal} attività</div>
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
