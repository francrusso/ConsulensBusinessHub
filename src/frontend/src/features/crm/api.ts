import type { Managed } from '@/components/common/ManagedNotice'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, errorMessage } from '@/lib/api'
import type { Person } from '@/features/cases/api'
import type { TabDot } from '@/components/common/PageHeader'

/** Shapes of /api/v1/opportunities and /api/v1/crm (API_SPECIFICATION "CRM (base Fase 4)", REQ-CRM-001…009). */
export type Stage = 'ToContact' | 'InContact' | 'Won' | 'Lost'
export type LostReason = 'NoAnswer' | 'NotInterested' | 'Price' | 'Competitor' | 'Duplicate' | 'Other'
export type TaxRegime = 'Forfettario' | 'Semplificato' | 'Ordinario' | 'Other'
export type Channel = 'MetaAds' | 'WebsiteForm' | 'Manual' | 'Partner' | 'ActiveCampaign' | 'Other'

export type ContactRef = { id: number; name: string; email: string; phone: string | null; customerId: number | null }
export type Opportunity = {
  id: number
  number: string
  contact: ContactRef
  stage: Stage
  lostReason: LostReason | null
  lostNote: string | null
  taxRegime: TaxRegime | null
  source: { channel: Channel; campaign: string | null; adSet: string | null; ad: string | null; form: string | null }
  owner: Person | null
  value: number | null
  openedAt: string
  stageEnteredAt: string
  lastActivityAt: string
  inactiveDays: number
  closedAt: string | null
  wonCustomerId: number | null
  activationCaseId: number | null
  version: number
} & Managed
export type Contact = {
  id: number; email: string; firstName: string | null; lastName: string | null; phone: string | null; customerId: number | null; customerName: string | null
  marketingConsent: boolean; marketingConsentAt: string | null; marketingConsentSource: string | null; unsubscribedAt: string | null; createdAt: string; version: number
} & Managed
export type OpportunityDetail = { opportunity: Opportunity; contact: Contact; otherOpportunities: Opportunity[]; createdBy: Person | null }
export type Board = { columns: { stage: Stage; items: Opportunity[]; total: number }[] }
export type OpportunityEvent = { id: number; at: string; kind: string; fromValue: string | null; toValue: string | null; staff: Person | null; detail: string | null }
export type CrmNote = {
  id: string; contactId: number; opportunityId: number | null; body: string; author: Person | null; source: 'Hub' | 'ActiveCampaign' | 'WebsiteForm'
  mentions: Person[]; createdAt: string; editedAt: string | null; version: number
} & Managed
export type SalesRep = { staffUserId: string; name: string; isActive: boolean; awayFrom: string | null; awayTo: string | null; sortOrder: number; availableToday: boolean }
export type CountBy = { key: string; label: string; count: number }
export type Stats = {
  from: string; to: string; newLeads: number; newBySource: CountBy[]; newByCampaign: CountBy[]; newByOwner: CountBy[]
  wonByOwner: CountBy[]; lostByOwner: CountBy[]; lostByReason: CountBy[]
}

/** `owner`: anyone, me, unassigned or the id of a salesperson. */
export type Filters = { owner: 'anyone' | 'me' | 'unassigned' | (string & {}); regime?: TaxRegime; channel?: Channel; q?: string }

export const crmKeys = {
  all: ['crm'] as const,
  board: (f: Filters) => ['crm', 'board', f] as const,
  list: (params: string) => ['crm', 'list', params] as const,
  detail: (id: number) => ['crm', id] as const,
  events: (id: number) => ['crm', id, 'events'] as const,
  notes: (contactId: number) => ['crm', 'notes', contactId] as const,
  reps: ['crm', 'reps'] as const,
  stats: (from: string, to: string) => ['crm', 'stats', from, to] as const,
}

function params(f: Filters) {
  const p = new URLSearchParams()
  if (f.owner !== 'anyone') p.set('owner', f.owner)
  if (f.regime) p.set('regime', f.regime)
  if (f.channel) p.set('channel', f.channel)
  if (f.q?.trim()) p.set('q', f.q.trim())
  return p
}

