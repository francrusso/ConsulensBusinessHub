import { useState } from 'react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { apiPatch } from '@/lib/api'
import { type TaskDetail, type TaskSummary, openDependenciesOf, openSubtasksOf, useTaskMutation } from './api'

/**
 * Changing the status of a task. Completing a task whose subtasks are still open (REQ-PRJ-102) or that still waits for others (REQ-PRJ-204) asks
 * first: the server refuses with 409 and the confirmation sends the change again with the matching confirm flag (both, after a second refusal).
 */
export function useStatusChange(task: TaskSummary, success?: string) {
  const [pending, setPending] = useState<{ body: Record<string, unknown>; open: number; kind: 'subtasks' | 'dependencies' } | null>(null)
  const change = useTaskMutation((body: Record<string, unknown>) => apiPatch<TaskDetail>(`/tasks/${task.id}`, body, task.version), success)
  const send = (body: Record<string, unknown>) => change.mutate(body, {
    onSuccess: () => setPending(null),
    onError: (error) => {
      const subtasks = openSubtasksOf(error)
      const dependencies = openDependenciesOf(error)
      if (subtasks !== null) setPending({ body, open: subtasks, kind: 'subtasks' })
      else if (dependencies !== null) setPending({ body, open: dependencies, kind: 'dependencies' })
    },
  })
  const dialog = (
    <ConfirmDialog open={pending !== null} onOpenChange={(o) => !o && setPending(null)} title="Completare l'attività?"
      description={!pending ? '' : pending.kind === 'subtasks'
        ? `Ha ancora ${pending.open === 1 ? 'una sotto-attività aperta' : `${pending.open} sotto-attività aperte`}: restano aperte.`
        : `Attende ancora ${pending.open === 1 ? "un'attività non completata" : `${pending.open} attività non completate`}.`}
      confirmLabel="Completa comunque" pending={change.isPending}
      onConfirm={() => { if (pending) send({ ...pending.body, [pending.kind === 'subtasks' ? 'confirmOpenSubtasks' : 'confirmOpenDependencies']: true }) }} />
  )
  return { send, dialog, isPending: change.isPending }
}
