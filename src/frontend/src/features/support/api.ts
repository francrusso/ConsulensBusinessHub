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
}
export type ConversationDetail = {
  conversation: ConversationSummary; tags: { id: string; name: string }[]
  events: { at: string; kind: string; fromValue: string | null; toValue: string | null; staffName: string | null }[]
  previousConversationId: number | null; ratingComment: string | null; autoCloseAt: string | null
}
export type MessageKind = 'Customer' | 'Agent' | 'InternalNote' | 'System'
export type SupportMessage = {
  id: number; conversationId: number; kind: MessageKind; authorStaffUserId: string | null; authorName: string | null
  body: string; createdAt: string; mentions: string[]
}
export type Category = { id: string; name: string; isActive: boolean }

export const channelLabels: Record<Channel, string> = { PlatformChat: 'Chat Piattaforma', WebsiteChat: 'Chat sito', Email: 'Email' }
export const statusLabels: Record<Status, string> = {
  New: 'Nuova', Assigned: 'In carico', WaitingOnCustomer: 'In attesa del cliente', Resolved: 'Risolta', Closed: 'Chiusa',
}

export const supportKeys = {
  all: ['support'] as const,
  list: (view: View, q: string) => ['support', 'list', view, q] as const,
  detail: (id: number) => ['support', 'detail', id] as const,
  messages: (id: number) => ['support', 'messages', id] as const,
}

export function useConversations(view: View, q: string) {
  return useInfiniteQuery({
    queryKey: supportKeys.list(view, q),
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ view, limit: '50' })
      if (q.trim()) params.set('q', q.trim())
      if (pageParam) params.set('cursor', pageParam)
      return apiGet<{ items: ConversationSummary[]; nextCursor: string | null }>(`/support/conversations?${params}`, signal)
    },
    getNextPageParam: (last) => last.nextCursor,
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
  useQuery({ queryKey: ['support', 'categories'], queryFn: ({ signal }) => apiGet<Category[]>('/support/categories', signal), staleTime: 300_000 })

/** "3 min", "2 h", "1 g": time since the customer started waiting. */
export function waited(since: string, now = Date.now()): string {
  const minutes = Math.max(0, Math.floor((now - new Date(since).getTime()) / 60_000))
  if (minutes < 60) return `${minutes} min`
  if (minutes < 60 * 24) return `${Math.floor(minutes / 60)} h`
  return `${Math.floor(minutes / 1440)} g`
}