export const useBoard = (f: Filters) =>
  useQuery({ queryKey: crmKeys.board(f), queryFn: ({ signal }) => apiGet<Board>(`/opportunities/board?${params(f)}`, signal), refetchInterval: 60_000 })

export function useOpportunities(f: Filters, stage: 'open' | 'closed' | 'all' | Stage) {
  const p = params(f)
  p.set('stage', stage)
  p.set('limit', '200')
  return useQuery({ queryKey: crmKeys.list(p.toString()), queryFn: ({ signal }) => apiGet<{ items: Opportunity[]; nextCursor: string | null }>(`/opportunities?${p}`, signal) })
}

export const useOpportunity = (id: number) =>
  useQuery({ queryKey: crmKeys.detail(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<OpportunityDetail>(`/opportunities/${id}`, signal) })

export const useOpportunityEvents = (id: number) =>
  useQuery({ queryKey: crmKeys.events(id), queryFn: ({ signal }) => apiGet<{ items: OpportunityEvent[] }>(`/opportunities/${id}/events`, signal) })

export const useCrmNotes = (contactId: number) =>
  useQuery({ queryKey: crmKeys.notes(contactId), queryFn: ({ signal }) => apiGet<CrmNote[]>(`/crm-contacts/${contactId}/notes`, signal) })

export const useSalesReps = () => useQuery({ queryKey: crmKeys.reps, queryFn: ({ signal }) => apiGet<SalesRep[]>('/crm/sales-reps', signal) })

export const useCrmStats = (from: string, to: string) =>
  useQuery({ queryKey: crmKeys.stats(from, to), queryFn: ({ signal }) => apiGet<Stats>(`/crm/stats?from=${from}&to=${to}`, signal) })

/** A change to sales: refreshes every sales query and the tasks; a 412 reloads before showing the message. */
export function useCrmMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>, success?: string, onDone?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: crmKeys.all })
      await queryClient.invalidateQueries({ queryKey: ['tasks'] })
      if (success) toast.success(success)
      onDone?.(result)
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await queryClient.invalidateQueries({ queryKey: crmKeys.all })
      toast.error(errorMessage(error))
    },
  })
}

export const stageLabels: Record<Stage, string> = { ToContact: 'Da contattare', InContact: 'In contatto', Won: 'Vinta', Lost: 'Persa' }
export const lostReasonLabels: Record<LostReason, string> = {
  NoAnswer: 'Nessuna risposta', NotInterested: 'Non interessato', Price: 'Prezzo', Competitor: 'Scelto un concorrente', Duplicate: 'Doppione', Other: 'Altro',
}
export const regimeLabels: Record<TaxRegime, string> = { Forfettario: 'Forfettario', Semplificato: 'Semplificato', Ordinario: 'Ordinario', Other: 'Altro' }
export const channelLabels: Record<Channel, string> = {
  MetaAds: 'Meta (Facebook/Instagram)', WebsiteForm: 'Modulo del sito', Manual: 'Inserito a mano', Partner: 'Partner',
  ActiveCampaign: 'Da ActiveCampaign', Other: 'Altro',
}
export const eventLabels: Record<string, string> = {
  Created: 'Creata', StageChanged: 'Cambio fase', Assigned: 'Commerciale', Won: 'Vinta', Lost: 'Persa', Reopened: 'Riaperta',
  InactivityWarning: 'Avviso inattività', AutoClosed: 'Chiusa automaticamente', EmailSent: 'Email inviata', Merged: 'Nuova richiesta',
}
export const stageTone = (s: Stage) => (s === 'Won' ? 'success' : s === 'Lost' ? 'danger' : 'primary') as 'success' | 'danger' | 'primary'
export const formatEuro = (v: number | null) => (v === null ? '—' : v.toLocaleString('it-IT', { style: 'currency', currency: 'EUR', useGrouping: 'always' }))
/** Colour of each stage (Figma "Pipeline contatti": dot and top border of the column, stage pills). */
export const stageDots: Record<Stage, TabDot> = { ToContact: 'gray', InContact: 'blue', Won: 'green', Lost: 'red' }
