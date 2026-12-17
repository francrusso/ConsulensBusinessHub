import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { apiGet } from '@/lib/api'

export type Channel = 'PlatformChat' | 'WebsiteChat' | 'Email'
export type Status = 'New' | 'Assigned' | 'WaitingOnCustomer' | 'Resolved' | 'Closed'
export type View = 'queue' | 'mine' | 'all'

export type ConversationSummary = {
  id: number; channel: Channel; status: Status; requesterName: string; requesterEmail: string | null; customerId: number | null
  identityVerified: boolean; subject: string | null; categoryId: string | null; categoryName: string | null
  assigneeStaffUserId: string | null; assigneeName: string | null; assigneeMicroTeamId: string | null; lastMessagePreview: string | null
  createdAt: string; lastActivityAt: string; waitingSince: string | null; firstResponseAt: string | null; rating: number | null; version: number
  sla: Sla | null
}
export type SlaKind = 'Chat' | 'Ticket' | 'Fiscal'
export type SlaState = 'Ok' | 'Warning' | 'Breached'
/** Working minutes the customer has waited against the target (D-036): shown, never blocking. */
export type Sla = { kind: SlaKind; targetMinutes: number; elapsedMinutes: number; state: SlaState }
export type ConversationDetail = {
  conversation: ConversationSummary; tags: { id: string; name: string }[]
  events: { at: string; kind: string; fromValue: string | null; toValue: string | null; staffName: string | null }[]
  previousConversationId: number | null; ratingComment: string | null; autoCloseAt: string | null; links: ConversationLink[]
  mailboxAddress: string | null
}
/** REQ-SUP-008, D-110: today only delegations; subscription and order after D-081. */
export type LinkTargetType = 'Subscription' | 'Order' | 'Delegation' | 'Invoice' | 'F24' | 'TaxReturn' | 'Case' | 'Opportunity' | 'Task'
export type ConversationLink = { id: string; targetType: LinkTargetType; targetId: string; label: string; createdAt: string; createdBy: string | null }
export type LinkOption = { targetType: LinkTargetType; targetId: string; label: string; isActive: boolean; linked: boolean }
export type MessageKind = 'Customer' | 'Agent' | 'InternalNote' | 'System'
import type { Attachment } from './attachmentDrafts'
export { fileSize, maxAttachmentBytes, maxAttachmentsPerMessage, type Attachment, type ScanStatus } from './attachmentDrafts'

export type EmailStatus = 'Pending' | 'Sent' | 'Failed' | 'Cancelled'
/** Email state of a staff reply (API_SPECIFICATION §6, D-093). */
export type EmailDelivery = { status: EmailStatus; reason: 'Reply' | 'UnreadChat'; toAddress: string; sentAt: string | null; error: string | null }

export type SupportMessage = {
  id: number; conversationId: number; kind: MessageKind; authorStaffUserId: string | null; authorName: string | null
  body: string; createdAt: string; mentions: string[]; attachments: Attachment[]; email?: EmailDelivery | null
}

/** A mailbox used for tickets (D-097, D-100). */
export type Mailbox = {
  id: string; address: string; displayName: string; isActive: boolean; isDefault: boolean; isAuthorized: boolean
  authorizedAt: string | null; authorizedBy: string | null; lastSyncAt: string | null; lastError: string | null; version: number
}
export type MailboxList = { configured: boolean; items: Mailbox[] }

export type Category = {
  id: string; name: string; routeToCustomerMicroTeam: boolean; defaultTeamId: string | null; sortOrder: number; isActive: boolean; version: number
}
export type Tag = { id: string; name: string; isActive: boolean }
export type CannedResponse = { id: string; title: string; body: string; updatedByName: string | null; updatedAt: string; version: number }
export type RenderedCannedResponse = { body: string; missing: string[] }
export type DayOfWeek = 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday' | 'Sunday'
export type OfficeHours = { dayOfWeek: DayOfWeek; opensAt: string; closesAt: string }
export type Holiday = { date: string; name: string }
export type SlaTargets = { chatFirstResponseMinutes: number; ticketFirstResponseHours: number; fiscalResponseDays: number }
export type SupportSettings = {
  autoCloseDays: number; sla: SlaTargets; hours: OfficeHours[]; holidays: Holiday[]; hoursDescription: string; revision: number
}

/** Variables of the canned responses (D-102), as written in the text. */
export const cannedVariables = ['nome', 'cognome', 'abbonamento', 'rinnovo', 'commercialista'] as const
export const variableLabels: Record<string, string> = {
  nome: 'nome del cliente', cognome: 'cognome del cliente', abbonamento: 'abbonamento', rinnovo: 'data di rinnovo', commercialista: 'commercialista',
}
/** Variables still written as {name} in a text: the data was missing, the operator must fill them before sending. */
export const unfilledVariables = (text: string) =>
  [...new Set([...text.matchAll(/\{([a-zà-ÿ_]+)\}/gi)].map((m) => m[1].toLowerCase()))].filter((v) => (cannedVariables as readonly string[]).includes(v))

