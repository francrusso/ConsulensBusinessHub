import { useState } from 'react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { apiPatch } from '@/lib/api'
import { type TaskDetail, type TaskSummary, openSubtasksOf, useTaskMutation } from './api'

/**
 * Changing the status of a task. Completing a task whose subtasks are still open asks first (REQ-PRJ-102): the server refuses with 409
 * "open-subtasks" and the confirmation sends the change again with confirmOpenSubtasks.
 */
export function useStatusChange(task: TaskSummary, success?: string) {
  const [pending, setPending] = useState<{ body: Record<string, unknown>; open: number } | null>(null)
  const change = useTaskMutation((body: Record<string, unknown>) => apiPatch<TaskDetail>(`/tasks/${task.id}`, body, task.version), success)
  const send = (body: Record<string, unknown>) => change.mutate(body, {
    onError: (error) => {
      const open = openSubtasksOf(error)
      if (open !== null) setPending({ body, open })
    },
  })
  const dialog = (
    <ConfirmDialog open={pending !== null} onOpenChange={(o) => !o && setPending(null)} title="Completare l'attività?"
      description={pending ? `Ha ancora ${pending.open === 1 ? 'una sotto-attività aperta' : `${pending.open} sotto-attività aperte`}: restano aperte.` : ''}
      confirmLabel="Completa comunque" pending={change.isPending}
      onConfirm={() => { if (pending) change.mutate({ ...pending.body, confirmOpenSubtasks: true }, { onSuccess: () => setPending(null) }) }} />
  )
  return { send, dialog, isPending: change.isPending }
}
