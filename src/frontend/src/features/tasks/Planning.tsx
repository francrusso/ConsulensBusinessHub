import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { toast } from 'sonner'
import { RiCloseLine, RiDeleteBinLine, RiPlayFill, RiStopFill, RiTimerLine } from '@remixicon/react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { ApiError, apiDelete, apiGet, apiPatch, apiPost, apiPut, errorMessage } from '@/lib/api'
import { useElapsed, useTaskTime, useTimeRefresh, useTimer } from './time'
import {
  type ShiftedTask, type TaskDetail, type TaskLink, formatDay, formatMinutes, parseDuration, statusLabels, todayIso, useTaskMutation, useTasks,
} from './api'
import { SectionTitle } from './SectionTitle'

/** The running timer, visible on every page (REQ-PRJ-206): goes to its task, stops it. */
export function HeaderTimer() {
  const timer = useTimer().data?.timer ?? null
  const elapsed = useElapsed(timer?.startedAt)
  const refresh = useTimeRefresh()
  const [stopping, setStopping] = useState(false)
  if (!timer) return null
  const stop = async () => {
    setStopping(true)
    try { await apiPost('/timer/stop'); await refresh(); toast.success('Tempo registrato') } catch (e) { toast.error(errorMessage(e)) } finally { setStopping(false) }
  }
  return (
    <div role="status" className="fixed bottom-4 left-1/2 z-40 flex -translate-x-1/2 items-center gap-2.5 rounded-full border bg-card py-1.5 pr-1.5 pl-3.5 shadow-[0_8px_24px_rgba(29,45,68,.14)]">
      <RiTimerLine className="size-4 text-primary" aria-hidden />
      <Link to={`/attivita/${timer.taskId}`} className="max-w-56 truncate text-[14px] font-medium text-title">{timer.taskTitle}</Link>
      <span className="font-mono text-sm tabular-nums text-foreground">{elapsed}</span>
      <Button size="sm" variant="outline" disabled={stopping} onClick={stop} aria-label="Ferma il timer"><RiStopFill aria-hidden /> Ferma</Button>
    </div>
  )
}

// ---------------------------------------------------------------- dates and estimate (REQ-PRJ-201, 205, 207)

/**
 * Start, due date and estimate of a task. When other tasks wait for this one, a later end is first shown as a preview of what will move
 * (REQ-PRJ-205), then saved.
 */
