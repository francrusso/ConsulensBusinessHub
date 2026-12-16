import { useMemo, useState } from 'react'
import { Link } from 'react-router'
import { RiAddLine, RiArrowLeftSLine, RiArrowRightSLine, RiCalendarLine, RiCheckboxCircleFill, RiCheckboxBlankCircleLine, RiLayoutColumnLine, RiListUnordered } from '@remixicon/react'
import { FilterTabs, ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { useCan } from '@/features/auth/useCurrentUser'
import { apiPatch, errorMessage } from '@/lib/api'
import { NewTaskDialog } from './NewTaskDialog'
import { useStatusChange } from './useStatusChange'
import { type TaskDetail, type TaskFilters, type TaskStatus, type TaskSummary, formatDue, priorityColors, priorityLabels, statusLabels, todayIso, useTaskMutation, useTasks } from './api'

type View = 'list' | 'board' | 'calendar'

/** Attività (REQ-ATT-004): list grouped by due date, board by status, calendar. Default: me and my micro teams, not done. */
export function TasksPage() {
  const [view, setView] = useState<View>('list')
  const [assignee, setAssignee] = useState<TaskFilters['assignee']>('default')
  const [creating, setCreating] = useState(false)
  const canWrite = useCan('tasks.write')
  const status: TaskFilters['status'] = view === 'list' ? 'open' : 'all'
  const tasks = useTasks({ assignee, status })
  const items = tasks.data?.items ?? []

  return (
    <>
      <PageHeader title="Attività" count={tasks.data ? items.filter((t) => t.status !== 'Done').length : undefined}
        actions={canWrite && <TintedButton onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova attività</TintedButton>} />
      <FilterTabs label="Di chi" value={assignee} onChange={setAssignee} tabs={[
        { id: 'default', label: 'Mie e dei miei micro team' }, { id: 'me', label: 'Assegnate a me' },
        { id: 'myMicroTeams', label: 'Dei miei micro team' }, { id: 'followed', label: 'Che seguo' }, { id: 'anyone', label: 'Tutte' },
      ]} />
      <div className="flex items-center px-5 py-3">
        <div className="flex-1" />
        <div role="group" aria-label="Vista" className="flex rounded-[9px] border p-0.5">
          {([['list', 'Elenco', RiListUnordered], ['board', 'Bacheca', RiLayoutColumnLine], ['calendar', 'Calendario', RiCalendarLine]] as const).map(([v, label, Icon]) => (
            <button key={v} type="button" aria-pressed={view === v} onClick={() => setView(v)}
              className={`flex h-8 items-center gap-1.5 rounded-[7px] px-3 text-sm ${view === v ? 'bg-[#e2edfc] font-medium text-primary' : 'text-foreground hover:text-title'}`}>
              <Icon className="size-4" aria-hidden />{label}
            </button>
          ))}
        </div>
      </div>
      {tasks.isPending ? <ListMessage>Caricamento…</ListMessage>
        : tasks.isError ? <ListMessage error>{errorMessage(tasks.error)}</ListMessage>
          : view === 'list' ? <GroupedList items={items} />
            : view === 'board' ? <StatusBoard items={items} />
              : <Calendar items={items} />}
      {creating && <NewTaskDialog onClose={() => setCreating(false)} />}
    </>
  )
}

export function GroupedList({ items }: { items: TaskSummary[] }) {
  const today = todayIso()
  const groups: { title: string; items: TaskSummary[] }[] = [
    { title: 'In ritardo', items: items.filter((t) => t.dueDate && t.dueDate < today) },
    { title: 'Oggi', items: items.filter((t) => t.dueDate === today) },
    { title: 'Prossime', items: items.filter((t) => t.dueDate && t.dueDate > today) },
    { title: 'Senza scadenza', items: items.filter((t) => !t.dueDate) },
  ].filter((g) => g.items.length > 0)
  if (groups.length === 0) return <ListMessage>Nessuna attività da fare. Ottimo lavoro.</ListMessage>
  return (
    <div className="border-t">
      {groups.map((g) => (
        <section key={g.title} aria-label={g.title}>
          <h2 className={`bg-muted/60 px-5 py-2 text-[13px] font-medium tracking-[.06em] uppercase ${g.title === 'In ritardo' ? 'text-danger-foreground' : 'text-muted-foreground'}`}>
            {g.title} <span className="font-normal">{g.items.length}</span>
          </h2>
          <ul>{g.items.map((t) => <TaskRow key={t.id} task={t} />)}</ul>
        </section>
      ))}
    </div>
  )
}

/** One task in a list: tick to complete, title, customer, case, due date, assignee. */
export function TaskRow({ task }: { task: TaskSummary }) {
  const canWrite = useCan('tasks.write')
  const done = task.status === 'Done'
  const toggle = useStatusChange(task, done ? 'Attività riaperta' : 'Attività completata')
  return (
    <li className="flex items-center gap-3 border-b px-5 py-3 last:border-b-0">
      {toggle.dialog}
      <button type="button" disabled={!canWrite || toggle.isPending} onClick={() => toggle.send({ status: done ? 'Todo' : 'Done' })}
        aria-label={done ? 'Riapri' : 'Segna come fatta'} className="text-muted-foreground hover:text-primary disabled:opacity-50">
        {done ? <RiCheckboxCircleFill className="size-5 text-success-foreground" aria-hidden /> : <RiCheckboxBlankCircleLine className="size-5" aria-hidden />}
      </button>
      <div className="min-w-0 flex-1">
        <Link to={`/attivita/${task.id}`} className={`block truncate text-[15px] font-medium ${done ? 'text-muted-foreground line-through' : 'text-title'}`}>{task.title}</Link>
        <div className="flex flex-wrap gap-x-3 text-[13px] text-muted-foreground">
          {task.customer && <Link to={`/clienti/${task.customer.customerId}`} className="hover:text-primary">{task.customer.name}</Link>}
          {task.caseNumber && <Link to={`/pratiche/${task.caseId}`} className="text-secondary">{task.caseNumber}</Link>}
          {task.conversationId && <Link to={`/assistenza/${task.conversationId}`} className="text-secondary">Ticket #{task.conversationId}</Link>}
          {task.checklistTotal > 0 && <span>{task.checklistDone}/{task.checklistTotal}</span>}
          {(task.subtasksTotal ?? 0) > 0 && <span>Sotto-attività {task.subtasksDone}/{task.subtasksTotal}</span>}
          {task.priority && task.priority !== 'None' && task.priority !== 'Normal' && (
            <span className="font-medium" style={{ color: priorityColors[task.priority] }}>{priorityLabels[task.priority]}</span>
          )}
        </div>
      </div>
      <span className={`hidden text-[13px] whitespace-nowrap sm:block ${task.overdue ? 'font-medium text-danger-foreground' : 'text-foreground'}`}>{formatDue(task)}</span>
      <span className="hidden w-40 truncate text-right text-[13px] text-muted-foreground md:block">{task.assignee?.name ?? task.assigneeMicroTeam?.name ?? '—'}</span>
    </li>
  )
}

function StatusBoard({ items }: { items: TaskSummary[] }) {
  const columns: TaskStatus[] = ['Todo', 'InProgress', 'Done']
  const move = useTaskMutation(({ task, status }: { task: TaskSummary; status: TaskStatus }) =>
    apiPatch<TaskDetail>(`/tasks/${task.id}`, { status }, task.version))
  const canWrite = useCan('tasks.write')
  return (
    <div className="flex gap-3 overflow-x-auto border-t bg-muted/40 px-5 py-4">
      {columns.map((status) => {
        const cards = items.filter((t) => t.status === status)
        return (
          <section key={status} aria-label={statusLabels[status]} className="flex w-[300px] shrink-0 flex-col rounded-[12px] bg-[#eef3fa]"
            onDragOver={(e) => canWrite && e.preventDefault()}
            onDrop={(e) => {
              const task = items.find((t) => String(t.id) === e.dataTransfer.getData('text/plain'))
              if (task && task.status !== status) move.mutate({ task, status })
            }}>
            <header className="flex items-center gap-2 px-3 pt-3 pb-2">
              <h2 className="text-[14px] font-medium text-title">{statusLabels[status]}</h2>
              <span className="text-[13px] text-muted-foreground">{cards.length}</span>
            </header>
            <div className="flex flex-col gap-2 px-2 pb-3">
              {cards.map((t) => (
                <Link key={t.id} to={`/attivita/${t.id}`} draggable={canWrite} onDragStart={(e) => e.dataTransfer.setData('text/plain', String(t.id))}
                  className="block rounded-[10px] border bg-card p-3 no-underline hover:border-primary/40">
                  <div className="text-[14px] font-medium text-title">{t.title}</div>
                  {t.customer && <div className="text-[13px] text-foreground">{t.customer.name}</div>}
                  <div className="mt-1.5 flex items-center gap-2 text-[12px]">
                    <span className={t.overdue ? 'font-medium text-danger-foreground' : 'text-muted-foreground'}>{formatDue(t)}</span>
                    <span className="ml-auto truncate text-muted-foreground">{t.assignee?.name ?? t.assigneeMicroTeam?.name}</span>
                  </div>
                </Link>
              ))}
            </div>
          </section>
        )
      })}
    </div>
  )
}

export function Calendar({ items }: { items: TaskSummary[] }) {
  const [month, setMonth] = useState(() => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth(), 1) })
  const today = todayIso()
  const days = useMemo(() => {
    const first = new Date(month)
    const offset = (first.getDay() + 6) % 7 // Monday first
    return Array.from({ length: 42 }, (_, i) => new Date(month.getFullYear(), month.getMonth(), 1 - offset + i))
  }, [month])
  const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
  const byDay = new Map<string, TaskSummary[]>()
  for (const t of items) if (t.dueDate) byDay.set(t.dueDate, [...(byDay.get(t.dueDate) ?? []), t])
  return (
    <div className="border-t px-5 py-4">
      <div className="mb-3 flex items-center gap-2">
        <button type="button" aria-label="Mese precedente" onClick={() => setMonth(new Date(month.getFullYear(), month.getMonth() - 1, 1))}
          className="rounded-[7px] border p-1.5 hover:bg-accent"><RiArrowLeftSLine className="size-4" aria-hidden /></button>
        <button type="button" aria-label="Mese successivo" onClick={() => setMonth(new Date(month.getFullYear(), month.getMonth() + 1, 1))}
          className="rounded-[7px] border p-1.5 hover:bg-accent"><RiArrowRightSLine className="size-4" aria-hidden /></button>
        <h2 className="text-[16px] font-medium text-title capitalize">{month.toLocaleDateString('it-IT', { month: 'long', year: 'numeric' })}</h2>
      </div>
      <div className="grid grid-cols-7 overflow-hidden rounded-[10px] border text-sm">
        {['lun', 'mar', 'mer', 'gio', 'ven', 'sab', 'dom'].map((d) => <div key={d} className="border-b bg-muted px-2 py-1.5 text-[12px] text-muted-foreground uppercase">{d}</div>)}
        {days.map((d) => {
          const key = iso(d)
          const inMonth = d.getMonth() === month.getMonth()
          return (
            <div key={key} className={`min-h-24 border-r border-b p-1.5 [&:nth-child(7n)]:border-r-0 ${inMonth ? 'bg-card' : 'bg-muted/40'}`}>
              <div className={`mb-1 text-[12px] ${key === today ? 'inline-flex size-5 items-center justify-center rounded-full bg-primary text-white' : inMonth ? 'text-title' : 'text-muted-foreground'}`}>{d.getDate()}</div>
              <div className="flex flex-col gap-0.5">
                {(byDay.get(key) ?? []).slice(0, 4).map((t) => (
                  <Link key={t.id} to={`/attivita/${t.id}`}
                    className={`truncate rounded px-1 text-[12px] ${t.status === 'Done' ? 'text-muted-foreground line-through' : t.overdue ? 'bg-danger text-danger-foreground' : 'bg-[#e2edfc] text-primary'}`}>
                    {t.title}
                  </Link>
                ))}
                {(byDay.get(key)?.length ?? 0) > 4 && <span className="text-[11px] text-muted-foreground">+{byDay.get(key)!.length - 4}</span>}
              </div>
            </div>
          )
        })}
      </div>
    </div>
  )
}

export function TaskStatusChip({ status }: { status: TaskStatus }) {
  return <StatusChip tone={status === 'Done' ? 'success' : status === 'InProgress' ? 'primary' : 'neutral'}>{statusLabels[status]}</StatusChip>
}
