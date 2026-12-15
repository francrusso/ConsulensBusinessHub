import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, errorMessage } from '@/lib/api'
import type { Person } from '@/features/cases/api'
import { taskKeys, type TaskStatus } from '@/features/tasks/api'

/** Shapes of /api/v1/spaces and /api/v1/projects (API_SPECIFICATION "Progetti (base Fase 5)", REQ-PRJ-001…004). */
export type ProjectState = 'Active' | 'OnHold' | 'Completed' | 'Archived'

export type Space = {
  id: string; name: string; teamId: string | null; teamName: string | null; color: string | null; isArchived: boolean
  members: Person[]; activeProjects: number; version: number
}

export type ProjectSummary = {
  id: number; number: string; name: string; spaceId: string; spaceName: string; owner: Person | null; startDate: string | null
  dueDate: string | null; status: ProjectState; tasksDone: number; tasksTotal: number; overdue: boolean; version: number
}

export type ProjectStatus = { id: string; name: string; color: string | null; sortOrder: number; category: TaskStatus; tasks: number }
export type ProjectDetail = { project: ProjectSummary; description: string | null; statuses: ProjectStatus[] }

export const projectKeys = {
  all: ['projects'] as const,
  spaces: ['projects', 'spaces'] as const,
  list: (spaceId: string | null, status: ProjectState | null) => ['projects', 'list', spaceId, status] as const,
  detail: (id: number) => ['projects', id] as const,
}

export const useSpaces = () => useQuery({ queryKey: projectKeys.spaces, queryFn: ({ signal }) => apiGet<Space[]>('/spaces', signal) })

export function useProjects(spaceId: string | null, status: ProjectState | null) {
  return useQuery({
    queryKey: projectKeys.list(spaceId, status),
    queryFn: ({ signal }) => {
      const p = new URLSearchParams()
      if (spaceId) p.set('spaceId', spaceId)
      if (status) p.set('status', status)
      return apiGet<ProjectSummary[]>(`/projects?${p}`, signal)
    },
  })
}

export const useProject = (id: number) =>
  useQuery({ queryKey: projectKeys.detail(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<ProjectDetail>(`/projects/${id}`, signal) })

/** Changes to spaces, projects and their statuses also change task lists (statuses, progress): both caches are refreshed. */
export function useProjectMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>, success?: string, onDone?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result) => {
      await Promise.all([queryClient.invalidateQueries({ queryKey: projectKeys.all }), queryClient.invalidateQueries({ queryKey: taskKeys.all })])
      if (success) toast.success(success)
      onDone?.(result)
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await queryClient.invalidateQueries({ queryKey: projectKeys.all })
      toast.error(errorMessage(error))
    },
  })
}

export const projectStateLabels: Record<ProjectState, string> = { Active: 'Attivo', OnHold: 'In pausa', Completed: 'Completato', Archived: 'Archiviato' }
export const categoryLabels: Record<TaskStatus, string> = { Todo: 'Da fare', InProgress: 'In corso', Done: 'Fatto' }
