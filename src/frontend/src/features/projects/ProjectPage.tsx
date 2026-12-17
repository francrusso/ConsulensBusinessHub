import { ManagedNotice } from '@/components/common/ManagedNotice'
import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { RiAddLine, RiArrowDownLine, RiArrowUpLine, RiCalendarLine, RiDeleteBinLine, RiFileCopyLine, RiInputField, RiLayoutColumnLine, RiListUnordered, RiSettings3Line, RiTableLine, RiBarChartHorizontalLine, RiChat3Line, RiDashboardLine } from '@remixicon/react'
import { ListMessage, Page, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCan } from '@/features/auth/useCurrentUser'
import { Avatar } from '@/features/customers/Avatar'
import { NewTaskDialog } from '@/features/tasks/NewTaskDialog'
import { Calendar, GroupedList } from '@/features/tasks/TasksPage'
import { type TaskDetail, type TaskStatus, type TaskSummary, formatDue, priorityColors, priorityLabels, useTaskMutation, useTasks } from '@/features/tasks/api'
import { apiPatch, apiPut, errorMessage } from '@/lib/api'
import { type ProjectDetail, type ProjectState, type ProjectStatus, categoryLabels, projectStateLabels, useFolders, useProject, useProjectMutation, useSpaces } from './api'
import { Bar, DetailHeader, HeaderField, SpaceIcon } from './ui'
import { FieldsEditor, FromTemplateDialog, ProjectTableView, SaveTemplatesDialog } from './ProjectTable'
import { ProjectGantt } from './ProjectGantt'

type View = 'board' | 'list' | 'table' | 'calendar' | 'gantt'

