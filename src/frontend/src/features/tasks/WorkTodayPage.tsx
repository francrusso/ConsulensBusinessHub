import { Link } from 'react-router'
import {
  RiAlarmWarningLine, RiCheckLine, RiCheckboxBlankCircleLine, RiCheckboxCircleFill, RiCheckboxLine, RiFolderLine, RiMessage3Line, RiTimerLine,
} from '@remixicon/react'
import { EmptyState, ListMessage, PageHeader, Panel, StatStrip, Tag, type Stat } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { type CaseSummary, slaLabel } from '@/features/cases/api'
import { errorMessage } from '@/lib/api'
import { useStatusChange } from './useStatusChange'
import { type TaskSummary, formatDue, priorityLabels, useWorkToday } from './api'

const greeting = () => (new Date().getHours() < 18 ? 'Buongiorno' : 'Buonasera')
const todayLabel = () => {
  const day = new Date().toLocaleDateString('it-IT', { weekday: 'long', day: 'numeric', month: 'long' })
  return day.charAt(0).toUpperCase() + day.slice(1)
}
const shortDate = (day: string) => new Date(`${day}T00:00:00`).toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit' })

/** Dashboard: "Il mio lavoro di oggi" (REQ-ATT-007). Tasks due by today, late cases of my micro teams, tickets assigned to me. */
export function WorkTodayPage() {
  const me = useCurrentUser().data
  const today = useWorkToday()
  const firstName = me?.displayName.split(/\s+/)[0] ?? ''
  const header = <PageHeader standalone title={`${greeting()}${firstName ? `, ${firstName}` : ''}`} subtitle={`${todayLabel()} · ecco il tuo lavoro di oggi`} />
  if (today.isPending) return <>{header}<ListMessage>Caricamento…</ListMessage></>
  if (today.isError) return <>{header}<ListMessage error>{errorMessage(today.error)}</ListMessage></>
  const { tasks, lateCases, assignedConversations } = today.data
  const overdue = tasks.filter((t) => t.overdue)
  const oldestOverdue = overdue.map((t) => t.dueDate).filter((d): d is string => !!d).sort()[0]

  const stats: Stat[] = [
    { label: 'Attività di oggi', value: tasks.length - overdue.length, hint: 'da completare entro stasera', icon: <RiCheckboxLine />, tone: 'blue' },
    {
      label: 'Attività in ritardo', value: overdue.length, icon: <RiTimerLine />, tone: 'red',
      hint: !oldestOverdue ? 'nessuna in ritardo' : overdue.length === 1 ? `scaduta il ${shortDate(oldestOverdue)}` : `la più vecchia dal ${shortDate(oldestOverdue)}`,
    },
    { label: 'Pratiche in ritardo', value: lateCases.length, hint: 'dei miei micro team', icon: <RiFolderLine />, tone: 'green' },
    ...(assignedConversations !== null ? [{
      label: 'Conversazioni mie', value: assignedConversations, icon: <RiMessage3Line />, tone: 'violet' as const,
      hint: assignedConversations === 0 ? 'nessuna in attesa' : 'assegnate a te',
    }] : []),
  ]

  return (
    <>
      {header}
      <StatStrip inset={false} stats={stats} />
      <div className="grid flex-1 gap-3 xl:grid-cols-2">
        <Panel title="Il mio lavoro di oggi" count={tasks.length} className="flex flex-col" bodyClassName="flex flex-1 flex-col"
          actions={<Button asChild variant="ghost" size="sm"><Link to="/attivita">Tutte le attività</Link></Button>}>
          {tasks.length === 0
            ? <EmptyState icon={<RiCheckLine />} title="Niente in scadenza oggi" text="Le tue attività di oggi sono tutte completate." />
            : <ul>{tasks.map((t) => <TodayTask key={t.id} task={t} />)}</ul>}
        </Panel>
        <Panel title="Pratiche in ritardo" className="flex flex-col" bodyClassName="flex flex-1 flex-col"
          actions={<Button asChild variant="ghost" size="sm"><Link to="/pratiche">Tutte le pratiche</Link></Button>}>
          {lateCases.length === 0
            ? <EmptyState icon={<RiCheckLine />} title="Nessuna pratica in ritardo" text="Le pratiche dei tuoi micro team sono tutte nei tempi." />
            : <ul>{lateCases.map((c) => <LateCase key={c.id} c={c} />)}</ul>}
          {assignedConversations !== null && assignedConversations > 0 && (
            <Link to="/assistenza" className="mt-auto flex items-center gap-2 border-t border-line px-[22px] py-4 text-[13px] text-secondary">
              <RiMessage3Line className="size-4" aria-hidden /> {assignedConversations} conversazioni di assistenza assegnate a te
            </Link>
          )}
        </Panel>
      </div>
    </>
  )
}

