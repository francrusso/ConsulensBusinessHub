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
import { TaskRow } from '@/features/tasks/TasksPage'
import { useTasks } from '@/features/tasks/api'
import { apiPatch, apiPost, errorMessage } from '@/lib/api'
import {
  type CaseDetail, type CaseSummary, type Stage, eventLabels, platformEventLabels, slaLabel, slaTone, sourceLabels, useCase, useCaseEvents,
  useCaseMutation, useCaseNotes,
} from './api'

/** Dettaglio pratica (REQ-PRA-008, 009, 010): stages, assignment, notes, tasks, linked tickets and history. Opening it is logged (SECURITY §12). */
export function CasePage() {
  const id = Number(useParams().caseId)
  const detail = useCase(id)
  if (detail.isPending) return <><PageHeader title="Pratica" /><ListMessage>Caricamento…</ListMessage></>
  if (detail.isError) return <><PageHeader title="Pratica" /><ListMessage error>{errorMessage(detail.error)}</ListMessage></>
  return <CaseView detail={detail.data} />
}

function CaseView({ detail }: { detail: CaseDetail }) {
  const c = detail.case
  const canWrite = useCan('cases.write')
  return (
    <>
      <PageHeader title={c.number} />
      <div className="border-b px-5 py-4">
        <div className="flex flex-wrap items-center gap-2 text-[13px] text-muted-foreground">
          <Link to="/pratiche" className="hover:text-primary">Pratiche</Link><span>/</span><span>{c.typeName}</span>
        </div>
        <h2 className="mt-1 text-[20px] font-medium text-title">{c.serviceName}{c.taxYear ? ` ${c.taxYear}` : ''}</h2>
        <div className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-1 text-[14px]">
          <Link to={`/clienti/${c.customer.customerId}`} className="font-medium text-secondary">{c.customer.name}</Link>
          <span className="text-muted-foreground">Aperta il {formatDate(c.openedAt)} · {sourceLabels[c.source]}</span>
          {c.closedAt ? <StatusChip tone="success">Evasa il {formatDate(c.closedAt)}</StatusChip> : <StatusChip tone="primary">{c.stageName}</StatusChip>}
          {c.sla && c.sla.state !== 'Ok' && (
            <span className={`flex items-center gap-1 ${slaTone(c.sla) === 'danger' ? 'text-danger-foreground' : 'text-[#8a5a00]'}`}>
              <RiAlarmWarningLine className="size-4" aria-hidden /> {slaLabel(c.sla)}
            </span>
          )}
        </div>
      </div>
      {c.managedBy && <div className="px-5 pt-4"><ManagedNotice managedBy={c.managedBy} what="La fase della pratica" /></div>}
      {/* Assignment, notes and tasks stay the Hub's; only the stage follows the source (REQ-SYN-003). */}
      <StageStepper c={c} stages={detail.stages} canWrite={canWrite && !c.readOnly} />
      <div className="grid gap-0 xl:grid-cols-[1fr_340px]">
        <div className="min-w-0 xl:border-r">
          <TasksSection c={c} canWrite={canWrite} />
          <NotesSection caseId={c.id} canWrite={canWrite} />
          <WorkAttachments owner="cases" ownerId={c.id} canWrite={canWrite} variant="panel" />
          <HistorySection caseId={c.id} />
        </div>
        <aside className="flex flex-col">
          <AssignmentSection c={c} canWrite={canWrite} />
          <Panel title="Ticket collegati">
            {detail.conversations.length === 0
              ? <p className="text-sm text-muted-foreground">Nessun ticket. Si collegano dalla conversazione di assistenza.</p>
              : (
                <ul className="flex flex-col gap-1.5">
                  {detail.conversations.map((t) => (
                    <li key={t.id}>
                      <Link to={`/assistenza/${t.conversationId}`} className="flex items-center gap-2 text-sm text-secondary">
                        <RiChat3Line className="size-4" aria-hidden /> {t.label}
                      </Link>
                    </li>
                  ))}
                </ul>
              )}
          </Panel>
          {detail.subscription && (
            <Panel title="Abbonamento">
              <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
                <dt className="text-muted-foreground">Piano</dt><dd>{detail.subscription.planName ?? '—'}</dd>
                <dt className="text-muted-foreground">Stato</dt>
                <dd className={['cancelled', 'expired'].includes(detail.subscription.status) ? 'font-medium text-success-foreground' : ''}>
                  {subscriptionStatus[detail.subscription.status] ?? detail.subscription.status}
                </dd>
                {detail.subscription.startDate && <><dt className="text-muted-foreground">Inizio</dt><dd>{formatDay(detail.subscription.startDate)}</dd></>}
                {detail.subscription.nextPaymentDate && <><dt className="text-muted-foreground">Prossimo rinnovo</dt><dd>{formatDay(detail.subscription.nextPaymentDate)}</dd></>}
                {detail.subscription.endDate && <><dt className="text-muted-foreground">Fine</dt><dd>{formatDay(detail.subscription.endDate)}</dd></>}
              </dl>
            </Panel>
          )}
          <Panel title="Dati">
            <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
              <dt className="text-muted-foreground">Tipo</dt><dd>{c.typeName}</dd>
              <dt className="text-muted-foreground">Nella fase da</dt><dd>{formatDateTime(c.stageEnteredAt)}</dd>
              <dt className="text-muted-foreground">Presa in carico</dt><dd>{c.startedAt ? formatDateTime(c.startedAt) : '—'}</dd>
              {detail.orderId && <><dt className="text-muted-foreground">Ordine</dt><dd>#{detail.orderId}</dd></>}
              {detail.createdBy && <><dt className="text-muted-foreground">Creata da</dt><dd>{detail.createdBy.name}</dd></>}
            </dl>
          </Panel>
        </aside>
      </div>
    </>
  )
}

function Panel({ title, children, action }: { title: string; children: ReactNode; action?: ReactNode }) {
  return (
    <section className="border-b px-5 py-4">
      <div className="mb-3 flex items-center gap-2">
        <h3 className="text-[15px] font-medium text-title">{title}</h3>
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
  return (
    <div className="border-b px-5 py-4">
      <ol className="flex flex-wrap gap-2" aria-label="Fasi">
        {stages.map((s, i) => {
          const done = i < current || (i === current && !!c.closedAt)
          const isCurrent = i === current
          return (
            <li key={s.id}>
              <button type="button" disabled={!canWrite || isCurrent} onClick={() => setTarget(s)}
                aria-current={isCurrent ? 'step' : undefined}
                className={`flex h-9 items-center gap-2 rounded-full border px-3.5 text-[14px] transition-colors disabled:cursor-default ${
                  isCurrent ? 'border-primary bg-primary text-white'
                    : done ? 'border-[#bfe8d6] bg-[#eefaf4] text-success-foreground hover:border-success-foreground'
                      : 'bg-card text-foreground hover:border-primary/50'}`}>
                {done && !isCurrent ? <RiCheckLine className="size-4" aria-hidden /> : <span className="text-[12px] opacity-70">{i + 1}</span>}
                {s.name}
                {s.waitingOnCustomer && <span className="text-[11px] opacity-70">· attesa cliente</span>}
              </button>
            </li>
          )
        })}
      </ol>
      {target && (
        <form className="mt-3 flex flex-col gap-2 rounded-[10px] border bg-muted/50 p-3"
          onSubmit={(e: FormEvent) => { e.preventDefault(); move.mutate(undefined) }}>
          <p className="text-sm">
            Spostare la pratica in <strong>{target.name}</strong>?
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
    <Panel title="Assegnazione">
      <div className="flex flex-col gap-3">
        <label className="grid gap-1.5 text-sm">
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
        <label className="grid gap-1.5 text-sm">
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
        <p className="text-[12px] text-muted-foreground">Se il cliente cambia commercialista, le pratiche aperte passano da sole al nuovo micro team.</p>
      </div>
    </Panel>
  )
}

function TasksSection({ c, canWrite }: { c: CaseSummary; canWrite: boolean }) {
  const [creating, setCreating] = useState(false)
  const tasks = useTasks({ assignee: 'anyone', status: 'all', caseId: c.id })
  return (
    <Panel title="Attività" action={canWrite && <TintedButton onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova attività</TintedButton>}>
      {tasks.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
        : tasks.isError ? <p className="text-sm text-danger-foreground">{errorMessage(tasks.error)}</p>
          : tasks.data.items.length === 0 ? <p className="text-sm text-muted-foreground">Nessuna attività per questa pratica.</p>
            : <ul className="-mx-5 border-t">{tasks.data.items.map((t) => <TaskRow key={t.id} task={t} />)}</ul>}
      {creating && <NewTaskDialog caseId={c.id} customer={{ customerId: c.customer.customerId, name: c.customer.name }} onClose={() => setCreating(false)} />}
    </Panel>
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
    <Panel title="Note interne">
      {canWrite && (
        <form className="mb-4 flex flex-col gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate(undefined) }}>
          <label htmlFor="case-note" className="sr-only">Nuova nota</label>
          <textarea id="case-note" className={textareaClass} placeholder="Scrivi una nota per i colleghi (il cliente non la vede)" value={body}
            onChange={(e) => setBody(e.target.value)} maxLength={10000} />
          <div><Button type="submit" disabled={!body.trim() || add.isPending}>Aggiungi nota</Button></div>
        </form>
      )}
      {notes.data?.length === 0 && <p className="text-sm text-muted-foreground">Nessuna nota.</p>}
      <ul className="flex flex-col gap-3">
        {notes.data?.map((n) => (
          <li key={n.id} className="rounded-[10px] border p-3">
            <div className="text-[12px] text-muted-foreground">{n.author?.name ?? 'Sistema'} · {formatDateTime(n.createdAt)}{n.editedAt ? ' · modificata' : ''}</div>
            <p className="mt-1 text-sm whitespace-pre-wrap text-title">{n.body}</p>
          </li>
        ))}
      </ul>
    </Panel>
  )
}

function HistorySection({ caseId }: { caseId: number }) {
  const events = useCaseEvents(caseId)
  return (
    <Panel title="Storico">
      <ol className="flex flex-col gap-2 text-sm">
        {events.data?.items.map((e) => (
          <li key={e.id} className="flex flex-wrap gap-x-2">
            <span className="w-36 shrink-0 text-muted-foreground">{formatDateTime(e.at)}</span>
            <span className="font-medium text-title">{eventLabels[e.kind] ?? e.kind}</span>
            <span className="text-foreground">
              {e.kind === 'PlatformEvent' ? platformEventLabels[e.toValue ?? ''] ?? e.toValue
                : [e.fromValue, e.toValue].filter(Boolean).join(' → ')}
            </span>
            <span className="text-muted-foreground">{e.staff ? `· ${e.staff.name}` : e.detail ? `· ${e.detail}` : ''}</span>
          </li>
        ))}
      </ol>
    </Panel>
  )
}

/** WooCommerce subscription statuses, as the customer page shows them. */
const subscriptionStatus: Record<string, string> = {
  active: 'Attivo', 'on-hold': 'Sospeso', cancelled: 'Annullato', expired: 'Scaduto', 'pending-cancel': 'In annullamento', pending: 'In attesa',
}

const formatDay = (iso: string) => new Date(iso).toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'Europe/Rome' })
