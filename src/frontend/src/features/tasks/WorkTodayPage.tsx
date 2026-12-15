import { Link } from 'react-router'
import { RiAlarmWarningLine, RiChat3Line } from '@remixicon/react'
import { ListMessage, PageHeader, StatStrip } from '@/components/common/PageHeader'
import { slaLabel } from '@/features/cases/api'
import { errorMessage } from '@/lib/api'
import { TaskRow } from './TasksPage'
import { useWorkToday } from './api'

/** Dashboard: "Il mio lavoro di oggi" (REQ-ATT-007). Tasks due by today, late cases of my micro teams, tickets assigned to me. */
export function WorkTodayPage() {
  const today = useWorkToday()
  if (today.isPending) return <><PageHeader title="Dashboard" /><ListMessage>Caricamento…</ListMessage></>
  if (today.isError) return <><PageHeader title="Dashboard" /><ListMessage error>{errorMessage(today.error)}</ListMessage></>
  const { tasks, lateCases, assignedConversations } = today.data
  const overdue = tasks.filter((t) => t.overdue).length

  return (
    <>
      <PageHeader title="Dashboard" />
      <StatStrip stats={[
        { label: 'Attività di oggi', value: tasks.length - overdue },
        { label: 'Attività in ritardo', value: overdue },
        { label: 'Pratiche in ritardo', value: lateCases.length, hint: 'dei miei micro team' },
        ...(assignedConversations !== null ? [{ label: 'Conversazioni assegnate a me', value: assignedConversations }] : []),
      ]} />
      <div className="grid xl:grid-cols-2">
        <section className="border-b xl:border-r">
          <div className="flex items-center px-5 py-4">
            <h2 className="text-[16px] font-medium text-title">Il mio lavoro di oggi</h2>
            <Link to="/attivita" className="ml-auto text-sm text-secondary">Tutte le attività</Link>
          </div>
          {tasks.length === 0 ? <ListMessage>Niente in scadenza oggi.</ListMessage>
            : <ul className="border-t">{tasks.map((t) => <TaskRow key={t.id} task={t} />)}</ul>}
        </section>
        <section className="border-b">
          <div className="flex items-center px-5 py-4">
            <h2 className="text-[16px] font-medium text-title">Pratiche in ritardo</h2>
            <Link to="/pratiche" className="ml-auto text-sm text-secondary">Tutte le pratiche</Link>
          </div>
          {lateCases.length === 0 ? <ListMessage>Nessuna pratica in ritardo.</ListMessage> : (
            <ul className="border-t">
              {lateCases.map((c) => (
                <li key={c.id} className="flex items-center gap-3 border-b px-5 py-3 last:border-b-0">
                  <RiAlarmWarningLine className={`size-5 shrink-0 ${c.sla?.state === 'Breached' ? 'text-danger-foreground' : 'text-[#8a5a00]'}`} aria-hidden />
                  <div className="min-w-0 flex-1">
                    <Link to={`/pratiche/${c.id}`} className="block truncate text-[15px] font-medium text-title">{c.customer.name} · {c.serviceName}</Link>
                    <div className="text-[13px] text-muted-foreground">{c.number} · {c.stageName} · {slaLabel(c.sla)}</div>
                  </div>
                </li>
              ))}
            </ul>
          )}
          {assignedConversations !== null && assignedConversations > 0 && (
            <Link to="/assistenza" className="flex items-center gap-2 px-5 py-4 text-sm text-secondary">
              <RiChat3Line className="size-4" aria-hidden /> {assignedConversations} conversazioni di assistenza assegnate a te
            </Link>
          )}
        </section>
      </div>
    </>
  )
}
