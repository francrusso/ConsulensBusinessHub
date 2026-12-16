import { useState } from 'react'
import { RiDownloadLine } from '@remixicon/react'
import { ListMessage, PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { formatMinutes, todayIso } from '@/features/tasks/api'
import { ApiError, errorMessage } from '@/lib/api'
import { useTimeReport } from './api'

/**
 * Monthly report by person and customer (REQ-PRJ-210): only with "time.report", which not even a Super Administrator has by default
 * (SECURITY §16.2). Every reading and every export is logged in the access log; the month is read only when asked for.
 */
export function TimeReportPage() {
  const me = useCurrentUser().data
  const allowed = !!me?.permissions.includes('time.report')
  const [month, setMonth] = useState(todayIso().slice(0, 7))
  const [asked, setAsked] = useState<string | null>(null)
  const report = useTimeReport(asked ?? '', allowed && asked !== null)
  if (!allowed) return <><PageHeader title="Rapporto tempo" /><ListMessage>Il rapporto del tempo per persona richiede un permesso dedicato.</ListMessage></>
  const off = report.error instanceof ApiError && report.error.status === 503
  const byPerson = new Map<string, number>()
  for (const r of report.data?.rows ?? []) byPerson.set(r.staffName, (byPerson.get(r.staffName) ?? 0) + r.minutes)
  return (
    <>
      <PageHeader title="Rapporto tempo" />
      <form className="flex flex-wrap items-center gap-3 px-5 py-3" onSubmit={(e) => { e.preventDefault(); setAsked(month) }}>
        <label htmlFor="report-month" className="text-sm text-muted-foreground">Mese</label>
        <Input id="report-month" type="month" className="w-44" value={month} max={todayIso().slice(0, 7)} onChange={(e) => setMonth(e.target.value)} />
        <Button type="submit">Mostra</Button>
        {report.data && (
          <Button variant="outline" asChild>
            <a href={`/api/v1/reports/time.csv?month=${report.data.month}`} download><RiDownloadLine aria-hidden /> Esporta CSV</a>
          </Button>
        )}
        <span className="text-[13px] text-muted-foreground">Ogni consultazione ed esportazione viene registrata.</span>
      </form>
      {asked === null ? <ListMessage>Scegli il mese e premi «Mostra».</ListMessage>
        : report.isPending ? <ListMessage>Caricamento…</ListMessage>
          : off ? <ListMessage>Il rapporto per persona non è ancora attivo: si attiva dopo gli adempimenti verso il personale (OI-37).</ListMessage>
            : report.isError ? <ListMessage error>{errorMessage(report.error)}</ListMessage>
              : report.data.rows.length === 0 ? <ListMessage>Nessun tempo registrato nel mese.</ListMessage> : (
                <div className="grid gap-6 px-5 pb-6 lg:grid-cols-[280px_1fr]">
                  <section aria-label="Per persona">
                    <h2 className="mb-2 text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase">Per persona</h2>
                    <ul className="text-sm">
                      {[...byPerson].sort((a, b) => b[1] - a[1]).map(([name, minutes]) => (
                        <li key={name} className="flex justify-between border-b py-1.5"><span className="text-title">{name}</span><span className="font-medium">{formatMinutes(minutes)}</span></li>
                      ))}
                      <li className="flex justify-between py-1.5 font-medium"><span>Totale</span><span>{formatMinutes(report.data.totalMinutes)}</span></li>
                    </ul>
                  </section>
                  <section aria-label="Per persona e cliente">
                    <h2 className="mb-2 text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase">Per persona e cliente</h2>
                    <table className="w-full text-sm">
                      <thead><tr className="border-b text-left text-[13px] text-muted-foreground"><th className="py-2 font-normal">Persona</th><th className="py-2 font-normal">Cliente</th><th className="py-2 text-right font-normal">Tempo</th></tr></thead>
                      <tbody>
                        {report.data.rows.map((r) => (
                          <tr key={`${r.staffUserId}:${r.customerId ?? 'none'}`} className="border-b">
                            <td className="py-1.5 text-title">{r.staffName}</td>
                            <td className="py-1.5 text-foreground">{r.customerName}</td>
                            <td className="py-1.5 text-right font-medium">{formatMinutes(r.minutes)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </section>
                </div>
              )}
    </>
  )
}
