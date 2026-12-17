import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { RiAddLine, RiDeleteBinLine, RiFlagLine, RiFolderAddLine, RiHistoryLine } from '@remixicon/react'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip, type TabDot } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { useTasks } from '@/features/tasks/api'
import { apiDelete, apiGet, apiPatch, apiPost, errorMessage } from '@/lib/api'
import { useProjects } from './api'
import { DetailHeader, HeaderField } from './ui'

/** Goals (REQ-PRJ-308, 309, D-149): targets as a number, an amount, yes/no, tasks or a whole project; the progress is their average. */

export type GoalTargetKind = 'Number' | 'Currency' | 'Boolean' | 'Tasks' | 'Project'
export type GoalTarget = {
  id: string; name: string; kind: GoalTargetKind; startValue: number | null; currentValue: number | null; targetValue: number | null; done: boolean
  projectId: number | null; projectName: string | null; taskIds: number[]; tasksDone: number; tasksTotal: number; progress: number; version: number
}
export type Goal = {
  id: string; folderId: string | null; folderName: string | null; name: string; description: string | null; owner: { staffUserId: string; name: string }
  dueDate: string | null; isArchived: boolean; overdue: boolean; progress: number; targets: GoalTarget[]; version: number
}
type GoalFolder = { id: string; name: string; sortOrder: number; isArchived: boolean; goals: number; version: number }
type HistoryRow = { at: string; oldValue: number | null; newValue: number | null; note: string | null; staffName: string }

const kindLabels: Record<GoalTargetKind, string> = { Number: 'Numero', Currency: 'Importo', Boolean: 'Sì/No', Tasks: 'Attività', Project: 'Progetto' }
const goalKeys = { all: ['goals'] as const, folders: ['goals', 'folders'] as const, list: (f: string) => ['goals', 'list', f] as const, detail: (id: string) => ['goals', 'detail', id] as const }
const formatValue = (t: GoalTarget, v: number | null) => v === null ? '—' : t.kind === 'Currency' ? v.toLocaleString('it-IT', { style: 'currency', currency: 'EUR', useGrouping: 'always' }) : v.toLocaleString('it-IT')
const formatDate = (d: string | null) => d ? new Date(`${d}T00:00:00`).toLocaleDateString('it-IT') : '—'

export function ProgressBar({ value, label }: { value: number; label?: string }) {
  return (
    <span className="flex shrink-0 items-center gap-3">
      <span className="h-1.5 w-28 overflow-hidden rounded-full bg-[#eef3fa]" role="progressbar" aria-valuenow={value} aria-valuemin={0} aria-valuemax={100} aria-label={label ?? 'Avanzamento'}>
        <span className={`block h-full rounded-full ${value >= 100 ? 'bg-success-foreground' : 'bg-primary'}`} style={{ width: `${Math.min(100, value)}%` }} />
      </span>
      <span className="w-10 text-right text-[13px] text-title tabular-nums">{Math.round(value)}%</span>
    </span>
  )
}

function useGoalMutation<T>(fn: (v: T) => Promise<unknown>, done?: string, after?: () => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: () => { void queryClient.invalidateQueries({ queryKey: goalKeys.all }); if (done) toast.success(done); after?.() },
    onError: (e) => toast.error(errorMessage(e)),
  })
}

