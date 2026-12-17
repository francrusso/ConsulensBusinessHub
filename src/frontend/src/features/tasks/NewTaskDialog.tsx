import { useState, type FormEvent } from 'react'
import { RiCloseLine } from '@remixicon/react'
import { CustomerPicker, type PickedCustomer } from '@/components/common/CustomerPicker'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useMicroTeams, useStaff } from '@/features/admin/api'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { useProject } from '@/features/projects/api'
import { apiPost } from '@/lib/api'
import { PrioritySelect } from './TaskExtras'
import { type TaskDetail, type TaskPriority, useTaskMutation } from './api'

export const textareaClass =
  'min-h-20 w-full resize-y rounded-[9px] border bg-card px-3 py-2 text-[15px] text-title outline-none placeholder:text-[#8b9fb9] focus-visible:ring-2 focus-visible:ring-ring/40'

const fieldLabel = 'text-[13px] font-normal text-muted-foreground'

/**
 * New task (REQ-ATT-001, 003; Figma "Progetto — nuova attività"). From a case or a ticket the customer is theirs and cannot be changed (D-047):
 * the server sets it anyway. From a project the stage (project status) can be chosen; elsewhere the field is not shown.
 */
export function NewTaskDialog({ onClose, caseId, conversationId, opportunityId, projectId, projectStatusId, customer: fixedCustomer, defaultTitle = '' }: {
  onClose: () => void; caseId?: number; conversationId?: number; opportunityId?: number; projectId?: number; projectStatusId?: string
  customer?: PickedCustomer | null; defaultTitle?: string
}) {
  const me = useCurrentUser().data
  const staff = useStaff()
  const teams = useMicroTeams()
  const project = useProject(projectId ?? Number.NaN)
  const [title, setTitle] = useState(defaultTitle)
  const [description, setDescription] = useState('')
  const [dueDate, setDueDate] = useState('')
  const [dueTime, setDueTime] = useState('')
  const [assignee, setAssignee] = useState(me ? `p:${me.id}` : '')
  const [statusId, setStatusId] = useState(projectStatusId ?? '')
  const [priority, setPriority] = useState<TaskPriority>('Normal')
  const [participants, setParticipants] = useState<string[]>([])
  const [customer, setCustomer] = useState<PickedCustomer | null>(fixedCustomer ?? null)
  const [checklist, setChecklist] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const inherited = caseId !== undefined || conversationId !== undefined || opportunityId !== undefined
  const statuses = project.data?.statuses ?? []
  const status = statuses.find((x) => x.id === statusId)
  const activeStaff = (staff.data ?? []).filter((x) => x.isActive)
  const assigneeId = assignee.startsWith('p:') ? assignee.slice(2) : null
  const people = participants.filter((id) => id !== assigneeId)

  const save = useTaskMutation(
    () => apiPost<TaskDetail>('/tasks', {
      title, description: description || null, dueDate: dueDate || null, dueTime: dueDate && dueTime ? dueTime : null,
      assigneeStaffUserId: assigneeId,
      assigneeMicroTeamId: assignee.startsWith('t:') ? assignee.slice(2) : null,
      customerId: inherited ? null : customer?.customerId ?? null, caseId: caseId ?? null, conversationId: conversationId ?? null, opportunityId: opportunityId ?? null,
      projectId: projectId ?? null, projectStatusId: projectId !== undefined ? statusId || null : null,
      priority, participants: people,
      checklist: checklist.split('\n').map((l) => l.trim()).filter(Boolean),
    }, { idempotencyKey: key }),
    'Attività creata',
    onClose,
  )
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-[448px]">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuova attività</DialogTitle>
            <DialogDescription className="text-[13px]">
              {projectId !== undefined
                ? project.data ? `Progetto ${project.data.project.name}${status ? ` · fase ${status.name}` : ''}` : 'Un lavoro del progetto, con scadenza e responsabile.'
                : opportunityId !== undefined ? 'Un passo della vendita: completarla conta come attività sul lead.'
                  : inherited ? 'Il cliente è quello della pratica o del ticket da cui nasce.' : 'Un lavoro da fare, con scadenza e responsabile.'}
            </DialogDescription>
          </DialogHeader>
          <div className="grid gap-1.5">
            <Label htmlFor="task-title" className={fieldLabel}>Titolo</Label>
            <Input id="task-title" required maxLength={300} value={title} onChange={(e) => setTitle(e.target.value)} placeholder="Cosa c'è da fare?" />
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            {projectId !== undefined && (
              <div className="grid gap-1.5">
                <Label htmlFor="task-stage" className={fieldLabel}>Fase</Label>
                <Select value={statusId} onValueChange={setStatusId} disabled={statuses.length === 0}>
                  <SelectTrigger id="task-stage" className="w-full"><SelectValue placeholder="Prima fase" /></SelectTrigger>
                  <SelectContent>{statuses.map((x) => <SelectItem key={x.id} value={x.id}>{x.name}</SelectItem>)}</SelectContent>
                </Select>
              </div>
            )}
            <div className="grid gap-1.5">
              <Label htmlFor="task-priority" className={fieldLabel}>Priorità</Label>
              <PrioritySelect id="task-priority" value={priority} onChange={setPriority} />
            </div>
            <div className={`grid gap-1.5 ${projectId !== undefined ? '' : 'sm:order-first'}`}>
              <Label htmlFor="task-assignee" className={fieldLabel}>Responsabile</Label>
              <Select value={assignee} onValueChange={setAssignee}>
                <SelectTrigger id="task-assignee" className="w-full"><SelectValue placeholder="Persona o micro team" /></SelectTrigger>
                <SelectContent>
                  {activeStaff.map((x) => <SelectItem key={x.id} value={`p:${x.id}`}>{x.displayName}</SelectItem>)}
                  {(teams.data ?? []).filter((t) => t.isActive).map((t) => <SelectItem key={t.id} value={`t:${t.id}`}>Micro team · {t.name}</SelectItem>)}
                </SelectContent>
              </Select>
            </div>
            <div className="grid gap-1.5">
              <Label htmlFor="task-due" className={fieldLabel}>Scadenza</Label>
              <div className="flex gap-2">
                <Input id="task-due" type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
                {dueDate && <Input type="time" aria-label="Ora (facoltativa)" className="w-[92px] shrink-0" value={dueTime} onChange={(e) => setDueTime(e.target.value)} />}
              </div>
            </div>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="task-participants" className={fieldLabel}>Partecipanti</Label>
            {people.length > 0 && (
              <ul className="flex flex-wrap gap-1.5">
                {people.map((id) => {
                  const name = activeStaff.find((x) => x.id === id)?.displayName ?? 'Persona'
                  return (
                    <li key={id} className="inline-flex items-center gap-1 rounded-full bg-[#f1f5fb] px-2.5 py-0.5 text-[13px] text-title">
                      {name}
                      <button type="button" aria-label={`Togli ${name}`} onClick={() => setParticipants(participants.filter((x) => x !== id))}
                        className="text-muted-foreground hover:text-danger-foreground"><RiCloseLine className="size-3.5" aria-hidden /></button>
                    </li>
                  )
                })}
              </ul>
            )}
            <Select value="" onValueChange={(v) => setParticipants([...participants, v])}>
              <SelectTrigger id="task-participants" className="w-full"><SelectValue placeholder="Aggiungi persone…" /></SelectTrigger>
              <SelectContent>
                {activeStaff.filter((x) => x.id !== assigneeId && !people.includes(x.id)).map((x) => <SelectItem key={x.id} value={x.id}>{x.displayName}</SelectItem>)}
              </SelectContent>
            </Select>
          </div>
          {!inherited && (
            <div className="grid gap-1.5">
              <Label htmlFor="task-customer" className={fieldLabel}>Cliente (facoltativo)</Label>
              <CustomerPicker id="task-customer" value={customer} onChange={setCustomer} />
            </div>
          )}
          <div className="grid gap-1.5">
            <Label htmlFor="task-description" className={fieldLabel}>Descrizione</Label>
            <textarea id="task-description" className={textareaClass} maxLength={10000} value={description} placeholder="Dettagli, link, note…"
              onChange={(e) => setDescription(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="task-checklist" className={fieldLabel}>Checklist (una voce per riga)</Label>
            <textarea id="task-checklist" className={`${textareaClass} min-h-16`} value={checklist} onChange={(e) => setChecklist(e.target.value)} />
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
