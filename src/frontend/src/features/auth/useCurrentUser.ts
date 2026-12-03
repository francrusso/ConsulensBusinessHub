import { useQuery } from '@tanstack/react-query'
import { ApiError, apiGet } from '@/lib/api'

export type CurrentUser = {
  id: string
  email: string
  displayName: string
  isSuperAdmin: boolean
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
