import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ApiError, apiGet, errorMessage } from '@/lib/api'

/** Shapes of /api/v1/automations (API_SPECIFICATION "Automazioni (Fase 4 completa)", REQ-AUT-001…003, 010…012). */
export type AutomationState = 'Draft' | 'Active' | 'Paused' | 'Archived'
export type PauseReason = 'Manual' | 'RateLimit' | 'Errors'
export type RunState = 'Running' | 'Waiting' | 'Completed' | 'Failed' | 'Cancelled'
export type StepOutcome = 'Done' | 'Skipped' | 'Failed' | 'Retrying' | 'Waiting'
export type BlockType = 'Start' | 'Condition' | 'Wait' | 'Action' | 'End'
export type FieldKind = 'Text' | 'TextArea' | 'Number' | 'Bool' | 'Select' | 'MultiSelect'
export type ConfigValue = string | number | boolean | string[] | null

export type GraphNode = { id: string; type: BlockType; config: Record<string, ConfigValue>; x: number; y: number }
export type GraphEdge = { from: string; to: string; port: string }
export type Graph = { nodes: GraphNode[]; edges: GraphEdge[] }
export type GraphProblem = { nodeId: string | null; message: string }

export type AutomationSummary = {
  id: number; number: string; name: string; description: string | null; state: AutomationState; pausedReason: PauseReason | null
  trigger: string | null; triggerLabel: string | null; activeVersionNumber: number | null; draftDiffers: boolean
  runsLast7Days: number; failedLast7Days: number; updatedAt: string; version: number
}

export type SimulatedPerson = { label: string; customerId: number | null; contactId: number | null; at: string; actions: string[] }
export type Simulation = {
  id: number; runAt: string; runBy: string; days: number; matches: number; actionCounts: Record<string, number>; sample: SimulatedPerson[]
  warnings: string[]; isForDraft: boolean; expired: boolean
}

export type AutomationDetail = {
  automation: AutomationSummary; draft: Graph; problems: GraphProblem[]; active: Graph | null; lastSimulation: Simulation | null
  hourlyLimit: number; createdBy: string; updatedBy: string
}

export type BlockField = { key: string; label: string; kind: FieldKind; required: boolean; options: string | null; help: string | null; min: number | null; max: number | null }
export type BlockDefinition = { key: string; label: string; group: string; fields: BlockField[]; help: string | null; external: boolean }
export type CatalogOption = { value: string; label: string }
export type Catalog = {
  starts: BlockDefinition[]; conditions: BlockDefinition[]; waits: BlockDefinition[]; actions: BlockDefinition[]
  options: Record<string, CatalogOption[]>; externalRefreshedAt: string | null; activeCampaignConfigured: boolean; calendlyConfigured: boolean
}

export type RunView = {
  id: number; automationId: number; automationName: string; versionNumber: number; state: RunState; currentStep: string | null
  startedAt: string; finishedAt: string | null; waitingUntil: string | null; error: string | null; customerId: number | null; contactId: number | null
  subjectType: string; subjectId: string; personLabel: string | null
}
export type RunStep = { stepKey: string; blockKind: BlockType; label: string | null; at: string; outcome: StepOutcome; detail: string | null }
export type RunDetail = { run: RunView; steps: RunStep[] }
export type VersionView = { number: number; publishedAt: string; publishedBy: string; trigger: string; simulationId: number }

export const automationKeys = {
  all: ['automations'] as const,
  list: (state: AutomationState | null) => ['automations', 'list', state] as const,
  detail: (id: number) => ['automations', id] as const,
  catalog: ['automations', 'catalog'] as const,
  runs: (id: number, state: RunState | null) => ['automations', id, 'runs', state] as const,
  run: (runId: number) => ['automations', 'run', runId] as const,
  versions: (id: number) => ['automations', id, 'versions'] as const,
}

export const useAutomations = (state: AutomationState | null) => useQuery({
  queryKey: automationKeys.list(state),
  queryFn: ({ signal }) => apiGet<AutomationSummary[]>(`/automations${state ? `?state=${state}` : ''}`, signal),
})

export const useAutomation = (id: number) => useQuery({
  queryKey: automationKeys.detail(id), enabled: Number.isInteger(id),
  queryFn: ({ signal }) => apiGet<AutomationDetail>(`/automations/${id}`, signal),
})