/** A project (REQ-PRJ-002…004): its tasks on a board by the project's own statuses, as a list or on a calendar. */
export function ProjectPage() {
  const id = Number(useParams().projectId)
  const project = useProject(id)
  const tasks = useTasks({ assignee: 'anyone', status: 'all', projectId: id })
  const [view, setView] = useState<View>('board')
  const [creating, setCreating] = useState<string | null>(null)
  const [editing, setEditing] = useState(false)
  const [dialog, setDialog] = useState<'fields' | 'fromTemplate' | 'templates' | null>(null)
  const folders = useFolders(project.data?.project.spaceId ?? null)
  const moveFolder = useProjectMutation((folderId: string | null) =>
    apiPut<ProjectDetail>(`/projects/${id}/folder`, { folderId }, project.data!.project.version), 'Progetto spostato')
  const canWrite = useCan('projects.write')
  const spaces = useSpaces()
  const canWriteTasks = useCan('tasks.write')
  const setState = useProjectMutation((status: ProjectState) =>
    apiPatch<ProjectDetail>(`/projects/${id}`, { status }, project.data!.project.version), 'Progetto aggiornato')

  if (project.isPending) return <Page><ListMessage>Caricamento…</ListMessage></Page>
  if (project.isError) return <Page><ListMessage error>{errorMessage(project.error)}</ListMessage></Page>
  const { project: p, description, statuses } = project.data
  // Subtasks show inside their task (REQ-PRJ-102); the table lists them under it.
  const items = (tasks.data?.items ?? []).filter((t) => !t.parentTaskId)
  const pct = p.tasksTotal === 0 ? 0 : Math.round((p.tasksDone / p.tasksTotal) * 100)
  const archived = p.status === 'Archived'
  // A project from ClickUp keeps its name, state, statuses and folder there while aligned (REQ-SYN-005).
  const editProject = canWrite && !p.readOnly
  const space = spaces.data?.find((x) => x.id === p.spaceId)

  return (
    <Page>
      <DetailHeader back={{ to: '/progetti', label: 'Progetti' }}>
        {p.managedBy && <div className="mt-2"><ManagedNotice managedBy={p.managedBy} what="Il progetto" /></div>}
        <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-2">
          <h1 className="font-sans text-[22px] leading-[33px] font-medium text-title">{p.name}</h1>
          <span className="text-[14px] text-muted-foreground">{p.number}</span>
          {editProject ? (
            <Select value={p.status} onValueChange={(v) => setState.mutate(v as ProjectState)}>
              <SelectTrigger aria-label="Stato del progetto" className="w-36"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(projectStateLabels) as ProjectState[]).map((s) => <SelectItem key={s} value={s}>{projectStateLabels[s]}</SelectItem>)}</SelectContent>
            </Select>
          ) : <StatusChip>{projectStateLabels[p.status]}</StatusChip>}
          <div className="flex-1" />
          <div className="flex flex-wrap items-center gap-2">
            <Button variant="outline" asChild><Link to={`/chat?project=${p.id}`}><RiChat3Line aria-hidden /> Chat</Link></Button>
            <Button variant="outline" asChild><Link to={`/progetti/${p.id}/dashboard`}><RiDashboardLine aria-hidden /> Dashboard</Link></Button>
            {editProject && <Button variant="outline" onClick={() => setEditing(true)}><RiSettings3Line aria-hidden /> Stati</Button>}
            {canWrite && <Button variant="outline" onClick={() => setDialog('fields')}><RiInputField aria-hidden /> Campi</Button>}
            {canWrite && <Button variant="outline" onClick={() => setDialog('templates')}><RiFileCopyLine aria-hidden /> Modelli</Button>}
            {canWriteTasks && !archived && <Button variant="outline" onClick={() => setDialog('fromTemplate')}>Da modello</Button>}
            {canWriteTasks && !archived && <Button onClick={() => setCreating(statuses[0]?.id ?? null)}><RiAddLine aria-hidden /> Nuova attività</Button>}
          </div>
        </div>
        <div className="flex flex-col gap-6 pt-3 lg:flex-row lg:items-start">
          <div className="flex min-w-0 flex-1 flex-col gap-3">
            <dl className="flex flex-wrap items-center gap-x-7 gap-y-2">
              <HeaderField label="Spazio"><SpaceIcon color={space?.color ?? null} size={22} />{p.spaceName}</HeaderField>
              <HeaderField label="Cartella">{editProject ? (
                <Select value={p.folderId ?? 'none'} onValueChange={(v) => moveFolder.mutate(v === 'none' ? null : v)}>
                  <SelectTrigger aria-label="Cartella" className="w-48 font-normal"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    <SelectItem value="none">Nessuna</SelectItem>
                    {(folders.data ?? []).filter((f) => !f.isArchived || f.id === p.folderId).map((f) => <SelectItem key={f.id} value={f.id}>{f.name}</SelectItem>)}
                  </SelectContent>
                </Select>
              ) : (p.folderName ?? '—')}</HeaderField>
              <HeaderField label="Responsabile">{p.owner ? <><Avatar name={p.owner.name} size={24} />{p.owner.name}</> : '—'}</HeaderField>
              <HeaderField label="Scadenza">
                <span className={p.overdue ? 'text-danger-foreground' : undefined}>{p.dueDate ? new Date(`${p.dueDate}T00:00:00`).toLocaleDateString('it-IT') : '—'}</span>
              </HeaderField>
            </dl>
            {description && <p className="max-w-3xl text-[14px] leading-5 whitespace-pre-wrap text-foreground">{description}</p>}
          </div>
          <div className="flex w-full flex-col gap-2 rounded-[12px] bg-[#f6f8fc] px-4 py-3.5 lg:w-80">
            <div className="flex items-center gap-2">
              <span className="flex-1 text-[13px] font-medium text-foreground">Avanzamento</span>
              <span className="text-[18px] font-semibold text-title">{pct}%</span>
            </div>
            <Bar value={pct} label="Avanzamento del progetto" />
            <span className="text-[12px] text-muted-foreground">{p.tasksDone} di {p.tasksTotal} attività completate</span>
          </div>
        </div>
      </DetailHeader>
      <div className="px-[22px] py-3">
        <div role="group" aria-label="Vista" className="flex overflow-x-auto rounded-[9px] border p-0.5">
          {([['board', 'Bacheca', RiLayoutColumnLine], ['list', 'Elenco', RiListUnordered], ['table', 'Tabella', RiTableLine], ['calendar', 'Calendario', RiCalendarLine], ['gantt', 'Gantt', RiBarChartHorizontalLine]] as const).map(([v, label, Icon]) => (
            <button key={v} type="button" aria-pressed={view === v} onClick={() => setView(v)}
              className={`flex h-8 min-w-24 flex-1 items-center justify-center gap-1.5 rounded-[7px] px-3 text-[14px] ${view === v ? 'bg-[#e2edfc] font-medium text-primary' : 'text-foreground hover:text-title'}`}>
              <Icon className="size-4" aria-hidden />{label}
            </button>
          ))}
        </div>
      </div>
      {tasks.isPending ? <ListMessage>Caricamento…</ListMessage>
        : tasks.isError ? <ListMessage error>{errorMessage(tasks.error)}</ListMessage>
          : view === 'board' ? <ProjectBoard statuses={statuses} items={items} onAdd={!archived && canWriteTasks ? setCreating : undefined} />
            : view === 'list' ? <div className="border-t"><GroupedList items={items.filter((t) => t.status !== 'Done')} /></div>
              : view === 'table' ? <ProjectTableView project={project.data} />
              : view === 'gantt' ? <ProjectGantt projectId={id} />
              : <div className="border-t"><Calendar items={items} /></div>}
      {creating && <NewTaskDialog onClose={() => setCreating(null)} projectId={id} projectStatusId={creating} />}
      {editing && <StatusEditor project={project.data} onClose={() => setEditing(false)} />}
      {dialog === 'fields' && <FieldsEditor project={project.data} onClose={() => setDialog(null)} />}
      {dialog === 'fromTemplate' && <FromTemplateDialog project={project.data} onClose={() => setDialog(null)} />}
      {dialog === 'templates' && <SaveTemplatesDialog project={project.data} onClose={() => setDialog(null)} />}
    </Page>
  )
}

