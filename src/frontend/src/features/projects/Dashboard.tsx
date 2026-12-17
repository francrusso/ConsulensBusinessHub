import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { ListMessage, Page } from '@/components/common/PageHeader'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { formatMinutes } from '@/features/tasks/api'
import { apiGet, errorMessage } from '@/lib/api'
import { type Goal, ProgressBar } from './Goals'
import { useProject, useSpaces } from './api'
import { DetailHeader } from './ui'

/**
 * Ready-made dashboards of a space or a project (REQ-PRJ-307, D-148). Workload counts open tasks, never hours; time appears only as a total (D-143).
 */
type Count = { key: string; name: string; color: string | null; count: number }
type Row = { id: number; title: string; dueDate: string | null; assignee: string | null; projectName: string | null }
type DashboardData = {
  open: number; done: number; overdue: number; dueThisWeek: number; byStatus: Count[]; workload: Count[]; timeMinutes: number; estimateMinutes: number
  overdueTasks: Row[]; dueSoonTasks: Row[]; goals: Goal[]
}

function Bars({ items, empty, fallback }: { items: Count[]; empty: string; fallback: string }) {
  const max = Math.max(1, ...items.map((i) => i.count))
  if (items.length === 0) return <p className="text-[14px] text-muted-foreground">{empty}</p>
  return (
    <ul className="grid gap-2">
      {items.map((i) => (
        <li key={i.key} className="grid grid-cols-3 items-center gap-3 text-[14px] leading-5">
          <span className="truncate text-foreground">{i.name}</span>
          <span className="h-2.5"><span className="block h-full rounded-full" style={{ width: `${(i.count / max) * 100}%`, background: i.color ?? fallback }} /></span>
          <span className="text-right text-title tabular-nums">{i.count}</span>
        </li>
      ))}
    </ul>
  )
}

function TaskRows({ rows, empty, showProject }: { rows: Row[]; empty: string; showProject: boolean }) {
  if (rows.length === 0) return <p className="text-[14px] text-muted-foreground">{empty}</p>
  return (
    <ul className="text-[14px] leading-5">
      {rows.map((r) => (
        <li key={r.id} className="flex items-center gap-3 border-b py-2 last:border-b-0">
          <Link to={`/attivita/${r.id}`} className="min-w-0 flex-1 truncate text-foreground no-underline hover:text-primary">{r.title}</Link>
          {showProject && r.projectName && <span className="truncate text-muted-foreground">{r.projectName}</span>}
          <span className="text-muted-foreground">{r.assignee ?? 'Senza responsabile'}</span>
          <span className="w-24 text-right text-title tabular-nums">{r.dueDate ? new Date(`${r.dueDate}T00:00:00`).toLocaleDateString('it-IT') : '—'}</span>
        </li>
      ))}
    </ul>
  )
}

function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return <section className="rounded-[12px] border bg-card p-5"><h2 className="mb-3 text-[16px] leading-6 font-medium text-title">{title}</h2>{children}</section>
}

/** Indicator band of the Figma dashboards: four cells split by lines, label, big number and a hint next to it. */
function Indicators({ stats }: { stats: { label: string; value: string | number; hint?: string }[] }) {
  return (
    <div className="grid border-b sm:grid-cols-2 xl:grid-cols-4">
      {stats.map((s) => (
        <div key={s.label} className="border-b px-5 py-6 last:border-b-0 sm:odd:border-r sm:nth-[n+3]:border-b-0 xl:border-r xl:border-b-0 xl:last:border-r-0">
          <div className="text-[15px] leading-[22px] text-foreground">{s.label}</div>
          <div className="flex items-baseline gap-2 pt-1">
            <span className="text-[30px] leading-[30px] font-medium text-title">{s.value}</span>
            {s.hint && <span className="text-[13px] text-muted-foreground">{s.hint}</span>}
          </div>
        </div>
      ))}
    </div>
  )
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
      <div className="flex flex-wrap items-end gap-3 border-b px-[22px] py-3">
        <div className="grid gap-1"><Label htmlFor="db-from" className="text-[12px] text-foreground">Scadenza dal</Label><Input id="db-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} className="h-8 w-40 rounded-[15px]" /></div>
        <div className="grid gap-1"><Label htmlFor="db-to" className="text-[12px] text-foreground">al</Label><Input id="db-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} className="h-8 w-40 rounded-[15px]" /></div>
        <div className="grid gap-1"><Label htmlFor="db-assignee" className="text-[12px] text-foreground">Responsabile</Label>
          <Select value={assignee} onValueChange={setAssignee}><SelectTrigger id="db-assignee" className="w-48"><SelectValue /></SelectTrigger>
            <SelectContent><SelectItem value="all">Tutti</SelectItem>{(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent></Select></div>
      </div>
      {data.isPending ? <ListMessage>Caricamento…</ListMessage> : data.isError || !d ? <ListMessage error>{errorMessage(data.error)}</ListMessage> : (
        <>
          <Indicators stats={[
            { label: 'Attività aperte', value: d.open, hint: `${d.done} fatte` },
            { label: 'In ritardo', value: d.overdue },
            { label: 'In scadenza questa settimana', value: d.dueThisWeek },
            { label: 'Tempo registrato', value: formatMinutes(d.timeMinutes), hint: d.estimateMinutes ? `stima ${formatMinutes(d.estimateMinutes)}` : undefined },
          ]} />
          <div className="grid gap-4 px-[22px] py-5 xl:grid-cols-2">
            <Card title="Attività per stato"><Bars items={d.byStatus} empty="Nessuna attività." fallback="#8496ab" /></Card>
            <Card title="Attività aperte per responsabile"><Bars items={d.workload} empty="Nessuna attività aperta." fallback="var(--primary)" /></Card>
            <Card title="In ritardo"><TaskRows rows={d.overdueTasks} empty="Niente in ritardo." showProject={perSpace} /></Card>
            <Card title="In scadenza questa settimana"><TaskRows rows={d.dueSoonTasks} empty="Niente in scadenza." showProject={perSpace} /></Card>
            {d.goals.length > 0 && (
              <Card title="Obiettivi collegati">
                <ul className="text-[14px] leading-5">
                  {d.goals.map((g) => (
                    <li key={g.id} className="flex items-center gap-3 py-2">
                      <Link to={`/obiettivi/${g.id}`} className="min-w-0 flex-1 truncate text-foreground no-underline hover:text-primary">{g.name}</Link>
                      <ProgressBar value={g.progress} label={`Avanzamento di ${g.name}`} />
                    </li>
                  ))}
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
    <Page>
      <DetailHeader back={{ to: `/progetti/${id}`, label: project.data?.project.name ?? 'Progetto' }}>
        <h1 className="pt-1 font-sans text-[20px] leading-[33px] font-medium text-title">Dashboard del progetto</h1>
      </DetailHeader>
      <DashboardBody path={`/projects/${id}/dashboard`} perSpace={false} />
    </Page>
  )
}

export function SpaceDashboardPage() {
  const { spaceId = '' } = useParams()
  const space = useSpaces().data?.find((s) => s.id === spaceId)
  return (
    <Page>
      <DetailHeader back={{ to: '/progetti', label: 'Progetti' }}>
        <h1 className="pt-1 font-sans text-[20px] leading-[33px] font-medium text-title">Dashboard · {space?.name ?? 'Spazio'}</h1>
      </DetailHeader>
      <DashboardBody path={`/spaces/${spaceId}/dashboard`} perSpace />
    </Page>
  )
}