/** One task of today (Figma "Il mio lavoro di oggi"): tick, title, customer, priority, due. */
function TodayTask({ task }: { task: TaskSummary }) {
  const canWrite = useCan('tasks.write')
  const done = task.status === 'Done'
  const toggle = useStatusChange(task, done ? 'Attività riaperta' : 'Attività completata')
  const details = [
    task.customer?.name,
    task.caseNumber,
    task.conversationId ? `Ticket #${task.conversationId}` : null,
    task.checklistTotal > 0 ? `${task.checklistDone}/${task.checklistTotal} checklist` : null,
    (task.subtasksTotal ?? 0) > 0 ? `${task.subtasksDone}/${task.subtasksTotal} sotto-attività` : null,
  ].filter(Boolean).join(' · ')
  return (
    <li className="flex items-center gap-3 border-b border-line px-[22px] py-3.5">
      {toggle.dialog}
      <button type="button" disabled={!canWrite || toggle.isPending} onClick={() => toggle.send({ status: done ? 'Todo' : 'Done' })}
        aria-label={done ? `Riapri ${task.title}` : `Segna come fatta: ${task.title}`} className="text-[#b6c6de] hover:text-primary disabled:opacity-50">
        {done ? <RiCheckboxCircleFill className="size-5 text-success-foreground" aria-hidden /> : <RiCheckboxBlankCircleLine className="size-5" aria-hidden />}
      </button>
      <div className="min-w-0 flex-1">
        <Link to={`/attivita/${task.id}`} className={`block truncate text-[14px] font-medium no-underline ${done ? 'text-muted-foreground line-through' : 'text-title hover:text-primary'}`}>
          {task.title}
        </Link>
        {details && <div className="truncate text-[12px] text-muted-foreground">{details}</div>}
      </div>
      {(task.priority === 'Urgent' || task.priority === 'High') && <Tag tone={task.priority === 'Urgent' ? 'danger' : 'warning'}>{priorityLabels[task.priority]}</Tag>}
      <span className={`hidden items-center gap-1 text-[12px] whitespace-nowrap sm:flex ${task.overdue ? 'font-medium text-danger-foreground' : 'text-foreground'}`}>
        <RiTimerLine className="size-3.5" aria-hidden />{formatDue(task)}{task.overdue && ' · in ritardo'}
      </span>
    </li>
  )
}

function LateCase({ c }: { c: CaseSummary }) {
  const breached = c.sla?.state === 'Breached'
  return (
    <li className="flex items-center gap-3 border-b border-line px-[22px] py-3.5">
      <RiAlarmWarningLine className={`size-5 shrink-0 ${breached ? 'text-danger-foreground' : 'text-[#8a5a00]'}`} aria-hidden />
      <div className="min-w-0 flex-1">
        <Link to={`/pratiche/${c.id}`} className="block truncate text-[14px] font-medium text-title no-underline hover:text-primary">{c.customer.name} · {c.serviceName}</Link>
        <div className="truncate text-[12px] text-muted-foreground">{c.number} · {c.stageName}</div>
      </div>
      <Tag tone={breached ? 'danger' : 'warning'}>{slaLabel(c.sla)}</Tag>
    </li>
  )
}