function ProjectBoard({ statuses, items, onAdd }: { statuses: ProjectStatus[]; items: TaskSummary[]; onAdd?: (statusId: string) => void }) {
  const canWrite = useCan('tasks.write')
  const move = useTaskMutation(({ task, statusId }: { task: TaskSummary; statusId: string }) =>
    apiPatch<TaskDetail>(`/tasks/${task.id}`, { projectStatusId: statusId }, task.version))
  return (
    <div className="flex items-start gap-3 overflow-x-auto border-t px-[22px] py-4">
      {statuses.map((s) => {
        const cards = items.filter((t) => t.projectStatusId === s.id)
        const color = s.color ?? '#8496ab'
        return (
          <section key={s.id} aria-label={s.name} className="relative flex min-w-[260px] flex-1 flex-col overflow-hidden rounded-[14px] bg-[#f6f8fc]"
            onDragOver={(e) => canWrite && e.preventDefault()}
            onDrop={(e) => {
              const task = items.find((t) => String(t.id) === e.dataTransfer.getData('text/plain'))
              if (task && !task.readOnly && task.projectStatusId !== s.id) move.mutate({ task, statusId: s.id })
            }}>
            <span aria-hidden className="absolute inset-x-0 top-0 h-[3px]" style={{ background: color }} />
            <header className="flex items-center gap-2 px-3 pt-3 pb-2">
              <span className="size-2.5 rounded-full" style={{ background: color }} aria-hidden />
              <h2 className="text-[14px] leading-[21px] font-medium text-title">{s.name}</h2>
              <span className="text-[13px] text-muted-foreground">{cards.length}</span>
              {onAdd && <button type="button" aria-label={`Nuova attività in ${s.name}`} onClick={() => onAdd(s.id)}
                className="ml-auto rounded p-0.5 text-muted-foreground hover:bg-card hover:text-primary"><RiAddLine className="size-4" aria-hidden /></button>}
            </header>
            <div className="flex flex-col gap-2 px-2 pb-3">
              {cards.map((t) => {
                const who = t.assignee?.name ?? t.assigneeMicroTeam?.name
                return (
                  <Link key={t.id} to={`/attivita/${t.id}`} draggable={canWrite && !t.readOnly} onDragStart={(e) => e.dataTransfer.setData('text/plain', String(t.id))}
                    className="block rounded-[10px] border bg-card p-3 no-underline hover:border-primary/40">
                    <div className={`text-[14px] leading-[21px] font-medium ${t.status === 'Done' ? 'text-muted-foreground line-through' : 'text-title'}`}>{t.title}</div>
                    {t.customer && <div className="text-[13px] text-foreground">{t.customer.name}</div>}
                    <div className="flex items-center gap-2 pt-1.5 text-[12px] leading-[18px]">
                      <span className={t.overdue ? 'font-medium text-danger-foreground' : 'text-muted-foreground'}>{formatDue(t)}</span>
                      {(t.subtasksTotal ?? 0) > 0 && <span className="text-muted-foreground">↳ {t.subtasksDone}/{t.subtasksTotal}</span>}
                      {t.checklistTotal > 0 && <span className="text-muted-foreground">{t.checklistDone}/{t.checklistTotal}</span>}
                      {t.priority && t.priority !== 'None' && <span className="size-2 shrink-0 rounded-full" style={{ background: priorityColors[t.priority] }} title={priorityLabels[t.priority]} aria-label={`Priorità ${priorityLabels[t.priority]}`} />}
                      {who && <span className="ml-auto flex min-w-0 items-center gap-1.5 text-foreground"><Avatar name={who} size={22} /><span className="truncate">{who}</span></span>}
                    </div>
                  </Link>
                )
              })}
            </div>
            {onAdd && (
              <div className="px-2 pb-3">
                <button type="button" onClick={() => onAdd(s.id)}
                  className="flex h-9 w-full items-center justify-center gap-1.5 rounded-[10px] border border-dashed border-[#c9d6ea] text-[13px] font-medium text-foreground hover:border-primary/50 hover:text-primary">
                  <RiAddLine className="size-4" aria-hidden /> Aggiungi attività
                </button>
              </div>
            )}
          </section>
        )
      })}
    </div>
  )
}

