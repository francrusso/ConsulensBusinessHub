import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { RiDeleteBinLine } from '@remixicon/react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { ManagedNotice } from '@/components/common/ManagedNotice'
import { ListMessage, PageHeader } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { formatDateTime, useMicroTeams, useStaff } from '@/features/admin/api'
import { useCan, useCurrentUser } from '@/features/auth/useCurrentUser'
import { CustomFields, Participants, PrioritySelect, Subtasks } from './TaskExtras'
import { useStatusChange } from './useStatusChange'
import { Dependencies, RecurrenceField, ScheduleFields, TaskTimeSection } from './Planning'
import { WorkAttachments } from './WorkAttachments'
import { apiDelete, apiPatch, apiPost, errorMessage } from '@/lib/api'
import { textareaClass } from './NewTaskDialog'
import { type TaskDetail, type TaskStatus, statusLabels, useTask, useTaskComments, useTaskMutation } from './api'

/** Dettaglio attività (REQ-ATT-002, 005): fields editable in place, checklist and comments. */
export function TaskPage() {
  const id = Number(useParams().taskId)
  const task = useTask(id)
  if (task.isPending) return <><PageHeader title="Attività" /><ListMessage>Caricamento…</ListMessage></>
  if (task.isError) return <><PageHeader title="Attività" /><ListMessage error>{errorMessage(task.error)}</ListMessage></>
  return <TaskView detail={task.data} />
}

