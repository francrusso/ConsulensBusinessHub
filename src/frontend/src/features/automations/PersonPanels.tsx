import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { StatusChip } from '@/components/common/PageHeader'
import { useCan } from '@/features/auth/useCurrentUser'
import { apiGet, errorMessage } from '@/lib/api'
import { type RunView, formatDateTime, runStateLabels } from './api'

/** Who the panels are about: a Platform customer, a sales contact, or an opportunity (with its contact). */
export type PersonRef = { customerId?: number; contactId?: number; opportunityId?: number }

type Booking = { id: number; eventTypeName: string; inviteeEmail: string; inviteeName: string | null; startAt: string; endAt: string; state: 'Scheduled' | 'Canceled' | 'NoShow'; canceledAt: string | null }

const bookingLabels = { Scheduled: 'Prenotata', Canceled: 'Annullata', NoShow: 'Non svolta' } as const

function query(person: PersonRef) {
  const p = new URLSearchParams()
  if (person.opportunityId) p.set('opportunityId', String(person.opportunityId))
  else if (person.customerId) p.set('customerId', String(person.customerId))
  else if (person.contactId) p.set('contactId', String(person.contactId))
  return p.toString()
}

function Wrapper({ title, heading, children }: { title: string; heading: 'h2' | 'h3'; children: ReactNode }) {
  const H = heading
  return (
    <section className={heading === 'h2' ? 'border-b px-5 py-5' : 'border-b px-5 py-4'} aria-label={title}>
      <H className={`mb-3 ${heading === 'h2' ? 'text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase' : 'text-[15px] font-medium text-title'}`}>{title}</H>
      {children}
    </section>
  )
}

/** Automations that ran or are waiting for this person (REQ-AUT-011): shown only to who can see automations. */
export function PersonAutomations({ person, heading = 'h2' }: { person: PersonRef; heading?: 'h2' | 'h3' }) {
  const canSee = useCan('automations.read')
  const q = query(person)
  const runs = useQuery({
    queryKey: ['automations', 'person', q], enabled: canSee && q.length > 0,
    queryFn: ({ signal }) => apiGet<RunView[]>(`/automation-runs?${q}`, signal),
  })
  if (!canSee) return null
  const items = runs.data ?? []
  return (
    <Wrapper title="Automazioni" heading={heading}>
      {runs.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
        : runs.isError ? <p role="alert" className="text-sm text-danger-foreground">{errorMessage(runs.error)}</p>
          : items.length === 0 ? <p className="text-sm text-muted-foreground">Nessuna automazione per questa persona.</p>
            : (
              <ul className="flex flex-col gap-2 text-sm">
                {items.slice(0, 20).map((r) => (
                  <li key={r.id} className="flex flex-wrap items-center gap-x-3 gap-y-0.5">
                    <Link to={`/automazioni/${r.automationId}`} className="font-medium text-secondary">{r.automationName}</Link>
                    <span className="text-muted-foreground">{formatDateTime(r.startedAt)}</span>
                    {r.state === 'Waiting' && r.waitingUntil && <span className="text-muted-foreground">fino al {formatDateTime(r.waitingUntil)}</span>}
                    {r.error && <span className="text-danger-foreground">{r.error}</span>}
                    <span className="ml-auto">
                      <StatusChip tone={r.state === 'Completed' ? 'success' : r.state === 'Failed' ? 'danger' : r.state === 'Cancelled' ? 'neutral' : 'primary'}>
                        {runStateLabels[r.state]}
                      </StatusChip>
                    </span>
                  </li>
                ))}
              </ul>
            )}
    </Wrapper>
  )
}

/** Calls booked with Calendly (REQ-AUT-008). The opportunity uses its contact. */
export function PersonCalls({ customerId, contactId, heading = 'h2' }: { customerId?: number; contactId?: number; heading?: 'h2' | 'h3' }) {
  const q = customerId ? `customerId=${customerId}` : contactId ? `contactId=${contactId}` : ''
  const calls = useQuery({
    queryKey: ['calendly', q], enabled: q.length > 0,
    queryFn: ({ signal }) => apiGet<Booking[]>(`/calendly-bookings?${q}`, signal),
  })
  // Without the permission to see the person the request is refused: the panel is simply not shown.
  if (calls.isError || (calls.isSuccess && calls.data.length === 0)) return null
  return (
    <Wrapper title="Call prenotate" heading={heading}>
      {calls.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p> : (
        <ul className="flex flex-col gap-2 text-sm">
          {calls.data.slice(0, 20).map((b) => (
            <li key={b.id} className="flex flex-wrap items-center gap-x-3 gap-y-0.5">
              <span className="font-medium text-title">{b.eventTypeName}</span>
              <span className="text-muted-foreground">{formatDateTime(b.startAt)}</span>
              <span className="ml-auto">
                <StatusChip tone={b.state === 'Scheduled' ? 'primary' : b.state === 'NoShow' ? 'warning' : 'neutral'}>{bookingLabels[b.state]}</StatusChip>
              </span>
            </li>
          ))}
        </ul>
      )}
    </Wrapper>
  )
}
