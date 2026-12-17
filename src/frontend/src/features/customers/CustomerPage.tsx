import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { RiAddLine, RiChat3Line, RiExternalLinkLine, RiFolderLine, RiLoginBoxLine, RiMailLine, RiPhoneLine, RiSafe2Line, RiTimeLine } from '@remixicon/react'
import { ListMessage, PageHeader, StatusChip, Tag } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { formatDateTime } from '@/features/admin/api'
import { useCan } from '@/features/auth/useCurrentUser'
import { NewCaseDialog } from '@/features/cases/CasesPage'
import { DirectEmails } from '@/features/email/DirectEmails'
import { slaLabel, slaTone, useCaseTypes, useCustomerCases } from '@/features/cases/api'
import { NewTaskDialog } from '@/features/tasks/NewTaskDialog'
import { TaskRow } from '@/features/tasks/TasksPage'
import { useTasks } from '@/features/tasks/api'
import { errorMessage } from '@/lib/api'
import { PersonAutomations, PersonCalls } from '@/features/automations/PersonPanels'
import { CustomerTime } from '@/features/time/CustomerTime'
import { Avatar } from './Avatar'
import { CustomerCommerce } from './CustomerCommerce'
import { CollapsiblePanel, FeedBox, IconLine, InfoGrid } from './DetailPanels'
import { Timeline } from './Timeline'
import { useTimeline } from './timelineApi'
import { customerName, formatDate, useCustomerCommerce, useCustomerHeader, useCustomerLinks, useCustomerTaxProfile } from './api'

const addButton = 'inline-flex h-7 items-center gap-1 rounded-[8px] px-2 text-[12px] font-medium text-primary hover:bg-[#e2edfc]'

/** Cases of the customer (REQ-PRA-008): the open ones first, then the closed ones as history. */
function CustomerCases({ customerId, name }: { customerId: number; name: string }) {
  const canWrite = useCan('cases.write')
  const cases = useCustomerCases(customerId)
  const types = useCaseTypes()
  const [creating, setCreating] = useState(false)
  const [showClosed, setShowClosed] = useState(false)
  const items = cases.data ?? []
  const open = items.filter((c) => !c.closedAt)
  const closed = items.filter((c) => c.closedAt)
  // REQ-ATV-003: the latest activation says where the customer is, from the won sale to "Operativo".
  // One activation type per regime (D-162): Activation (forfettario), ActivationSemplificato, ActivationOrdinario.
  const activationTypes = new Set((types.data ?? []).filter((t) => t.code.startsWith('Activation')).map((t) => t.id))
  const activation = items.filter((c) => activationTypes.has(c.caseTypeId)).sort((a, b) => b.openedAt.localeCompare(a.openedAt))[0]
  const row = (c: (typeof items)[number]) => (
    <li key={c.id}>
      <Link to={`/pratiche/${c.id}`} className="flex flex-wrap items-center gap-x-2 gap-y-1 rounded-[10px] px-2 py-2 no-underline hover:bg-[#f5f9ff]">
        <span className="text-[12px] text-subtle tabular-nums">{c.number}</span>
        <span className="text-[13px] font-medium text-title">{c.serviceName}{c.taxYear ? ` ${c.taxYear}` : ''}</span>
        <StatusChip tone={c.closedAt ? 'success' : 'primary'}>{c.stageName}</StatusChip>
        {c.sla && c.sla.state !== 'Ok' && <StatusChip tone={slaTone(c.sla)}>{slaLabel(c.sla)}</StatusChip>}
        <span className="w-full text-[12px] text-muted-foreground">
          {c.closedAt ? `evasa il ${formatDate(c.closedAt)}` : `aperta il ${formatDate(c.openedAt)}`}{c.microTeam && ` · ${c.microTeam.name}`}
        </span>
      </Link>
    </li>
  )
  return (
    <CollapsiblePanel title="Pratiche" count={cases.data ? open.length : undefined} defaultOpen={false} aside={canWrite && types.data && (
      <button type="button" className={addButton} onClick={() => setCreating(true)}><RiAddLine className="size-4" aria-hidden /> Nuova pratica</button>
    )}>
      {cases.isPending ? <p className="text-[13px] text-muted-foreground">Caricamento…</p>
        : cases.isError ? <p role="alert" className="text-[13px] text-danger-foreground">{errorMessage(cases.error)}</p>
          : (
            <>
              {activation && (
                <p className="mb-2 flex flex-wrap items-center gap-2 text-[13px]">
                  <span className="text-muted-foreground">{activation.typeName}</span>
                  <Link to={`/pratiche/${activation.id}`}>
                    <StatusChip tone={activation.closedAt ? 'success' : 'warning'}>{activation.closedAt ? 'Operativo' : activation.stageName}</StatusChip>
                  </Link>
                  {!activation.closedAt && <span className="text-[12px] text-muted-foreground">dal {formatDate(activation.stageEnteredAt)}</span>}
                </p>
              )}
              {open.length === 0 && <p className="text-[13px] text-muted-foreground">Nessuna pratica aperta.</p>}
              {open.length > 0 && <ul className="-mx-2 grid">{open.map(row)}</ul>}
              {closed.length > 0 && (
                <>
                  <button type="button" className="mt-2 text-[12px] font-medium text-primary hover:underline" onClick={() => setShowClosed((v) => !v)}>
                    {showClosed ? 'Nascondi le pratiche evase' : `Mostra le pratiche evase (${closed.length})`}
                  </button>
                  {showClosed && <ul className="-mx-2 mt-1 grid">{closed.map(row)}</ul>}
                </>
              )}
            </>
          )}
      {creating && types.data && <NewCaseDialog types={types.data} customer={{ customerId, name }} onClose={() => setCreating(false)} />}
    </CollapsiblePanel>
  )
}