export function ScheduleFields({ detail, canWrite }: { detail: TaskDetail; canWrite: boolean }) {
  const t = detail.task
  const [preview, setPreview] = useState<{ body: Record<string, unknown>; moves: ShiftedTask[] } | null>(null)
  const [estimate, setEstimate] = useState(t.estimateMinutes ? formatMinutes(t.estimateMinutes) : '')
  const update = useTaskMutation((body: Record<string, unknown>) => apiPatch<TaskDetail>(`/tasks/${t.id}`, body, t.version), undefined, (r) => {
    setPreview(null)
    const moved = r.rescheduled?.length ?? 0
    toast.success(moved ? `Date salvate: ${moved === 1 ? "spostata un'attività che dipende da questa" : `spostate ${moved} attività che dipendono da questa`}` : 'Attività aggiornata')
  })
  const send = async (body: Record<string, unknown>, start: string | null, due: string | null) => {
    if (detail.blocking?.length) {
      try {
        const moves = await apiPost<ShiftedTask[]>(`/tasks/${t.id}/reschedule-preview`, { startDate: start, dueDate: due })
        if (moves.length > 0) { setPreview({ body, moves }); return }
      } catch (e) { toast.error(errorMessage(e)); return }
    }
    update.mutate(body)
  }
  const setStart = (v: string) => send(v ? { startDate: v } : { clearStart: true }, v || null, t.dueDate)
  const setDue = (v: string) => send(v ? { dueDate: v, dueTime: t.dueTime } : { clearDue: true }, t.startDate ?? null, v || null)
  const saveEstimate = () => {
    if (!estimate.trim()) { if (t.estimateMinutes) update.mutate({ clearEstimate: true }); return }
    const minutes = parseDuration(estimate)
    if (!minutes) { toast.error('Stima non valida: scrivi per esempio "2h 30" o "90".'); return }
    if (minutes !== t.estimateMinutes) update.mutate({ estimateMinutes: minutes })
    setEstimate(formatMinutes(minutes))
  }
  return (
    <>
      <div className="grid gap-1.5">
        <span className="text-muted-foreground">Inizio</span>
        <Input type="date" aria-label="Data di inizio" value={t.startDate ?? ''} max={t.dueDate ?? undefined} disabled={!canWrite} onChange={(e) => setStart(e.target.value)} />
      </div>
      <div className="grid gap-1.5">
        <span className="text-muted-foreground">Scadenza</span>
        <div className="flex gap-2">
          <Input type="date" aria-label="Data di scadenza" value={t.dueDate ?? ''} min={t.startDate ?? undefined} disabled={!canWrite} onChange={(e) => setDue(e.target.value)} />
          <Input type="time" aria-label="Ora di scadenza" className="w-28" value={t.dueTime?.slice(0, 5) ?? ''} disabled={!canWrite || !t.dueDate}
            onChange={(e) => t.dueDate && update.mutate({ dueDate: t.dueDate, dueTime: e.target.value || null })} />
        </div>
        {t.overdue && <p className="text-[13px] font-medium text-danger-foreground">In ritardo</p>}
      </div>
      <div className="grid gap-1.5">
        <label htmlFor="task-estimate" className="text-muted-foreground">Stima</label>
        <Input id="task-estimate" placeholder="es. 2h 30" value={estimate} disabled={!canWrite} onChange={(e) => setEstimate(e.target.value)}
          onBlur={saveEstimate} onKeyDown={(e) => e.key === 'Enter' && (e.target as HTMLInputElement).blur()} />
      </div>
      <Dialog open={preview !== null} onOpenChange={(o) => !o && setPreview(null)}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Spostare anche le attività che dipendono da questa?</DialogTitle>
            <DialogDescription>
              {preview?.moves.length === 1 ? "Un'attività" : `${preview?.moves.length} attività`} inizierebbe prima che questa finisca: il Hub le sposta in avanti
              mantenendo la durata, e avvisa i responsabili e i partecipanti.
            </DialogDescription>
          </DialogHeader>
          <ul className="max-h-64 overflow-y-auto text-sm">
            {preview?.moves.map((m) => (
              <li key={m.id} className="flex items-baseline gap-2 border-b py-1.5 last:border-0">
                <span className="flex-1 truncate text-title">{m.title}{m.projectName && m.projectId !== t.projectId ? <span className="text-muted-foreground"> · {m.projectName}</span> : null}</span>
                <span className="shrink-0 text-muted-foreground">{formatDay(m.oldStart ?? m.oldDue)} → <span className="text-title">{formatDay(m.newStart ?? m.newDue)}</span></span>
                <span className="shrink-0 text-[12px] text-muted-foreground">+{m.days} g</span>
              </li>
            ))}
          </ul>
          <DialogFooter>
            <Button variant="outline" onClick={() => setPreview(null)}>Annulla</Button>
            <Button disabled={update.isPending} onClick={() => preview && update.mutate(preview.body)}>Salva e sposta</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}

// ---------------------------------------------------------------- dependencies (REQ-PRJ-204)

export function Dependencies({ detail, canWrite }: { detail: TaskDetail; canWrite: boolean }) {
  const t = detail.task
  const projectTasks = useTasks({ assignee: 'anyone', status: 'all', projectId: t.projectId ?? undefined })
  const [other, setOther] = useState('')
  const done = (r: TaskDetail) => {
    const moved = r.rescheduled?.length ?? 0
    toast.success(moved ? `Dipendenza aggiunta: ${moved === 1 ? "spostata un'attività" : `spostate ${moved} attività`}` : 'Dipendenza aggiunta')
    setOther('')
  }
  const add = useTaskMutation((dependsOnTaskId: number) => apiPost<TaskDetail>(`/tasks/${t.id}/dependencies`, { dependsOnTaskId }), undefined, done)
  const remove = useTaskMutation((dependsOn: number) => apiDelete(`/tasks/${t.id}/dependencies/${dependsOn}`))
  const waiting = detail.waitingOn ?? []
  const blocking = detail.blocking ?? []
  const taken = new Set([t.id, ...waiting.map((w) => w.id)])
  const candidates = t.projectId ? (projectTasks.data?.items ?? []).filter((x) => !taken.has(x.id)) : []
  return (
    <section className="pt-7">
      <SectionTitle>Dipendenze</SectionTitle>
      <div className="grid gap-4 sm:grid-cols-2">
        <LinkList title="Attende" empty="Non attende altre attività." links={waiting} onRemove={canWrite ? (id) => remove.mutate(id) : undefined} />
        <LinkList title="Blocca" empty="Nessuna attività attende questa." links={blocking} />
      </div>
      {canWrite && (
        <div className="mt-2 flex flex-wrap gap-2">
          {t.projectId && (
            <Select value="" onValueChange={(v) => add.mutate(Number(v))}>
              <SelectTrigger className="w-72" aria-label="Aggiungi un'attività da attendere"><SelectValue placeholder="Attende un'attività del progetto…" /></SelectTrigger>
              <SelectContent>{candidates.map((c) => <SelectItem key={c.id} value={String(c.id)}>{c.title}</SelectItem>)}</SelectContent>
            </Select>
          )}
          <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (Number(other) > 0) add.mutate(Number(other)) }}>
            <Input aria-label="Numero di un'attività di un altro progetto" placeholder="N. attività" inputMode="numeric" className="w-32" value={other}
              onChange={(e) => setOther(e.target.value.replace(/\D/g, ''))} />
            <Button type="submit" variant="outline" disabled={!other || add.isPending}>Attendi</Button>
          </form>
        </div>
      )}
    </section>
  )
}

