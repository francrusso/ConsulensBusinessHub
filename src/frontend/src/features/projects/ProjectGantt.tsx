import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Gantt, Willow, type IApi, type ILink, type IScaleConfig, type ITask } from '@svar-ui/react-gantt'
import '@svar-ui/react-gantt/all.css'
import { ListMessage } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { useCan } from '@/features/auth/useCurrentUser'
import { type ShiftedTask, type TaskDetail, type TaskLink, type TaskPriority, type TaskStatus, formatDay, taskKeys } from '@/features/tasks/api'
import { apiDelete, apiGet, apiPatch, apiPost, errorMessage } from '@/lib/api'

/** Shapes of GET /projects/{id}/gantt (REQ-PRJ-202). */
type GanttTask = {
  id: number; title: string; parentTaskId: number | null; startDate: string | null; dueDate: string | null; status: TaskStatus
  projectStatusId: string | null; statusName: string | null; statusColor: string | null; assignee: { name: string } | null; priority: TaskPriority; version: number
}
type GanttData = { tasks: GanttTask[]; links: { taskId: number; dependsOnTaskId: number }[]; external: TaskLink[]; undated: number }

type Zoom = 'day' | 'week' | 'month'

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const day = (s: string) => new Date(`${s}T00:00:00`)
const addDays = (d: Date, n: number) => { const r = new Date(d); r.setDate(r.getDate() + n); return r }
const fmt = (o: Intl.DateTimeFormatOptions) => (d: Date) => d.toLocaleDateString('it-IT', o)

const scales: Record<Zoom, { cellWidth: number; scales: IScaleConfig[] }> = {
  day: { cellWidth: 36, scales: [{ unit: 'month', step: 1, format: fmt({ month: 'long', year: 'numeric' }) }, { unit: 'day', step: 1, format: fmt({ day: 'numeric' }) }] },
  week: { cellWidth: 90, scales: [{ unit: 'month', step: 1, format: fmt({ month: 'long', year: 'numeric' }) }, { unit: 'week', step: 1, format: (d: Date) => `${fmt({ day: 'numeric', month: 'short' })(d)}` }] },
  month: { cellWidth: 120, scales: [{ unit: 'year', step: 1, format: fmt({ year: 'numeric' }) }, { unit: 'month', step: 1, format: fmt({ month: 'short' }) }] },
}

/**
 * Gantt of a project (REQ-PRJ-202, 203): bars from start to due date (a task with one date is one day long), drag to move or stretch, connect
 * two bars to make "B waits for A". The Hub stays the source of truth: every change goes to the API (with the preview of what the automatic
 * rescheduling will move, REQ-PRJ-205) and the chart is read again. Tasks of other projects at the end of a dependency are shown read-only.
 */