/** Open tasks of the customer (REQ-ATT-001): whatever their link, case, ticket or none. */
function CustomerTasks({ customerId, name }: { customerId: number; name: string }) {
  const canWrite = useCan('tasks.write')
  const tasks = useTasks({ assignee: 'anyone', status: 'open', customerId })
  const [creating, setCreating] = useState(false)
  const items = tasks.data?.items ?? []
  return (
    <CollapsiblePanel title="Attività" count={tasks.data ? items.length : undefined} defaultOpen={false} bodyClassName="pb-3" aside={canWrite && (
      <button type="button" className={addButton} onClick={() => setCreating(true)}><RiAddLine className="size-4" aria-hidden /> Nuova attività</button>
    )}>
      {tasks.isPending ? <p className="px-[22px] text-[13px] text-muted-foreground">Caricamento…</p>
        : tasks.isError ? <p role="alert" className="px-[22px] text-[13px] text-danger-foreground">{errorMessage(tasks.error)}</p>
          : items.length === 0 ? <p className="px-[22px] text-[13px] text-muted-foreground">Nessuna attività da fare.</p>
            : <ul className="border-t border-line">{items.map((t) => <TaskRow key={t.id} task={t} />)}</ul>}
      {creating && <NewTaskDialog customer={{ customerId, name }} onClose={() => setCreating(false)} />}
    </CollapsiblePanel>
  )
}

/** "Ultime note": the newest note of the timeline, so it is read before anything else. */
function LatestNote({ customerId }: { customerId: number }) {
  const notes = useTimeline(customerId, 'note')
  const latest = notes.data?.pages.flatMap((p) => p.items).find((i) => i.type === 'Note' && !i.note.deletedAt)
  if (!latest || latest.type !== 'Note') return null
  return (
    <section aria-label="Ultime note" className="rounded-2xl border bg-card px-[22px] py-4">
      <h2 className="mb-2 flex items-center gap-2 text-[15px] font-medium text-title">
        <RiChat3Line className="size-4 text-primary" aria-hidden /> Ultime note
      </h2>
      <div className="mb-2 flex items-baseline gap-2 text-[12px] text-muted-foreground">
        <span className="flex-1">{latest.note.author?.name ?? (latest.note.source === 'ActiveCampaign' ? 'ActiveCampaign' : '—')}</span>
        <time dateTime={latest.at} className="text-[11px] text-subtle">{formatDateTime(latest.at)}</time>
      </div>
      <FeedBox>{latest.note.body}</FeedBox>
    </section>
  )
}

