import { useState } from 'react'
import { Link } from 'react-router'
import { RiAddLine, RiCheckboxBlankCircleLine, RiCheckboxCircleFill, RiCloseLine, RiUserFollowLine, RiUserUnfollowLine } from '@remixicon/react'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { apiDelete, apiPatch, apiPost, apiPut } from '@/lib/api'
import { toast } from 'sonner'
import {
  type TaskDetail, type TaskField, type TaskPriority, type TaskSummary, formatDue, priorityColors, priorityLabels,
  useTaskMutation,
} from './api'
import { SectionTitle } from './SectionTitle'

export function PrioritySelect({ value, disabled, onChange, id }: { value: TaskPriority; disabled?: boolean; onChange: (p: TaskPriority) => void; id?: string }) {
  return (
    <Select value={value} disabled={disabled} onValueChange={(v) => onChange(v as TaskPriority)}>
      <SelectTrigger id={id} className="w-full" aria-label={id ? undefined : 'Priorità'}><SelectValue /></SelectTrigger>
      <SelectContent>
        {(['Urgent', 'High', 'Normal', 'Low', 'None'] as TaskPriority[]).map((p) => (
          <SelectItem key={p} value={p}>
            <span className="inline-flex items-center gap-2"><span className="size-2 rounded-full" style={{ background: priorityColors[p] }} aria-hidden />{priorityLabels[p]}</span>
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

/** Subtasks (REQ-PRJ-102): one level, in the task's project; ticking one completes it. */
export function Subtasks({ detail, canWrite }: { detail: TaskDetail; canWrite: boolean }) {
  const t = detail.task
  const [title, setTitle] = useState('')
  const [key, setKey] = useState(() => crypto.randomUUID())
  const add = useTaskMutation(() => apiPost<TaskDetail>('/tasks', {
    title, parentTaskId: t.id, assigneeStaffUserId: t.assignee?.staffUserId ?? null, assigneeMicroTeamId: t.assignee ? null : t.assigneeMicroTeam?.id ?? null,
  }, { idempotencyKey: key }), undefined, () => { setTitle(''); setKey(crypto.randomUUID()) })
  if (t.parentTaskId) return null
  const subs = detail.subtasks ?? []
  return (
    <section className="pt-7">
      <SectionTitle>
        Sotto-attività {subs.length > 0 && <span className="font-normal text-muted-foreground">{subs.filter((s) => s.status === 'Done').length}/{subs.length}</span>}
      </SectionTitle>
      <ul className="flex flex-col gap-2">{subs.map((s) => <SubtaskRow key={s.id} task={s} canWrite={canWrite} />)}</ul>
      {canWrite && (
        <form className="mt-2 flex gap-2" onSubmit={(e) => { e.preventDefault(); if (title.trim()) add.mutate(undefined) }}>
          <Input aria-label="Nuova sotto-attività" placeholder="Aggiungi una sotto-attività" value={title} maxLength={300} onChange={(e) => setTitle(e.target.value)} />
          <Button type="submit" variant="outline" disabled={!title.trim() || add.isPending}><RiAddLine aria-hidden /> Aggiungi</Button>
        </form>
      )}
    </section>
  )
}

function SubtaskRow({ task, canWrite }: { task: TaskSummary; canWrite: boolean }) {
  const done = task.status === 'Done'
  const toggle = useTaskMutation(() => apiPatch<TaskDetail>(`/tasks/${task.id}`, { status: done ? 'Todo' : 'Done' }, task.version))
  return (
    <li className="flex min-h-[46px] items-center gap-3 rounded-[10px] bg-[#f6f8fc] px-3.5 py-2">
      <button type="button" disabled={!canWrite || toggle.isPending} onClick={() => toggle.mutate(undefined)} aria-label={done ? `Riapri ${task.title}` : `Completa ${task.title}`}
        className="text-muted-foreground hover:text-primary disabled:opacity-50">
        {done ? <RiCheckboxCircleFill className="size-5 text-success-foreground" aria-hidden /> : <RiCheckboxBlankCircleLine className="size-5" aria-hidden />}
      </button>
      <Link to={`/attivita/${task.id}`} className={`flex-1 truncate text-[15px] ${done ? 'text-muted-foreground line-through' : 'text-title'}`}>{task.title}</Link>
      <span className={`text-[13px] ${task.overdue ? 'font-medium text-[#b12a38]' : 'text-foreground'}`}>{task.dueDate ? formatDue(task) : ''}</span>
      <span className="w-28 truncate text-right text-[13px] text-foreground">{task.assignee?.name ?? task.assigneeMicroTeam?.name ?? ''}</span>
    </li>
  )
}

/** Participants (D-138): they follow the task and hear of comments and status changes; anyone can follow or leave it. */
export function Participants({ detail, canWrite, meId }: { detail: TaskDetail; canWrite: boolean; meId?: string }) {
  const t = detail.task
  const staff = useStaff()
  const people = detail.participantList ?? []
  const set = useTaskMutation((ids: string[]) => apiPut<TaskDetail>(`/tasks/${t.id}/participants`, ids, t.version))
  const follow = useTaskMutation(async (on: boolean) => { if (on) await apiPost<TaskDetail>(`/tasks/${t.id}/follow`); else await apiDelete(`/tasks/${t.id}/follow`) })
  const ids = people.map((p) => p.staffUserId)
  const candidates = (staff.data ?? []).filter((s) => s.isActive && !ids.includes(s.id) && s.id !== t.assignee?.staffUserId)
  const isResponsible = meId !== undefined && meId === t.assignee?.staffUserId
  return (
    <div className="flex flex-col gap-1.5">
      {people.length === 0 && <span className="text-muted-foreground">Nessuno</span>}
      <ul className="flex flex-wrap gap-1.5">
        {people.map((p) => (
          <li key={p.staffUserId} className="inline-flex items-center gap-1 rounded-full bg-[#f1f5fb] px-2.5 py-0.5 text-[13px] text-title">
            {p.name}
            {canWrite && <button type="button" aria-label={`Togli ${p.name}`} onClick={() => set.mutate(ids.filter((x) => x !== p.staffUserId))}
              className="text-muted-foreground hover:text-danger-foreground"><RiCloseLine className="size-3.5" aria-hidden /></button>}
          </li>
        ))}
      </ul>
      {canWrite && (
        <div className="flex gap-2">
          <Select value="" onValueChange={(v) => set.mutate([...ids, v])}>
            <SelectTrigger className="flex-1" aria-label="Aggiungi un partecipante"><SelectValue placeholder="Aggiungi…" /></SelectTrigger>
            <SelectContent>{candidates.map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent>
          </Select>
          {!isResponsible && (
            <Button variant="outline" disabled={follow.isPending} onClick={() => follow.mutate(!detail.followedByMe)}>
              {detail.followedByMe ? <><RiUserUnfollowLine aria-hidden /> Non seguire</> : <><RiUserFollowLine aria-hidden /> Segui</>}
            </Button>
          )}
        </div>
      )}
    </div>
  )
}

/** Custom fields of the task's project and space (REQ-PRJ-105): one input per type; the server checks the value. */
export function CustomFields({ detail, canWrite }: { detail: TaskDetail; canWrite: boolean }) {
  const fields = detail.fields ?? []
  if (fields.length === 0) return null
  return (
    <div className="flex flex-col gap-3 border-t border-line pt-4">
      {fields.map((f) => (
        <div key={f.fieldId} className="grid gap-1.5">
          <span className="text-muted-foreground">{f.name}</span>
          <FieldInput task={detail.task} field={f} disabled={!canWrite} />
        </div>
      ))}
    </div>
  )
}

export function FieldInput({ task, field, disabled }: { task: TaskSummary; field: TaskField; disabled?: boolean }) {
  const staff = useStaff()
  const save = useTaskMutation((value: unknown) => apiPut<TaskDetail>(`/tasks/${task.id}/fields/${field.fieldId}`, { value }, task.version))
  const current = field.value
  const [text, setText] = useState(current == null ? '' : String(current))
  const commit = (raw: string) => {
    const trimmed = raw.trim()
    if (trimmed === (current == null ? '' : String(current))) return
    if (field.type === 'Number' || field.type === 'Currency') {
      if (trimmed && Number.isNaN(Number(trimmed.replace(',', '.')))) { toast.error('Scrivi un numero.'); return }
      save.mutate(trimmed ? Number(trimmed.replace(',', '.')) : null)
    } else save.mutate(trimmed || null)
  }
  const label = `Campo ${field.name}`
  switch (field.type) {
    case 'Checkbox':
      return <Checkbox aria-label={label} checked={current === true} disabled={disabled} onCheckedChange={(v) => save.mutate(v === true)} />
    case 'Dropdown':
      return (
        <Select value={typeof current === 'string' ? current : '__none'} disabled={disabled} onValueChange={(v) => save.mutate(v === '__none' ? null : v)}>
          <SelectTrigger className="w-full" aria-label={label}><SelectValue /></SelectTrigger>
          <SelectContent>
            <SelectItem value="__none">—</SelectItem>
            {field.options.map((o) => <SelectItem key={o.id} value={o.id}>{o.label}</SelectItem>)}
          </SelectContent>
        </Select>
      )
    case 'MultiSelect': {
      const chosen = Array.isArray(current) ? (current as string[]) : []
      return (
        <div className="flex flex-wrap gap-1.5" role="group" aria-label={label}>
          {field.options.map((o) => {
            const on = chosen.includes(o.id)
            return (
              <button key={o.id} type="button" disabled={disabled} aria-pressed={on}
                onClick={() => save.mutate(on ? chosen.filter((x) => x !== o.id) : [...chosen, o.id])}
                className={`rounded-full border px-2.5 py-0.5 text-[13px] ${on ? 'border-primary bg-[#e2edfc] text-primary' : 'text-foreground'}`}>{o.label}</button>
            )
          })}
        </div>
      )
    }
    case 'Person':
      return (
        <Select value={typeof current === 'string' ? current : '__none'} disabled={disabled} onValueChange={(v) => save.mutate(v === '__none' ? null : v)}>
          <SelectTrigger className="w-full" aria-label={label}><SelectValue /></SelectTrigger>
          <SelectContent>
            <SelectItem value="__none">—</SelectItem>
            {(staff.data ?? []).filter((s) => s.isActive || s.id === current).map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}
          </SelectContent>
        </Select>
      )
    case 'Date':
      return <Input type="date" aria-label={label} value={typeof current === 'string' ? current : ''} disabled={disabled} onChange={(e) => save.mutate(e.target.value || null)} />
    case 'LongText':
      return <textarea aria-label={label} className="min-h-16 w-full rounded-[9px] border bg-card px-3 py-2 text-sm" value={text} disabled={disabled} maxLength={4000}
        onChange={(e) => setText(e.target.value)} onBlur={() => commit(text)} />
    case 'Url':
      return (
        <div className="flex items-center gap-2">
          <Input aria-label={label} value={text} disabled={disabled} placeholder="https://…" onChange={(e) => setText(e.target.value)} onBlur={() => commit(text)} />
          {/* Only http/https reach here (the server refuses the rest); rel keeps the opened page away from the Hub. */}
          {typeof current === 'string' && /^https?:\/\//i.test(current) && <a href={current} target="_blank" rel="noopener noreferrer" className="text-secondary">Apri</a>}
        </div>
      )
    default:
      return <Input aria-label={label} value={text} disabled={disabled} inputMode={field.type === 'Number' || field.type === 'Currency' ? 'decimal' : undefined}
        type={field.type === 'Email' ? 'email' : field.type === 'Phone' ? 'tel' : 'text'} onChange={(e) => setText(e.target.value)} onBlur={() => commit(text)} />
  }
}

