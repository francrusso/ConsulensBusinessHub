import { useMemo, useState } from 'react'
import { Link } from 'react-router'
import { RiAddLine, RiArrowLeftSLine, RiArrowRightSLine, RiCalendarLine, RiCheckboxCircleFill, RiCheckboxBlankCircleLine, RiLayoutColumnLine, RiListUnordered } from '@remixicon/react'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { useCan } from '@/features/auth/useCurrentUser'
import { Avatar } from '@/features/customers/Avatar'
import { apiPatch, errorMessage } from '@/lib/api'
import { NewTaskDialog } from './NewTaskDialog'
import { staffColor } from './staffColor'
import { useStatusChange } from './useStatusChange'
import { ViewSwitch } from './ViewSwitch'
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
    <Page>
      <PageHeader title="Attività" count={tasks.data ? items.filter((t) => t.status !== 'Done').length : undefined}
        actions={canWrite && <Button onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova attività</Button>} />
      <FilterTabs label="Di chi" value={assignee} onChange={setAssignee} tabs={[
        { id: 'default', label: 'Mie e dei miei micro team' }, { id: 'me', label: 'Assegnate a me' },
        { id: 'myMicroTeams', label: 'Dei miei micro team' }, { id: 'followed', label: 'Che seguo' }, { id: 'anyone', label: 'Tutte' },
      ]} />
      <div className="flex items-center justify-end px-[22px] py-4">
        <ViewSwitch label="Vista" value={view} onChange={setView} options={[
          { id: 'list', label: 'Elenco', icon: <RiListUnordered aria-hidden /> },
          { id: 'board', label: 'Bacheca', icon: <RiLayoutColumnLine aria-hidden /> },
          { id: 'calendar', label: 'Calendario', icon: <RiCalendarLine aria-hidden /> },
        ]} />
      </div>
      <div className="flex min-h-0 flex-1 flex-col border-t border-line">
        {tasks.isPending ? <ListMessage>Caricamento…</ListMessage>
          : tasks.isError ? <ListMessage error>{errorMessage(tasks.error)}</ListMessage>
            : view === 'list' ? <GroupedList items={items} />
              : view === 'board' ? <StatusBoard items={items} />
                : <Calendar items={items} />}
      </div>
      {creating && <NewTaskDialog onClose={() => setCreating(false)} />}
    </Page>
  )
}

/** Open tasks grouped by due date (Figma "Attività — elenco"): uppercase group title, then one tinted card per task. */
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
    <div className="flex flex-col px-5 pb-4">
      {groups.map((g) => (
        <section key={g.title} aria-label={g.title}>
          <h2 className={`px-1 pt-3.5 pb-2.5 font-sans text-[13px] leading-5 font-medium tracking-[.06em] uppercase ${g.title === 'In ritardo' ? 'text-[#b12a38]' : 'text-muted-foreground'}`}>
            {g.title} <span className="font-normal">{g.items.length}</span>
          </h2>
          <ul className="flex flex-col gap-2">{g.items.map((t) => <TaskRow key={t.id} task={t} variant="card" />)}</ul>
        </section>
      ))}
    </div>
  )
}

/**
 * One task in a list: tick to complete, title, customer, case, due date, assignee.
 * `card` is the Figma look (tinted rounded card, avatar of the assignee, in a <ul className="flex flex-col gap-2">);
 * `row` (default) is a full-width row with a separator, for lists inside other cards.
 */
