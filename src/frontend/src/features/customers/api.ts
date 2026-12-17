import { keepPreviousData, useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { apiGet } from '@/lib/api'

/** Shapes of /api/v1/customers (API_SPECIFICATION "Clienti e scheda"). Data comes from the Platform views (D-079). */
export type CustomerFilter = 'all' | 'active' | 'disabled' | 'unassigned'

export type CustomerListItem = {
  customerId: number
  firstName: string
  lastName: string
  businessName: string | null
  email: string
  phone: string | null
  vatNumber: string | null
  isDisabled: boolean
  acquiredAt: string | null
  advisorName: string | null
}

export type CustomerPage = { items: CustomerListItem[]; nextCursor: string | null }
export type CustomerSummary = { total: number; active: number; disabled: number; unassigned: number }

export type PersonRef = { staffUserId: string; name: string }

export type CustomerHeader = {
  customerId: number
  wordPressId: number
  firstName: string
  lastName: string
  businessName: string | null
  email: string
  phone: string | null
  vatNumber: string | null
  taxCode: string | null
  isDisabled: boolean
  acquiredAt: string | null
  lastLoginAt: string | null
  advisor: { advisorId: number; name: string; email: string; assignedAt: string } | null
  microTeam: { id: string; name: string; advisor: PersonRef; taxAnalysts: PersonRef[] } | null
}

export type CustomerDelegation = {
  delegationId: number
  type: string | null
  status: string | null
  statusDescription: string | null
  startDate: string
  endDate: string
  isActive: boolean
}

export type CustomerTaxProfile = {
  customerId: number
  accountingRegime: string | null
  accountingRegimeLabel: string | null
  legalForm: string | null
  legalFormLabel: string | null
  taxRegimeCode: string | null
  activityStartDate: string | null
  pensionFund: string | null
  vatRegime: string | null
  primaryAtecoCode: string | null
  primaryAtecoDescription: string | null
  hasActiveDelegation: boolean
  delegations: CustomerDelegation[]
}

export const customerKeys = {
  all: ['customers'] as const,
  list: (q: string, filter: CustomerFilter) => ['customers', 'list', q, filter] as const,
  summary: ['customers', 'summary'] as const,
  header: (id: number) => ['customers', id, 'header'] as const,
  taxProfile: (id: number) => ['customers', id, 'tax-profile'] as const,
  links: (id: number) => ['customers', id, 'links'] as const,
}

export function useCustomerList(q: string, filter: CustomerFilter) {
  return useInfiniteQuery({
    queryKey: customerKeys.list(q, filter),
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ filter, limit: '50' })
      if (q) params.set('q', q)
      if (pageParam) params.set('cursor', pageParam)
      return apiGet<CustomerPage>(`/customers?${params}`, signal)
    },
    getNextPageParam: (last) => last.nextCursor,
    placeholderData: keepPreviousData,
  })
}

export const useCustomerSummary = () =>
  useQuery({ queryKey: customerKeys.summary, queryFn: ({ signal }) => apiGet<CustomerSummary>('/customers/summary', signal) })

export const useCustomerHeader = (id: number) =>
  useQuery({ queryKey: customerKeys.header(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<CustomerHeader>(`/customers/${id}`, signal) })

export const useCustomerTaxProfile = (id: number) =>
  useQuery({ queryKey: customerKeys.taxProfile(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<CustomerTaxProfile>(`/customers/${id}/tax-profile`, signal) })

export const customerName = (c: { firstName: string; lastName: string }) => `${c.firstName} ${c.lastName}`.trim()

export function formatDate(value: string | null | undefined) {
  if (!value) return '—'
  return new Date(value).toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit', year: 'numeric' })
}

export type CustomerLink = { kind: 'platform' | 'wooOrders' | 'wordPressUser'; label: string; url: string }

export const useCustomerLinks = (id: number) =>
  useQuery({ queryKey: customerKeys.links(id), enabled: Number.isInteger(id), staleTime: 5 * 60_000,
    queryFn: ({ signal }) => apiGet<CustomerLink[]>(`/customers/${id}/links`, signal) })

/** Subscriptions and orders of the customer, read from WooCommerce (D-129). */
export type Subscription = {
  id: number; status: string; planName: string | null; billingPeriod: string | null; billingInterval: number; total: number
  paymentMethodTitle: string | null; startDate: string | null; nextPaymentDate: string | null; lastPaymentDate: string | null
  paymentRetryDate: string | null; endDate: string | null
}
export type Order = { id: number; number: string | null; status: string; total: number; paymentMethodTitle: string | null; createdAt: string; paidAt: string | null; items: string[] }
export type Commerce = { configured: boolean; syncedAt: string | null; subscriptions: Subscription[]; orders: Order[] }

export const useCustomerCommerce = (customerId: number) =>
  useQuery({ queryKey: ['customers', customerId, 'commerce'], queryFn: ({ signal }) => apiGet<Commerce>(`/customers/${customerId}/commerce`, signal) })