function TaskView({ detail }: { detail: TaskDetail }) {
  const t = detail.task
  const navigate = useNavigate()
  const canWrite = useCan('tasks.write')
  // From ClickUp while it is aligned: the task itself is read only, checklist, subtasks, time, files and comments of the Hub stay free.
  const editable = canWrite && !t.readOnly
  const staff = useStaff()
  const teams = useMicroTeams()
  const [title, setTitle] = useState(t.title)
  const [description, setDescription] = useState(detail.description ?? '')
  const [confirmDelete, setConfirmDelete] = useState(false)
  const update = useTaskMutation((body: Record<string, unknown>) => apiPatch<TaskDetail>(`/tasks/${t.id}`, body, t.version), 'Attività aggiornata')
  const status = useStatusChange(t, 'Attività aggiornata')
  const me = useCurrentUser().data
  const remove = useTaskMutation(() => apiDelete(`/tasks/${t.id}`, t.version), 'Attività eliminata', () => navigate('/attivita'))
  const assignee = t.assignee ? `p:${t.assignee.staffUserId}` : t.assigneeMicroTeam ? `t:${t.assigneeMicroTeam.id}` : ''

  return (
    <>
      <PageHeader title="Attività" actions={editable && (
        <Button variant="outline" onClick={() => setConfirmDelete(true)}><RiDeleteBinLine aria-hidden /> Elimina</Button>
      )} />
      <div className="grid xl:grid-cols-[1fr_320px]">
        <div className="min-w-0 px-5 py-5 xl:border-r">
          <ManagedNotice managedBy={t.managedBy} what="L'attività" />
          {detail.parent && (
            <Link to={`/attivita/${detail.parent.id}`} className="mb-1 inline-block text-[13px] text-muted-foreground hover:text-primary">
              Sotto-attività di «{detail.parent.title}»
            </Link>
          )}
          <label htmlFor="task-title-edit" className="sr-only">Titolo</label>
          <Input id="task-title-edit" value={title} disabled={!editable} onChange={(e) => setTitle(e.target.value)}
            onBlur={() => title.trim() && title !== t.title && update.mutate({ title })}
            className="h-11 border-transparent text-[20px] font-medium md:text-[20px] text-title shadow-none hover:border-border" />
          <div className="mt-4">
            <label htmlFor="task-desc-edit" className="mb-1.5 block text-sm text-muted-foreground">Descrizione</label>
            <textarea id="task-desc-edit" className={textareaClass} value={description} disabled={!editable} maxLength={10000}
              onChange={(e) => setDescription(e.target.value)}
              onBlur={() => description !== (detail.description ?? '') && update.mutate(description.trim() ? { description } : { clearDescription: true })} />
          </div>
          <Subtasks detail={detail} canWrite={canWrite} />
          <Checklist detail={detail} canWrite={canWrite} />
          <Dependencies detail={detail} canWrite={editable} />
          <TaskTimeSection taskId={t.id} canWrite={canWrite} />
          <WorkAttachments owner="tasks" ownerId={t.id} canWrite={canWrite} variant="section" />
          <Comments taskId={t.id} canWrite={canWrite} fromClickUp={!!t.managedBy} />
        </div>
        <aside className="flex flex-col gap-4 px-5 py-5 text-sm">
          <Field label="Stato">
            <Select value={t.status} disabled={!editable} onValueChange={(v) => status.send({ status: v as TaskStatus })}>
              <SelectTrigger className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(statusLabels) as TaskStatus[]).map((s) => <SelectItem key={s} value={s}>{statusLabels[s]}</SelectItem>)}</SelectContent>
            </Select>
          </Field>
          <Field label="Priorità">
            <PrioritySelect value={t.priority ?? 'None'} disabled={!editable} onChange={(priority) => update.mutate({ priority })} />
          </Field>
          <Field label="Responsabile">
            <Select value={assignee} disabled={!editable} onValueChange={(v) => update.mutate({
              changeAssignee: true,
              assigneeStaffUserId: v.startsWith('p:') ? v.slice(2) : null,
              assigneeMicroTeamId: v.startsWith('t:') ? v.slice(2) : null,
            })}>
              <SelectTrigger className="w-full"><SelectValue placeholder="Nessuno" /></SelectTrigger>
              <SelectContent>
                {(staff.data ?? []).filter((s) => s.isActive || `p:${s.id}` === assignee).map((s) => <SelectItem key={s.id} value={`p:${s.id}`}>{s.displayName}</SelectItem>)}
                {(teams.data ?? []).filter((m) => m.isActive || `t:${m.id}` === assignee).map((m) => <SelectItem key={m.id} value={`t:${m.id}`}>Micro team · {m.name}</SelectItem>)}
              </SelectContent>
            </Select>
          </Field>
          <Field label="Partecipanti">
            <Participants detail={detail} canWrite={editable} meId={me?.id} />
          </Field>
          <ScheduleFields key={`${t.id}:${t.version}`} detail={detail} canWrite={editable} />
          <RecurrenceField detail={detail} canWrite={editable} />
          <Field label="Collegata a">
            <div className="flex flex-col gap-1">
              {t.customer ? <Link to={`/clienti/${t.customer.customerId}`} className="text-secondary">{t.customer.name}</Link> : <span className="text-muted-foreground">Nessun cliente</span>}
              {t.caseNumber && <Link to={`/pratiche/${t.caseId}`} className="text-secondary">Pratica {t.caseNumber}</Link>}
              {t.conversationId && <Link to={`/assistenza/${t.conversationId}`} className="text-secondary">Ticket #{t.conversationId}</Link>}
              {t.projectId && <Link to={`/progetti/${t.projectId}`} className="text-secondary">Progetto PJ-{t.projectId}</Link>}
            </div>
          </Field>
          <CustomFields detail={detail} canWrite={canWrite} />
          <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 border-t pt-4 text-[13px]">
            <dt className="text-muted-foreground">Creata</dt><dd>{formatDateTime(t.createdAt)}{detail.createdBy ? ` · ${detail.createdBy.name}` : ''}</dd>
            {t.completedAt && <><dt className="text-muted-foreground">Fatta</dt><dd>{formatDateTime(t.completedAt)}{detail.completedBy ? ` · ${detail.completedBy.name}` : ''}</dd></>}
          </dl>
        </aside>
      </div>
      {status.dialog}
      <ConfirmDialog open={confirmDelete} onOpenChange={setConfirmDelete} title="Eliminare l'attività?"
        description="L'attività sparisce dagli elenchi. Resta nel registro modifiche." confirmLabel="Elimina"
        onConfirm={() => remove.mutate(undefined)} pending={remove.isPending}
        {...(detail.subtasks?.length ? { description: `Insieme all'attività spariscono le sue ${detail.subtasks.length} sotto-attività. Restano nel registro modifiche.` } : {})} />
    </>
  )
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return <div className="grid gap-1.5"><span className="text-muted-foreground">{label}</span>{children}</div>
}

