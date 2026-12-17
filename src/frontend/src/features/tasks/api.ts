import type { Managed } from '@/components/common/ManagedNotice'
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
  priority?: TaskPriority
  parentTaskId?: number | null
  subtasksDone?: number
  subtasksTotal?: number
  participants?: number
  startDate?: string | null
  estimateMinutes?: number | null
  timeMinutes?: number
} & Managed

/** A task at the other end of a dependency (REQ-PRJ-204). */
export type TaskLink = { id: number; title: string; status: TaskStatus; projectId: number | null; projectName: string | null; startDate: string | null; dueDate: string | null }
/** A task moved by the automatic rescheduling (REQ-PRJ-205). */
export type ShiftedTask = {
  id: number; title: string; projectId: number | null; projectName: string | null; oldStart: string | null; oldDue: string | null
  newStart: string | null; newDue: string | null; days: number
}

export type TaskPriority = 'None' | 'Low' | 'Normal' | 'High' | 'Urgent'

/** Custom field types (REQ-PRJ-105, B.18). */
export type CustomFieldType = 'Text' | 'LongText' | 'Number' | 'Currency' | 'Date' | 'Checkbox' | 'Dropdown' | 'MultiSelect' | 'Person' | 'Email' | 'Phone' | 'Url'
export type FieldOption = { id: string; label: string; color: string | null }
export type TaskField = { fieldId: string; name: string; type: CustomFieldType; options: FieldOption[]; value: unknown }

export type ChecklistItem = { id: string; text: string; isDone: boolean; sortOrder: number; doneAt: string | null }
export type TaskDetail = {
  task: TaskSummary; description: string | null; checklist: ChecklistItem[]; createdBy: Person | null; completedBy: Person | null
  subtasks?: TaskSummary[] | null; participantList?: Person[] | null; fields?: TaskField[] | null; parent?: { id: number; title: string } | null; followedByMe?: boolean
  waitingOn?: TaskLink[] | null; blocking?: TaskLink[] | null; rescheduled?: ShiftedTask[] | null; myTimeMinutes?: number
}
export type TaskComment = {
  id: string; body: string; author: Person | null; mentions: Person[]; createdAt: string; editedAt: string | null; version: number; importedAuthorName?: string | null
} & Managed
export type TaskPage = { items: TaskSummary[]; nextCursor: string | null }
export type WorkToday = { tasks: TaskSummary[]; lateCases: CaseSummary[]; assignedConversations: number | null }

export type TaskFilters = {
  assignee: 'default' | 'me' | 'myMicroTeams' | 'anyone' | 'followed'; status: 'open' | 'done' | 'all'; caseId?: number; customerId?: number
  conversationId?: number; opportunityId?: number; projectId?: number; topLevelOnly?: boolean
}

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
      if (f.assignee === 'followed') p.set('followedBy', 'me')
      else if (f.assignee !== 'default') p.set('assignee', f.assignee)
      if (f.topLevelOnly) p.set('topLevelOnly', 'true')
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
      // The open-subtasks and open-dependencies refusals are not errors for the user: the page asks for a confirmation instead.
      if (openSubtasksOf(error) === null && openDependenciesOf(error) === null) toast.error(errorMessage(error))
    },
  })
}

export const statusLabels: Record<TaskStatus, string> = { Todo: 'Da fare', InProgress: 'In corso', Done: 'Fatta' }
export const priorityLabels: Record<TaskPriority, string> = { None: 'Nessuna', Low: 'Bassa', Normal: 'Normale', High: 'Alta', Urgent: 'Urgente' }
export const priorityColors: Record<TaskPriority, string> = { None: '#8496ab', Low: '#8496ab', Normal: '#2f6fdf', High: '#d97706', Urgent: '#dc2626' }

/** The open-subtasks refusal (409 with problems.code = "open-subtasks"): the page asks for a confirmation. */
export function openSubtasksOf(error: unknown): number | null {
  if (!(error instanceof ApiError) || error.status !== 409) return null
  const details = (error.problem as { problems?: { code?: string; open?: number } }).problems
  return details?.code === 'open-subtasks' ? details.open ?? 0 : null
}

/** The refusal to complete a task that still waits for others (409 "open-dependencies", REQ-PRJ-204). */
export function openDependenciesOf(error: unknown): number | null {
  if (!(error instanceof ApiError) || error.status !== 409) return null
  const details = (error.problem as { problems?: { code?: string; open?: number } }).problems
  return details?.code === 'open-dependencies' ? details.open ?? 0 : null
}

/** Minutes as "2 h 05" / "45 min". */
export function formatMinutes(minutes: number | null | undefined) {
  const m = Math.max(0, Math.round(minutes ?? 0))
  if (m < 60) return `${m} min`
  return `${Math.floor(m / 60)} h${m % 60 ? ` ${String(m % 60).padStart(2, '0')}` : ''}`
}

/** "1h 30", "90", "1,5" or "1:30" typed by a person, in minutes; null when not readable. */
export function parseDuration(text: string): number | null {
  const t = text.trim().toLowerCase().replace(',', '.')
  if (!t) return null
  const colon = /^(\d+):(\d{1,2})$/.exec(t)
  if (colon) return Number(colon[1]) * 60 + Number(colon[2])
  const hm = /^(?:(\d+(?:\.\d+)?)\s*h)?\s*(?:(\d+)\s*(?:m|min)?)?$/.exec(t)
  if (hm && (hm[1] || hm[2])) {
    if (!hm[1] && !t.includes('m')) return Number(hm[2]) // a bare number is minutes
    return Math.round(Number(hm[1] ?? 0) * 60 + Number(hm[2] ?? 0))
  }
  const hours = /^(\d+(?:\.\d+)?)$/.exec(t)
  return hours ? Math.round(Number(hours[1]) * 60) : null
}

export function formatDay(day: string | null | undefined) {
  return day ? new Date(`${day}T00:00:00`).toLocaleDateString('it-IT', { day: '2-digit', month: 'short' }) : '—'
}

/** Today in the office time zone, as yyyy-mm-dd (the API compares dates without time). */
export function todayIso() {
  return new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Rome' }).format(new Date())
}

export function formatDue(t: Pick<TaskSummary, 'dueDate' | 'dueTime'>) {
  if (!t.dueDate) return 'Senza scadenza'
  const date = new Date(`${t.dueDate}T00:00:00`).toLocaleDateString('it-IT', { weekday: 'short', day: '2-digit', month: 'short' })
  return t.dueTime ? `${date}, ${t.dueTime.slice(0, 5)}` : date
}
