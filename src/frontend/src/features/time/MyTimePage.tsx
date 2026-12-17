import { useState } from 'react'
import { Link } from 'react-router'
import { RiArrowLeftSLine, RiArrowRightSLine } from '@remixicon/react'
import { ListMessage, Page, PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { formatMinutes, todayIso } from '@/features/tasks/api'
import { ViewSwitch } from '@/features/tasks/ViewSwitch'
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
    <Page>
      <PageHeader title="Il mio tempo" />
      <div className="flex flex-wrap items-center gap-3 px-[22px] py-3">
        <ViewSwitch label="Periodo" value={mode} onChange={setMode} options={[{ id: 'week', label: 'Settimana' }, { id: 'month', label: 'Mese' }]} />
        <Button variant="outline" size="icon" className="ml-1 bg-card" aria-label="Periodo precedente" onClick={() => move(-1)}><RiArrowLeftSLine aria-hidden /></Button>
        <span className={`min-w-48 text-center text-[14px] font-medium text-title ${mode === 'month' ? 'capitalize' : ''}`}>{label}</span>
        <Button variant="outline" size="icon" className="bg-card" aria-label="Periodo successivo" onClick={() => move(1)}><RiArrowRightSLine aria-hidden /></Button>
        <div className="flex-1" />
        {time.data && <span className="text-[14px] text-muted-foreground">Totale <span className="font-medium text-title">{formatMinutes(time.data.totalMinutes)}</span></span>}
      </div>
      {mode === 'week' && (
        <div className="grid grid-cols-7 border-t border-line">
          {Array.from({ length: 7 }, (_, i) => addDays(from, i)).map((d) => (
            <div key={iso(d)} className="border-r border-line px-3 py-3 text-center last:border-r-0">
              <div className="text-[12px] leading-[18px] text-muted-foreground capitalize">{d.toLocaleDateString('it-IT', { weekday: 'short', day: 'numeric' })}</div>
              <div className="text-[15px] leading-[22px] font-medium text-title">{days.get(iso(d)) ? formatMinutes(days.get(iso(d))) : '—'}</div>
            </div>
          ))}
        </div>
      )}
      {time.isPending ? <ListMessage>Caricamento…</ListMessage> : time.isError ? <ListMessage error>{errorMessage(time.error)}</ListMessage>
        : time.data.entries.length === 0 ? <ListMessage>Nessun tempo registrato in questo periodo.</ListMessage> : (
          <table className="w-full border-t border-line text-[14px] leading-5" aria-label="Tempo registrato">
            <thead><tr className="border-b border-line text-left text-[13px] text-muted-foreground">
              <th className="px-5 py-2.5 font-normal">Giorno</th><th className="px-3 py-2.5 font-normal">Attività</th><th className="px-3 py-2.5 font-normal">Progetto</th>
              <th className="px-3 py-2.5 font-normal">Cliente</th><th className="px-3 py-2.5 font-normal">Nota</th><th className="px-5 py-2.5 text-right font-normal">Durata</th>
            </tr></thead>
            <tbody>
              {time.data.entries.map((e) => (
                <tr key={e.id} className="border-b border-line hover:bg-[#f6f8fc]">
                  <td className="px-5 py-2.5 whitespace-nowrap text-foreground capitalize">{parse(e.day).toLocaleDateString('it-IT', { weekday: 'short', day: '2-digit', month: 'short' })}</td>
                  <td className="px-3 py-2.5"><Link to={`/attivita/${e.taskId}`} className="text-title">{e.taskTitle}</Link></td>
                  <td className="px-3 py-2.5">{e.projectId ? <Link to={`/progetti/${e.projectId}`} className="text-secondary">{e.projectName}</Link> : <span className="text-muted-foreground">—</span>}</td>
                  <td className="px-3 py-2.5">{e.customer ? <Link to={`/clienti/${e.customer.customerId}`} className="text-secondary">{e.customer.name}</Link> : <span className="text-muted-foreground">—</span>}</td>
                  <td className="px-3 py-2.5 text-foreground">{e.note ?? ''}</td>
                  <td className="px-5 py-2.5 text-right font-medium whitespace-nowrap text-title">{formatMinutes(e.minutes)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
    </Page>
  )
}