function Checklist({ detail, canWrite }: { detail: TaskDetail; canWrite: boolean }) {
  const id = detail.task.id
  const [text, setText] = useState('')
  const add = useTaskMutation(() => apiPost(`/tasks/${id}/checklist`, { text }), undefined, () => setText(''))
  const toggle = useTaskMutation(({ itemId, isDone }: { itemId: string; isDone: boolean }) => apiPatch(`/tasks/${id}/checklist/${itemId}`, { isDone }))
  const remove = useTaskMutation((itemId: string) => apiDelete(`/tasks/${id}/checklist/${itemId}`))
  const done = detail.checklist.filter((i) => i.isDone).length
  return (
    <section className="mt-6">
      <h2 className="mb-2 text-[15px] font-medium text-title">Checklist {detail.checklist.length > 0 && <span className="font-normal text-muted-foreground">{done}/{detail.checklist.length}</span>}</h2>
      <ul className="flex flex-col">
        {detail.checklist.map((i) => (
          <li key={i.id} className="group flex items-center gap-2.5 rounded-[7px] px-1 py-1.5 hover:bg-muted/60">
            <Checkbox checked={i.isDone} disabled={!canWrite} aria-label={i.text} onCheckedChange={(v) => toggle.mutate({ itemId: i.id, isDone: v === true })} />
            <span className={`flex-1 text-[15px] ${i.isDone ? 'text-muted-foreground line-through' : 'text-title'}`}>{i.text}</span>
            {canWrite && (
              <button type="button" aria-label={`Togli ${i.text}`} onClick={() => remove.mutate(i.id)}
                className="text-muted-foreground opacity-0 group-hover:opacity-100 hover:text-danger-foreground focus-visible:opacity-100">
                <RiDeleteBinLine className="size-4" aria-hidden />
              </button>
            )}
          </li>
        ))}
      </ul>
      {canWrite && (
        <form className="mt-2 flex gap-2" onSubmit={(e) => { e.preventDefault(); if (text.trim()) add.mutate(undefined) }}>
          <Input aria-label="Nuova voce" placeholder="Aggiungi una voce" value={text} maxLength={500} onChange={(e) => setText(e.target.value)} />
          <Button type="submit" variant="outline" disabled={!text.trim() || add.isPending}>Aggiungi</Button>
        </form>
      )}
    </section>
  )
}

function Comments({ taskId, canWrite, fromClickUp }: { taskId: number; canWrite: boolean; fromClickUp: boolean }) {
  const comments = useTaskComments(taskId)
  const [body, setBody] = useState('')
  const [key, setKey] = useState(() => crypto.randomUUID())
  const add = useTaskMutation(() => apiPost(`/tasks/${taskId}/comments`, { body }, { idempotencyKey: key }), undefined,
    () => { setBody(''); setKey(crypto.randomUUID()) })
  return (
    <section className="mt-8">
      <h2 className="mb-3 text-[15px] font-medium text-title">Commenti</h2>
      <ul className="flex flex-col gap-3">
        {comments.data?.map((c) => (
          <li key={c.id} className="rounded-[10px] border p-3">
            <div className="text-[12px] text-muted-foreground">{c.author?.name ?? c.importedAuthorName ?? 'Sistema'} · {formatDateTime(c.createdAt)}{c.editedAt ? ' · modificato' : ''}{fromClickUp && !c.managedBy ? ' · solo nel Hub' : ''}</div>
            <p className="mt-1 text-sm whitespace-pre-wrap text-title">{c.body}</p>
          </li>
        ))}
        {comments.data?.length === 0 && <li className="text-sm text-muted-foreground">Nessun commento.</li>}
      </ul>
      {canWrite && (
        <form className="mt-3 flex flex-col gap-2" onSubmit={(e) => { e.preventDefault(); add.mutate(undefined) }}>
          <label htmlFor="task-comment" className="sr-only">Nuovo commento</label>
          <textarea id="task-comment" className={textareaClass} placeholder="Scrivi un commento" value={body} maxLength={10000} onChange={(e) => setBody(e.target.value)} />
          <div><Button type="submit" disabled={!body.trim() || add.isPending}>Commenta</Button></div>
        </form>
      )}
    </section>
  )
}