export function TaskRow({ task, variant = 'row' }: { task: TaskSummary; variant?: 'row' | 'card' }) {
  const canWrite = useCan('tasks.write')
  const done = task.status === 'Done'
  const toggle = useStatusChange(task, done ? 'Attività riaperta' : 'Attività completata')
  const card = variant === 'card'
  const who = task.assignee?.name ?? task.assigneeMicroTeam?.name
  return (
    <li className={card ? 'flex items-center gap-3.5 rounded-[12px] bg-[#f6f8fc] px-4 py-3.5' : 'flex items-center gap-3 border-b border-line px-5 py-3 last:border-b-0'}>
      {toggle.dialog}
      <button type="button" disabled={!canWrite || toggle.isPending} onClick={() => toggle.send({ status: done ? 'Todo' : 'Done' })}
        aria-label={done ? 'Riapri' : 'Segna come fatta'} className="shrink-0 text-[#627793] hover:text-primary disabled:opacity-50">
        {done ? <RiCheckboxCircleFill className={`${card ? 'size-6' : 'size-5'} text-success-foreground`} aria-hidden />
          : <RiCheckboxBlankCircleLine className={card ? 'size-6' : 'size-5'} aria-hidden />}
      </button>
      <div className="min-w-0 flex-1">
        <Link to={`/attivita/${task.id}`} className={`block truncate text-[15px] leading-[22.5px] font-medium ${done ? 'text-muted-foreground line-through' : 'text-title'}`}>{task.title}</Link>
        <div className="flex flex-wrap gap-x-3 text-[13px] leading-[19.5px] text-muted-foreground">
          {task.customer && <Link to={`/clienti/${task.customer.customerId}`} className="hover:text-primary">{task.customer.name}</Link>}
          {task.caseNumber && <Link to={`/pratiche/${task.caseId}`} className="text-secondary">{task.caseNumber}</Link>}
          {task.conversationId && <Link to={`/assistenza/${task.conversationId}`} className="text-secondary">Ticket #{task.conversationId}</Link>}
          {task.checklistTotal > 0 && <span>{task.checklistDone}/{task.checklistTotal}</span>}
          {(task.subtasksTotal ?? 0) > 0 && <span>Sotto-attività {task.subtasksDone}/{task.subtasksTotal}</span>}
          {task.priority && task.priority !== 'None' && task.priority !== 'Normal' && (
            <span className={task.priority === 'Low' ? '' : 'font-medium'} style={task.priority === 'Low' ? undefined : { color: priorityColors[task.priority] }}>{priorityLabels[task.priority]}</span>
          )}
        </div>
      </div>
      <span className={`hidden text-[13px] whitespace-nowrap sm:block ${task.overdue ? 'font-medium text-[#b12a38]' : 'text-foreground'}`}>{formatDue(task)}</span>
      {card ? (
        <span className="hidden w-[150px] items-center gap-2 md:flex">
          {who && <Avatar name={who} size={24} color={staffColor(who)} />}
          <span className="truncate text-[13px] font-medium text-title">{who ?? '—'}</span>
        </span>
      ) : <span className="hidden w-40 truncate text-right text-[13px] text-muted-foreground md:block">{who ?? '—'}</span>}
    </li>
  )
}

const statusColors: Record<TaskStatus, string> = { Todo: '#8496ab', InProgress: '#2c6bff', Done: '#1f9d6b' }

function StatusBoard({ items }: { items: TaskSummary[] }) {
  const columns: TaskStatus[] = ['Todo', 'InProgress', 'Done']
  const move = useTaskMutation(({ task, status }: { task: TaskSummary; status: TaskStatus }) =>
    apiPatch<TaskDetail>(`/tasks/${task.id}`, { status }, task.version))
  const canWrite = useCan('tasks.write')
  return (
    <div className="flex min-h-[420px] flex-1 gap-3 overflow-x-auto px-[22px] py-4">
      {columns.map((status) => {
        const cards = items.filter((t) => t.status === status)
        return (
          <section key={status} aria-label={statusLabels[status]} className="relative flex min-w-[260px] flex-[1_0_260px] flex-col overflow-hidden rounded-[14px] bg-[#f6f8fc]"
            onDragOver={(e) => canWrite && e.preventDefault()}
            onDrop={(e) => {
              const task = items.find((t) => String(t.id) === e.dataTransfer.getData('text/plain'))
              if (task && task.status !== status) move.mutate({ task, status })
            }}>
            <span aria-hidden className="absolute inset-x-0 top-0 h-[3px]" style={{ backgroundColor: statusColors[status] }} />
            <header className="flex items-center gap-2 px-3 pt-3 pb-2">
              <span aria-hidden className="size-2 rounded-full" style={{ backgroundColor: statusColors[status] }} />
              <h2 className="font-sans text-[14px] leading-[21px] font-medium text-title">{statusLabels[status]}</h2>
              <span className="text-[13px] text-muted-foreground">{cards.length}</span>
            </header>
            <div className="flex flex-col gap-2 px-2 pb-3">
              {cards.length === 0 && <p className="px-2 py-4 text-center text-[13px] text-muted-foreground">Nessuna attività</p>}
              {cards.map((t) => (
                <Link key={t.id} to={`/attivita/${t.id}`} draggable={canWrite} onDragStart={(e) => e.dataTransfer.setData('text/plain', String(t.id))}
                  className="block rounded-[10px] border bg-card p-3 no-underline shadow-[0_1px_1px_rgba(29,45,68,.06)] hover:border-primary/40">
                  <div className="text-[14px] leading-[21px] font-medium text-title">{t.title}</div>
                  {t.customer && <div className="text-[13px] text-foreground">{t.customer.name}</div>}
                  <div className="mt-1.5 flex items-center gap-2 text-[12px]">
                    <span className={t.overdue ? 'font-medium text-[#b12a38]' : 'text-muted-foreground'}>{formatDue(t)}</span>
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
    <div className="px-[22px] py-4">
      <div className="mb-3 flex items-center gap-2">
        <button type="button" aria-label="Mese precedente" onClick={() => setMonth(new Date(month.getFullYear(), month.getMonth() - 1, 1))}
          className="flex size-8 items-center justify-center rounded-[7px] border bg-card hover:bg-accent"><RiArrowLeftSLine className="size-4" aria-hidden /></button>
        <button type="button" aria-label="Mese successivo" onClick={() => setMonth(new Date(month.getFullYear(), month.getMonth() + 1, 1))}
          className="flex size-8 items-center justify-center rounded-[7px] border bg-card hover:bg-accent"><RiArrowRightSLine className="size-4" aria-hidden /></button>
        <h2 className="ml-1 font-sans text-[16px] font-medium text-title capitalize">{month.toLocaleDateString('it-IT', { month: 'long', year: 'numeric' })}</h2>
      </div>
      <div className="grid grid-cols-7 overflow-hidden rounded-[12px] border text-sm">
        {['lun', 'mar', 'mer', 'gio', 'ven', 'sab', 'dom'].map((d) => <div key={d} className="border-b border-line bg-[#f6f8fc] px-2 py-1.5 text-[12px] font-medium tracking-[.06em] text-muted-foreground uppercase">{d}</div>)}
        {days.map((d) => {
          const key = iso(d)
          const inMonth = d.getMonth() === month.getMonth()
          return (
            <div key={key} className={`min-h-24 border-r border-b border-line p-1.5 [&:nth-child(7n)]:border-r-0 ${inMonth ? 'bg-card' : 'bg-[#f6f8fc]'}`}>
              <div className={`mb-1 text-[12px] ${key === today ? 'inline-flex size-5 items-center justify-center rounded-full bg-primary text-white' : inMonth ? 'text-title' : 'text-muted-foreground'}`}>{d.getDate()}</div>
              <div className="flex flex-col gap-0.5">
                {(byDay.get(key) ?? []).slice(0, 4).map((t) => (
                  <Link key={t.id} to={`/attivita/${t.id}`}
                    className={`truncate rounded-[5px] px-1.5 py-px text-[12px] ${t.status === 'Done' ? 'text-muted-foreground line-through' : t.overdue ? 'bg-danger text-danger-foreground' : 'bg-[#e2edfc] text-primary'}`}>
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
