import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { apiDelete, apiGet, apiPatch, apiPost, errorMessage } from '@/lib/api'

/** Shapes of /customers/{id}/timeline, /notes, /contact-logs (API_SPECIFICATION "Note e contatti"). */
export type StaffRef = { staffUserId: string; name: string }
export type ContactReason = 'FailedRenewal' | 'Other'
export type ContactChannel = 'Phone' | 'Email' | 'WhatsApp' | 'Other'
export type ContactOutcome = 'Reached' | 'NoAnswer' | 'LeftMessage' | 'Other'

export type TimelineNote = {
  id: string
  body: string
  author: StaffRef | null
  source: 'Hub' | 'ActiveCampaign'
  mentions: StaffRef[]
  editedAt: string | null
  deletedAt: string | null
  version: number
}

export type TimelineContact = {
  id: string
  staff: StaffRef
  reason: ContactReason
  channel: ContactChannel
  outcome: ContactOutcome
  notes: string | null
}

export type TimelineItem =
  | { type: 'Note'; at: string; note: TimelineNote; contact: null }
  | { type: 'Contact'; at: string; note: null; contact: TimelineContact }

export type TimelineFilter = 'all' | 'note' | 'contact'

export const reasonLabels: Record<ContactReason, string> = { FailedRenewal: 'Rinnovo non riuscito', Other: 'Altro motivo' }
export const channelLabels: Record<ContactChannel, string> = { Phone: 'Telefono', Email: 'Email', WhatsApp: 'WhatsApp', Other: 'Altro canale' }
export const outcomeLabels: Record<ContactOutcome, string> = { Reached: 'Raggiunto', NoAnswer: 'Nessuna risposta', LeftMessage: 'Lasciato un messaggio', Other: 'Altro' }

export const timelineKey = (customerId: number) => ['customers', customerId, 'timeline'] as const

export function useTimeline(customerId: number, filter: TimelineFilter) {
  return useInfiniteQuery({
    queryKey: [...timelineKey(customerId), filter],
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ limit: '30' })
      if (filter !== 'all') params.set('types', filter)
      if (pageParam) params.set('cursor', pageParam)
      return apiGet<{ items: TimelineItem[]; nextCursor: string | null }>(`/customers/${customerId}/timeline?${params}`, signal)
    },
    getNextPageParam: (last) => last.nextCursor,
  })
}

/** A change to the timeline: refreshes it and confirms; errors are returned to the form that made the change. */
function useTimelineMutation<TVars>(customerId: number, fn: (vars: TVars) => Promise<unknown>, success: string, toastErrors = false) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: timelineKey(customerId) })
      toast.success(success)
    },
    onError: async (error) => {
      await queryClient.invalidateQueries({ queryKey: timelineKey(customerId) })
      if (toastErrors) toast.error(errorMessage(error))
    },
  })
}

export const useCreateNote = (customerId: number) =>
  useTimelineMutation(customerId, (v: { body: string; mentionedStaffUserIds: string[]; idempotencyKey: string }) =>
    apiPost(`/customers/${customerId}/notes`, { body: v.body, mentionedStaffUserIds: v.mentionedStaffUserIds }, { idempotencyKey: v.idempotencyKey }), 'Nota aggiunta.')

export const useEditNote = (customerId: number) =>
  useTimelineMutation(customerId, (v: { note: TimelineNote; body: string; mentionedStaffUserIds: string[] }) =>
    apiPatch(`/notes/${v.note.id}`, { body: v.body, mentionedStaffUserIds: v.mentionedStaffUserIds }, v.note.version), 'Nota modificata.')

export const useDeleteNote = (customerId: number) =>
  useTimelineMutation(customerId, (note: TimelineNote) => apiDelete(`/notes/${note.id}`, note.version), 'Nota cancellata.', true)

export const useLogContact = (customerId: number) =>
  useTimelineMutation(customerId, (v: { reason: ContactReason; channel: ContactChannel; outcome: ContactOutcome; notes: string; idempotencyKey: string }) =>
    apiPost(`/customers/${customerId}/contact-logs`, { reason: v.reason, channel: v.channel, outcome: v.outcome, notes: v.notes || null }, { idempotencyKey: v.idempotencyKey }),
  'Contatto registrato.')
