import { useState, type FormEvent, type ReactNode } from 'react'
import { PersonAutomations, PersonCalls } from '@/features/automations/PersonPanels'
import { DirectEmails } from '@/features/email/DirectEmails'
import { Link, useParams } from 'react-router'
import { RiAddLine, RiCheckLine, RiCloseLine, RiTimeLine } from '@remixicon/react'
import { ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { ManagedNotice } from '@/components/common/ManagedNotice'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { formatDateTime, useStaff } from '@/features/admin/api'
import { useCan } from '@/features/auth/useCurrentUser'
import { formatDate } from '@/features/customers/api'
import { NewTaskDialog, textareaClass } from '@/features/tasks/NewTaskDialog'
import { TaskRow } from '@/features/tasks/TasksPage'
import { useTasks } from '@/features/tasks/api'
import { apiPatch, apiPost, errorMessage } from '@/lib/api'
import {
  type LostReason, type Opportunity, type OpportunityDetail, type Stage, type TaxRegime, channelLabels, eventLabels, formatEuro, lostReasonLabels,
  regimeLabels, stageLabels, stageTone, useCrmMutation, useCrmNotes, useOpportunity, useOpportunityEvents,
} from './api'

/** Dettaglio opportunità (REQ-CRM-001, 002, 006): stage, owner, notes, tasks, history. With a customer linked, opening it is logged. */
export function OpportunityPage() {
  const id = Number(useParams().opportunityId)
  const detail = useOpportunity(id)
  if (detail.isPending) return <><PageHeader title="Opportunità" /><ListMessage>Caricamento…</ListMessage></>
  if (detail.isError) return <><PageHeader title="Opportunità" /><ListMessage error>{errorMessage(detail.error)}</ListMessage></>
  return <OpportunityView detail={detail.data} />
}

function OpportunityView({ detail }: { detail: OpportunityDetail }) {
  const o = detail.opportunity
  const c = detail.contact
  const canWrite = useCan('crm.write')
  // A sale from ActiveCampaign follows it while aligned: stage, owner, regime and value change there (REQ-SYN-005).
  const editable = canWrite && !o.readOnly
  const open = o.stage === 'ToContact' || o.stage === 'InContact'
  return (
    <>
      <PageHeader title={o.number} />
      <div className="border-b px-5 py-4">
        <div className="flex flex-wrap items-center gap-2 text-[13px] text-muted-foreground">
          <Link to="/vendite" className="hover:text-primary">Vendite</Link><span>/</span><span>{o.number}</span>
        </div>
        <h2 className="mt-1 text-[20px] font-medium text-title">{o.contact.name}</h2>
        <div className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-1 text-[14px]">
          <a href={`mailto:${c.email}`} className="text-secondary">{c.email}</a>
          {c.phone && <a href={`tel:${c.phone}`} className="text-secondary">{c.phone}</a>}
          <span className="text-muted-foreground">Aperta il {formatDate(o.openedAt)} · {channelLabels[o.source.channel]}</span>
          <StatusChip tone={stageTone(o.stage)}>{stageLabels[o.stage]}{o.stage === 'Lost' && o.lostReason ? ` · ${lostReasonLabels[o.lostReason]}` : ''}</StatusChip>
          {open && o.inactiveDays >= 30 && (
            <span className="flex items-center gap-1 text-[#8a5a00]"><RiTimeLine className="size-4" aria-hidden /> Nessuna attività da {o.inactiveDays} giorni</span>
          )}
          {c.customerId && <Link to={`/clienti/${c.customerId}`} className="font-medium text-secondary">È cliente: {c.customerName ?? `#${c.customerId}`}</Link>}
          {o.activationCaseId && <Link to={`/pratiche/${o.activationCaseId}`} className="font-medium text-secondary">Attivazione PR-{o.activationCaseId}</Link>}
          {o.stage === 'Won' && !o.activationCaseId && (!o.taxRegime || o.taxRegime === 'Other') && (
            <span className="text-[#8a5a00]">Attivazione in attesa del regime: indicalo nei dettagli</span>
          )}
        </div>
      </div>
      {o.managedBy && <div className="px-5 pt-4"><ManagedNotice managedBy={o.managedBy} what="L'opportunità" /></div>}
      <StageBar o={o} canWrite={editable} />
      <div className="grid gap-0 xl:grid-cols-[1fr_340px]">
        <div className="min-w-0 xl:border-r">
          <TasksSection o={o} canWrite={canWrite} />
          <NotesSection contactId={c.id} opportunityId={o.id} canWrite={canWrite} />
          <DirectEmails link={{ contactId: c.id, opportunityId: o.id }} defaultTo={c.email} heading="h3" />
          <HistorySection id={o.id} />
        </div>
        <aside className="flex flex-col">
          <DetailsSection o={o} canWrite={editable} />
          <PersonCalls contactId={c.id} heading="h3" />
          <PersonAutomations person={{ opportunityId: o.id }} heading="h3" />
          <Panel title="Contatto">
            <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
              <dt className="text-muted-foreground">Consenso offerte</dt>
              <dd>{c.marketingConsent ? `Sì, dal ${formatDate(c.marketingConsentAt)}` : c.unsubscribedAt ? `Revocato il ${formatDate(c.unsubscribedAt)}` : 'No'}</dd>
              {c.marketingConsentSource && <><dt className="text-muted-foreground">Fonte consenso</dt><dd className="break-words">{c.marketingConsentSource}</dd></>}
              <dt className="text-muted-foreground">Nel Hub dal</dt><dd>{formatDate(c.createdAt)}</dd>
            </dl>
          </Panel>
          {detail.otherOpportunities.length > 0 && (
            <Panel title="Altre opportunità">
              <ul className="flex flex-col gap-1.5 text-sm">
                {detail.otherOpportunities.map((x) => (
                  <li key={x.id} className="flex items-center gap-2">
                    <Link to={`/vendite/${x.id}`} className="font-medium text-secondary">{x.number}</Link>
                    <span className="text-muted-foreground">{formatDate(x.openedAt)}</span>
                    <span className="ml-auto"><StatusChip tone={stageTone(x.stage)}>{stageLabels[x.stage]}</StatusChip></span>
                  </li>
                ))}
              </ul>
            </Panel>
          )}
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

const stages: Stage[] = ['ToContact', 'InContact', 'Won', 'Lost']

function StageBar({ o, canWrite }: { o: Opportunity; canWrite: boolean }) {
  const [target, setTarget] = useState<Stage | null>(null)
  const [reason, setReason] = useState<LostReason | ''>('')
  const [note, setNote] = useState('')
  const move = useCrmMutation(
    () => apiPatch(`/opportunities/${o.id}`, { stage: target, lostReason: target === 'Lost' ? reason : null, lostNote: target === 'Lost' ? note || null : null }, o.version),
    'Fase aggiornata',
    () => { setTarget(null); setReason(''); setNote('') },
  )
  return (
    <div className="border-b px-5 py-4">
      <ol className="flex flex-wrap gap-2" aria-label="Fasi">
        {stages.map((s) => {
          const current = s === o.stage
          return (
            <li key={s}>
              <button type="button" disabled={!canWrite || current} onClick={() => setTarget(s)} aria-current={current ? 'step' : undefined}
                className={`flex h-9 items-center gap-2 rounded-full border px-3.5 text-[14px] transition-colors disabled:cursor-default ${
                  current ? (s === 'Won' ? 'border-success-foreground bg-[#eefaf4] text-success-foreground' : s === 'Lost' ? 'border-[#d64550] bg-[#fdeef0] text-danger-foreground' : 'border-primary bg-primary text-white')
                    : 'bg-card text-foreground hover:border-primary/50'}`}>
                {s === 'Won' ? <RiCheckLine className="size-4" aria-hidden /> : s === 'Lost' ? <RiCloseLine className="size-4" aria-hidden /> : null}
                {stageLabels[s]}
              </button>
            </li>
          )
        })}
      </ol>
      {target && (
        <form className="mt-3 flex flex-col gap-2 rounded-[10px] border bg-muted/50 p-3" onSubmit={(e: FormEvent) => { e.preventDefault(); move.mutate(undefined) }}>
          <p className="text-sm">
            Spostare l'opportunità in <strong>{stageLabels[target]}</strong>?
            {target === 'Won' && " Il cliente si collega da solo quando la stessa email è un cliente della Piattaforma."}
            {(o.stage === 'Won' || o.stage === 'Lost') && (target === 'ToContact' || target === 'InContact') && " L'opportunità verrà riaperta."}
          </p>
          {target === 'Lost' && (
            <>
              <Select value={reason} onValueChange={(v) => setReason(v as LostReason)}>
                <SelectTrigger aria-label="Motivo" className="w-full max-w-sm"><SelectValue placeholder="Motivo della perdita" /></SelectTrigger>
                <SelectContent>{Object.entries(lostReasonLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}</SelectContent>
              </Select>
              <textarea className={textareaClass} placeholder="Dettaglio (facoltativo)" value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />
            </>
          )}
          <div className="flex gap-2">
            <Button type="submit" disabled={move.isPending || (target === 'Lost' && !reason)}>{move.isPending ? 'Salvataggio…' : 'Conferma'}</Button>
            <Button type="button" variant="outline" onClick={() => setTarget(null)}>Annulla</Button>
          </div>
        </form>
      )}
    </div>
  )
}

function DetailsSection({ o, canWrite }: { o: Opportunity; canWrite: boolean }) {
  const staff = useStaff()
  const [value, setValue] = useState(o.value === null ? '' : String(o.value))
  const update = useCrmMutation((body: object) => apiPatch(`/opportunities/${o.id}`, body, o.version), 'Opportunità aggiornata')
  return (
    <Panel title="Dati">
      <div className="flex flex-col gap-3 text-sm">
        <label className="grid gap-1.5">
          <span className="text-muted-foreground">Commerciale</span>
          <Select value={o.owner?.staffUserId ?? 'none'} disabled={!canWrite || update.isPending}
            onValueChange={(v) => update.mutate({ changeOwner: true, ownerStaffUserId: v === 'none' ? null : v })}>
            <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="none">Nessuno</SelectItem>
              {(staff.data ?? []).filter((s) => s.isActive || s.id === o.owner?.staffUserId).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
            </SelectContent>
          </Select>
        </label>
        <label className="grid gap-1.5">
          <span className="text-muted-foreground">Regime</span>
          <Select value={o.taxRegime ?? 'none'} disabled={!canWrite || update.isPending}
            onValueChange={(v) => update.mutate(v === 'none' ? { clearTaxRegime: true } : { taxRegime: v as TaxRegime })}>
            <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="none">Non indicato</SelectItem>
              {Object.entries(regimeLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
            </SelectContent>
          </Select>
        </label>
        <form className="grid gap-1.5" onSubmit={(e) => {
          e.preventDefault()
          update.mutate(value.trim() === '' ? { clearValue: true } : { value: Number(value.replace(',', '.')) })
        }}>
          <label htmlFor="opp-value" className="text-muted-foreground">Valore (€) · attuale {formatEuro(o.value)}</label>
          <div className="flex gap-2">
            <Input id="opp-value" inputMode="decimal" value={value} disabled={!canWrite} onChange={(e) => setValue(e.target.value)} />
            {canWrite && <Button type="submit" variant="outline" disabled={update.isPending}>Salva</Button>}
          </div>
        </form>
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5">
          <dt className="text-muted-foreground">Fonte</dt><dd>{channelLabels[o.source.channel]}</dd>
          {o.source.campaign && <><dt className="text-muted-foreground">Campagna</dt><dd>{o.source.campaign}</dd></>}
          {o.source.adSet && <><dt className="text-muted-foreground">Gruppo annunci</dt><dd>{o.source.adSet}</dd></>}
          {o.source.ad && <><dt className="text-muted-foreground">Annuncio</dt><dd>{o.source.ad}</dd></>}
          {o.source.form && <><dt className="text-muted-foreground">Modulo</dt><dd>{o.source.form}</dd></>}
          <dt className="text-muted-foreground">Ultima attività</dt><dd>{formatDateTime(o.lastActivityAt)}</dd>
          {o.closedAt && <><dt className="text-muted-foreground">Chiusa il</dt><dd>{formatDateTime(o.closedAt)}</dd></>}
          {o.lostNote && <><dt className="text-muted-foreground">Dettaglio perdita</dt><dd>{o.lostNote}</dd></>}
        </dl>
      </div>
    </Panel>
  )
}

function TasksSection({ o, canWrite }: { o: Opportunity; canWrite: boolean }) {
  const [creating, setCreating] = useState(false)
  const tasks = useTasks({ assignee: 'anyone', status: 'all', opportunityId: o.id })
  return (
    <Panel title="Attività" action={canWrite && <TintedButton onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova attività</TintedButton>}>
      {tasks.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
        : tasks.isError ? <p className="text-sm text-danger-foreground">{errorMessage(tasks.error)}</p>
          : tasks.data.items.length === 0 ? <p className="text-sm text-muted-foreground">Nessuna attività, per esempio "Richiamare giovedì".</p>
            : <ul className="-mx-5 border-t">{tasks.data.items.map((t) => <TaskRow key={t.id} task={t} />)}</ul>}
      {creating && <NewTaskDialog opportunityId={o.id} defaultTitle={`Richiamare ${o.contact.name}`} onClose={() => setCreating(false)} />}
    </Panel>
  )
}

const noteSource: Record<string, string> = { ActiveCampaign: 'da ActiveCampaign', WebsiteForm: 'dal modulo del sito', Hub: '' }

function NotesSection({ contactId, opportunityId, canWrite }: { contactId: number; opportunityId: number; canWrite: boolean }) {
  const notes = useCrmNotes(contactId)
  const [body, setBody] = useState('')
  const [key, setKey] = useState(() => crypto.randomUUID())
  const add = useCrmMutation(
    () => apiPost(`/crm-contacts/${contactId}/notes`, { body, opportunityId }, { idempotencyKey: key }),
    'Nota aggiunta',
    () => { setBody(''); setKey(crypto.randomUUID()) },
  )
  return (
    <Panel title="Note">
      {canWrite && (
        <form className="mb-4 flex flex-col gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate(undefined) }}>
          <label htmlFor="opp-note" className="sr-only">Nuova nota</label>
          <textarea id="opp-note" className={textareaClass} placeholder="Esito della chiamata, cosa chiede, quando richiamare…" value={body}
            onChange={(e) => setBody(e.target.value)} maxLength={10000} />
          <div><Button type="submit" disabled={!body.trim() || add.isPending}>Aggiungi nota</Button></div>
        </form>
      )}
      {notes.data?.length === 0 && <p className="text-sm text-muted-foreground">Nessuna nota.</p>}
      <ul className="flex flex-col gap-3">
        {notes.data?.map((n) => (
          <li key={n.id} className="rounded-[10px] border p-3">
            <div className="text-[12px] text-muted-foreground">
              {n.author ? `${n.author.name} ${noteSource[n.source]}` : n.source === 'WebsiteForm' ? 'Modulo del sito' : n.source === 'ActiveCampaign' ? 'Da ActiveCampaign' : 'Sistema'} · {formatDateTime(n.createdAt)}{n.editedAt ? ' · modificata' : ''}
              {n.opportunityId !== null && n.opportunityId !== opportunityId && <> · <Link to={`/vendite/${n.opportunityId}`}>OP-{n.opportunityId}</Link></>}
            </div>
            <p className="mt-1 text-sm whitespace-pre-wrap text-title">{n.body}</p>
          </li>
        ))}
      </ul>
    </Panel>
  )
}

function HistorySection({ id }: { id: number }) {
  const events = useOpportunityEvents(id)
  return (
    <Panel title="Storico">
      <ol className="flex flex-col gap-2 text-sm">
        {events.data?.items.map((e) => (
          <li key={e.id} className="flex flex-wrap gap-x-2">
            <span className="w-36 shrink-0 text-muted-foreground">{formatDateTime(e.at)}</span>
            <span className="font-medium text-title">{eventLabels[e.kind] ?? e.kind}</span>
            <span className="text-foreground">{[e.fromValue, e.toValue].filter(Boolean).join(' → ')}</span>
            <span className="text-muted-foreground">{[e.staff?.name, e.detail].filter(Boolean).map((x) => `· ${x}`).join(' ')}</span>
          </li>
        ))}
      </ol>
    </Panel>
  )
}
