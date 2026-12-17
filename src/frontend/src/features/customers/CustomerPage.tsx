import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { RiAddLine, RiArrowLeftLine, RiExternalLinkLine } from '@remixicon/react'
import { ListMessage, PageHeader, StatusChip } from '@/components/common/PageHeader'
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
import { CustomerCommerce } from './CustomerCommerce'
import { Timeline } from './Timeline'
import { CustomerTime } from '@/features/time/CustomerTime'
import { customerName, formatDate, useCustomerHeader, useCustomerLinks, useCustomerTaxProfile } from './api'

function Section({ title, children, aside }: { title: string; children: ReactNode; aside?: ReactNode }) {
  return (
    <section className="border-b px-5 py-5" aria-label={title}>
      <div className="mb-3 flex items-center gap-2">
        <h2 className="text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase">{title}</h2>
        {aside}
      </div>
      {children}
    </section>
  )
}

function Fields({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className="grid gap-x-8 gap-y-3 sm:grid-cols-2 xl:grid-cols-3">
      {items.map(([label, value]) => (
        <div key={label} className="min-w-0">
          <dt className="text-[13px] text-muted-foreground">{label}</dt>
          <dd className="text-[15px] break-words text-title">{value ?? '—'}</dd>
        </div>
      ))}
    </dl>
  )
}

const addButton = 'inline-flex h-7 items-center gap-1 rounded-[6px] px-2 text-[13px] text-primary hover:bg-[#e2edfc]'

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
      <Link to={`/pratiche/${c.id}`} className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-[7px] px-2 py-2 hover:bg-[#f3f7fc]">
        <span className="text-[13px] text-muted-foreground tabular-nums">{c.number}</span>
        <span className="text-[15px] text-title">{c.serviceName}{c.taxYear ? ` ${c.taxYear}` : ''}</span>
        <StatusChip tone={c.closedAt ? 'success' : 'primary'}>{c.stageName}</StatusChip>
        {c.sla && c.sla.state !== 'Ok' && <StatusChip tone={slaTone(c.sla)}>{slaLabel(c.sla)}</StatusChip>}
        <span className="ml-auto text-[13px] text-muted-foreground">
          {c.closedAt ? `evasa il ${formatDate(c.closedAt)}` : `aperta il ${formatDate(c.openedAt)}`}{c.microTeam && ` · ${c.microTeam.name}`}
        </span>
      </Link>
    </li>
  )
  return (
    <Section title="Pratiche" aside={canWrite && types.data && (
      <button type="button" className={addButton} onClick={() => setCreating(true)}><RiAddLine className="size-4" aria-hidden /> Nuova pratica</button>
    )}>
      {cases.isPending ? <p className="text-[15px] text-muted-foreground">Caricamento…</p>
        : cases.isError ? <p className="text-[15px] text-destructive">{errorMessage(cases.error)}</p>
          : (
            <>
              {activation && (
                <p className="mb-2 flex flex-wrap items-center gap-2 text-[15px]">
                  <span className="text-muted-foreground">{activation.typeName}</span>
                  <Link to={`/pratiche/${activation.id}`}>
                    <StatusChip tone={activation.closedAt ? 'success' : 'warning'}>{activation.closedAt ? 'Operativo' : activation.stageName}</StatusChip>
                  </Link>
                  {!activation.closedAt && <span className="text-[13px] text-muted-foreground">dal {formatDate(activation.stageEnteredAt)}</span>}
                </p>
              )}
              {open.length === 0 && <p className="text-[15px] text-muted-foreground">Nessuna pratica aperta.</p>}
              {open.length > 0 && <ul className="-mx-2 grid">{open.map(row)}</ul>}
              {closed.length > 0 && (
                <>
                  <button type="button" className="mt-2 text-[13px] text-primary hover:underline" onClick={() => setShowClosed((v) => !v)}>
                    {showClosed ? 'Nascondi le pratiche evase' : `Mostra le pratiche evase (${closed.length})`}
                  </button>
                  {showClosed && <ul className="-mx-2 mt-1 grid">{closed.map(row)}</ul>}
                </>
              )}
            </>
          )}
      {creating && types.data && <NewCaseDialog types={types.data} customer={{ customerId, name }} onClose={() => setCreating(false)} />}
    </Section>
  )
}

