import { ManagedNotice } from '@/components/common/ManagedNotice'
import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { RiAddLine, RiAlarmWarningLine, RiCheckLine, RiChat3Line } from '@remixicon/react'
import { ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { formatDateTime, useMicroTeams, useStaff } from '@/features/admin/api'
import { useCan } from '@/features/auth/useCurrentUser'
import { WorkAttachments } from '@/features/tasks/WorkAttachments'
import { formatDate } from '@/features/customers/api'
import { NewTaskDialog, textareaClass } from '@/features/tasks/NewTaskDialog'
import { NoteBubble } from '@/features/tasks/NoteBubble'
import { TaskRow } from '@/features/tasks/TasksPage'
import { useTasks } from '@/features/tasks/api'
import { apiPatch, apiPost, errorMessage } from '@/lib/api'
import {
  type CaseDetail, type CaseSummary, type Stage, eventLabels, platformEventLabels, slaLabel, slaTone, sourceLabels, useCase, useCaseEvents,
  useCaseMutation, useCaseNotes,
} from './api'

const back = { to: '/pratiche', label: 'Pratiche' }

/** Dettaglio pratica (REQ-PRA-008, 009, 010): stages, assignment, notes, tasks, linked tickets and history. Opening it is logged (SECURITY §12). */
export function CasePage() {
  const id = Number(useParams().caseId)
  const detail = useCase(id)
  if (detail.isPending) return <><PageHeader standalone back={back} title="Pratica" /><Card><ListMessage>Caricamento…</ListMessage></Card></>
  if (detail.isError) return <><PageHeader standalone back={back} title="Pratica" /><Card><ListMessage error>{errorMessage(detail.error)}</ListMessage></Card></>
  return <CaseView detail={detail.data} />
}

function Card({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <section className={`min-w-0 overflow-hidden rounded-2xl border bg-card ${className}`}>{children}</section>
}

function CaseView({ detail }: { detail: CaseDetail }) {
  const c = detail.case
  const canWrite = useCan('cases.write')
  return (
    <>
      <Card>
        <PageHeader back={back} title={c.number} />
        <div className="border-b border-line px-[22px] py-4">
          <h2 className="pt-1 font-sans text-[20px] leading-[30px] font-medium text-title">{c.serviceName}{c.taxYear ? ` ${c.taxYear}` : ''}</h2>
          <div className="flex flex-wrap items-center gap-x-4 gap-y-1 pt-1 text-[14px] leading-[21px]">
            <Link to={`/clienti/${c.customer.customerId}`} className="font-medium text-secondary">{c.customer.name}</Link>
            <span className="text-muted-foreground">{c.typeName} · Aperta il {formatDate(c.openedAt)} · {sourceLabels[c.source]}</span>
            {c.closedAt ? <StatusChip tone="success">Evasa il {formatDate(c.closedAt)}</StatusChip> : <StatusChip tone="primary">{c.stageName}</StatusChip>}
            {c.sla && c.sla.state !== 'Ok' && (
              <span className={`flex items-center gap-1 ${slaTone(c.sla) === 'danger' ? 'text-danger-foreground' : 'text-[#8a5a00]'}`}>
                <RiAlarmWarningLine className="size-4" aria-hidden /> {slaLabel(c.sla)}
              </span>
            )}
          </div>
        </div>
        {c.managedBy && <div className="px-[22px] pt-4"><ManagedNotice managedBy={c.managedBy} what="La fase della pratica" /></div>}
        {/* Assignment, notes and tasks stay the Hub's; only the stage follows the source (REQ-SYN-003). */}
        <StageStepper c={c} stages={detail.stages} canWrite={canWrite && !c.readOnly} />
      </Card>
      <div className="grid items-start gap-3 xl:grid-cols-[minmax(0,1fr)_340px]">
        <Card className="px-[22px] pt-4 pb-2">
          <TasksSection c={c} canWrite={canWrite} />
          <NotesSection caseId={c.id} canWrite={canWrite} />
          <WorkAttachments owner="cases" ownerId={c.id} canWrite={canWrite} variant="panel" />
          <HistorySection caseId={c.id} />
        </Card>
        <Card className="px-[22px] pt-4 pb-2">
          <AssignmentSection c={c} canWrite={canWrite} />
          <Section title="Ticket collegati">
            {detail.conversations.length === 0
              ? <p className="text-sm text-muted-foreground">Nessun ticket. Si collegano dalla conversazione di assistenza.</p>
              : (
                <ul className="flex flex-col gap-1.5">
                  {detail.conversations.map((t) => (
                    <li key={t.id}>
                      <Link to={`/assistenza/${t.conversationId}`} className="flex items-center gap-2 text-[15px] text-secondary">
                        <RiChat3Line className="size-4" aria-hidden /> {t.label}
                      </Link>
                    </li>
                  ))}
                </ul>
              )}
          </Section>
          {detail.subscription && (
            <Section title="Abbonamento">
              <dl className={dataGrid}>
                <dt className="text-muted-foreground">Piano</dt><dd className="text-title">{detail.subscription.planName ?? '—'}</dd>
                <dt className="text-muted-foreground">Stato</dt>
                <dd className={['cancelled', 'expired'].includes(detail.subscription.status) ? 'font-medium text-success-foreground' : 'text-title'}>
                  {subscriptionStatus[detail.subscription.status] ?? detail.subscription.status}
                </dd>
                {detail.subscription.startDate && <><dt className="text-muted-foreground">Inizio</dt><dd className="text-title">{formatDay(detail.subscription.startDate)}</dd></>}
                {detail.subscription.nextPaymentDate && <><dt className="text-muted-foreground">Prossimo rinnovo</dt><dd className="text-title">{formatDay(detail.subscription.nextPaymentDate)}</dd></>}
                {detail.subscription.endDate && <><dt className="text-muted-foreground">Fine</dt><dd className="text-title">{formatDay(detail.subscription.endDate)}</dd></>}
              </dl>
            </Section>
          )}
          <Section title="Dati">
            <dl className={dataGrid}>
              <dt className="text-muted-foreground">Tipo</dt><dd className="truncate text-title" title={c.typeName}>{c.typeName}</dd>
              <dt className="text-muted-foreground">Nella fase da</dt><dd className="text-title">{formatDateTime(c.stageEnteredAt)}</dd>
              <dt className="text-muted-foreground">Presa in carico</dt><dd className="text-title">{c.startedAt ? formatDateTime(c.startedAt) : '—'}</dd>
              {detail.orderId && <><dt className="text-muted-foreground">Ordine</dt><dd className="text-title">#{detail.orderId}</dd></>}
              {detail.createdBy && <><dt className="text-muted-foreground">Creata da</dt><dd className="text-title">{detail.createdBy.name}</dd></>}
            </dl>
          </Section>
        </Card>
      </div>
    </>
  )
}

const dataGrid = 'grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-[14px] leading-5'

/** One block of a card (Figma "Section"): title row, content, a separator line under it. */
function Section({ title, children, action }: { title: string; children: ReactNode; action?: ReactNode }) {
  return (
    <section className="border-b border-line px-5 py-4 last:border-b-0">
      <div className="mb-3 flex min-h-6 items-center gap-2">
        <h3 className="font-sans text-[15px] leading-[22.5px] font-medium text-title">{title}</h3>
        <div className="flex-1" />
        {action}
      </div>
      {children}
    </section>
  )
}

function StageStepper({ c, stages, canWrite }: { c: CaseSummary; stages: Stage[]; canWrite: boolean }) {
  const [target, setTarget] = useState<Stage | null>(null)
  const [note, setNote] = useState('')
  const current = stages.findIndex((s) => s.id === c.stageId)
  const move = useCaseMutation(
    () => apiPost<CaseSummary>(`/cases/${c.id}/stage`, { stageId: target!.id, note: note.trim() || null }, { version: c.version }),
    'Fase aggiornata',
    () => { setTarget(null); setNote('') },
  )
  const stateOf = (i: number) => i < current || (i === current && !!c.closedAt) ? 'done' : i === current ? 'current' : 'todo'
  const line = (on: boolean) => <span aria-hidden className={`h-[3px] flex-1 rounded-[2px] ${on ? 'bg-[#1f9d6b]' : 'bg-border'}`} />
  return (
    <div className="px-[22px] pt-3.5 pb-[18px]">
      <ol className="flex overflow-x-auto px-2 pt-4 pb-3.5" aria-label="Fasi">
        {stages.map((s, i) => {
          const state = stateOf(i)
          const isCurrent = i === current
          return (
            <li key={s.id} className="flex min-w-[110px] flex-1 flex-col">
              <button type="button" disabled={!canWrite || isCurrent} onClick={() => setTarget(s)} aria-current={isCurrent ? 'step' : undefined}
                className="group flex flex-col items-center gap-2 rounded-[10px] pb-1 disabled:cursor-default">
                <span className="flex w-full items-center">
                  <span className="flex flex-1 items-center pr-1.5">{i > 0 && line(state !== 'todo')}</span>
                  <span className={`flex size-7 shrink-0 items-center justify-center rounded-full text-[12px] font-semibold ${
                    state === 'done' ? 'bg-[#1f9d6b] text-white'
                      : state === 'current' ? 'border-4 border-[#dce9ff] bg-primary text-white'
                        : 'border-[1.5px] border-[#c9d6ea] bg-card text-subtle group-enabled:group-hover:border-primary'}`}>
                    {state === 'done' ? <RiCheckLine className="size-3.5" aria-hidden /> : i + 1}
                  </span>
                  <span className="flex flex-1 items-center pl-1.5">{i < stages.length - 1 && line(state === 'done')}</span>
                </span>
                <span className={`px-1 text-center text-[13px] leading-[19px] ${
                  state === 'current' ? 'font-medium text-primary' : state === 'done' ? 'font-medium text-title group-enabled:group-hover:text-primary' : 'text-subtle group-enabled:group-hover:text-primary'}`}>
                  {s.name}
                </span>
              </button>
              {s.waitingOnCustomer && <span className="text-center text-[11px] leading-4 text-[#9a3412]">attesa cliente</span>}
            </li>
          )
        })}
      </ol>
      {target && (
        <form className="mt-1 flex flex-col gap-2 rounded-[12px] border bg-[#f6f8fc] p-3"
          onSubmit={(e: FormEvent) => { e.preventDefault(); move.mutate(undefined) }}>
          <p className="text-sm text-title">
            Spostare la pratica in <strong className="font-medium">{target.name}</strong>?
            {target.isFinal && ' La pratica verrà chiusa come evasa.'}
            {c.closedAt && ' La pratica verrà riaperta.'}
          </p>
          <textarea className={textareaClass} placeholder="Nota (facoltativa)" value={note} onChange={(e) => setNote(e.target.value)} maxLength={10000} />
          <div className="flex gap-2">
            <Button type="submit" disabled={move.isPending}>{move.isPending ? 'Salvataggio…' : 'Conferma'}</Button>
            <Button type="button" variant="outline" onClick={() => setTarget(null)}>Annulla</Button>
          </div>
        </form>
      )}
    </div>
  )
}

function AssignmentSection({ c, canWrite }: { c: CaseSummary; canWrite: boolean }) {
  const teams = useMicroTeams()
  const staff = useStaff()
  const reassign = useCaseMutation(
    (microTeamId: string | null) => apiPost<CaseSummary>(`/cases/${c.id}/reassign`, { microTeamId }, { version: c.version }),
    'Micro team aggiornato',
  )
  const setResponsible = useCaseMutation(
    (staffId: string | null) => apiPatch<CaseSummary>(`/cases/${c.id}`, staffId ? { responsibleStaffUserId: staffId } : { clearResponsible: true }, c.version),
    'Responsabile aggiornato',
  )
  const team = teams.data?.find((t) => t.id === c.microTeam?.id)
  const members = new Set(team ? [team.advisorStaffUserId, ...team.taxAnalystStaffUserIds] : [])
  const candidates = (staff.data ?? []).filter((s) => s.isActive && (members.size === 0 || members.has(s.id)))
  return (
    <Section title="Assegnazione">
      <div className="flex flex-col gap-3">
        <label className="grid gap-1.5 text-[14px]">
          <span className="text-muted-foreground">Micro team</span>
          <Select value={c.microTeam?.id ?? 'none'} disabled={!canWrite || reassign.isPending}
            onValueChange={(v) => reassign.mutate(v === 'none' ? null : v)}>
            <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="none">Nessun micro team</SelectItem>
              {(teams.data ?? []).filter((t) => t.isActive || t.id === c.microTeam?.id).map((t) => <SelectItem key={t.id} value={t.id}>{t.name}</SelectItem>)}
            </SelectContent>
          </Select>
        </label>
        <label className="grid gap-1.5 text-[14px]">
          <span className="text-muted-foreground">Responsabile</span>
          <Select value={c.responsible?.staffUserId ?? 'none'} disabled={!canWrite || setResponsible.isPending}
            onValueChange={(v) => setResponsible.mutate(v === 'none' ? null : v)}>
            <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="none">Tutto il micro team</SelectItem>
              {candidates.map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
            </SelectContent>
          </Select>
        </label>
        <p className="text-[12px] leading-[18px] text-muted-foreground">Se il cliente cambia commercialista, le pratiche aperte passano da sole al nuovo micro team.</p>
      </div>
    </Section>
  )
}

function TasksSection({ c, canWrite }: { c: CaseSummary; canWrite: boolean }) {
  const [creating, setCreating] = useState(false)
  const tasks = useTasks({ assignee: 'anyone', status: 'all', caseId: c.id })
  return (
    <Section title="Attività" action={canWrite && <TintedButton onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova attività</TintedButton>}>
      {tasks.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
        : tasks.isError ? <p className="text-sm text-danger-foreground">{errorMessage(tasks.error)}</p>
          : tasks.data.items.length === 0 ? <p className="text-sm text-muted-foreground">Nessuna attività per questa pratica.</p>
            : <ul className="flex flex-col gap-2">{tasks.data.items.map((t) => <TaskRow key={t.id} task={t} variant="card" />)}</ul>}
      {creating && <NewTaskDialog caseId={c.id} customer={{ customerId: c.customer.customerId, name: c.customer.name }} onClose={() => setCreating(false)} />}
    </Section>
  )
}

function NotesSection({ caseId, canWrite }: { caseId: number; canWrite: boolean }) {
  const notes = useCaseNotes(caseId)
  const [body, setBody] = useState('')
  const [key, setKey] = useState(() => crypto.randomUUID())
  const add = useCaseMutation(
    () => apiPost(`/cases/${caseId}/notes`, { body }, { idempotencyKey: key }),
    'Nota aggiunta',
    () => { setBody(''); setKey(crypto.randomUUID()) },
  )
  return (
    <Section title="Note interne">
      {notes.data?.length === 0 && <p className="text-sm text-muted-foreground">Nessuna nota.</p>}
      {notes.isError && <p className="text-sm text-danger-foreground">{errorMessage(notes.error)}</p>}
      <ul className="flex flex-col gap-3.5 pb-1">
        {notes.data?.map((n) => (
          <NoteBubble key={n.id} author={n.author?.name ?? 'Sistema'} at={n.createdAt} suffix={n.editedAt ? ' · modificata' : ''}>{n.body}</NoteBubble>
        ))}
      </ul>
      {canWrite && (
        <form className="mt-4 flex flex-col gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate(undefined) }}>
          <label htmlFor="case-note" className="sr-only">Nuova nota</label>
          <textarea id="case-note" className={textareaClass} placeholder="Scrivi una nota per i colleghi (il cliente non la vede)" value={body}
            onChange={(e) => setBody(e.target.value)} maxLength={10000} />
          <div className="flex justify-end"><Button type="submit" disabled={!body.trim() || add.isPending}>Aggiungi nota</Button></div>
        </form>
      )}
    </Section>
  )
}

function HistorySection({ caseId }: { caseId: number }) {
  const events = useCaseEvents(caseId)
  return (
    <Section title="Storico">
      {events.isError && <p className="text-sm text-danger-foreground">{errorMessage(events.error)}</p>}
      <ol className="flex flex-col gap-1.5 text-[14px] leading-[22px]">
        {events.data?.items.map((e) => (
          <li key={e.id} className="flex flex-wrap gap-x-2">
            <span className="w-[144px] shrink-0 text-muted-foreground">{formatDateTime(e.at)}</span>
            <span className="font-medium text-title">{eventLabels[e.kind] ?? e.kind}</span>
            <span className="text-foreground">
              {e.kind === 'PlatformEvent' ? platformEventLabels[e.toValue ?? ''] ?? e.toValue
                : [e.fromValue, e.toValue].filter(Boolean).join(' → ')}
            </span>
            <span className="text-muted-foreground">{e.staff ? `· ${e.staff.name}` : e.detail ? `· ${e.detail}` : ''}</span>
          </li>
        ))}
      </ol>
    </Section>
  )
}

/** WooCommerce subscription statuses, as the customer page shows them. */
const subscriptionStatus: Record<string, string> = {
  active: 'Attivo', 'on-hold': 'Sospeso', cancelled: 'Annullato', expired: 'Scaduto', 'pending-cancel': 'In annullamento', pending: 'In attesa',
}

const formatDay = (iso: string) => new Date(iso).toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'Europe/Rome' })
