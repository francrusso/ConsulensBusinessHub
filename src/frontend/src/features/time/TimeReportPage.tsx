import { useState } from 'react'
import { RiDownloadLine } from '@remixicon/react'
import { ListMessage, Page, PageHeader } from '@/components/common/PageHeader'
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
  if (!allowed) return <Page><PageHeader title="Rapporto tempo" /><ListMessage>Il rapporto del tempo per persona richiede un permesso dedicato.</ListMessage></Page>
  const off = report.error instanceof ApiError && report.error.status === 503
  const byPerson = new Map<string, number>()
  for (const r of report.data?.rows ?? []) byPerson.set(r.staffName, (byPerson.get(r.staffName) ?? 0) + r.minutes)
  return (
    <Page>
      <PageHeader title="Rapporto tempo" />
      <form className="flex flex-wrap items-center gap-2.5 px-[22px] py-3" onSubmit={(e) => { e.preventDefault(); setAsked(month) }}>
        <label htmlFor="report-month" className="text-[14px] text-foreground">Mese</label>
        <Input id="report-month" type="month" className="h-8 w-[140px] rounded-[15px] text-[14px] text-foreground" value={month} max={todayIso().slice(0, 7)} onChange={(e) => setMonth(e.target.value)} />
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
                <div className="grid items-start gap-5 px-[22px] pt-2 pb-6 lg:grid-cols-[300px_1fr]">
                  <section aria-labelledby="report-by-person" className="rounded-[12px] border bg-card">
                    <h2 id="report-by-person" className="border-b border-line px-4 py-3 font-sans text-[15px] font-medium">Per persona</h2>
                    <ul className="px-4 py-1 text-[14px]">
                      {[...byPerson].sort((a, b) => b[1] - a[1]).map(([name, minutes]) => (
                        <li key={name} className="flex justify-between border-b border-line py-2"><span className="text-title">{name}</span><span className="font-medium text-title tabular-nums">{formatMinutes(minutes)}</span></li>
                      ))}
                      <li className="flex justify-between py-2 font-medium text-title"><span>Totale</span><span className="tabular-nums">{formatMinutes(report.data.totalMinutes)}</span></li>
                    </ul>
                  </section>
                  <section aria-labelledby="report-by-customer" className="min-w-0 overflow-x-auto rounded-[12px] border bg-card">
                    <h2 id="report-by-customer" className="border-b border-line px-4 py-3 font-sans text-[15px] font-medium">Per persona e cliente</h2>
                    <table className="w-full text-[14px]">
                      <thead><tr className="border-b border-line text-left text-[11px] tracking-[.08em] text-subtle uppercase"><th className="px-4 py-2.5 font-medium">Persona</th><th className="px-2 py-2.5 font-medium">Cliente</th><th className="px-4 py-2.5 text-right font-medium">Tempo</th></tr></thead>
                      <tbody>
                        {report.data.rows.map((r) => (
                          <tr key={`${r.staffUserId}:${r.customerId ?? 'none'}`} className="border-b border-line last:border-b-0">
                            <td className="px-4 py-2 text-title">{r.staffName}</td>
                            <td className="px-2 py-2 text-foreground">{r.customerName}</td>
                            <td className="px-4 py-2 text-right font-medium text-title tabular-nums">{formatMinutes(r.minutes)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </section>
                </div>
              )}
    </Page>
  )
}
