import { useState } from 'react'
import { Link } from 'react-router'
import { RiArrowLeftSLine, RiArrowRightSLine } from '@remixicon/react'
import { ListMessage, PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { formatMinutes, todayIso } from '@/features/tasks/api'
import { errorMessage } from '@/lib/api'
import { useMyTime } from './api'

const parse = (s: string) => new Date(`${s}T00:00:00`)
const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const addDays = (d: Date, n: number) => { const r = new Date(d); r.setDate(r.getDate() + n); return r }
const monday = (d: Date) => addDays(d, -((d.getDay() + 6) % 7))

/** "Il mio tempo" (REQ-PRJ-209): one's own time by week or month; nobody else's (D-143). */
export function MyTimePage() {
  const [mode, setMode] = useState<'week' | 'month'>('week')
  const [anchor, setAnchor] = useState(() => parse(todayIso()))
  const from = mode === 'week' ? monday(anchor) : new Date(anchor.getFullYear(), anchor.getMonth(), 1)
  const to = mode === 'week' ? addDays(from, 6) : new Date(anchor.getFullYear(), anchor.getMonth() + 1, 0)
  const time = useMyTime(iso(from), iso(to))
  const move = (n: number) => setAnchor(mode === 'week' ? addDays(anchor, 7 * n) : new Date(anchor.getFullYear(), anchor.getMonth() + n, 1))
  const label = mode === 'week'
    ? `${from.toLocaleDateString('it-IT', { day: 'numeric', month: 'short' })} – ${to.toLocaleDateString('it-IT', { day: 'numeric', month: 'short', year: 'numeric' })}`
    : from.toLocaleDateString('it-IT', { month: 'long', year: 'numeric' })
  const days = new Map<string, number>()
  for (const e of time.data?.entries ?? []) days.set(e.day, (days.get(e.day) ?? 0) + e.minutes)
  return (
    <>
      <PageHeader title="Il mio tempo" />
      <div className="flex flex-wrap items-center gap-3 px-5 py-3">
        <div role="group" aria-label="Periodo" className="flex rounded-[9px] border p-0.5">
          {([['week', 'Settimana'], ['month', 'Mese']] as const).map(([m, l]) => (
            <button key={m} type="button" aria-pressed={mode === m} onClick={() => setMode(m)}
              className={`h-8 rounded-[7px] px-3 text-sm ${mode === m ? 'bg-[#e2edfc] font-medium text-primary' : 'text-foreground hover:text-title'}`}>{l}</button>
          ))}
        </div>
        <Button variant="outline" size="icon" aria-label="Periodo precedente" onClick={() => move(-1)}><RiArrowLeftSLine aria-hidden /></Button>
        <span className={`min-w-48 text-center text-sm font-medium text-title ${mode === 'month' ? 'capitalize' : ''}`}>{label}</span>
        <Button variant="outline" size="icon" aria-label="Periodo successivo" onClick={() => move(1)}><RiArrowRightSLine aria-hidden /></Button>
        <div className="flex-1" />
        {time.data && <span className="text-sm text-muted-foreground">Totale <span className="font-medium text-title">{formatMinutes(time.data.totalMinutes)}</span></span>}
      </div>
      {mode === 'week' && (
        <div className="grid grid-cols-7 gap-px border-y bg-border">
          {Array.from({ length: 7 }, (_, i) => addDays(from, i)).map((d) => (
            <div key={iso(d)} className="bg-card px-3 py-2 text-center">
              <div className="text-[12px] text-muted-foreground capitalize">{d.toLocaleDateString('it-IT', { weekday: 'short', day: 'numeric' })}</div>
              <div className="text-[15px] font-medium text-title">{days.get(iso(d)) ? formatMinutes(days.get(iso(d))) : '—'}</div>
            </div>
          ))}
        </div>
      )}
      {time.isPending ? <ListMessage>Caricamento…</ListMessage> : time.isError ? <ListMessage error>{errorMessage(time.error)}</ListMessage>
        : time.data.entries.length === 0 ? <ListMessage>Nessun tempo registrato in questo periodo.</ListMessage> : (
          <table className="w-full text-sm">
            <thead><tr className="border-b text-left text-[13px] text-muted-foreground">
              <th className="px-5 py-2 font-normal">Giorno</th><th className="px-3 py-2 font-normal">Attività</th><th className="px-3 py-2 font-normal">Progetto</th>
              <th className="px-3 py-2 font-normal">Cliente</th><th className="px-3 py-2 font-normal">Nota</th><th className="px-5 py-2 text-right font-normal">Durata</th>
            </tr></thead>
            <tbody>
              {time.data.entries.map((e) => (
                <tr key={e.id} className="border-b">
                  <td className="px-5 py-2 whitespace-nowrap text-foreground capitalize">{parse(e.day).toLocaleDateString('it-IT', { weekday: 'short', day: '2-digit', month: 'short' })}</td>
                  <td className="px-3 py-2"><Link to={`/attivita/${e.taskId}`} className="text-title">{e.taskTitle}</Link></td>
                  <td className="px-3 py-2">{e.projectId ? <Link to={`/progetti/${e.projectId}`} className="text-secondary">{e.projectName}</Link> : <span className="text-muted-foreground">—</span>}</td>
                  <td className="px-3 py-2">{e.customer ? <Link to={`/clienti/${e.customer.customerId}`} className="text-secondary">{e.customer.name}</Link> : <span className="text-muted-foreground">—</span>}</td>
                  <td className="px-3 py-2 text-foreground">{e.note ?? ''}</td>
                  <td className="px-5 py-2 text-right font-medium text-title">{formatMinutes(e.minutes)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
    </>
  )
}