function LinkList({ title, empty, links, onRemove }: { title: string; empty: string; links: TaskLink[]; onRemove?: (id: number) => void }) {
  return (
    <div>
      <h3 className="mb-1 text-[13px] text-muted-foreground">{title}</h3>
      {links.length === 0 ? <p className="text-[14px] text-foreground">{empty}</p> : (
        <ul className="flex flex-col gap-1">
          {links.map((l) => (
            <li key={l.id} className="group flex items-center gap-2 text-sm">
              <Link to={`/attivita/${l.id}`} className={`flex-1 truncate ${l.status === 'Done' ? 'text-muted-foreground line-through' : 'text-title'}`}>{l.title}</Link>
              <span className="shrink-0 text-[12px] text-muted-foreground">{l.projectName ? `${l.projectName} · ` : ''}{statusLabels[l.status]}{l.dueDate ? ` · ${formatDay(l.dueDate)}` : ''}</span>
              {onRemove && <button type="button" aria-label={`Togli la dipendenza da ${l.title}`} onClick={() => onRemove(l.id)}
                className="text-muted-foreground opacity-0 group-hover:opacity-100 hover:text-danger-foreground focus-visible:opacity-100"><RiCloseLine className="size-4" aria-hidden /></button>}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

// ---------------------------------------------------------------- time (REQ-PRJ-206, 207)

/** Time of a task: one's timer and entries; the total of everyone, never split by person (D-143). */
export function TaskTimeSection({ taskId, canWrite }: { taskId: number; canWrite: boolean }) {
  const time = useTaskTime(taskId)
  const refresh = useTimeRefresh()
  const [day, setDay] = useState(todayIso())
  const [duration, setDuration] = useState('')
  const [note, setNote] = useState('')
  const [key, setKey] = useState(() => crypto.randomUUID())
  const [busy, setBusy] = useState(false)
  const elapsed = useElapsed(time.data?.myTimer?.startedAt)
  const run = async (action: () => Promise<unknown>, success?: string) => {
    setBusy(true)
    try { await action(); await refresh(); if (success) toast.success(success); return true }
    catch (e) {
      if (e instanceof ApiError && e.status === 412) await refresh()
      toast.error(errorMessage(e)); return false
    } finally { setBusy(false) }
  }
  const add = async () => {
    const minutes = parseDuration(duration)
    if (!minutes) { toast.error('Durata non valida: scrivi per esempio "1h 30" o "45".'); return }
    if (await run(() => apiPost(`/tasks/${taskId}/time-entries`, { day, minutes, note: note || null }, { idempotencyKey: key }), 'Tempo registrato')) {
      setDuration(''); setNote(''); setKey(crypto.randomUUID())
    }
  }
  const d = time.data
  return (
    <section className="pt-7">
      <div className="mb-2.5 flex flex-wrap items-center gap-3">
        <SectionTitle className="">Tempo</SectionTitle>
        {d && <span className="text-[14px] text-muted-foreground">
          Tuo {formatMinutes(d.myMinutes)} · Totale {formatMinutes(d.totalMinutes)}{d.estimateMinutes ? ` su ${formatMinutes(d.estimateMinutes)} stimati` : ''}
        </span>}
        <div className="flex-1" />
        {canWrite && (d?.myTimer
          ? <Button variant="outline" disabled={busy} onClick={() => run(() => apiPost('/timer/stop'), 'Tempo registrato')}>
            <RiStopFill aria-hidden /> Ferma <span className="font-mono tabular-nums">{elapsed}</span></Button>
          : <Button variant="outline" disabled={busy} onClick={() => run(() => apiPost(`/tasks/${taskId}/timer/start`))}><RiPlayFill aria-hidden /> Avvia il timer</Button>)}
      </div>
      {d && d.estimateMinutes ? (
        <div className="mb-3 h-1.5 w-full max-w-md overflow-hidden rounded-full bg-muted" aria-hidden>
          <div className={`h-full rounded-full ${d.totalMinutes > d.estimateMinutes ? 'bg-danger-foreground' : 'bg-success-foreground'}`}
            style={{ width: `${Math.min(100, Math.round((d.totalMinutes / d.estimateMinutes) * 100))}%` }} />
        </div>
      ) : null}
      {d && d.mine.length > 0 && (
        <ul className="mb-2 flex flex-col gap-2">
          {d.mine.map((e) => (
            <li key={e.id} className="group flex min-h-10 items-center gap-6 rounded-[10px] bg-[#f6f8fc] px-3.5 py-2 text-[14px]">
              <span className="w-14 shrink-0 text-muted-foreground">{formatDay(e.day)}</span>
              <span className="w-14 shrink-0 font-medium text-title">{formatMinutes(e.minutes)}</span>
              <span className="flex-1 truncate text-foreground">{e.note ?? (e.source === 'Timer' ? 'Timer' : '')}</span>
              {canWrite && <button type="button" aria-label={`Cancella ${formatMinutes(e.minutes)} del ${formatDay(e.day)}`} disabled={busy}
                onClick={() => run(() => apiDelete(`/time-entries/${e.id}`, e.version), 'Registrazione cancellata')}
                className="text-muted-foreground opacity-0 group-hover:opacity-100 hover:text-danger-foreground focus-visible:opacity-100"><RiDeleteBinLine className="size-4" aria-hidden /></button>}
            </li>
          ))}
        </ul>
      )}
      {canWrite && (
        <form className="flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); void add() }}>
          <Input type="date" aria-label="Giorno" className="w-40" value={day} max={todayIso()} onChange={(e) => setDay(e.target.value)} />
          <Input aria-label="Durata" placeholder="Durata, es. 1h 30" className="w-40" value={duration} onChange={(e) => setDuration(e.target.value)} />
          <Input aria-label="Nota" placeholder="Nota (facoltativa)" className="min-w-40 flex-1" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
          <Button type="submit" variant="outline" disabled={!duration.trim() || busy}>Registra</Button>
        </form>
      )}
    </section>
  )
}

/* ---------------------------------------------------------------- recurrence (REQ-PRJ-310, D-150) */

type RecurrenceUnit = 'Day' | 'Week' | 'Month' | 'Year' | 'DayOfMonth'
type RecurrenceMode = 'OnCompletion' | 'OnSchedule'
type Recurrence = { unit: RecurrenceUnit; interval: number; dayOfMonth: number | null; mode: RecurrenceMode; leadDays: number; endsOn: string | null; nextDueDate: string; version: number }
const unitLabels: Record<RecurrenceUnit, string> = { Day: 'giorni', Week: 'settimane', Month: 'mesi', Year: 'anni', DayOfMonth: 'mesi, il giorno' }

export function RecurrenceField({ detail, canWrite }: { detail: TaskDetail; canWrite: boolean }) {
  const t = detail.task
  const queryClient = useQueryClient()
  const key = ['tasks', 'recurrence', t.id]
  const rec = useQuery({ queryKey: key, enabled: !t.parentTaskId, queryFn: ({ signal }) => apiGet<{ recurrence: Recurrence | null }>(`/tasks/${t.id}/recurrence`, signal) })
  const [editing, setEditing] = useState(false)
  const r = rec.data?.recurrence ?? null
  const [unit, setUnit] = useState<RecurrenceUnit>('Week')
  const [interval, setInterval] = useState('1')
  const [day, setDay] = useState('1')
  const [mode, setMode] = useState<RecurrenceMode>('OnCompletion')
  const [lead, setLead] = useState('3')
  const [ends, setEnds] = useState('')
  const done = () => { void queryClient.invalidateQueries({ queryKey: key }); setEditing(false) }
  const save = useMutation({
    mutationFn: () => apiPut<Recurrence>(`/tasks/${t.id}/recurrence`, {
      unit, interval: Number(interval), dayOfMonth: unit === 'DayOfMonth' ? Number(day) : null, mode, leadDays: mode === 'OnSchedule' ? Number(lead) : null, endsOn: ends || null,
    }, r?.version),
    onSuccess: () => { toast.success('Ricorrenza salvata.'); done() }, onError: (e) => toast.error(errorMessage(e)),
  })
  const remove = useMutation({ mutationFn: () => apiDelete(`/tasks/${t.id}/recurrence`), onSuccess: () => { toast.success('Non si ripete più.'); done() }, onError: (e) => toast.error(errorMessage(e)) })
  if (t.parentTaskId) return null
  const start = () => {
    setUnit(r?.unit ?? 'Week'); setInterval(String(r?.interval ?? 1)); setDay(String(r?.dayOfMonth ?? 1)); setMode(r?.mode ?? 'OnCompletion')
    setLead(String(r?.leadDays ?? 3)); setEnds(r?.endsOn ?? ''); setEditing(true)
  }
  const describe = (x: Recurrence) => `Ogni ${x.interval > 1 || x.unit === 'DayOfMonth' ? `${x.interval} ` : ''}${x.interval === 1 && x.unit !== 'DayOfMonth' ? { Day: 'giorno', Week: 'settimana', Month: 'mese', Year: 'anno', DayOfMonth: '' }[x.unit] : unitLabels[x.unit]}${x.unit === 'DayOfMonth' ? ` ${x.dayOfMonth}` : ''}`
  return (
    <div className="grid gap-1.5">
      <span className="text-[13px] text-muted-foreground">Si ripete</span>
      {!editing ? (
        <div className="flex flex-wrap items-center gap-2 text-sm">
          {r ? <span className="text-title">{describe(r)} · {r.mode === 'OnCompletion' ? 'alla chiusura' : 'a calendario'} · prossima {new Date(`${r.nextDueDate}T00:00:00`).toLocaleDateString('it-IT')}</span>
            : <span className="text-muted-foreground">No</span>}
          {canWrite && <Button size="sm" variant="outline" onClick={start} disabled={!t.dueDate} title={t.dueDate ? undefined : 'Serve una scadenza'}>{r ? 'Modifica' : 'Imposta'}</Button>}
          {canWrite && r && <Button size="sm" variant="ghost" onClick={() => remove.mutate()}>Togli</Button>}
        </div>
      ) : (
        <form className="grid gap-2 rounded-[9px] border p-3 text-sm" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="flex flex-wrap items-center gap-2">
            Ogni <Input aria-label="Intervallo" type="number" min={1} max={365} value={interval} onChange={(e) => setInterval(e.target.value)} className="h-8 w-16" />
            <Select value={unit} onValueChange={(v) => setUnit(v as RecurrenceUnit)}><SelectTrigger aria-label="Unità" className="h-8 w-40"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(unitLabels) as RecurrenceUnit[]).map((u) => <SelectItem key={u} value={u}>{unitLabels[u]}</SelectItem>)}</SelectContent></Select>
            {unit === 'DayOfMonth' && <Input aria-label="Giorno del mese" type="number" min={1} max={31} value={day} onChange={(e) => setDay(e.target.value)} className="h-8 w-16" />}
          </div>
          <Select value={mode} onValueChange={(v) => setMode(v as RecurrenceMode)}><SelectTrigger aria-label="Quando nasce la copia" className="h-8"><SelectValue /></SelectTrigger>
            <SelectContent><SelectItem value="OnCompletion">Alla chiusura della precedente</SelectItem><SelectItem value="OnSchedule">A calendario, anche se la precedente è aperta</SelectItem></SelectContent></Select>
          {mode === 'OnSchedule' && <label className="flex items-center gap-2">Crea la copia <Input aria-label="Giorni prima" type="number" min={0} max={60} value={lead} onChange={(e) => setLead(e.target.value)} className="h-8 w-16" /> giorni prima della scadenza</label>}
          <label className="flex items-center gap-2">Fino al <Input aria-label="Fine della ricorrenza" type="date" value={ends} onChange={(e) => setEnds(e.target.value)} className="h-8 w-40" /> <span className="text-muted-foreground">(facoltativo)</span></label>
          <div className="flex gap-2"><Button size="sm" type="submit" disabled={save.isPending}>Salva</Button><Button size="sm" variant="outline" type="button" onClick={() => setEditing(false)}>Annulla</Button></div>
        </form>
      )}
    </div>
  )
}
