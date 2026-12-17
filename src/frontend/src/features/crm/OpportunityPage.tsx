import { useState, type FormEvent, type ReactNode } from 'react'
import { PersonAutomations, PersonCalls } from '@/features/automations/PersonPanels'
import { DirectEmails } from '@/features/email/DirectEmails'
import { Link, useParams } from 'react-router'
import {
  RiAddLine, RiArrowRightLine, RiCalendarLine, RiChat3Line, RiCheckboxLine, RiFilter3Line, RiLayoutGridLine, RiMailLine, RiPhoneLine, RiTimeLine,
  RiUserStarLine,
} from '@remixicon/react'
import { FilterTabs, ListMessage, PageHeader, Panel, Pill, StatusChip, Tag } from '@/components/common/PageHeader'
import { ManagedNotice } from '@/components/common/ManagedNotice'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { formatDateTime, useStaff } from '@/features/admin/api'
import { useCan } from '@/features/auth/useCurrentUser'
import { Avatar } from '@/features/customers/Avatar'
import { CollapsiblePanel, FeedBox, FeedEntry, IconLine, InfoGrid } from '@/features/customers/DetailPanels'
import { formatDate } from '@/features/customers/api'
import { NewTaskDialog, textareaClass } from '@/features/tasks/NewTaskDialog'
import { TaskRow } from '@/features/tasks/TasksPage'
import { useTasks } from '@/features/tasks/api'
import { apiPatch, apiPost, errorMessage } from '@/lib/api'
import {
  type CrmNote, type LostReason, type Opportunity, type OpportunityDetail, type OpportunityEvent, type Stage, type TaxRegime, channelLabels, eventLabels,
  formatEuro, lostReasonLabels, regimeLabels, stageDots, stageLabels, stageTone, useCrmMutation, useCrmNotes, useOpportunity, useOpportunityEvents,
} from './api'

const back = { to: '/vendite', label: 'Pipeline contatti' }

/** Dettaglio opportunità (REQ-CRM-001, 002, 006): stage, owner, notes, tasks, history. With a customer linked, opening it is logged. */
export function OpportunityPage() {
  const id = Number(useParams().opportunityId)
  const detail = useOpportunity(id)
  if (detail.isPending) return <><PageHeader standalone back={back} title="Opportunità" /><ListMessage>Caricamento…</ListMessage></>
  if (detail.isError) return <><PageHeader standalone back={back} title="Opportunità" /><ListMessage error>{errorMessage(detail.error)}</ListMessage></>
  return <OpportunityView detail={detail.data} />
}

const shortDate = (iso: string) => new Date(iso).toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit', year: '2-digit' })

