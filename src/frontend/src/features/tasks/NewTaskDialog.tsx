import { useState, type FormEvent } from 'react'
import { CustomerPicker, type PickedCustomer } from '@/components/common/CustomerPicker'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useMicroTeams, useStaff } from '@/features/admin/api'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { apiPost } from '@/lib/api'
import { type TaskDetail, useTaskMutation } from './api'

export const textareaClass =
  'min-h-20 w-full resize-y rounded-[9px] border bg-card px-3 py-2 text-[15px] text-title outline-none placeholder:text-[#8b9fb9] focus-visible:ring-2 focus-visible:ring-ring/40'

/**
 * New task (REQ-ATT-001, 003). From a case or a ticket the customer is theirs and cannot be changed (D-047): the server sets it anyway.
 */
export function NewTaskDialog({ onClose, caseId, conversationId, opportunityId, projectId, projectStatusId, customer: fixedCustomer, defaultTitle = '' }: {
  onClose: () => void; caseId?: number; conversationId?: number; opportunityId?: number; projectId?: number; projectStatusId?: string
  customer?: PickedCustomer | null; defaultTitle?: string
}) {
  const me = useCurrentUser().data
  const staff = useStaff()
  const teams = useMicroTeams()
  const [title, setTitle] = useState(defaultTitle)
  const [description, setDescription] = useState('')
  const [dueDate, setDueDate] = useState('')
  const [dueTime, setDueTime] = useState('')
  const [assignee, setAssignee] = useState(me ? `p:${me.id}` : '')
  const [customer, setCustomer] = useState<PickedCustomer | null>(fixedCustomer ?? null)
  const [checklist, setChecklist] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const inherited = caseId !== undefined || conversationId !== undefined || opportunityId !== undefined

  const save = useTaskMutation(
    () => apiPost<TaskDetail>('/tasks', {
      title, description: description || null, dueDate: dueDate || null, dueTime: dueDate && dueTime ? dueTime : null,
      assigneeStaffUserId: assignee.startsWith('p:') ? assignee.slice(2) : null,
      assigneeMicroTeamId: assignee.startsWith('t:') ? assignee.slice(2) : null,
      customerId: inherited ? null : customer?.customerId ?? null, caseId: caseId ?? null, conversationId: conversationId ?? null, opportunityId: opportunityId ?? null,
      projectId: projectId ?? null, projectStatusId: projectStatusId ?? null,
      checklist: checklist.split('\n').map((l) => l.trim()).filter(Boolean),
    }, { idempotencyKey: key }),
    'Attività creata',
    onClose,
  )
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuova attività</DialogTitle>
            <DialogDescription>
              {opportunityId !== undefined ? 'Un passo della vendita: completarla conta come attività sul lead.'
                : inherited ? 'Il cliente è quello della pratica o del ticket da cui nasce.' : 'Un lavoro da fare, con scadenza e responsabile.'}
            </DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="task-title">Titolo</Label>
            <Input id="task-title" required maxLength={300} value={title} onChange={(e) => setTitle(e.target.value)} placeholder="es. Chiedere l'estratto di ruolo" />
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="grid gap-1.5">
              <Label htmlFor="task-due">Scadenza</Label>
              <Input id="task-due" type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="task-time">Ora (facoltativa)</Label>
              <Input id="task-time" type="time" value={dueTime} onChange={(e) => setDueTime(e.target.value)} disabled={!dueDate} />
            </div>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="task-assignee">Assegnata a</Label>
            <Select value={assignee} onValueChange={setAssignee}>
              <SelectTrigger id="task-assignee" className="w-full"><SelectValue placeholder="Persona o micro team" /></SelectTrigger>
              <SelectContent>
                {(staff.data ?? []).filter((s) => s.isActive).map((s) => <SelectItem key={s.id} value={`p:${s.id}`}>{s.displayName}</SelectItem>)}
                {(teams.data ?? []).filter((t) => t.isActive).map((t) => <SelectItem key={t.id} value={`t:${t.id}`}>Micro team · {t.name}</SelectItem>)}
              </SelectContent>
            </Select>
          </div>
          {!inherited && (
            <div className="grid gap-1.5">
              <Label htmlFor="task-customer">Cliente (facoltativo)</Label>
              <CustomerPicker id="task-customer" value={customer} onChange={setCustomer} />
            </div>
          )}
          <div className="grid gap-1.5">
            <Label htmlFor="task-description">Descrizione</Label>
            <textarea id="task-description" className={textareaClass} maxLength={10000} value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="task-checklist">Checklist (una voce per riga)</Label>
            <textarea id="task-checklist" className={textareaClass} value={checklist} onChange={(e) => setChecklist(e.target.value)} />
          </div>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!title.trim() || !assignee || save.isPending}>{save.isPending ? 'Creazione…' : 'Crea attività'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
