import { useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { FilterTabs, ListMessage, Page, PageHeader } from '@/components/common/PageHeader'
import { apiGet, errorMessage } from '@/lib/api'
import { slaKindLabels, workingTime, type SlaKind } from './api'

type CountItem = { key: string; label: string; count: number }
type Durations = { count: number; medianMinutes: number | null; averageMinutes: number | null }
type SupportStats = {
  from: string; to: string; conversations: number; resolved: number; openNow: number
  perDay: { date: string; count: number }[]; byChannel: CountItem[]; byCategory: CountItem[]
  firstResponse: Durations; resolution: Durations
  sla: { measured: number; met: number; byKind: { kind: SlaKind; targetMinutes: number; measured: number; met: number }[] }
  ratings: { count: number; average: number | null; distribution: number[] }
}

type Period = '7' | '30' | '90' | '365'

/** yyyy-mm-dd of a local date. */
const isoDay = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const dayLabel = (iso: string, opts: Intl.DateTimeFormatOptions = { day: 'numeric', month: 'short' }) =>
  new Date(`${iso}T12:00:00`).toLocaleDateString('it-IT', opts)
const percent = (part: number, whole: number) => (whole === 0 ? '—' : `${Math.round((part / whole) * 100)}%`)

function useStats(period: Period) {
  return useQuery({
    queryKey: ['support', 'stats', period],
    queryFn: ({ signal }) => {
      const to = new Date()
      const from = new Date(to)
      from.setDate(to.getDate() - Number(period) + 1)
      return apiGet<SupportStats>(`/support/stats?${new URLSearchParams({ from: isoDay(from), to: isoDay(to) })}`, signal)
    },
    refetchInterval: 5 * 60_000,
  })
}

/** Statistiche dell'assistenza (REQ-SUP-011, D-039): volumes, working times, SLA met (D-107), ratings. */
export function SupportStatsPage() {
  const [period, setPeriod] = useState<Period>('30')
  const stats = useStats(period)
  const s = stats.data

  return (
    <Page>
      <PageHeader title="Statistiche dell'assistenza" />
      <FilterTabs label="Periodo" value={period} onChange={setPeriod} className="px-[22px] py-3" tabs={[
        { id: '7', label: 'Ultimi 7 giorni' }, { id: '30', label: 'Ultimi 30 giorni' }, { id: '90', label: 'Ultimi 90 giorni' }, { id: '365', label: 'Ultimo anno' },
      ]} />
      {stats.isPending ? <ListMessage>Caricamento…</ListMessage>
        : stats.isError ? <ListMessage error>{errorMessage(stats.error)}</ListMessage>
          : s && (
            <>
              <Indicators items={[
                { label: 'Conversazioni', value: s.conversations, hint: `${s.resolved} risolte` },
                { label: 'Aperte adesso', value: s.openNow, hint: 'in coda, in carico o in attesa' },
                { label: 'Prima risposta nei tempi', value: percent(s.sla.met, s.sla.measured), hint: `${s.sla.met} su ${s.sla.measured}` },
                { label: 'Voto medio', value: s.ratings.average?.toLocaleString('it-IT') ?? '—', hint: `${s.ratings.count} ${s.ratings.count === 1 ? 'voto' : 'voti'}` },
              ]} />
              <div className="grid gap-x-12 gap-y-9 px-[22px] pt-7 pb-8 xl:grid-cols-2">
                <Panel title="Nuove conversazioni al giorno" wide>
                  <DailyBars days={s.perDay} />
                </Panel>
                <Panel title="Tempi (solo orario di apertura)">
                  <dl className="grid gap-3.5 sm:grid-cols-2">
                    <Duration label="Prima risposta" d={s.firstResponse} />
                    <Duration label="Fino alla risoluzione" d={s.resolution} />
                  </dl>
                </Panel>
                <Panel title="Prima risposta entro l'obiettivo (lavorativo)">
                  <HBars label="Prima risposta entro l'obiettivo, per tipo" items={s.sla.byKind.filter((k) => k.measured > 0).map((k) => ({
                    key: k.kind, label: `${slaKindLabels[k.kind][0].toUpperCase()}${slaKindLabels[k.kind].slice(1)} (obiettivo ${workingTime(k.targetMinutes)})`,
                    value: k.met, max: k.measured, text: `${k.met} su ${k.measured} · ${percent(k.met, k.measured)}`,
                  }))} empty="Nessuna prima risposta nel periodo." />
                </Panel>
                <Panel title="Per canale">
                  <HBars label="Conversazioni per canale" items={counts(s.byChannel)} empty="Nessuna conversazione nel periodo." />
                </Panel>
                <Panel title="Per categoria">
                  <HBars label="Conversazioni per categoria" items={counts(s.byCategory)} empty="Nessuna conversazione nel periodo." />
                </Panel>
                <Panel title="Voti dei clienti">
                  <HBars label="Voti dei clienti" empty="Nessun voto nel periodo." items={s.ratings.count === 0 ? [] : [5, 4, 3, 2, 1].map((score) => ({
                    key: String(score), label: `${score} ${score === 1 ? 'stella' : 'stelle'}`, value: s.ratings.distribution[score - 1],
                    max: Math.max(...s.ratings.distribution), text: String(s.ratings.distribution[score - 1]),
                  }))} />
                </Panel>
              </div>
            </>
          )}
    </Page>
  )
}

/** The four numbers under the period (Figma "Statistiche"): cells divided by thin lines, value with its hint beside it. */
function Indicators({ items }: { items: { label: string; value: number | string; hint: string }[] }) {
  return (
    <dl className="grid border-y border-line sm:grid-cols-2 xl:grid-cols-4">
      {items.map((i) => (
        <div key={i.label} className="flex flex-col gap-1 border-line px-[18px] py-5 max-sm:border-b sm:even:border-l xl:border-l xl:first:border-l-0">
          <dt className="text-[14px] leading-5 text-foreground">{i.label}</dt>
          <dd className="flex items-baseline gap-2">
            <span className="text-[26px] leading-8 font-medium text-title">{i.value}</span>
            <span className="max-w-[150px] text-[12px] leading-[17px] text-subtle">{i.hint}</span>
          </dd>
        </div>
      ))}
    </dl>
  )
}

const counts = (items: CountItem[]) => {
  const max = Math.max(0, ...items.map((i) => i.count))
  return max === 0 ? [] : items.map((i) => ({ key: i.key, label: i.label, value: i.count, max, text: String(i.count) }))
}

function Panel({ title, wide, children }: { title: string; wide?: boolean; children: ReactNode }) {
  return (
    <section className={wide ? 'xl:col-span-2' : undefined}>
      <h2 className="mb-3.5 text-[16px] leading-6 font-medium text-title">{title}</h2>
      {children}
    </section>
  )
}

function Duration({ label, d }: { label: string; d: Durations }) {
  return (
    <div className="rounded-[14px] border px-3.5 py-3.5">
      <dt className="text-[13px] leading-5 text-foreground">{label}</dt>
      <dd>
        <span className="text-[22px] leading-7 font-medium whitespace-nowrap text-title">{d.medianMinutes === null ? '—' : workingTime(d.medianMinutes)}</span>
        <span className="ml-2 text-[12px] text-subtle">mediana</span>
        <div className="mt-1.5 text-[12px] leading-[17px] text-subtle">
          {d.averageMinutes === null ? 'nessun dato' : `media ${workingTime(d.averageMinutes)} · ${d.count} conversazioni`}
        </div>
      </dd>
    </div>
  )
}

/** One series of magnitudes: bars of a single colour, value on hover and in text; no legend needed. */
function HBars({ label, items, empty }: {
  label: string; empty: string; items: { key: string; label: string; value: number; max: number; text: string }[]
}) {
  if (items.length === 0) return <p className="text-[14px] text-muted-foreground">{empty}</p>
  return (
    <ul aria-label={label} className="grid gap-3">
      {items.map((i) => (
        <li key={i.key} className="grid grid-cols-[minmax(0,15rem)_1fr_auto] items-center gap-3 text-[13px] leading-5">
          <span className="truncate text-foreground" title={i.label}>{i.label}</span>
          <span className="h-2 rounded-full bg-[#eef3fa]" aria-hidden>
            <span className="block h-full rounded-full bg-primary" style={{ width: `${i.max === 0 ? 0 : (i.value / i.max) * 100}%` }} />
          </span>
          <span className="min-w-6 text-right text-[12px] text-title tabular-nums">{i.text}</span>
        </li>
      ))}
    </ul>
  )
}

/** New conversations per day: one series, vertical bars from the baseline, tooltip on hover/focus, table for screen readers. */
function DailyBars({ days }: { days: { date: string; count: number }[] }) {
  const [active, setActive] = useState<number | null>(null)
  const max = Math.max(1, ...days.map((d) => d.count))
  const step = Math.max(1, Math.ceil(days.length / 10)) // at most ~10 date labels
  const shown = active === null ? null : days[active]
  return (
    <div>
      <p className="mb-2 text-[11px] text-muted-foreground" aria-hidden>Giorno più alto: {max} {max === 1 ? 'conversazione' : 'conversazioni'}</p>
      <div className="relative">
        <div className="flex h-40 items-end gap-[2px] border-b border-[#dbe4ef]" onMouseLeave={() => setActive(null)} aria-hidden>
          {days.map((d, i) => (
            <div key={d.date} className="flex h-full min-w-0 flex-1 items-end" onMouseEnter={() => setActive(i)}>
              <div className={`w-full rounded-t-[4px] ${active === i ? 'bg-[#1d4fd1]' : 'bg-primary'}`}
                style={{ height: d.count === 0 ? 0 : `max(2px, ${(d.count / max) * 100}%)` }} />
            </div>
          ))}
        </div>
        {shown && (
          <div className="pointer-events-none absolute -top-2 rounded-md border bg-white px-2.5 py-1.5 text-[13px] shadow-sm"
            style={{ left: `clamp(0px, calc(${((active! + 0.5) / days.length) * 100}% - 60px), calc(100% - 120px))` }}>
            <div className="text-muted-foreground">{dayLabel(shown.date, { weekday: 'short', day: 'numeric', month: 'short' })}</div>
            <div className="font-medium text-title">{shown.count} {shown.count === 1 ? 'conversazione' : 'conversazioni'}</div>
          </div>
        )}
        <div className="mt-1.5 flex text-[11px] text-subtle" aria-hidden>
          {days.map((d, i) => <span key={d.date} className="min-w-0 flex-1 overflow-visible whitespace-nowrap">{i % step === 0 ? dayLabel(d.date) : ''}</span>)}
        </div>
      </div>
      <table className="sr-only">
        <caption>Nuove conversazioni al giorno</caption>
        <thead><tr><th>Giorno</th><th>Conversazioni</th></tr></thead>
        <tbody>{days.map((d) => <tr key={d.date}><td>{dayLabel(d.date)}</td><td>{d.count}</td></tr>)}</tbody>
      </table>
    </div>
  )
}
