import type { Managed } from '@/components/common/ManagedNotice'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, apiPost, errorMessage } from '@/lib/api'
import type { Person } from '@/features/cases/api'
import { taskKeys, type CustomFieldType, type FieldOption, type TaskPriority, type TaskStatus, type TaskSummary } from '@/features/tasks/api'

/** Shapes of /api/v1/spaces and /api/v1/projects (API_SPECIFICATION "Progetti (base Fase 5)", REQ-PRJ-001…004). */
export type ProjectState = 'Active' | 'OnHold' | 'Completed' | 'Archived'

export type Space = {
  id: string; name: string; teamId: string | null; teamName: string | null; color: string | null; isArchived: boolean
  members: Person[]; activeProjects: number; version: number
} & Managed

export type ProjectSummary = {
  id: number; number: string; name: string; spaceId: string; spaceName: string; owner: Person | null; startDate: string | null
  dueDate: string | null; status: ProjectState; tasksDone: number; tasksTotal: number; overdue: boolean; version: number
  folderId?: string | null; folderName?: string | null
} & Managed

/** First release of the full projects (API §Progetti completi, REQ-PRJ-101, 105…107). */
export type Folder = { id: string; spaceId: string; name: string; microTeamId: string | null; sortOrder: number; isArchived: boolean; projects: number; version: number } & Managed
export type CustomField = {
  id: string; spaceId: string | null; projectId: number | null; name: string; type: CustomFieldType; options: FieldOption[]; sortOrder: number
  isArchived: boolean; values: number; version: number
}
export type TableFilter = { column: string; op: 'eq' | 'neq' | 'contains' | 'gte' | 'lte' | 'empty' | 'notempty'; value?: string | null }
export type TableQuery = { sort?: string; descending?: boolean; filters?: TableFilter[]; includeDone?: boolean }
export type TableRow = { task: TaskSummary; fields: Record<string, unknown> }
export type TablePage = { fields: CustomField[]; rows: TableRow[]; total: number; nextCursor: string | null }
export type TableView = { columns?: string[]; sort?: string; descending?: boolean; filters?: TableFilter[]; includeDone?: boolean }
export type TemplateKind = 'Task' | 'Project'
export type TemplateSummary = { id: string; kind: TemplateKind; spaceId: string | null; name: string; createdBy: string; updatedAt: string; isArchived: boolean; version: number }
export type TemplateSubtask = { title: string; dueInDays?: number | null; assigneeStaffUserId?: string | null }
export type TaskTemplateContent = {
  title: string; description?: string | null; checklist?: string[]; subtasks?: TemplateSubtask[]; priority?: TaskPriority; dueInDays?: number | null
}

export type ProjectStatus = { id: string; name: string; color: string | null; sortOrder: number; category: TaskStatus; tasks: number }
export type ProjectDetail = { project: ProjectSummary; description: string | null; statuses: ProjectStatus[] }

export const projectKeys = {
  all: ['projects'] as const,
  spaces: ['projects', 'spaces'] as const,
  list: (spaceId: string | null, status: ProjectState | null) => ['projects', 'list', spaceId, status] as const,
  detail: (id: number) => ['projects', id] as const,
  folders: (spaceId: string) => ['projects', 'folders', spaceId] as const,
  fields: (projectId: number) => ['projects', projectId, 'fields'] as const,
  table: (projectId: number, q: TableQuery) => ['projects', projectId, 'table', q] as const,
  tableView: (projectId: number) => ['projects', projectId, 'table-view'] as const,
  templates: (kind: TemplateKind, spaceId: string | null) => ['projects', 'templates', kind, spaceId] as const,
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

export const useFolders = (spaceId: string | null) =>
  useQuery({ queryKey: projectKeys.folders(spaceId ?? ''), enabled: !!spaceId, queryFn: ({ signal }) => apiGet<Folder[]>(`/spaces/${spaceId}/folders`, signal) })

export const useProjectFields = (projectId: number) =>
  useQuery({ queryKey: projectKeys.fields(projectId), queryFn: ({ signal }) => apiGet<CustomField[]>(`/custom-fields?projectId=${projectId}&includeArchived=true`, signal) })

export const useTableView = (projectId: number) =>
  useQuery({ queryKey: projectKeys.tableView(projectId), queryFn: ({ signal }) => apiGet<TableView>(`/projects/${projectId}/table-view`, signal) })

export function useProjectTable(projectId: number, q: TableQuery, enabled: boolean) {
  return useQuery({
    queryKey: projectKeys.table(projectId, q), enabled,
    queryFn: ({ signal }) => apiPost<TablePage>(`/projects/${projectId}/table?limit=500`, q, { signal }),
  })
}

export const useTemplates = (kind: TemplateKind, spaceId: string | null) =>
  useQuery({
    queryKey: projectKeys.templates(kind, spaceId),
    queryFn: ({ signal }) => apiGet<TemplateSummary[]>(`/${kind === 'Task' ? 'task' : 'project'}-templates${spaceId ? `?spaceId=${spaceId}` : ''}`, signal),
  })

export const fieldTypeLabels: Record<CustomFieldType, string> = {
  Text: 'Testo', LongText: 'Testo lungo', Number: 'Numero', Currency: 'Valuta (€)', Date: 'Data', Checkbox: 'Sì/no', Dropdown: 'Menu a tendina',
  MultiSelect: 'Scelta multipla', Person: 'Persona', Email: 'Email', Phone: 'Telefono', Url: 'Link',
}