/** Open tasks of the customer (REQ-ATT-001): whatever their link, case, ticket or none. */
function CustomerTasks({ customerId, name }: { customerId: number; name: string }) {
  const canWrite = useCan('tasks.write')
  const tasks = useTasks({ assignee: 'anyone', status: 'open', customerId })
  const [creating, setCreating] = useState(false)
  const items = tasks.data?.items ?? []
  return (
    <Section title="Attività" aside={canWrite && (
      <button type="button" className={addButton} onClick={() => setCreating(true)}><RiAddLine className="size-4" aria-hidden /> Nuova attività</button>
    )}>
      {tasks.isPending ? <p className="text-[15px] text-muted-foreground">Caricamento…</p>
        : tasks.isError ? <p className="text-[15px] text-destructive">{errorMessage(tasks.error)}</p>
          : items.length === 0 ? <p className="text-[15px] text-muted-foreground">Nessuna attività da fare.</p>
            : <ul className="-mx-5 border-t">{items.map((t) => <TaskRow key={t.id} task={t} />)}</ul>}
      {creating && <NewTaskDialog customer={{ customerId, name }} onClose={() => setCreating(false)} />}
    </Section>
  )
}

/** Scheda cliente (REQ-CLI-001, 002, D-030): header and tax profile from the Platform. Each opening is logged. */
export function CustomerPage() {
  const id = Number(useParams().customerId)
  const header = useCustomerHeader(id)
  const tax = useCustomerTaxProfile(id)
  const links = useCustomerLinks(id)
  const c = header.data
  const canCases = useCan('cases.read')
  const canTasks = useCan('tasks.read')

  if (!Number.isInteger(id)) return <ListMessage error>Indirizzo del cliente non valido.</ListMessage>

  return (
    <>
      <PageHeader
        title={c ? customerName(c) : 'Cliente'}
        actions={(
          <Link to="/clienti" className="inline-flex h-10 items-center gap-1.5 rounded-[7px] px-3 text-[14px] text-primary hover:bg-[#e2edfc]">
            <RiArrowLeftLine className="size-4" aria-hidden /> Clienti
          </Link>
        )}
      />
      {header.isPending ? <ListMessage>Caricamento…</ListMessage>
        : header.isError ? <ListMessage error>{errorMessage(header.error)}</ListMessage>
          : c && (
            <>
              <Section title="Anagrafica" aside={<StatusChip tone={c.isDisabled ? 'danger' : 'success'}>{c.isDisabled ? 'Account disattivato' : 'Account attivo'}</StatusChip>}>
                <Fields items={[
                  ['Denominazione', c.businessName],
                  ['Email', c.email && <a className="text-primary hover:underline" href={`mailto:${c.email}`}>{c.email}</a>],
                  ['Telefono', c.phone],
                  ['Codice fiscale', c.taxCode],
                  ['Partita IVA', c.vatNumber],
                  ['Cliente dal', formatDate(c.acquiredAt)],
                  ['Ultimo accesso alla Piattaforma', formatDateTime(c.lastLoginAt)],
                  ['Codice cliente', c.customerId],
                ]} />
              </Section>
              {!!links.data?.length && (
                <nav aria-label="Collegamenti rapidi" className="flex flex-wrap gap-2 border-b px-5 py-3">
                  {links.data.map((l) => (
                    <a key={l.kind} href={l.url} target="_blank" rel="noopener noreferrer"
                      className="inline-flex h-8 items-center gap-1.5 rounded-[7px] bg-[#e2edfc] px-3 text-[13px] text-primary hover:bg-[#cfdef6]">
                      {l.label} <RiExternalLinkLine className="size-3.5" aria-hidden />
                      <span className="sr-only">(si apre in una nuova scheda)</span>
                    </a>
                  ))}
                </nav>
              )}
              <Section title="Commercialista e micro team">
                {c.advisor ? (
                  <Fields items={[
                    ['Commercialista', c.advisor.name],
                    ['Assegnato dal', formatDate(c.advisor.assignedAt)],
                    ['Micro team', c.microTeam?.name ?? <span className="text-muted-foreground">Nessun micro team attivo nel Hub</span>],
                    ['Tax analyst', c.microTeam
                      ? (c.microTeam.taxAnalysts.length ? c.microTeam.taxAnalysts.map((p) => p.name).join(', ') : 'Nessuno')
                      : '—'],
                  ]} />
                ) : <p className="text-[15px] text-muted-foreground">Nessun commercialista assegnato nella Piattaforma.</p>}
              </Section>
              <Section title="Profilo fiscale" aside={tax.data && (
                <StatusChip tone={tax.data.hasActiveDelegation ? 'success' : 'danger'}>
                  {tax.data.hasActiveDelegation ? 'Delega valida' : 'Nessuna delega valida'}
                </StatusChip>
              )}>
                {tax.isPending ? <p className="text-muted-foreground">Caricamento…</p>
                  : tax.isError ? <p role="alert" className="text-danger-foreground">{errorMessage(tax.error)}</p>
                    : (
                      <>
                        <Fields items={[
                          ['Regime contabile', tax.data.accountingRegimeLabel],
                          ['Forma giuridica', tax.data.legalFormLabel],
                          ['ATECO principale', tax.data.primaryAtecoCode && `${tax.data.primaryAtecoCode}${tax.data.primaryAtecoDescription ? ` — ${tax.data.primaryAtecoDescription}` : ''}`],
                          ['Inizio attività', formatDate(tax.data.activityStartDate)],
                          ['Cassa previdenziale', tax.data.pensionFund],
                          ['Regime IVA', tax.data.vatRegime],
                        ]} />
                        {tax.data.delegations.length > 0 && (
                          <table className="mt-5 w-full border-collapse text-[14px]" aria-label="Deleghe">
                            <thead>
                              <tr className="text-left text-[12px] tracking-[.08em] text-[#8496ab] uppercase">
                                <th className="border-b py-2 pr-4 font-medium">Delega</th>
                                <th className="border-b py-2 pr-4 font-medium">Stato</th>
                                <th className="border-b py-2 pr-4 font-medium">Dal</th>
                                <th className="border-b py-2 font-medium">Al</th>
                              </tr>
                            </thead>
                            <tbody>
                              {tax.data.delegations.map((d) => (
                                <tr key={d.delegationId}>
                                  <td className="py-2 pr-4 text-title">{d.type ?? '—'}</td>
                                  <td className="py-2 pr-4"><StatusChip tone={d.isActive ? 'success' : 'neutral'}>{d.status ?? (d.isActive ? 'Valida' : 'Non valida')}</StatusChip></td>
                                  <td className="py-2 pr-4 whitespace-nowrap text-foreground">{formatDate(d.startDate)}</td>
                                  <td className="py-2 whitespace-nowrap text-foreground">{formatDate(d.endDate)}</td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        )}
                      </>
                    )}
              </Section>
              <Section title="Abbonamento e acquisti">
                <CustomerCommerce customerId={id} />
              </Section>
              {canCases && <CustomerCases customerId={id} name={customerName(c)} />}
              {canTasks && <CustomerTasks customerId={id} name={customerName(c)} />}
              {canTasks && <CustomerTime customerId={id} />}
              <PersonCalls customerId={id} />
              <PersonAutomations person={{ customerId: id }} />
              <DirectEmails link={{ customerId: id }} defaultTo={c.email} />
              <Timeline customerId={id} />
            </>
          )}
    </>
  )
}
