import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { RiArrowLeftLine } from '@remixicon/react'
import { ListMessage, StatStrip } from '@/components/common/PageHeader'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { formatMinutes } from '@/features/tasks/api'
import { apiGet, errorMessage } from '@/lib/api'
import { type Goal, ProgressBar } from './Goals'
import { useProject, useSpaces } from './api'

/**
 * Ready-made dashboards of a space or a project (REQ-PRJ-307, D-148). Workload counts open tasks, never hours; time appears only as a total (D-143).
 */
type Count = { key: string; name: string; color: string | null; count: number }
type Row = { id: number; title: string; dueDate: string | null; assignee: string | null; projectName: string | null }
type DashboardData = {
  open: number; done: number; overdue: number; dueThisWeek: number; byStatus: Count[]; workload: Count[]; timeMinutes: number; estimateMinutes: number
  overdueTasks: Row[]; dueSoonTasks: Row[]; goals: Goal[]
}

function Bars({ items, empty }: { items: Count[]; empty: string }) {
  const max = Math.max(1, ...items.map((i) => i.count))
  if (items.length === 0) return <p className="text-sm text-muted-foreground">{empty}</p>
  return (
    <ul className="grid gap-2">
      {items.map((i) => (
        <li key={i.key} className="grid grid-cols-[10rem_1fr_2.5rem] items-center gap-3 text-sm">
          <span className="truncate text-foreground">{i.name}</span>
          <span className="h-2.5 overflow-hidden rounded-full bg-muted"><span className="block h-full rounded-full" style={{ width: `${(i.count / max) * 100}%`, background: i.color ?? 'var(--primary)' }} /></span>
          <span className="text-right text-title tabular-nums">{i.count}</span>
        </li>
      ))}
    </ul>
  )
}

function TaskRows({ rows, empty, showProject }: { rows: Row[]; empty: string; showProject: boolean }) {
  if (rows.length === 0) return <p className="text-sm text-muted-foreground">{empty}</p>
  return (
    <ul className="divide-y text-sm">
      {rows.map((r) => (
        <li key={r.id} className="flex items-center gap-3 py-2">
          <Link to={`/attivita/${r.id}`} className="flex-1 truncate">{r.title}</Link>
          {showProject && r.projectName && <span className="truncate text-muted-foreground">{r.projectName}</span>}
          <span className="text-muted-foreground">{r.assignee ?? 'Senza responsabile'}</span>
          <span className="w-24 text-right text-title tabular-nums">{r.dueDate ? new Date(`${r.dueDate}T00:00:00`).toLocaleDateString('it-IT') : '—'}</span>
        </li>
      ))}
    </ul>
  )
}

function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return <section className="rounded-[12px] border bg-card p-5"><h2 className="mb-3 text-[16px] font-medium text-title">{title}</h2>{children}</section>
}

function DashboardBody({ path, perSpace }: { path: string; perSpace: boolean }) {
  const staff = useStaff()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [assignee, setAssignee] = useState('all')
  const params = new URLSearchParams()
  if (from) params.set('from', from)
  if (to) params.set('to', to)
  if (assignee !== 'all') params.set('assignee', assignee)
  const data = useQuery({ queryKey: ['dashboard', path, from, to, assignee], queryFn: ({ signal }) => apiGet<DashboardData>(`${path}?${params}`, signal) })
  const d = data.data
  return (
    <>
      <div className="flex flex-wrap items-end gap-3 border-b px-5 py-3">
        <div className="grid gap-1"><Label htmlFor="db-from" className="text-[12px]">Scadenza dal</Label><Input id="db-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} className="h-8 w-40" /></div>
        <div className="grid gap-1"><Label htmlFor="db-to" className="text-[12px]">al</Label><Input id="db-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} className="h-8 w-40" /></div>
        <div className="grid gap-1"><Label className="text-[12px]">Responsabile</Label>
          <Select value={assignee} onValueChange={setAssignee}><SelectTrigger aria-label="Responsabile" className="h-8 w-48"><SelectValue /></SelectTrigger>
            <SelectContent><SelectItem value="all">Tutti</SelectItem>{(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent></Select></div>
      </div>
      {data.isPending ? <ListMessage>Caricamento…</ListMessage> : data.isError || !d ? <ListMessage error>{errorMessage(data.error)}</ListMessage> : (
        <>
          <StatStrip stats={[
            { label: 'Attività aperte', value: d.open, hint: `${d.done} fatte` },
            { label: 'In ritardo', value: d.overdue },
            { label: 'In scadenza questa settimana', value: d.dueThisWeek },
            { label: 'Tempo registrato', value: formatMinutes(d.timeMinutes), hint: d.estimateMinutes ? `stima ${formatMinutes(d.estimateMinutes)}` : undefined },
          ]} />
          <div className="grid gap-4 p-5 xl:grid-cols-2">
            <Card title="Attività per stato"><Bars items={d.byStatus} empty="Nessuna attività." /></Card>
            <Card title="Attività aperte per responsabile"><Bars items={d.workload} empty="Nessuna attività aperta." /></Card>
            <Card title="In ritardo"><TaskRows rows={d.overdueTasks} empty="Niente in ritardo." showProject={perSpace} /></Card>
            <Card title="In scadenza questa settimana"><TaskRows rows={d.dueSoonTasks} empty="Niente in scadenza." showProject={perSpace} /></Card>
            {d.goals.length > 0 && (
              <Card title="Obiettivi collegati">
                <ul className="divide-y text-sm">
                  {d.goals.map((g) => <li key={g.id} className="flex items-center gap-3 py-2"><Link to={`/obiettivi/${g.id}`} className="flex-1 truncate">{g.name}</Link><ProgressBar value={g.progress} /></li>)}
                </ul>
              </Card>
            )}
          </div>
        </>
      )}
    </>
  )
}

export function ProjectDashboardPage() {
  const id = Number(useParams().projectId)
  const project = useProject(id)
  return (
    <>
      <header className="border-b px-5 pt-4 pb-4">
        <Link to={`/progetti/${id}`} className="inline-flex items-center gap-1 text-[13px] text-muted-foreground hover:text-primary"><RiArrowLeftLine className="size-4" aria-hidden /> {project.data?.project.name ?? 'Progetto'}</Link>
        <h1 className="mt-1 text-[22px] font-medium text-title">Dashboard del progetto</h1>
      </header>
      <DashboardBody path={`/projects/${id}/dashboard`} perSpace={false} />
    </>
  )
}

export function SpaceDashboardPage() {
  const { spaceId = '' } = useParams()
  const space = useSpaces().data?.find((s) => s.id === spaceId)
  return (
    <>
      <header className="border-b px-5 pt-4 pb-4">
        <Link to="/progetti" className="inline-flex items-center gap-1 text-[13px] text-muted-foreground hover:text-primary"><RiArrowLeftLine className="size-4" aria-hidden /> Progetti</Link>
        <h1 className="mt-1 text-[22px] font-medium text-title">Dashboard · {space?.name ?? 'Spazio'}</h1>
      </header>
      <DashboardBody path={`/spaces/${spaceId}/dashboard`} perSpace />
    </>
  )
}