function OpportunityView({ detail }: { detail: OpportunityDetail }) {
  const o = detail.opportunity
  const c = detail.contact
  const canWrite = useCan('crm.write')
  // A sale from ActiveCampaign follows it while aligned: stage, owner, regime and value change there (REQ-SYN-005).
  const editable = canWrite && !o.readOnly
  const open = o.stage === 'ToContact' || o.stage === 'InContact'
  return (
    <>
      <PageHeader standalone back={back} title={`${o.number} · ${o.contact.name}`} />
      <div className="grid items-start gap-3 lg:grid-cols-[minmax(300px,380px)_1fr]">
        <div className="flex min-w-0 flex-col gap-3">
          <section aria-label="Lead" className="rounded-2xl border bg-card px-[22px] py-5">
            <div className="flex items-center gap-4">
              <Avatar name={o.contact.name} size={56} color="#8b5cf6" />
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2">
                  <h2 className="text-[20px] leading-7 font-medium text-title">{o.contact.name}</h2>
                  <StatusChip tone={stageTone(o.stage)}>{stageLabels[o.stage]}</StatusChip>
                </div>
                <p className="text-[12px] text-muted-foreground">{o.number} · Lead da {channelLabels[o.source.channel]}</p>
              </div>
            </div>
            <ul className="mt-4 flex flex-col gap-2">
              <IconLine icon={<RiCalendarLine />}>Aperta il {formatDate(o.openedAt)}</IconLine>
              <IconLine icon={<RiMailLine />}><a href={`mailto:${c.email}`} className="text-foreground hover:text-primary">{c.email}</a></IconLine>
              {c.phone && <IconLine icon={<RiPhoneLine />}><a href={`tel:${c.phone}`} className="text-foreground hover:text-primary">{c.phone}</a></IconLine>}
            </ul>
            <div className="mt-4 flex flex-wrap gap-1.5">
              {o.taxRegime && <Tag>{regimeLabels[o.taxRegime]}</Tag>}
              <Tag>{o.source.campaign ?? channelLabels[o.source.channel]}</Tag>
              {o.value !== null && <Tag>{formatEuro(o.value)}</Tag>}
            </div>
            {(c.customerId || o.activationCaseId || (open && o.inactiveDays >= 30) || (o.stage === 'Won' && !o.activationCaseId && (!o.taxRegime || o.taxRegime === 'Other'))) && (
              <div className="mt-4 flex flex-col gap-1.5 text-[13px]">
                {open && o.inactiveDays >= 30 && (
                  <span className="flex items-center gap-1 text-[#8a5a00]"><RiTimeLine className="size-4" aria-hidden /> Nessuna attività da {o.inactiveDays} giorni</span>
                )}
                {c.customerId && <Link to={`/clienti/${c.customerId}`} className="font-medium text-secondary">È cliente: {c.customerName ?? `#${c.customerId}`}</Link>}
                {o.activationCaseId && <Link to={`/pratiche/${o.activationCaseId}`} className="font-medium text-secondary">Attivazione PR-{o.activationCaseId}</Link>}
                {o.stage === 'Won' && !o.activationCaseId && (!o.taxRegime || o.taxRegime === 'Other') && (
                  <span className="text-[#8a5a00]">Attivazione in attesa del regime: indicalo nei dati</span>
                )}
              </div>
            )}
          </section>
          {o.managedBy && <ManagedNotice managedBy={o.managedBy} what="L'opportunità" />}
          <StageBar o={o} canWrite={editable} />
          <TasksSection o={o} canWrite={canWrite} />
          <DetailsSection o={o} canWrite={editable} />
          <CollapsiblePanel title="Contatto">
            <InfoGrid items={[
              ['Consenso offerte', c.marketingConsent ? `Sì, dal ${formatDate(c.marketingConsentAt)}` : c.unsubscribedAt ? `Revocato il ${formatDate(c.unsubscribedAt)}` : 'No'],
              ['Nel Hub dal', formatDate(c.createdAt)],
              ...(c.marketingConsentSource ? [['Fonte consenso', c.marketingConsentSource] as [string, ReactNode]] : []),
            ]} />
          </CollapsiblePanel>
          {detail.otherOpportunities.length > 0 && (
            <CollapsiblePanel title="Altre opportunità" count={detail.otherOpportunities.length}>
              <ul className="flex flex-col gap-2 text-[13px]">
                {detail.otherOpportunities.map((x) => (
                  <li key={x.id} className="flex items-center gap-2">
                    <Link to={`/vendite/${x.id}`} className="font-medium text-secondary">{x.number}</Link>
                    <span className="text-muted-foreground">{formatDate(x.openedAt)}</span>
                    <span className="ml-auto"><StatusChip tone={stageTone(x.stage)}>{stageLabels[x.stage]}</StatusChip></span>
                  </li>
                ))}
              </ul>
            </CollapsiblePanel>
          )}
          <DirectEmails link={{ contactId: c.id, opportunityId: o.id }} defaultTo={c.email} heading="h3" />
          <PersonCalls contactId={c.id} heading="h3" />
          <PersonAutomations person={{ opportunityId: o.id }} heading="h3" />
        </div>
        <ActivityFeed o={o} contactId={c.id} canWrite={canWrite} />
      </div>
    </>
  )
}

const stages: Stage[] = ['ToContact', 'InContact', 'Won', 'Lost']

