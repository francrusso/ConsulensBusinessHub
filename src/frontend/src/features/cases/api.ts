import type { Managed } from '@/components/common/ManagedNotice'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, errorMessage } from '@/lib/api'

/** Shapes of /api/v1/cases (API_SPECIFICATION §1 "Pratiche", REQ-PRA-001…011). */
export type Person = { staffUserId: string; name: string }
export type CustomerRef = { customerId: number; name: string; email: string | null }
export type MicroTeamRef = { id: string; name: string }

export type Stage = { id: string; name: string; sortOrder: number; isFinal: boolean; waitingOnCustomer: boolean; platformStep: string | null; isActive: boolean }
export type CaseType = { id: string; code: string; name: string; isActive: boolean; stages: Stage[]; version: number }

export type CaseSla = { kind: 'Start' | 'Stuck'; elapsedDays: number; targetDays: number; state: 'Ok' | 'Warning' | 'Breached' }

export type CaseSummary = {
  id: number
  number: string
  caseTypeId: string
  typeName: string
  stageId: string
  stageName: string
  serviceName: string
  customer: CustomerRef
  microTeam: MicroTeamRef | null
  responsible: Person | null
  taxYear: number | null
  source: 'Order' | 'Platform' | 'Manual' | 'ActiveCampaign' | 'Opportunity'
  openedAt: string
  stageEnteredAt: string
  startedAt: string | null
  closedAt: string | null
  sla: CaseSla | null
  version: number
} & Managed

export type CaseDetail = {
  case: CaseSummary
  stages: Stage[]
  orderId: number | null
  orderLineId: number | null
  createdBy: Person | null
  conversations: { id: string; conversationId: number; label: string }[]
  /** The WooCommerce subscription of a cancellation (REQ-PRJ-108): status, plan and dates only. */
  subscription?: { id: number; planName: string | null; status: string; startDate: string | null; nextPaymentDate: string | null; endDate: string | null } | null
}

export type CaseBoard = { type: CaseType; columns: { stage: Stage; cases: CaseSummary[] }[] }
export type CasePage = { items: CaseSummary[]; nextCursor: string | null }
export type CaseEvent = { id: number; at: string; kind: string; fromValue: string | null; toValue: string | null; staff: Person | null; detail: string | null }
export type CaseNote = { id: string; body: string; author: Person | null; source: string; mentions: Person[]; createdAt: string; editedAt: string | null; version: number } & Managed
export type CaseProduct = { id: string; wooProductId: number; wooVariationId: number | null; caseTypeId: string; serviceName: string; isActive: boolean; version: number }
export type ProductCandidate = { wooProductId: number; wooVariationId: number | null; name: string; lines: number; lastSoldAt: string }

export type BoardFilters = { mine: boolean; late: boolean; microTeamId?: string }

export const caseKeys = {
  all: ['cases'] as const,
  types: ['cases', 'types'] as const,
  board: (typeId: string, f: BoardFilters) => ['cases', 'board', typeId, f] as const,
  list: (params: string) => ['cases', 'list', params] as const,
  detail: (id: number) => ['cases', id] as const,
  events: (id: number) => ['cases', id, 'events'] as const,
  notes: (id: number) => ['cases', id, 'notes'] as const,
  customer: (customerId: number) => ['cases', 'customer', customerId] as const,
  products: ['cases', 'products'] as const,
  candidates: ['cases', 'products', 'candidates'] as const,
}

export const useCaseTypes = (includeInactive = false) =>
  useQuery({
    queryKey: [...caseKeys.types, includeInactive],
    queryFn: ({ signal }) => apiGet<CaseType[]>(`/case-types${includeInactive ? '?includeInactive=true' : ''}`, signal),
    staleTime: 5 * 60_000,
  })

