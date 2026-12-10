import type { ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { RiArrowLeftLine, RiExternalLinkLine } from '@remixicon/react'
import { ListMessage, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { formatDateTime } from '@/features/admin/api'
import { errorMessage } from '@/lib/api'
import { Timeline } from './Timeline'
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

/** Scheda cliente (REQ-CLI-001, 002, D-030): header and tax profile from the Platform. Each opening is logged. */
export function CustomerPage() {
  const id = Number(useParams().customerId)
  const header = useCustomerHeader(id)
  const tax = useCustomerTaxProfile(id)
  const links = useCustomerLinks(id)
  const c = header.data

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
                <p className="text-[15px] text-muted-foreground">
                  Arrivano con le viste di abbonamenti e ordini, dopo che la Piattaforma avrà aggiunto stato e metodo di pagamento degli ordini (D-081).
                </p>
              </Section>
              <Timeline customerId={id} />
            </>
          )}
    </>
  )
}
