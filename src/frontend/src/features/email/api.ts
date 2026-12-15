import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, errorMessage } from '@/lib/api'

/** Shapes of the email API (API_SPECIFICATION "Email (base Fase 6)", REQ-EML-001…004). */
export type GmailStatus = { configured: boolean; connected: boolean; googleEmail: string | null; grantedAt: string | null; lastError: string | null }

export type DirectEmail = {
  id: number; direction: 'Out' | 'In'; status: 'Sent' | 'Failed' | 'Received'; fromEmail: string; toEmail: string; subject: string; bodyText: string
  at: string; staffName: string | null; customerId: number | null; contactId: number | null; opportunityId: number | null; error: string | null
}

export type CampaignKind = 'Service' | 'Marketing'
export type CampaignAudience = 'Customers' | 'Leads'
export type CampaignStatus = 'Draft' | 'Tested' | 'Sending' | 'Sent' | 'Failed' | 'Cancelled'
export type LeadRegime = 'Forfettario' | 'Semplificato' | 'Ordinario' | 'Other'
export type CampaignFilter = { regimeCodes?: string[] | null; leadRegimes?: LeadRegime[] | null; includeCustomersAmongLeads?: boolean }

export type Campaign = {
  id: number; name: string; kind: CampaignKind; audience: CampaignAudience; filter: CampaignFilter; subject: string; body: string; fromName: string
  fromEmail: string; status: CampaignStatus; testSentAt: string | null; testSentTo: string | null; recipientCount: number; startedAt: string | null
  sentAt: string | null; createdAt: string; createdBy: string | null; sentBy: string | null; lastError: string | null; version: number
}

export type RecipientPreview = { count: number; skipped: number; first: { email: string; name: string | null; skipReason: string | null }[]; skippedByReason: Record<string, number> }
export type CampaignStats = {
  recipients: number; skipped: number; pending: number; sent: number; delivered: number; opened: number; clicked: number; softBounces: number
  hardBounces: number; complaints: number; unsubscribed: number; failed: number
}
export type AudienceOptions = { customerRegimes: { code: string; customers: number }[]; senders: string[]; testDomains: string[]; brevoConfigured: boolean }
export type Suppression = { email: string; reason: 'Unsubscribed' | 'HardBounce' | 'Complaint' | 'Manual'; scope: 'Marketing' | 'All'; at: string; source: string }

export const emailKeys = {
  all: ['email'] as const,
  gmail: ['email', 'gmail'] as const,
  direct: (q: string) => ['email', 'direct', q] as const,
  campaigns: ['email', 'campaigns'] as const,
  campaign: (id: number) => ['email', 'campaigns', id] as const,
  stats: (id: number) => ['email', 'campaigns', id, 'stats'] as const,
  options: ['email', 'options'] as const,
  suppressions: (q: string) => ['email', 'suppressions', q] as const,
}

export const useGmail = () => useQuery({ queryKey: emailKeys.gmail, queryFn: ({ signal }) => apiGet<GmailStatus>('/me/gmail', signal) })

export function useDirectEmails(link: { customerId?: number; contactId?: number; opportunityId?: number }) {
  const p = new URLSearchParams()
  if (link.customerId) p.set('customerId', String(link.customerId))
  if (link.contactId) p.set('contactId', String(link.contactId))
  if (link.opportunityId) p.set('opportunityId', String(link.opportunityId))
  return useQuery({ queryKey: emailKeys.direct(p.toString()), queryFn: ({ signal }) => apiGet<DirectEmail[]>(`/direct-emails?${p}`, signal), refetchInterval: 300_000 })
}

export const useCampaigns = (enabled = true) =>
  useQuery({ queryKey: emailKeys.campaigns, enabled, queryFn: ({ signal }) => apiGet<Campaign[]>('/campaigns', signal) })
export const useCampaign = (id: number) =>
  useQuery({ queryKey: emailKeys.campaign(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<Campaign>(`/campaigns/${id}`, signal),
    refetchInterval: (q) => (q.state.data?.status === 'Sending' ? 5_000 : false) })
export const useCampaignStats = (id: number, enabled: boolean) =>
  useQuery({ queryKey: emailKeys.stats(id), enabled, queryFn: ({ signal }) => apiGet<CampaignStats>(`/campaigns/${id}/stats`, signal), refetchInterval: 30_000 })
export const useAudienceOptions = () => useQuery({ queryKey: emailKeys.options, queryFn: ({ signal }) => apiGet<AudienceOptions>('/campaigns/options', signal) })
export const useSuppressions = (q: string, enabled = true) =>
  useQuery({ queryKey: emailKeys.suppressions(q), enabled, queryFn: ({ signal }) => apiGet<Suppression[]>(`/email-suppressions?q=${encodeURIComponent(q)}`, signal) })

export function useEmailMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>, success?: string, onDone?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: emailKeys.all })
      if (success) toast.success(success)
      onDone?.(result)
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await queryClient.invalidateQueries({ queryKey: emailKeys.all })
      toast.error(errorMessage(error))
    },
  })
}

export const campaignStatusLabels: Record<CampaignStatus, string> = {
  Draft: 'Bozza', Tested: 'Prova inviata', Sending: 'In invio', Sent: 'Inviato', Failed: 'Non riuscito', Cancelled: 'Annullato',
}
export const kindLabels: Record<CampaignKind, string> = { Service: 'Avviso di servizio', Marketing: 'Offerta (marketing)' }
export const audienceLabels: Record<CampaignAudience, string> = { Customers: 'Clienti', Leads: 'Lead' }
export const suppressionLabels: Record<Suppression['reason'], string> = {
  Unsubscribed: 'Iscrizione annullata', HardBounce: 'Indirizzo inesistente', Complaint: 'Segnalata come spam', Manual: 'Esclusa a mano',
}