/** "Fase della trattativa": the four stages as pills; choosing one asks for confirmation (and the reason, when lost). */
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
    <section aria-label="Fase della trattativa" className="rounded-2xl border bg-card px-[22px] py-4">
      <div className="mb-3 flex items-center gap-2">
        <RiFilter3Line className="size-4 text-primary" aria-hidden />
        <h2 className="text-[15px] font-medium text-title">Fase della trattativa</h2>
        <span className="ml-auto text-[11px] text-subtle">dal {shortDate(o.stageEnteredAt)}</span>
      </div>
      <ol className="flex flex-wrap gap-2" aria-label="Fasi">
        {stages.map((s) => {
          const current = s === o.stage
          return (
            <li key={s}>
              <Pill selected={current} dot={stageDots[s]} disabled={!canWrite || current} onClick={() => setTarget(s)} aria-current={current ? 'step' : undefined}
                className="disabled:cursor-default">
                {stageLabels[s]}
              </Pill>
            </li>
          )
        })}
      </ol>
      {o.stage === 'Lost' && o.lostReason && <p className="mt-3 text-[13px] text-muted-foreground">Motivo: {lostReasonLabels[o.lostReason]}{o.lostNote ? ` · ${o.lostNote}` : ''}</p>}
      {target && (
        <form className="mt-3 flex flex-col gap-2 rounded-[10px] bg-[#f2f5fa] p-3" onSubmit={(e: FormEvent) => { e.preventDefault(); move.mutate(undefined) }}>
          <p className="text-[13px] text-title">
            Spostare l'opportunità in <strong className="font-medium">{stageLabels[target]}</strong>?
            {target === 'Won' && " Il cliente si collega da solo quando la stessa email è un cliente della Piattaforma."}
            {(o.stage === 'Won' || o.stage === 'Lost') && (target === 'ToContact' || target === 'InContact') && " L'opportunità verrà riaperta."}
          </p>
          {target === 'Lost' && (
            <>
              <Select value={reason} onValueChange={(v) => setReason(v as LostReason)}>
                <SelectTrigger aria-label="Motivo" className="w-full"><SelectValue placeholder="Motivo della perdita" /></SelectTrigger>
                <SelectContent>{Object.entries(lostReasonLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}</SelectContent>
              </Select>
              <textarea aria-label="Dettaglio della perdita" className={textareaClass} placeholder="Dettaglio (facoltativo)" value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />
            </>
          )}
          <div className="flex gap-2">
            <Button type="submit" size="sm" disabled={move.isPending || (target === 'Lost' && !reason)}>{move.isPending ? 'Salvataggio…' : 'Conferma'}</Button>
            <Button type="button" size="sm" variant="outline" onClick={() => setTarget(null)}>Annulla</Button>
          </div>
        </form>
      )}
    </section>
  )
}