/** Scheda cliente (REQ-CLI-001, 002, D-030): header and tax profile from the Platform. Each opening is logged. */
export function CustomerPage() {
  const id = Number(useParams().customerId)
  const header = useCustomerHeader(id)
  const tax = useCustomerTaxProfile(id)
  const links = useCustomerLinks(id)
  const commerce = useCustomerCommerce(id)
  const c = header.data
  const canCases = useCan('cases.read')
  const canTasks = useCan('tasks.read')
  const back = { to: '/clienti', label: 'Clienti' }

  if (!Number.isInteger(id)) return <><PageHeader standalone back={back} title="Cliente" /><ListMessage error>Indirizzo del cliente non valido.</ListMessage></>
  if (header.isPending) return <><PageHeader standalone back={back} title="Cliente" /><ListMessage>Caricamento…</ListMessage></>
  if (header.isError || !c) return <><PageHeader standalone back={back} title="Cliente" /><ListMessage error>{errorMessage(header.error)}</ListMessage></>

  const name = customerName(c)
  const t = tax.data
  const commerceCount = commerce.data ? commerce.data.subscriptions.length + commerce.data.orders.length : undefined

  return (
    <>
      <PageHeader standalone back={back} title={name} />
      <div className="grid items-start gap-3 lg:grid-cols-[minmax(300px,380px)_1fr]">
        <div className="flex min-w-0 flex-col gap-3">
          <section aria-label="Cliente" className="rounded-2xl border bg-card px-[22px] py-5">
            <div className="flex items-center gap-4">
              <Avatar name={name} size={56} color="#f97316" />
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2">
                  <h2 className="text-[20px] leading-7 font-medium text-title">{name}</h2>
                  <StatusChip tone={c.isDisabled ? 'danger' : 'success'}>{c.isDisabled ? 'Disattivato' : 'Attivo'}</StatusChip>
                </div>
                {(c.businessName || t?.legalFormLabel) && (
                  <p className="text-[12px] text-muted-foreground">{[c.businessName, t?.legalFormLabel].filter(Boolean).join(' · ')}</p>
                )}
              </div>
            </div>
            <ul className="mt-4 flex flex-col gap-2">
              <IconLine icon={<RiTimeLine />}>Cliente dal {formatDate(c.acquiredAt)}</IconLine>
              <IconLine icon={<RiLoginBoxLine />}>Accesso alla Piattaforma {formatDateTime(c.lastLoginAt)}</IconLine>
              {c.email && <IconLine icon={<RiMailLine />}><a href={`mailto:${c.email}`} className="text-foreground hover:text-primary">{c.email}</a></IconLine>}
              {c.phone && <IconLine icon={<RiPhoneLine />}><a href={`tel:${c.phone}`} className="text-foreground hover:text-primary">{c.phone}</a></IconLine>}
            </ul>
            <div className="mt-4 flex flex-wrap gap-1.5">
              {t?.accountingRegimeLabel && <Tag>{t.accountingRegimeLabel}</Tag>}
              {t?.legalFormLabel && <Tag>{t.legalFormLabel}</Tag>}
              <Tag>Codice {c.customerId}</Tag>
            </div>
            {!!links.data?.length && (
              <nav aria-label="Collegamenti rapidi" className="mt-4 flex flex-wrap gap-2">
                {links.data.map((l) => (
                  <Button key={l.kind} asChild variant="outline" size="sm">
                    <a href={l.url} target="_blank" rel="noopener noreferrer">
                      {l.label} <RiExternalLinkLine aria-hidden />
                      <span className="sr-only">(si apre in una nuova scheda)</span>
                    </a>
                  </Button>
                ))}
              </nav>
            )}
          </section>
          <LatestNote customerId={id} />
          <CollapsiblePanel title="Anagrafica e assegnazione">
            <InfoGrid items={[
              ['Codice fiscale', c.taxCode],
              ['Partita IVA', c.vatNumber],
              ['Commercialista', c.advisor?.name ?? <span className="text-[#c2410c]">Non assegnato</span>],
              ['Micro team', c.advisor ? c.microTeam?.name ?? 'Nessun micro team attivo nel Hub' : null],
              ['Tax analyst', c.microTeam ? (c.microTeam.taxAnalysts.length ? c.microTeam.taxAnalysts.map((p) => p.name).join(', ') : 'Nessuno') : null],
              ['Codice cliente', c.customerId],
              ...(c.advisor ? [['Assegnato dal', formatDate(c.advisor.assignedAt)] as [string, ReactNode]] : []),
              ['Denominazione', c.businessName],
            ]} />
          </CollapsiblePanel>
          <CollapsiblePanel title="Profilo fiscale">
            {tax.isPending ? <p className="text-[13px] text-muted-foreground">Caricamento…</p>
              : tax.isError ? <p role="alert" className="text-[13px] text-danger-foreground">{errorMessage(tax.error)}</p>
                : (
                  <div className="flex flex-col gap-3">
                    <div className="flex gap-3 rounded-[12px] border px-3.5 py-3">
                      <span aria-hidden className="flex size-9 shrink-0 items-center justify-center rounded-[10px] bg-[#f97316] text-white"><RiFolderLine className="size-4" /></span>
                      <div className="min-w-0">
                        <div className="text-[14px] font-medium text-title">{tax.data.accountingRegimeLabel ?? 'Regime non indicato'}</div>
                        <div className="text-[12px] text-muted-foreground">
                          {[tax.data.primaryAtecoCode && `ATECO ${tax.data.primaryAtecoCode}${tax.data.primaryAtecoDescription ? ` — ${tax.data.primaryAtecoDescription}` : ''}`, tax.data.pensionFund]
                            .filter(Boolean).join(' · ') || 'ATECO non indicato'}
                        </div>
                      </div>
                    </div>
                    <InfoGrid items={[
                      ['Forma giuridica', tax.data.legalFormLabel],
                      ['Inizio attività', formatDate(tax.data.activityStartDate)],
                      ['Regime IVA', tax.data.vatRegime],
                    ]} />
                    {tax.data.delegations.length === 0 ? (
                      <div className="flex items-center gap-3 rounded-[12px] border px-3.5 py-3">
                        <span aria-hidden className="flex size-9 shrink-0 items-center justify-center rounded-[10px] bg-[#8496ab] text-white"><RiSafe2Line className="size-4" /></span>
                        <span className="flex-1 text-[13px] text-title">Cassetto fiscale</span>
                        <StatusChip tone="danger">Nessuna delega valida</StatusChip>
                      </div>
                    ) : tax.data.delegations.map((d) => (
                      <div key={d.delegationId} className="flex items-center gap-3 rounded-[12px] border px-3.5 py-3">
                        <span aria-hidden className={`flex size-9 shrink-0 items-center justify-center rounded-[10px] text-white ${d.isActive ? 'bg-[#1f9d6b]' : 'bg-[#8496ab]'}`}>
                          <RiSafe2Line className="size-4" />
                        </span>
                        <div className="min-w-0 flex-1">
                          <div className="text-[14px] font-medium text-title">{d.type ?? 'Delega'}</div>
                          <div className="text-[12px] text-muted-foreground">Delega dal {formatDate(d.startDate)} al {formatDate(d.endDate)}</div>
                        </div>
                        <StatusChip tone={d.isActive ? 'success' : 'neutral'}>{d.status ?? (d.isActive ? 'Delega valida' : 'Non valida')}</StatusChip>
                      </div>
                    ))}
                  </div>
                )}
          </CollapsiblePanel>
          {canCases && <CustomerCases customerId={id} name={name} />}
          {canTasks && <CustomerTasks customerId={id} name={name} />}
          <CollapsiblePanel title="Abbonamento e acquisti" count={commerceCount} defaultOpen={false}>
            <CustomerCommerce customerId={id} />
          </CollapsiblePanel>
          {canTasks && <CustomerTime customerId={id} />}
          <PersonCalls customerId={id} />
          <PersonAutomations person={{ customerId: id }} />
          <DirectEmails link={{ customerId: id }} defaultTo={c.email} />
        </div>
        <Timeline customerId={id} />
      </div>
    </>
  )
}