export const useCaseBoard = (typeId: string | undefined, f: BoardFilters) =>
  useQuery({
    queryKey: caseKeys.board(typeId ?? '', f),
    enabled: !!typeId,
    queryFn: ({ signal }) => {
      const p = new URLSearchParams({ typeId: typeId! })
      if (f.mine) p.set('mine', 'true')
      if (f.late) p.set('late', 'true')
      if (f.microTeamId) p.set('microTeamId', f.microTeamId)
      return apiGet<CaseBoard>(`/cases/board?${p}`, signal)
    },
    refetchInterval: 60_000,
  })

export const useCaseList = (params: URLSearchParams) =>
  useQuery({ queryKey: caseKeys.list(params.toString()), queryFn: ({ signal }) => apiGet<CasePage>(`/cases?${params}`, signal) })

export const useCase = (id: number) =>
  useQuery({ queryKey: caseKeys.detail(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<CaseDetail>(`/cases/${id}`, signal) })

export const useCaseEvents = (id: number) =>
  useQuery({ queryKey: caseKeys.events(id), queryFn: ({ signal }) => apiGet<{ items: CaseEvent[] }>(`/cases/${id}/events`, signal) })

export const useCaseNotes = (id: number) =>
  useQuery({ queryKey: caseKeys.notes(id), queryFn: ({ signal }) => apiGet<CaseNote[]>(`/cases/${id}/notes`, signal) })

export const useCustomerCases = (customerId: number) =>
  useQuery({ queryKey: caseKeys.customer(customerId), queryFn: ({ signal }) => apiGet<CaseSummary[]>(`/customers/${customerId}/cases?status=all`, signal) })

export const useCaseProducts = () =>
  useQuery({ queryKey: caseKeys.products, queryFn: ({ signal }) => apiGet<CaseProduct[]>('/case-products', signal) })

export const useProductCandidates = (enabled: boolean) =>
  useQuery({
    queryKey: caseKeys.candidates, enabled, retry: false,
    queryFn: ({ signal }) => apiGet<ProductCandidate[]>('/case-products/candidates', signal),
  })

/** A change to cases: refreshes every case query (board, list, detail) and confirms; a 412 reloads before showing the message. */
export function useCaseMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>, success?: string, onDone?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: caseKeys.all })
      await queryClient.invalidateQueries({ queryKey: ['tasks'] })
      if (success) toast.success(success)
      onDone?.(result)
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await queryClient.invalidateQueries({ queryKey: caseKeys.all })
      toast.error(errorMessage(error))
    },
  })
}

export const slaTone = (sla: CaseSla | null) =>
  !sla ? 'neutral' : sla.state === 'Breached' ? 'danger' : sla.state === 'Warning' ? 'warning' : 'neutral'

export function slaLabel(sla: CaseSla | null) {
  if (!sla) return null
  const what = sla.kind === 'Start' ? 'da prendere in carico' : 'ferma'
  return `${what} da ${sla.elapsedDays} gg lav. (obiettivo ${sla.targetDays})`
}

export const sourceLabels: Record<CaseSummary['source'], string> = {
  Order: 'Ordine', Platform: 'Piattaforma', Manual: 'Manuale', ActiveCampaign: 'ActiveCampaign', Opportunity: 'Vendita vinta',
}

export const eventLabels: Record<string, string> = {
  Created: 'Creata', StageChanged: 'Cambio fase', Reassigned: 'Riassegnata', ResponsibleChanged: 'Responsabile', ServiceChanged: 'Servizio',
  PlatformEvent: 'Evento Piattaforma', Linked: 'Ticket collegato', Unlinked: 'Ticket scollegato',
  AttachmentAdded: 'Allegato aggiunto', AttachmentRemoved: 'Allegato eliminato',
}

export const platformEventLabels: Record<string, string> = {
  TaxReturnQuestionnaireSigned: 'Questionario firmato', TaxReturnDelegationSigned: 'Delega firmata', TaxReturnDocumentsUploaded: 'Documenti caricati',
}

export function daysAgo(iso: string) {
  const days = Math.floor((Date.now() - new Date(iso).getTime()) / 86_400_000)
  return days <= 0 ? 'oggi' : days === 1 ? 'ieri' : `${days} giorni fa`
}