export const useCatalog = () => useQuery({ queryKey: automationKeys.catalog, staleTime: 60_000, queryFn: ({ signal }) => apiGet<Catalog>('/automations/catalog', signal) })

export const useRuns = (id: number, state: RunState | null) => useQuery({
  queryKey: automationKeys.runs(id, state),
  queryFn: ({ signal }) => apiGet<{ items: RunView[]; nextCursor: string | null }>(`/automations/${id}/runs${state ? `?state=${state}` : ''}`, signal),
})

export const useRun = (runId: number | null) => useQuery({
  queryKey: automationKeys.run(runId ?? 0), enabled: runId !== null,
  queryFn: ({ signal }) => apiGet<RunDetail>(`/automation-runs/${runId}`, signal),
})

export const useVersions = (id: number) => useQuery({ queryKey: automationKeys.versions(id), queryFn: ({ signal }) => apiGet<VersionView[]>(`/automations/${id}/versions`, signal) })

export function useAutomationMutation<TVars, TResult>(fn: (vars: TVars) => Promise<TResult>, success?: string, onDone?: (result: TResult) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: automationKeys.all })
      if (success) toast.success(success)
      onDone?.(result)
    },
    onError: async (error) => {
      if (error instanceof ApiError && error.status === 412) await queryClient.invalidateQueries({ queryKey: automationKeys.all })
      toast.error(errorMessage(error))
    },
  })
}

export const stateLabels: Record<AutomationState, string> = { Draft: 'Bozza', Active: 'Attiva', Paused: 'In pausa', Archived: 'Archiviata' }
export const pauseLabels: Record<PauseReason, string> = {
  Manual: 'sospesa a mano', RateLimit: 'troppe esecuzioni in un\'ora', Errors: 'troppi errori di fila',
}
export const runStateLabels: Record<RunState, string> = {
  Running: 'In corso', Waiting: 'In attesa', Completed: 'Completata', Failed: 'Non riuscita', Cancelled: 'Annullata',
}
export const outcomeLabels: Record<StepOutcome, string> = { Done: 'Fatto', Skipped: 'Saltato', Failed: 'Errore', Retrying: 'Riprova', Waiting: 'In attesa' }
export const blockLabels: Record<BlockType, string> = { Start: 'Inizio', Condition: 'Condizione', Wait: 'Attesa', Action: 'Azione', End: 'Fine' }

export const stateTone = (s: AutomationState) => (s === 'Active' ? 'success' : s === 'Paused' ? 'warning' : s === 'Archived' ? 'neutral' : 'primary') as
  'success' | 'warning' | 'neutral' | 'primary'

/** The setting that says what a block does: start → event, condition → condition, wait → mode, action → action. */
export const kindKey: Record<BlockType, string | null> = { Start: 'event', Condition: 'condition', Wait: 'mode', Action: 'action', End: null }

export function definitionsOf(catalog: Catalog, type: BlockType): BlockDefinition[] {
  switch (type) {
    case 'Start': return catalog.starts
    case 'Condition': return catalog.conditions
    case 'Wait': return catalog.waits
    case 'Action': return catalog.actions
    default: return []
  }
}

export function definitionOf(catalog: Catalog | undefined, node: GraphNode): BlockDefinition | undefined {
  const key = kindKey[node.type]
  if (!catalog || !key) return undefined
  return definitionsOf(catalog, node.type).find((d) => d.key === node.config[key])
}

/** Output ports of a block, with their labels: the validator requires each one to be connected. */
export function portsOf(node: GraphNode): { port: string; label: string }[] {
  switch (node.type) {
    case 'Condition': return [{ port: 'yes', label: 'Sì' }, { port: 'no', label: 'No' }]
    case 'Wait': return node.config.mode === 'event' ? [{ port: 'next', label: 'È successo' }, { port: 'timeout', label: 'Tempo scaduto' }] : [{ port: 'next', label: '' }]
    case 'End': return []
    default: return [{ port: 'next', label: '' }]
  }
}

/** The list of values of a field; "caseStages:{caseTypeId}" depends on the case type chosen in the same block. */
export function optionsOf(catalog: Catalog | undefined, field: BlockField, node: GraphNode): CatalogOption[] | undefined {
  if (!catalog || !field.options) return undefined
  const key = field.options.replace(/\{(\w+)\}/g, (_, k: string) => String(node.config[k] ?? ''))
  return catalog.options[key]
}

export const formatDateTime = (iso: string | null) =>
  iso ? new Date(iso).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—'