export function ProjectGantt({ projectId }: { projectId: number }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const canWrite = useCan('tasks.write')
  const [zoom, setZoom] = useState<Zoom>('day')
  const [preview, setPreview] = useState<{ task: GanttTask; start: string; due: string; moves: ShiftedTask[] } | null>(null)
  const [saving, setSaving] = useState(false)
  const gantt = useQuery({ queryKey: ['projects', projectId, 'gantt'], queryFn: ({ signal }) => apiGet<GanttData>(`/projects/${projectId}/gantt`, signal) })
  const data = gantt.data
  const byId = useMemo(() => new Map((data?.tasks ?? []).map((t) => [t.id, t])), [data])
  // The chart's handlers are set once (init): they read the current tasks through this ref.
  const latest = useRef(byId)
  useEffect(() => { latest.current = byId }, [byId])
  const [today] = useState(() => { const d = new Date(); d.setHours(0, 0, 0, 0); return d })

  const { tasks, links } = useMemo(() => {
    if (!data) return { tasks: [] as ITask[], links: [] as ILink[] }
    const ids = new Set(data.tasks.map((t) => t.id))
    const own: ITask[] = data.tasks.map((t) => {
      const first = day(t.startDate ?? t.dueDate!)
      const last = day(t.dueDate ?? t.startDate!)
      return {
        id: t.id, text: t.title, start: first, end: addDays(last, 1), type: 'task', open: true,
        parent: t.parentTaskId && ids.has(t.parentTaskId) ? t.parentTaskId : 0,
        progress: t.status === 'Done' ? 100 : 0, status: t.statusName ?? '', assignee: t.assignee?.name ?? '',
      }
    })
    const external: ITask[] = data.external.filter((x) => x.startDate || x.dueDate).map((x) => ({
      id: x.id, text: `↗ ${x.projectName ?? 'Altro progetto'} · ${x.title}`, start: day(x.startDate ?? x.dueDate!), end: addDays(day(x.dueDate ?? x.startDate!), 1),
      type: 'task', parent: 0, progress: x.status === 'Done' ? 100 : 0, status: '', assignee: '', external: true,
    }))
    const shown = new Set([...own, ...external].map((t) => t.id))
    return {
      tasks: [...own, ...external],
      links: data.links.filter((l) => shown.has(l.taskId) && shown.has(l.dependsOnTaskId))
        .map((l) => ({ id: `${l.dependsOnTaskId}-${l.taskId}`, source: l.dependsOnTaskId, target: l.taskId, type: 'e2s' as const })),
    }
  }, [data])

  const refresh = () => Promise.all([
    queryClient.invalidateQueries({ queryKey: ['projects', projectId, 'gantt'] }),
    queryClient.invalidateQueries({ queryKey: taskKeys.all }),
  ])

  const saveDates = async (task: GanttTask, start: string, due: string) => {
    setSaving(true)
    try {
      const r = await apiPatch<TaskDetail>(`/tasks/${task.id}`, { startDate: start, dueDate: due, dueTime: null }, task.version)
      const moved = r.rescheduled?.length ?? 0
      toast.success(moved ? `Date salvate: spostate anche ${moved} attività che dipendono da questa` : 'Date salvate')
    } catch (e) { toast.error(errorMessage(e)) } finally {
      setSaving(false)
      setPreview(null)
      await refresh()
    }
  }

  const moved = async (id: number, start: Date, end: Date) => {
    const task = latest.current.get(id)
    if (!task) return
    const s = iso(start)
    const d = iso(addDays(end, -1) < start ? start : addDays(end, -1))
    if (s === (task.startDate ?? task.dueDate) && d === (task.dueDate ?? task.startDate)) return
    try {
      const moves = await apiPost<ShiftedTask[]>(`/tasks/${id}/reschedule-preview`, { startDate: s, dueDate: d })
      if (moves.length > 0) { setPreview({ task, start: s, due: d, moves }); return }
    } catch (e) { toast.error(errorMessage(e)); await refresh(); return }
    await saveDates(task, s, d)
  }

  const init = (api: IApi) => {
    // The Hub's own task page instead of the built-in editor.
    api.intercept('show-editor', (ev) => { if (ev.id) navigate(`/attivita/${ev.id}`); return false })
    for (const action of ['add-task', 'delete-task', 'move-task', 'copy-task', 'indent-task'] as const) api.intercept(action, () => false)
    api.intercept('update-task', (ev) => {
      if (ev.inProgress || !ev.task.start || !ev.task.end) return true
      const id = Number(ev.id)
      if (!latest.current.has(id)) return false // a task of another project: read-only here
      void moved(id, ev.task.start, ev.task.end)
      return true
    })
    api.intercept('add-link', (ev) => {
      const { source, target, type } = ev.link
      if (type !== 'e2s') { toast.error('Si collega la fine di un\'attività all\'inizio di quella che la attende.'); return false }
      if (!latest.current.has(Number(target))) { toast.error('L\'attività che attende deve essere di questo progetto.'); return false }
      void (async () => {
        try {
          const r = await apiPost<TaskDetail>(`/tasks/${target}/dependencies`, { dependsOnTaskId: Number(source) })
          const n = r.rescheduled?.length ?? 0
          toast.success(n ? `Dipendenza aggiunta: spostate ${n} attività` : 'Dipendenza aggiunta')
        } catch (e) { toast.error(errorMessage(e)) } finally { await refresh() }
      })()
      return false
    })
    api.intercept('delete-link', (ev) => {
      const [dependsOn, task] = String(ev.id).split('-').map(Number)
      void (async () => {
        try { await apiDelete(`/tasks/${task}/dependencies/${dependsOn}`); toast.success('Dipendenza tolta') } catch (e) { toast.error(errorMessage(e)) } finally { await refresh() }
      })()
      return false
    })
  }

  if (gantt.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (gantt.isError) return <ListMessage error>{errorMessage(gantt.error)}</ListMessage>
  return (
    <div className="border-t">
      <div className="flex flex-wrap items-center gap-3 px-[22px] py-3 text-[13px]">
        <div role="group" aria-label="Scala" className="flex rounded-[9px] border p-0.5">
          {([['day', 'Giorni'], ['week', 'Settimane'], ['month', 'Mesi']] as const).map(([z, label]) => (
            <button key={z} type="button" aria-pressed={zoom === z} onClick={() => setZoom(z)}
              className={`h-7 rounded-[7px] px-3 ${zoom === z ? 'bg-[#e2edfc] font-medium text-primary' : 'text-foreground hover:text-title'}`}>{label}</button>
          ))}
        </div>
        {data!.undated > 0 && <span className="text-muted-foreground">{data!.undated === 1 ? "1 attività senza date non compare" : `${data!.undated} attività senza date non compaiono`}</span>}
        <span className="text-muted-foreground">{canWrite ? 'Trascina una barra per spostarla, il bordo per cambiarne la durata; collega la fine di una barra all\'inizio di un\'altra per creare una dipendenza. Doppio clic per aprire l\'attività.' : 'Doppio clic per aprire l\'attività.'}</span>
      </div>
      {tasks.length === 0 ? <ListMessage>Nessuna attività con date: aggiungi inizio o scadenza alle attività per vederle qui.</ListMessage> : (
        <div className="h-[calc(100vh-280px)] min-h-[420px]">
          <Willow fonts={false}>
            <Gantt key={zoom} init={init} tasks={tasks} links={links} readonly={!canWrite || saving}
              scales={scales[zoom].scales} cellWidth={scales[zoom].cellWidth} cellHeight={34} scaleHeight={30}
              markers={[{ start: today, text: 'Oggi', css: 'hub-gantt-today' }]}
              highlightTime={(d: Date, unit: string) => unit === 'day' && (d.getDay() === 0 || d.getDay() === 6) ? 'hub-gantt-weekend' : ''}
              columns={[
                { id: 'text', header: 'Attività', flexgrow: 1 },
                { id: 'start', header: 'Inizio', width: 80, align: 'center', template: (v: Date) => fmt({ day: '2-digit', month: 'short' })(v) },
                { id: 'end', header: 'Fine', width: 80, align: 'center', template: (v: Date) => fmt({ day: '2-digit', month: 'short' })(addDays(v, -1)) },
                { id: 'assignee', header: 'Responsabile', width: 120 },
              ]} />
          </Willow>
        </div>
      )}
      <Dialog open={preview !== null} onOpenChange={(o) => { if (!o) { setPreview(null); void refresh() } }}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Spostare anche le attività che dipendono da «{preview?.task.title}»?</DialogTitle>
            <DialogDescription>Le attività qui sotto inizierebbero prima che questa finisca: il Hub le sposta in avanti mantenendo la durata e avvisa le persone interessate.</DialogDescription>
          </DialogHeader>
          <ul className="max-h-64 overflow-y-auto text-sm">
            {preview?.moves.map((m) => (
              <li key={m.id} className="flex items-baseline gap-2 border-b py-1.5 last:border-0">
                <span className="flex-1 truncate text-title">{m.title}{m.projectName && m.projectId !== projectId ? <span className="text-muted-foreground"> · {m.projectName}</span> : null}</span>
                <span className="shrink-0 text-muted-foreground">{formatDay(m.oldStart ?? m.oldDue)} → <span className="text-title">{formatDay(m.newStart ?? m.newDue)}</span></span>
              </li>
            ))}
          </ul>
          <DialogFooter>
            <Button variant="outline" onClick={() => { setPreview(null); void refresh() }}>Annulla</Button>
            <Button disabled={saving} onClick={() => preview && saveDates(preview.task, preview.start, preview.due)}>Salva e sposta</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  )
}
