import { Panel } from '@/components/common/PageHeader'
import { formatMinutes } from '@/features/tasks/api'
import { useCustomerTime } from './api'

/** Time spent on a customer (REQ-PRJ-208): tasks of the customer or of their cases, without persons (D-143). Hidden when there is none. */
export function CustomerTime({ customerId }: { customerId: number }) {
  const time = useCustomerTime(customerId)
  const d = time.data
  if (!d || d.last12MonthsMinutes === 0) return null
  const max = Math.max(...d.byMonth.map((m) => m.minutes), 1)
  return (
    <Panel title="Tempo dedicato" bodyClassName="px-[22px] py-4">
      <div className="flex flex-wrap items-end gap-8 text-[14px]">
        <div><div className="text-[13px] text-muted-foreground">Questo mese</div><div className="text-[20px] leading-7 font-medium text-title">{formatMinutes(d.monthMinutes)}</div></div>
        <div><div className="text-[13px] text-muted-foreground">Ultimi 12 mesi</div><div className="text-[20px] leading-7 font-medium text-title">{formatMinutes(d.last12MonthsMinutes)}</div></div>
        <div className="flex h-14 items-end gap-1" role="img" aria-label="Tempo per mese negli ultimi 12 mesi">
          {d.byMonth.map((m) => (
            <div key={m.key} title={`${m.name}: ${formatMinutes(m.minutes)}`} className="w-4 rounded-t-[3px] bg-primary"
              style={{ height: `${m.minutes === 0 ? 2 : Math.max(6, Math.round((m.minutes / max) * 56))}px`, opacity: m.minutes === 0 ? 0.25 : 1 }} />
          ))}
        </div>
        {d.byProject.length > 0 && (
          <ul className="min-w-56 text-[13px]">
            {d.byProject.slice(0, 5).map((p) => (
              <li key={p.key} className="flex justify-between gap-4"><span className="text-foreground">{p.name}</span><span className="font-medium text-title">{formatMinutes(p.minutes)}</span></li>
            ))}
          </ul>
        )}
      </div>
    </Panel>
  )
}