function DetailsSection({ o, canWrite }: { o: Opportunity; canWrite: boolean }) {
  const staff = useStaff()
  const [value, setValue] = useState(o.value === null ? '' : String(o.value))
  const update = useCrmMutation((body: object) => apiPatch(`/opportunities/${o.id}`, body, o.version), 'Opportunità aggiornata')
  const label = 'text-[11px] leading-4 text-subtle'
  return (
    <CollapsiblePanel title="Dati">
      <div className="flex flex-col gap-3">
        <div className="grid grid-cols-2 gap-x-6 gap-y-3">
          <label className="grid min-w-0 gap-1">
            <span className={label}>Commerciale</span>
            <Select value={o.owner?.staffUserId ?? 'none'} disabled={!canWrite || update.isPending}
              onValueChange={(v) => update.mutate({ changeOwner: true, ownerStaffUserId: v === 'none' ? null : v })}>
              <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="none">Nessuno</SelectItem>
                {(staff.data ?? []).filter((s) => s.isActive || s.id === o.owner?.staffUserId).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
              </SelectContent>
            </Select>
          </label>
          <label className="grid min-w-0 gap-1">
            <span className={label}>Regime</span>
            <Select value={o.taxRegime ?? 'none'} disabled={!canWrite || update.isPending}
              onValueChange={(v) => update.mutate(v === 'none' ? { clearTaxRegime: true } : { taxRegime: v as TaxRegime })}>
              <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem value="none">Non indicato</SelectItem>
                {Object.entries(regimeLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
              </SelectContent>
            </Select>
          </label>
        </div>
        <form className="grid gap-1" onSubmit={(e) => {
          e.preventDefault()
          update.mutate(value.trim() === '' ? { clearValue: true } : { value: Number(value.replace(',', '.')) })
        }}>
          <label htmlFor="opp-value" className={label}>Valore (€) · attuale {formatEuro(o.value)}</label>
          <div className="flex gap-2">
            <Input id="opp-value" inputMode="decimal" value={value} disabled={!canWrite} onChange={(e) => setValue(e.target.value)} className="h-8" />
            {canWrite && <Button type="submit" size="sm" variant="outline" className="h-8" disabled={update.isPending}>Salva</Button>}
          </div>
        </form>
        <InfoGrid items={[
          ['Fonte', channelLabels[o.source.channel]],
          ...(o.source.campaign ? [['Campagna', o.source.campaign] as [string, ReactNode]] : []),
          ...(o.source.adSet ? [['Gruppo annunci', o.source.adSet] as [string, ReactNode]] : []),
          ...(o.source.ad ? [['Annuncio', o.source.ad] as [string, ReactNode]] : []),
          ...(o.source.form ? [['Modulo', o.source.form] as [string, ReactNode]] : []),
          ['Ultima attività', formatDateTime(o.lastActivityAt)],
          ['Aperta il', formatDate(o.openedAt)],
          ...(o.closedAt ? [['Chiusa il', formatDateTime(o.closedAt)] as [string, ReactNode]] : []),
        ]} />
      </div>
    </CollapsiblePanel>
  )
}

function TasksSection({ o, canWrite }: { o: Opportunity; canWrite: boolean }) {
  const [creating, setCreating] = useState(false)
  const tasks = useTasks({ assignee: 'anyone', status: 'all', opportunityId: o.id })
  const items = tasks.data?.items ?? []
  return (
    <CollapsiblePanel title="Prossima attività" count={tasks.data ? items.filter((t) => t.status !== 'Done').length : undefined} bodyClassName="pb-3">
      {tasks.isPending ? <p className="px-[22px] text-[13px] text-muted-foreground">Caricamento…</p>
        : tasks.isError ? <p role="alert" className="px-[22px] text-[13px] text-danger-foreground">{errorMessage(tasks.error)}</p>
          : items.length === 0 ? <p className="px-[22px] text-[13px] text-muted-foreground">Nessuna attività, per esempio "Richiamare giovedì".</p>
            : <ul className="border-t border-line">{items.map((t) => <TaskRow key={t.id} task={t} />)}</ul>}
      {canWrite && (
        <div className="px-[14px] pt-2">
          <Button variant="ghost" size="sm" onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova attività</Button>
        </div>
      )}
      {creating && <NewTaskDialog opportunityId={o.id} defaultTitle={`Richiamare ${o.contact.name}`} onClose={() => setCreating(false)} />}
    </CollapsiblePanel>
  )
}

const noteSource: Record<string, string> = { ActiveCampaign: 'da ActiveCampaign', WebsiteForm: 'dal modulo del sito', Hub: '' }

type FeedFilter = 'all' | 'notes' | 'history'
type FeedItem = { at: string; key: string; note?: CrmNote; event?: OpportunityEvent }

/** "Attività recente": notes of the contact and the history of the opportunity in one timeline, newest first. */
function ActivityFeed({ o, contactId, canWrite }: { o: Opportunity; contactId: number; canWrite: boolean }) {
  const [filter, setFilter] = useState<FeedFilter>('all')
  const notes = useCrmNotes(contactId)
  const events = useOpportunityEvents(o.id)
  const items: FeedItem[] = [
    ...(filter !== 'history' ? (notes.data ?? []).map((n) => ({ at: n.createdAt, key: `n-${n.id}`, note: n })) : []),
    ...(filter !== 'notes' ? (events.data?.items ?? []).map((e) => ({ at: e.at, key: `e-${e.id}`, event: e })) : []),
  ].sort((a, b) => b.at.localeCompare(a.at))
  const pending = (filter !== 'history' && notes.isPending) || (filter !== 'notes' && events.isPending)
  const error = notes.error ?? events.error

  return (
    <Panel title="Attività recente" bodyClassName="px-[22px] pb-6">
      <FilterTabs label="Filtra le attività" value={filter} onChange={setFilter} className="pt-4"
        tabs={[{ id: 'all', label: 'Tutto' }, { id: 'notes', label: 'Note' }, { id: 'history', label: 'Storico' }]} />
      {canWrite && <NoteComposer contactId={contactId} opportunityId={o.id} />}
      <div className="mt-5">
        {pending ? <p className="text-[13px] text-muted-foreground">Caricamento…</p>
          : error ? <p role="alert" className="text-[13px] text-danger-foreground">{errorMessage(error)}</p>
            : items.length === 0 ? <p className="text-[13px] text-muted-foreground">Nessuna attività.</p>
              : (
                <ol>
                  {items.map((item) => item.note
                    ? <NoteItem key={item.key} n={item.note} opportunityId={o.id} />
                    : <EventItem key={item.key} e={item.event!} />)}
                </ol>
              )}
      </div>
    </Panel>
  )
}

function NoteComposer({ contactId, opportunityId }: { contactId: number; opportunityId: number }) {
  const [body, setBody] = useState('')
  const [key, setKey] = useState(() => crypto.randomUUID())
  const add = useCrmMutation(
    () => apiPost(`/crm-contacts/${contactId}/notes`, { body, opportunityId }, { idempotencyKey: key }),
    'Nota aggiunta',
    () => { setBody(''); setKey(crypto.randomUUID()) },
  )
  return (
    <form className="mt-4 rounded-[12px] border bg-card p-3 focus-within:ring-2 focus-within:ring-ring/40" onSubmit={(e) => { e.preventDefault(); add.mutate(undefined) }}>
      <label htmlFor="opp-note" className="sr-only">Nuova nota</label>
      <textarea id="opp-note" className="min-h-12 w-full resize-y bg-transparent text-[13px] text-title outline-none placeholder:text-subtle"
        placeholder="Esito della chiamata, cosa chiede, quando richiamare…" value={body} onChange={(e) => setBody(e.target.value)} maxLength={10000} />
      <div className="flex justify-end">
        <Button type="submit" size="sm" disabled={!body.trim() || add.isPending}>{add.isPending ? 'Salvataggio…' : 'Aggiungi nota'}</Button>
      </div>
    </form>
  )
}

function NoteItem({ n, opportunityId }: { n: CrmNote; opportunityId: number }) {
  const who = n.author ? n.author.name : n.source === 'WebsiteForm' ? 'Modulo del sito' : n.source === 'ActiveCampaign' ? 'ActiveCampaign' : 'Sistema'
  return (
    <FeedEntry icon={<RiChat3Line />} color="#8b5cf6" at={<time dateTime={n.createdAt}>{formatDateTime(n.createdAt)}</time>}
      head={<>
        <strong className="font-medium text-title">{who}</strong> {n.author && noteSource[n.source] ? `${noteSource[n.source]} ` : ''}ha scritto una nota
        {n.editedAt && ' · modificata'}
        {n.opportunityId !== null && n.opportunityId !== opportunityId && <> · <Link to={`/vendite/${n.opportunityId}`}>OP-{n.opportunityId}</Link></>}
      </>}>
      <FeedBox>{n.body}</FeedBox>
    </FeedEntry>
  )
}

const eventStyle: Record<string, { icon: ReactNode; color: string }> = {
  Created: { icon: <RiLayoutGridLine />, color: '#8496ab' },
  StageChanged: { icon: <RiFilter3Line />, color: '#2c6bff' },
  Reopened: { icon: <RiFilter3Line />, color: '#2c6bff' },
  Won: { icon: <RiFilter3Line />, color: '#1f9d6b' },
  Lost: { icon: <RiFilter3Line />, color: '#d93c4a' },
  AutoClosed: { icon: <RiFilter3Line />, color: '#d93c4a' },
  Assigned: { icon: <RiUserStarLine />, color: '#8496ab' },
  InactivityWarning: { icon: <RiTimeLine />, color: '#f0a020' },
  EmailSent: { icon: <RiMailLine />, color: '#2c6bff' },
  Merged: { icon: <RiCheckboxLine />, color: '#f0a020' },
}
const stageEvents = new Set(['StageChanged', 'Reopened', 'Won', 'Lost', 'AutoClosed'])

function EventItem({ e }: { e: OpportunityEvent }) {
  const style = eventStyle[e.kind] ?? { icon: <RiTimeLine />, color: '#8496ab' }
  const isStage = stageEvents.has(e.kind)
  return (
    <FeedEntry icon={style.icon} color={style.color} at={<time dateTime={e.at}>{formatDateTime(e.at)}</time>}
      head={<>
        {e.staff && <strong className="font-medium text-title">{e.staff.name} </strong>}
        {isStage && e.staff ? 'ha cambiato fase' : <span className="font-medium text-title">{eventLabels[e.kind] ?? e.kind}</span>}
        {!isStage && (e.fromValue || e.toValue) && <>: <span className="text-title">{[e.fromValue, e.toValue].filter(Boolean).join(' → ')}</span></>}
        {e.detail && <> · {e.detail}</>}
      </>}>
      {isStage && (e.fromValue || e.toValue) && (
        <div className="flex flex-wrap items-center gap-2">
          {e.fromValue && <StatusChip>{e.fromValue}</StatusChip>}
          {e.fromValue && e.toValue && <RiArrowRightLine className="size-3.5 text-subtle" aria-label="diventa" />}
          {e.toValue && <StatusChip tone="primary">{e.toValue}</StatusChip>}
        </div>
      )}
    </FeedEntry>
  )
}