type Draft = { key: string; id: string | null; name: string; color: string; category: TaskStatus; tasks: number; previousName: string }

/** The project's statuses (REQ-PRJ-003): rename, recolour, reorder, add, remove; a used status removed says where its tasks go. */
function StatusEditor({ project, onClose }: { project: ProjectDetail; onClose: () => void }) {
  const [rows, setRows] = useState<Draft[]>(() => project.statuses.map((s) => ({
    key: s.id, id: s.id, name: s.name, color: s.color ?? '#8496ab', category: s.category, tasks: s.tasks, previousName: s.name,
  })))
  const [removed, setRemoved] = useState<Draft[]>([])
  const [moves, setMoves] = useState<Record<string, string>>({})
  const save = useProjectMutation(() => apiPut<ProjectDetail>(`/projects/${project.project.id}/statuses`, {
    statuses: rows.map((r) => ({ id: r.id, name: r.name, color: r.color, category: r.category })),
    moves: Object.fromEntries(removed.filter((r) => r.id && moves[r.key]).map((r) => [r.id, rows.findIndex((x) => x.key === moves[r.key])])),
  }, project.project.version), 'Stati salvati', onClose)
  const update = (key: string, patch: Partial<Draft>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...patch } : r)))
  const swap = (i: number, j: number) => setRows((rs) => { const c = [...rs]; [c[i], c[j]] = [c[j], c[i]]; return c })
  const remove = (r: Draft) => {
    setRows((rs) => rs.filter((x) => x.key !== r.key))
    if (r.id) setRemoved((rm) => [...rm, r])
  }
  const missing = removed.filter((r) => r.tasks > 0 && !rows.some((x) => x.key === moves[r.key]))
  const valid = rows.length > 0 && rows.every((r) => r.name.trim()) && rows.some((r) => r.category === 'Todo') && rows.some((r) => r.category === 'Done')

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Stati del progetto</DialogTitle>
          <DialogDescription>L'ordine è quello delle colonne della bacheca. Il tipo dice se l'attività è da fare, in corso o fatta, anche nella dashboard.</DialogDescription>
        </DialogHeader>
        <ul className="flex flex-col gap-2">
          {rows.map((r, i) => (
            <li key={r.key} className="flex items-center gap-2">
              <input type="color" aria-label={`Colore di ${r.name || 'nuovo stato'}`} value={r.color} onChange={(e) => update(r.key, { color: e.target.value })}
                className="h-9 w-10 cursor-pointer rounded-[7px] border bg-card p-1" />
              <Input aria-label="Nome dello stato" maxLength={50} value={r.name} onChange={(e) => update(r.key, { name: e.target.value })} className="flex-1" />
              <Select value={r.category} onValueChange={(v) => update(r.key, { category: v as TaskStatus })}>
                <SelectTrigger aria-label="Tipo" className="w-32"><SelectValue /></SelectTrigger>
                <SelectContent>{(Object.keys(categoryLabels) as TaskStatus[]).map((c) => <SelectItem key={c} value={c}>{categoryLabels[c]}</SelectItem>)}</SelectContent>
              </Select>
              <span className="w-16 text-right text-[12px] text-muted-foreground">{r.tasks} att.</span>
              <Button variant="ghost" size="icon" aria-label="Sposta su" disabled={i === 0} onClick={() => swap(i, i - 1)}><RiArrowUpLine /></Button>
              <Button variant="ghost" size="icon" aria-label="Sposta giù" disabled={i === rows.length - 1} onClick={() => swap(i, i + 1)}><RiArrowDownLine /></Button>
              <Button variant="ghost" size="icon" aria-label={`Elimina ${r.name}`} disabled={rows.length === 1} onClick={() => remove(r)}><RiDeleteBinLine /></Button>
            </li>
          ))}
        </ul>
        <Button variant="outline" className="self-start" disabled={rows.length >= 20}
          onClick={() => setRows((rs) => [...rs, { key: crypto.randomUUID(), id: null, name: '', color: '#8496ab', category: 'InProgress', tasks: 0, previousName: '' }])}>
          <RiAddLine aria-hidden /> Aggiungi stato
        </Button>
        {removed.filter((r) => r.tasks > 0).map((r) => (
          <div key={r.key} className="flex items-center gap-2 rounded-[10px] bg-[#fff6e0] px-3 py-2 text-sm text-[#8a5a00]">
            <span className="flex-1">{r.tasks === 1 ? `L'attività di «${r.previousName}» va in` : `Le ${r.tasks} attività di «${r.previousName}» vanno in`}</span>
            <Select value={moves[r.key] ?? ''} onValueChange={(v) => setMoves((m) => ({ ...m, [r.key]: v }))}>
              <SelectTrigger aria-label={`Dove spostare le attività di ${r.previousName}`} className="w-48 bg-card"><SelectValue placeholder="Scegli lo stato" /></SelectTrigger>
              <SelectContent>{rows.filter((x) => x.name.trim()).map((x) => <SelectItem key={x.key} value={x.key}>{x.name}</SelectItem>)}</SelectContent>
            </Select>
          </div>
        ))}
        {!valid && <p className="text-sm text-muted-foreground">Ogni stato ha un nome; serve almeno uno stato «Da fare» e uno «Fatto».</p>}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button disabled={!valid || missing.length > 0 || save.isPending} onClick={() => save.mutate(undefined)}>{save.isPending ? 'Salvataggio…' : 'Salva'}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
