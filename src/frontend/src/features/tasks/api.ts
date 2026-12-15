import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, errorMessage } from '@/lib/api'
import type { CaseSummary, CustomerRef, MicroTeamRef, Person } from '@/features/cases/api'

/** Shapes of /api/v1/tasks (API_SPECIFICATION §1 "Attività", REQ-ATT-001…007). */
export type TaskStatus = 'Todo' | 'InProgress' | 'Done'

export type TaskSummary = {
  id: number
  title: string
  status: TaskStatus
  dueDate: string | null
  dueTime: string | null
  assignee: Person | null
  assigneeMicroTeam: MicroTeamRef | null
  customer: CustomerRef | null
  caseId: number | null
  caseNumber: string | null
  conversationId: number | null
  checklistDone: number
  checklistTotal: number
  overdue: boolean
  createdAt: string
  completedAt: string | null
  version: number
  opportunityId?: number | null
  projectId?: number | null
  projectStatusId?: string | null
}

export type ChecklistItem = { id: string; text: string; isDone: boolean; sortOrder: number; doneAt: string | null }
export type TaskDetail = { task: TaskSummary; description: string | null; checklist: ChecklistItem[]; createdBy: Person | null; completedBy: Person | null }
export type TaskComment = { id: string; body: string; author: Person | null; mentions: Person[]; createdAt: string; editedAt: string | null; version: number }
export type TaskPage = { items: TaskSummary[]; nextCursor: string | null }
export type WorkToday = { tasks: TaskSummary[]; lateCases: CaseSummary[]; assignedConversations: number | null }

export type TaskFilters = { assignee: 'default' | 'me' | 'myMicroTeams' | 'anyone'; status: 'open' | 'done' | 'all'; caseId?: number; customerId?: number; conversationId?: number; opportunityId?: number; projectId?: number }

export const taskKeys = {
  all: ['tasks'] as const,
  list: (f: TaskFilters) => ['tasks', 'list', f] as const,
  detail: (id: number) => ['tasks', id] as const,
  comments: (id: number) => ['tasks', id, 'comments'] as const,
  today: ['tasks', 'today'] as const,
}

export function useTasks(f: TaskFilters) {
  return useQuery({
    queryKey: taskKeys.list(f),
    queryFn: ({ signal }) => {
      const p = new URLSearchParams({ status: f.status, limit: '500' })
      if (f.assignee !== 'default') p.set('assignee', f.assignee)
      if (f.caseId) p.set('caseId', String(f.caseId))
      if (f.customerId) p.set('customerId', String(f.customerId))
      if (f.conversationId) p.set('conversationId', String(f.conversationId))
      if (f.opportunityId) p.set('opportunityId', String(f.opportunityId))
      if (f.projectId) p.set('projectId', String(f.projectId))
      return apiGet<TaskPage>(`/tasks?${p}`, signal)
    },
  })
}

export const useTask = (id: number) =>
  useQuery({ queryKey: taskKeys.detail(id), enabled: Number.isInteger(id), queryFn: ({ signal }) => apiGet<TaskDetail>(`/tasks/${id}`, signal) })

export const useTaskComments = (id: number) =>
  useQuery({ queryKey: taskKeys.comments(id), queryFn: ({ signal }) => apiGet<TaskComment[]>(`/tasks/${id}/comments`, signal) })

export const useWorkToday = () =>
  useQuery({ queryKey: taskKeys.today, queryFn: ({ signal }) => apiGet<WorkToday>('/me/work-today', signal), refetchInterval: 120_000 })

export function useTaskMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>, success?: string, onDone?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: taskKeys.all })
      if (success) toast.success(success)
      onDone?.(result)
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await queryClient.invalidateQueries({ queryKey: taskKeys.all })
      toast.error(errorMessage(error))
    },
  })
}

export const statusLabels: Record<TaskStatus, string> = { Todo: 'Da fare', InProgress: 'In corso', Done: 'Fatta' }

/** Today in the office time zone, as yyyy-mm-dd (the API compares dates without time). */
export function todayIso() {
  return new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Rome' }).format(new Date())
}

export function formatDue(t: Pick<TaskSummary, 'dueDate' | 'dueTime'>) {
  if (!t.dueDate) return 'Senza scadenza'
  const date = new Date(`${t.dueDate}T00:00:00`).toLocaleDateString('it-IT', { weekday: 'short', day: '2-digit', month: 'short' })
  return t.dueTime ? `${date}, ${t.dueTime.slice(0, 5)}` : date
}