export function GoalsPage() {
  const canWrite = useCan('projects.write')
  const [folder, setFolder] = useState('all')
  const [creating, setCreating] = useState<'goal' | 'folder' | null>(null)
  const folders = useQuery({ queryKey: goalKeys.folders, queryFn: ({ signal }) => apiGet<GoalFolder[]>('/goal-folders', signal) })
  const goals = useQuery({
    queryKey: goalKeys.list(folder),
    queryFn: ({ signal }) => apiGet<Goal[]>(`/goals${folder === 'all' ? '' : folder === 'archived' ? '?includeArchived=true' : `?folderId=${folder}`}`, signal),
  })
  const items = (goals.data ?? []).filter((g) => folder === 'archived' ? g.isArchived : !g.isArchived)
  const tabs: { id: string; label: string; count?: number; dot?: TabDot }[] = [
    { id: 'all', label: 'Tutti' }, ...(folders.data ?? []).filter((f) => !f.isArchived).map((f) => ({ id: f.id, label: f.name, count: f.goals })),
    { id: 'archived', label: 'Archiviati', dot: 'gray' },
  ]
  return (
    <Page>
      <PageHeader title="Obiettivi" count={items.length} actions={canWrite && <>
        <Button variant="outline" onClick={() => setCreating('folder')}><RiFolderAddLine aria-hidden /> Nuova cartella</Button>
        <Button onClick={() => setCreating('goal')}><RiAddLine aria-hidden /> Nuovo obiettivo</Button>
      </>} />
      <FilterTabs tabs={tabs} value={folder} onChange={setFolder} label="Cartelle" className="border-b px-[22px] py-3" />
      {goals.isPending ? <ListMessage>Caricamento…</ListMessage>
        : goals.isError ? <ListMessage error>{errorMessage(goals.error)}</ListMessage>
          : items.length === 0 ? <ListMessage>Nessun obiettivo.</ListMessage>
            : (
              <ul>
                {items.map((g) => (
                  <li key={g.id} className="border-b border-line">
                    <Link to={`/obiettivi/${g.id}`} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-[22px] py-3.5 no-underline hover:bg-[#f5f9ff]">
                      <RiFlagLine className="size-5 text-foreground" aria-hidden />
                      <span className="min-w-48 flex-1">
                        <span className="block text-[15px] leading-[22px] font-medium text-title">{g.name}</span>
                        <span className="text-[13px] leading-5 text-muted-foreground">{g.folderName ? `${g.folderName} · ` : ''}{g.targets.length} traguardi · {g.owner.name}</span>
                      </span>
                      <span className={`text-[13px] ${g.overdue ? 'font-medium text-danger-foreground' : 'text-muted-foreground'}`}>Scadenza {formatDate(g.dueDate)}</span>
                      <ProgressBar value={g.progress} label={`Avanzamento di ${g.name}`} />
                    </Link>
                  </li>
                ))}
              </ul>
            )}
      {creating === 'goal' && <GoalDialog folders={folders.data ?? []} defaultFolder={folder !== 'all' && folder !== 'archived' ? folder : null} onClose={() => setCreating(null)} />}
      {creating === 'folder' && <FolderDialog onClose={() => setCreating(null)} />}
    </Page>
  )
}

function FolderDialog({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState('')
  const create = useGoalMutation(() => apiPost('/goal-folders', { name }, { idempotencyKey: crypto.randomUUID() }), 'Cartella creata.', onClose)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Nuova cartella</DialogTitle><DialogDescription>Per raggruppare gli obiettivi, per esempio per anno o per area.</DialogDescription></DialogHeader>
        <div className="grid gap-1.5"><Label htmlFor="gf-name">Nome</Label><Input id="gf-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} /></div>
        <DialogFooter><Button variant="outline" onClick={onClose}>Annulla</Button><Button onClick={() => create.mutate(undefined)} disabled={!name.trim() || create.isPending}>Crea</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function GoalDialog({ goal, folders, defaultFolder, onClose }: { goal?: Goal; folders: GoalFolder[]; defaultFolder?: string | null; onClose: () => void }) {
  const me = useCurrentUser().data
  const staff = useStaff()
  const navigate = useNavigate()
  const [name, setName] = useState(goal?.name ?? '')
  const [description, setDescription] = useState(goal?.description ?? '')
  const [owner, setOwner] = useState(goal?.owner.staffUserId ?? me?.id ?? '')
  const [due, setDue] = useState(goal?.dueDate ?? '')
  const [folder, setFolder] = useState(goal?.folderId ?? defaultFolder ?? 'none')
  const body = { name, description, ownerStaffUserId: owner, dueDate: due || null, folderId: folder === 'none' ? null : folder }
  const save = useGoalMutation(async () => {
    if (goal) return apiPatch(`/goals/${goal.id}`, body, goal.version)
    const created = await apiPost<Goal>('/goals', body, { idempotencyKey: crypto.randomUUID() })
    navigate(`/obiettivi/${created.id}`)
  }, goal ? 'Obiettivo aggiornato.' : 'Obiettivo creato: aggiungi i traguardi.', onClose)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>{goal ? 'Modifica obiettivo' : 'Nuovo obiettivo'}</DialogTitle><DialogDescription>Il responsabile aggiorna i valori dei traguardi.</DialogDescription></DialogHeader>
        <div className="grid gap-3">
          <div className="grid gap-1.5"><Label htmlFor="g-name">Nome</Label><Input id="g-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} /></div>
          <div className="grid gap-1.5"><Label htmlFor="g-desc">Descrizione</Label>
            <textarea id="g-desc" value={description} onChange={(e) => setDescription(e.target.value)} maxLength={4000} rows={3} className="rounded-[9px] border px-3 py-2 text-sm" /></div>
          <div className="grid grid-cols-2 gap-3">
            <div className="grid gap-1.5"><Label>Responsabile</Label>
              <Select value={owner} onValueChange={setOwner}><SelectTrigger aria-label="Responsabile"><SelectValue /></SelectTrigger>
                <SelectContent>{(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent></Select></div>
            <div className="grid gap-1.5"><Label htmlFor="g-due">Scadenza</Label><Input id="g-due" type="date" value={due} onChange={(e) => setDue(e.target.value)} /></div>
          </div>
          <div className="grid gap-1.5"><Label>Cartella</Label>
            <Select value={folder} onValueChange={setFolder}><SelectTrigger aria-label="Cartella"><SelectValue /></SelectTrigger>
              <SelectContent><SelectItem value="none">Nessuna</SelectItem>{folders.filter((f) => !f.isArchived).map((f) => <SelectItem key={f.id} value={f.id}>{f.name}</SelectItem>)}</SelectContent></Select></div>
        </div>
        <DialogFooter><Button variant="outline" onClick={onClose}>Annulla</Button><Button onClick={() => save.mutate(undefined)} disabled={!name.trim() || !owner || save.isPending}>Salva</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function GoalPage() {
  const { goalId = '' } = useParams()
  const me = useCurrentUser().data
  const canWrite = useCan('projects.write')
  const goal = useQuery({ queryKey: goalKeys.detail(goalId), queryFn: ({ signal }) => apiGet<Goal>(`/goals/${goalId}`, signal) })
  const folders = useQuery({ queryKey: goalKeys.folders, queryFn: ({ signal }) => apiGet<GoalFolder[]>('/goal-folders', signal) })
  const [dialog, setDialog] = useState<'edit' | 'target' | null>(null)
  const [history, setHistory] = useState<GoalTarget | null>(null)
  const archive = useGoalMutation((g: Goal) => apiPatch(`/goals/${g.id}`, { archived: !g.isArchived }, g.version), 'Fatto.')
  const remove = useGoalMutation((t: GoalTarget) => apiDelete(`/goals/${goalId}/targets/${t.id}`), 'Traguardo tolto.')
  if (goal.isPending) return <Page><ListMessage>Caricamento…</ListMessage></Page>
  if (goal.isError) return <Page><ListMessage error>{errorMessage(goal.error)}</ListMessage></Page>
  const g = goal.data
  const canUpdate = g.owner.staffUserId === me?.id || !!me?.isSuperAdmin
  return (
    <Page>
      <DetailHeader back={{ to: '/obiettivi', label: 'Obiettivi' }}>
        <div className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-2">
          <h1 className="font-sans text-[22px] leading-[33px] font-medium text-title">{g.name}</h1>
          <ProgressBar value={g.progress} label={`Avanzamento di ${g.name}`} />
          {g.isArchived && <StatusChip>Archiviato</StatusChip>}
          <div className="flex-1" />
          {canWrite && <div className="flex flex-wrap gap-2">
            <Button variant="outline" onClick={() => setDialog('edit')}>Modifica</Button>
            <Button variant="outline" onClick={() => archive.mutate(g)}>{g.isArchived ? 'Ripristina' : 'Archivia'}</Button>
            {!g.isArchived && <Button onClick={() => setDialog('target')}><RiAddLine aria-hidden /> Traguardo</Button>}
          </div>}
        </div>
        <dl className="mt-2 flex flex-wrap gap-x-5 gap-y-1">
          <HeaderField label="Responsabile">{g.owner.name}</HeaderField>
          <HeaderField label="Scadenza"><span className={g.overdue ? 'text-danger-foreground' : undefined}>{formatDate(g.dueDate)}</span></HeaderField>
          <HeaderField label="Cartella">{g.folderName ?? '—'}</HeaderField>
        </dl>
        {g.description && <p className="mt-2 max-w-3xl text-[14px] leading-5 whitespace-pre-wrap text-foreground">{g.description}</p>}
      </DetailHeader>
      {g.targets.length === 0 ? <ListMessage>Nessun traguardo: l'avanzamento si calcola dai traguardi.</ListMessage> : (
        <ul>
          {g.targets.map((t) => (
            <li key={t.id} className="flex flex-wrap items-center gap-x-4 gap-y-2 border-b border-line px-[22px] py-3.5">
              <span className="min-w-48 flex-1">
                <span className="block text-[15px] leading-[22px] font-medium text-title">{t.name}</span>
                <span className="text-[13px] leading-5 text-muted-foreground">{kindLabels[t.kind]}
                  {t.kind === 'Tasks' && ` · ${t.tasksDone} di ${t.tasksTotal} attività fatte`}
                  {t.kind === 'Project' && <> · <Link to={`/progetti/${t.projectId}`}>{t.projectName}</Link> · {t.tasksDone} di {t.tasksTotal}</>}
                  {(t.kind === 'Number' || t.kind === 'Currency') && ` · ${formatValue(t, t.currentValue)} di ${formatValue(t, t.targetValue)} (partenza ${formatValue(t, t.startValue)})`}
                </span>
              </span>
              <ProgressBar value={t.progress} label={`Avanzamento di ${t.name}`} />
              {canUpdate && (t.kind === 'Number' || t.kind === 'Currency' || t.kind === 'Boolean') && <ValueEditor goalId={g.id} target={t} />}
              {(t.kind === 'Number' || t.kind === 'Currency' || t.kind === 'Boolean') && (
                <Button variant="ghost" size="icon" aria-label={`Storico di ${t.name}`} onClick={() => setHistory(t)}><RiHistoryLine /></Button>
              )}
              {canWrite && <Button variant="ghost" size="icon" aria-label={`Togli ${t.name}`} onClick={() => { if (window.confirm('Togliere il traguardo?')) remove.mutate(t) }}><RiDeleteBinLine /></Button>}
            </li>
          ))}
        </ul>
      )}
      {dialog === 'edit' && <GoalDialog goal={g} folders={folders.data ?? []} onClose={() => setDialog(null)} />}
      {dialog === 'target' && <TargetDialog goalId={g.id} onClose={() => setDialog(null)} />}
      {history && <HistoryDialog goalId={g.id} target={history} onClose={() => setHistory(null)} />}
    </Page>
  )
}

function ValueEditor({ goalId, target }: { goalId: string; target: GoalTarget }) {
  const [value, setValue] = useState(target.currentValue?.toString() ?? '')
  const save = useGoalMutation((body: object) => apiPost(`/goals/${goalId}/targets/${target.id}/value`, body), 'Valore aggiornato.')
  if (target.kind === 'Boolean')
    return <label className="flex items-center gap-2 text-sm"><Checkbox checked={target.done} onCheckedChange={(v) => save.mutate({ done: v === true })} /> Fatto</label>
  return (
    <form className="flex items-center gap-1" onSubmit={(e) => { e.preventDefault(); save.mutate({ value: Number(value.replace(',', '.')) }) }}>
      <Input aria-label={`Valore di ${target.name}`} inputMode="decimal" value={value} onChange={(e) => setValue(e.target.value)} className="h-8 w-28 rounded-[15px]" />
      <Button size="sm" variant="outline" type="submit" disabled={save.isPending || value.trim() === '' || Number.isNaN(Number(value.replace(',', '.')))}>Aggiorna</Button>
    </form>
  )
}

function TargetDialog({ goalId, onClose }: { goalId: string; onClose: () => void }) {
  const [name, setName] = useState('')
  const [kind, setKind] = useState<GoalTargetKind>('Number')
  const [start, setStart] = useState('0')
  const [target, setTarget] = useState('')
  const [projectId, setProjectId] = useState('')
  const [taskIds, setTaskIds] = useState<number[]>([])
  const projects = useProjects(null, null)
  const tasks = useTasks({ assignee: 'anyone', status: 'open', topLevelOnly: true })
  const num = (s: string) => Number(s.replace(',', '.'))
  const save = useGoalMutation(() => apiPost(`/goals/${goalId}/targets`, {
    name, kind, startValue: kind === 'Number' || kind === 'Currency' ? num(start) : null, targetValue: kind === 'Number' || kind === 'Currency' ? num(target) : null,
    projectId: kind === 'Project' ? Number(projectId) : null, taskIds: kind === 'Tasks' ? taskIds : null,
  }), 'Traguardo aggiunto.', onClose)
  const valid = name.trim() && (kind === 'Boolean' || (kind === 'Project' && projectId) || (kind === 'Tasks' && taskIds.length > 0)
    || ((kind === 'Number' || kind === 'Currency') && target.trim() && !Number.isNaN(num(target)) && num(target) !== num(start)))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Nuovo traguardo</DialogTitle><DialogDescription>Attività e progetti si calcolano da soli; numeri, importi e sì/no li aggiorna il responsabile.</DialogDescription></DialogHeader>
        <div className="grid gap-3">
          <div className="grid gap-1.5"><Label htmlFor="t-name">Nome</Label><Input id="t-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} /></div>
          <div className="grid gap-1.5"><Label>Tipo</Label>
            <Select value={kind} onValueChange={(v) => setKind(v as GoalTargetKind)}><SelectTrigger aria-label="Tipo"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(kindLabels) as GoalTargetKind[]).map((k) => <SelectItem key={k} value={k}>{kindLabels[k]}</SelectItem>)}</SelectContent></Select></div>
          {(kind === 'Number' || kind === 'Currency') && (
            <div className="grid grid-cols-2 gap-3">
              <div className="grid gap-1.5"><Label htmlFor="t-start">Partenza</Label><Input id="t-start" inputMode="decimal" value={start} onChange={(e) => setStart(e.target.value)} /></div>
              <div className="grid gap-1.5"><Label htmlFor="t-target">Da raggiungere</Label><Input id="t-target" inputMode="decimal" value={target} onChange={(e) => setTarget(e.target.value)} /></div>
            </div>
          )}
          {kind === 'Project' && (
            <div className="grid gap-1.5"><Label>Progetto</Label>
              <Select value={projectId} onValueChange={setProjectId}><SelectTrigger aria-label="Progetto"><SelectValue placeholder="Scegli" /></SelectTrigger>
                <SelectContent>{(projects.data ?? []).map((p) => <SelectItem key={p.id} value={String(p.id)}>{p.name}</SelectItem>)}</SelectContent></Select></div>
          )}
          {kind === 'Tasks' && (
            <div className="grid gap-1.5"><Label>Attività aperte</Label>
              <div className="max-h-56 overflow-y-auto rounded-[9px] border p-1">
                {(tasks.data?.items ?? []).map((t) => (
                  <label key={t.id} className="flex items-center gap-2 rounded-[6px] px-2 py-1 text-sm hover:bg-[#f7f9fc]">
                    <Checkbox checked={taskIds.includes(t.id)} onCheckedChange={(v) => setTaskIds(v ? [...taskIds, t.id] : taskIds.filter((x) => x !== t.id))} />{t.title}
                  </label>
                ))}
              </div>
            </div>
          )}
        </div>
        <DialogFooter><Button variant="outline" onClick={onClose}>Annulla</Button><Button onClick={() => save.mutate(undefined)} disabled={!valid || save.isPending}>Aggiungi</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function HistoryDialog({ goalId, target, onClose }: { goalId: string; target: GoalTarget; onClose: () => void }) {
  const rows = useQuery({ queryKey: ['goals', 'history', target.id], queryFn: ({ signal }) => apiGet<HistoryRow[]>(`/goals/${goalId}/targets/${target.id}/history`, signal) })
  const show = (v: number | null) => target.kind === 'Boolean' ? (v === 1 ? 'Fatto' : 'Da fare') : formatValue(target, v)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Storico · {target.name}</DialogTitle><DialogDescription>Ogni aggiornamento del valore.</DialogDescription></DialogHeader>
        {(rows.data ?? []).length === 0 ? <p className="text-sm text-muted-foreground">{rows.isPending ? 'Caricamento…' : 'Nessun aggiornamento.'}</p> : (
          <ul className="max-h-80 divide-y overflow-y-auto text-sm">
            {(rows.data ?? []).map((r, i) => (
              <li key={i} className="py-2"><span className="text-title">{show(r.oldValue)} → {show(r.newValue)}</span>
                <span className="block text-[12px] text-muted-foreground">{new Date(r.at).toLocaleString('it-IT')} · {r.staffName}{r.note ? ` · ${r.note}` : ''}</span></li>
            ))}
          </ul>
        )}
      </DialogContent>
    </Dialog>
  )
}
