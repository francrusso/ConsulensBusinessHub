import { useQuery } from '@tanstack/react-query'
import { ApiError, apiGet } from '@/lib/api'

export type CurrentUser = {
  id: string
  email: string
  displayName: string
  isSuperAdmin: boolean
  /** Granular permissions (REQ-ORG-004): today everyone has all of them. */
  permissions: string[]
  /** Modules turned on in this deploy (D-003). */
  modules: { support: boolean }
}

/** The signed-in staff member, or null when there is no valid session (401). */
export function useCurrentUser() {
  return useQuery({
    queryKey: ['me'],
    queryFn: async ({ signal }) => {
      try {
        return await apiGet<CurrentUser>('/me', signal)
      } catch (error) {
        if (error instanceof ApiError && error.status === 401) return null
        throw error
      }
    },
    retry: false,
    staleTime: 5 * 60_000,
  })
}

/** Whether the signed-in person has a permission (the server checks it anyway: this only hides what would be refused). */
export function useCan(permission: string) {
  const me = useCurrentUser().data
  return !!me && (me.isSuperAdmin || me.permissions.includes(permission))
}
