import { useQuery } from '@tanstack/react-query'
import { apiGet } from '@/lib/api'

/** Shapes of /api/v1/staff, /teams, /micro-teams (API_SPECIFICATION §1 "Organizzazione"). */
export type Staff = {
  id: string
  email: string
  displayName: string
  isActive: boolean
  isSuperAdmin: boolean
  leftAt: string | null
  lastLoginAt: string | null
  version: number
}

export type TeamKind = 'Operational' | 'MarketingSupport' | 'Administrative' | 'Sales' | 'Custom'

export type Team = {
  id: string
  name: string
  kind: TeamKind
  isActive: boolean
  memberStaffUserIds: string[]
  version: number
}

export type MicroTeam = {
  id: string
  name: string
  advisorStaffUserId: string
  advisorPlatformUserId: number
  isActive: boolean
  taxAnalystStaffUserIds: string[]
  version: number
}

export const teamKindLabels: Record<TeamKind, string> = {
  Operational: 'Operativo',
  MarketingSupport: 'Marketing e supporto',
  Administrative: 'Amministrativo',
  Sales: 'Commerciale',
  Custom: 'Altro',
}

export const adminKeys = {
  staff: ['admin', 'staff'] as const,
  teams: ['admin', 'teams'] as const,
  microTeams: ['admin', 'micro-teams'] as const,
  roles: ['admin', 'roles'] as const,
  me: ['me'] as const,
}

export const useStaff = () => useQuery({ queryKey: adminKeys.staff, queryFn: ({ signal }) => apiGet<Staff[]>('/staff', signal) })
export const useTeams = () => useQuery({ queryKey: adminKeys.teams, queryFn: ({ signal }) => apiGet<Team[]>('/teams', signal) })
export const useMicroTeams = () =>
  useQuery({ queryKey: adminKeys.microTeams, queryFn: ({ signal }) => apiGet<MicroTeam[]>('/micro-teams', signal) })

export function staffStatus(s: Staff): { label: string; variant: 'success' | 'muted' | 'danger' } {
  if (s.leftAt) return { label: 'Uscito', variant: 'danger' }
  return s.isActive ? { label: 'Attivo', variant: 'success' } : { label: 'Disattivato', variant: 'muted' }
}

export function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]!.toUpperCase()).join('')
}

export const formatDateTime = (iso: string | null) =>
  iso ? new Intl.DateTimeFormat('it-IT', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(iso)) : '—'

export type Permission = { code: string; group: string; label: string }
export const usePermissionCatalogue = () =>
  useQuery({ queryKey: ['permissions'], queryFn: ({ signal }) => apiGet<Permission[]>('/permissions', signal), staleTime: Infinity })