export const slaKindLabels: Record<SlaKind, string> = { Chat: 'chat', Ticket: 'ticket', Fiscal: 'domanda fiscale' }
export const dayLabels: Record<DayOfWeek, string> = {
  Monday: 'Lunedì', Tuesday: 'Martedì', Wednesday: 'Mercoledì', Thursday: 'Giovedì', Friday: 'Venerdì', Saturday: 'Sabato', Sunday: 'Domenica',
}

/** "3 min", "4 h", "1 h 30 min": a duration in working minutes. */
export function workingTime(minutes: number): string {
  if (minutes < 60) return `${minutes} min`
  const h = Math.floor(minutes / 60), m = minutes % 60
  return m === 0 ? `${h} h` : `${h} h ${m} min`
}

export const channelLabels: Record<Channel, string> = { PlatformChat: 'Chat Piattaforma', WebsiteChat: 'Chat sito', Email: 'Email' }
export const statusLabels: Record<Status, string> = {
  New: 'Nuova', Assigned: 'In carico', WaitingOnCustomer: 'In attesa del cliente', Resolved: 'Risolta', Closed: 'Chiusa',
}

export const supportKeys = {
  all: ['support'] as const,
  list: (view: View, q: string, filters: ListFilters = {}) => ['support', 'list', view, q, filters] as const,
  detail: (id: number) => ['support', 'detail', id] as const,
  messages: (id: number) => ['support', 'messages', id] as const,
  categories: ['support', 'categories'] as const,
  tags: ['support', 'tags'] as const,
  canned: ['support', 'canned'] as const,
  settings: ['support', 'settings'] as const,
  mailboxes: ['support', 'mailboxes'] as const,
}

/** Optional narrowing of a view: one status (e.g. only "In attesa del cliente") and/or one channel. */
export type ListFilters = { status?: Status; channel?: Channel }

export function useConversations(view: View, q: string, filters: ListFilters = {}) {
  return useInfiniteQuery({
    queryKey: supportKeys.list(view, q, filters),
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ view, limit: '50' })
      if (q.trim()) params.set('q', q.trim())
      if (filters.status) params.set('status', filters.status)
      if (filters.channel) params.set('channel', filters.channel)
      if (pageParam) params.set('cursor', pageParam)
      return apiGet<{ items: ConversationSummary[]; nextCursor: string | null }>(`/support/conversations?${params}`, signal)
    },
    getNextPageParam: (last) => last.nextCursor,
    refetchInterval: 60_000, // SLA times grow even when nothing happens
  })
}

export const useConversation = (id: number) =>
  useQuery({ queryKey: supportKeys.detail(id), queryFn: ({ signal }) => apiGet<ConversationDetail>(`/support/conversations/${id}`, signal) })

export const useMessages = (id: number) =>
  useQuery({
    queryKey: supportKeys.messages(id),
    queryFn: ({ signal }) => apiGet<{ items: SupportMessage[]; nextCursor: string | null }>(`/support/conversations/${id}/messages?limit=200`, signal),
  })

export const useCategories = () =>
  useQuery({ queryKey: supportKeys.categories, queryFn: ({ signal }) => apiGet<Category[]>('/support/categories', signal), staleTime: 300_000 })

export const useTags = () =>
  useQuery({ queryKey: supportKeys.tags, queryFn: ({ signal }) => apiGet<Tag[]>('/support/tags?includeInactive=true', signal) })

export const useCannedResponses = () =>
  useQuery({ queryKey: supportKeys.canned, queryFn: ({ signal }) => apiGet<CannedResponse[]>('/support/canned-responses', signal), staleTime: 60_000 })

export const useMailboxes = () =>
  useQuery({ queryKey: supportKeys.mailboxes, queryFn: ({ signal }) => apiGet<MailboxList>('/support/mailboxes', signal) })

export const useSupportSettings = () =>
  useQuery({ queryKey: supportKeys.settings, queryFn: ({ signal }) => apiGet<SupportSettings>('/support/settings', signal) })

/** "3 min", "2 h", "1 g": time since the customer started waiting. */
export function waited(since: string, now = Date.now()): string {
  const minutes = Math.max(0, Math.floor((now - new Date(since).getTime()) / 60_000))
  if (minutes < 60) return `${minutes} min`
  if (minutes < 60 * 24) return `${Math.floor(minutes / 60)} h`
  return `${Math.floor(minutes / 1440)} g`
}

/** Tag colours of the Figma: one per name, always the same. */
const tagTones = ['success', 'info', 'warning', 'violet', 'danger', 'neutral'] as const
export function tagTone(name: string) {
  let hash = 0
  for (const ch of name) hash = (hash * 31 + ch.charCodeAt(0)) | 0
  return tagTones[Math.abs(hash) % tagTones.length]
}
