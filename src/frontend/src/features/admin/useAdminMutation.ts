import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, errorMessage } from '@/lib/api'
import { adminKeys } from './api'

/**
 * A change to the organization: on success it refreshes staff, teams and micro teams (a change to one can affect
 * the others, e.g. an exit ends memberships) and confirms; on error it shows the server's message.
 */
export function useAdminMutation<TVars, TResult>(
  fn: (vars: TVars) => Promise<TResult>,
  success: string,
  onDone?: () => void,
  /** In a dialog the error is shown inside it (FormError) instead of as a toast. */
  { inlineErrors = false }: { inlineErrors?: boolean } = {},
) {
  const queryClient = useQueryClient()
  const refresh = () => Promise.all(Object.values(adminKeys).map((queryKey) => queryClient.invalidateQueries({ queryKey })))
  return useMutation({
    mutationFn: fn,
    onSuccess: async () => {
      await refresh()
      toast.success(success)
      onDone?.()
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await refresh()
      if (!inlineErrors) toast.error(errorMessage(error))
    },
  })
}

