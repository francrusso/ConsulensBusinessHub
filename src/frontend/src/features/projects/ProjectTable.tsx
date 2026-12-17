import { useMemo, useState } from 'react'
import { Link } from 'react-router'
import { RiAddLine, RiArrowDownLine, RiArrowUpLine, RiCloseLine, RiDeleteBinLine } from '@remixicon/react'
import { ListMessage } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCan } from '@/features/auth/useCurrentUser'
import { FieldInput } from '@/features/tasks/TaskExtras'
import { type CustomFieldType, type FieldOption, type TaskDetail, formatDay, formatDue, formatMinutes, priorityColors, priorityLabels, useTaskMutation } from '@/features/tasks/api'
import { ApiError, apiPatch, apiPost, apiPut, errorMessage } from '@/lib/api'
import {
  type CustomField, type ProjectDetail, type TableFilter, type TableQuery, type TableView, type TemplateSummary, fieldTypeLabels, useProjectFields,
  useProjectMutation, useProjectTable, useTableView, useTemplates,
} from './api'

const standard = [['title', 'Titolo'], ['status', 'Stato'], ['assignee', 'Responsabile'], ['priority', 'Priorità'], ['start', 'Inizio'], ['due', 'Scadenza'],
  ['estimate', 'Stima'], ['time', 'Tempo']] as const

/**
 * Table view (REQ-PRJ-106): chosen columns, filters, sorting on the server, values edited in the cell. The layout of the table is kept
 * per person and project (TableViewPreferences).
 */
export function ProjectTableView({ project }: { project: ProjectDetail }) {
  const id = project.project.id
  const saved = useTableView(id)
  const [edited, setView] = useState<TableView | null>(null)
  const view = edited ?? saved.data ?? null
  const query: TableQuery = useMemo(() => ({ sort: view?.sort, descending: view?.descending, filters: view?.filters ?? [], includeDone: view?.includeDone ?? true }), [view])
  const table = useProjectTable(id, query, view !== null)
  const persist = useProjectMutation((v: TableView) => apiPut<TableView>(`/projects/${id}/table-view`, v))
  const canWrite = useCan('tasks.write')
  const [columnsOpen, setColumnsOpen] = useState(false)

  if (saved.isPending || view === null) return <ListMessage>Caricamento…</ListMessage>
  const update = (patch: Partial<TableView>) => { const next = { ...view, ...patch }; setView(next); persist.mutate(next) }
  const fields = table.data?.fields ?? []
  const allColumns: [string, string][] = [...standard.map(([k, l]) => [k, l] as [string, string]), ...fields.map((f) => [f.id, f.name] as [string, string])]
  const columns = (view.columns?.length ? view.columns : allColumns.map(([k]) => k)).filter((c) => allColumns.some(([k]) => k === c))
  const statusName = (sid?: string | null) => project.statuses.find((s) => s.id === sid)?.name ?? ''
  const sortBy = (c: string) => update({ sort: c, descending: view.sort === c ? !view.descending : false })

  return (
    <div className="border-t">
      <div className="flex flex-wrap items-center gap-2 px-[22px] py-3">
        <FilterBar fields={fields} project={project} filters={view.filters ?? []} onChange={(filters) => update({ filters })} />
        <div className="flex-1" />
        <label className="flex items-center gap-1.5 text-sm text-foreground">
          <Checkbox checked={view.includeDone ?? true} onCheckedChange={(v) => update({ includeDone: v === true })} /> Mostra le fatte
        </label>
        <Button variant="outline" onClick={() => setColumnsOpen(true)}>Colonne</Button>
      </div>
      {table.isPending ? <ListMessage>Caricamento…</ListMessage>
        : table.isError ? <ListMessage error>{errorMessage(table.error)}</ListMessage>
          : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[720px] border-collapse text-sm">
                <thead>
                  <tr className="border-y text-left">
                    {columns.map((c) => {
                      const label = allColumns.find(([k]) => k === c)?.[1] ?? c
                      return (
                        <th key={c} scope="col" className="px-3 py-3 text-[12px] font-medium tracking-[.08em] whitespace-nowrap text-[#8496ab] uppercase first:pl-[22px]"
                          aria-sort={view.sort === c ? (view.descending ? 'descending' : 'ascending') : undefined}>
                          <button type="button" onClick={() => sortBy(c)} className="inline-flex items-center gap-1 tracking-[.08em] uppercase hover:text-title">
                            {label}{view.sort === c && (view.descending ? <RiArrowDownLine className="size-3.5" aria-hidden /> : <RiArrowUpLine className="size-3.5" aria-hidden />)}
                          </button>
                        </th>
                      )
                    })}
                  </tr>
                </thead>
                <tbody>
                  {table.data.rows.map(({ task: t }) => (
                    <tr key={t.id} className="border-b border-line align-top hover:bg-[#f5f9ff]">
                      {columns.map((c) => {
                        const field = fields.find((f) => f.id === c)
                        if (field) {
                          return (
                            <td key={c} className="min-w-40 px-3 py-2 first:pl-[22px]">
                              <FieldInput key={`${t.id}-${t.version}`} task={t}
                                field={{ fieldId: field.id, name: field.name, type: field.type, options: field.options, value: table.data.rows.find((r) => r.task.id === t.id)?.fields[field.id] ?? null }}
                                disabled={!canWrite} />
                            </td>
                          )
                        }
                        return (
                          <td key={c} className="px-3 py-3 first:pl-[22px]">
                            {c === 'title' && (
                              <Link to={`/attivita/${t.id}`} className={`font-medium ${t.parentTaskId ? 'pl-5' : ''} ${t.status === 'Done' ? 'text-muted-foreground line-through' : 'text-title'}`}>
                                {t.parentTaskId ? '↳ ' : ''}{t.title}
                              </Link>
                            )}
                            {c === 'status' && <StatusCell project={project} taskId={t.id} version={t.version} value={t.projectStatusId ?? ''} disabled={!canWrite} label={statusName(t.projectStatusId)} />}
                            {c === 'assignee' && <span className="text-foreground">{t.assignee?.name ?? t.assigneeMicroTeam?.name ?? '—'}</span>}
                            {c === 'priority' && t.priority && t.priority !== 'None' && <span className="font-medium" style={{ color: priorityColors[t.priority] }}>{priorityLabels[t.priority]}</span>}
                            {c === 'due' && <span className={t.overdue ? 'font-medium text-danger-foreground' : 'text-foreground'}>{t.dueDate ? formatDue(t) : '—'}</span>}
                            {c === 'start' && <span className="text-foreground">{t.startDate ? formatDay(t.startDate) : '—'}</span>}
                            {c === 'estimate' && <span className="text-foreground">{t.estimateMinutes ? formatMinutes(t.estimateMinutes) : '—'}</span>}
                            {c === 'time' && <span className={t.estimateMinutes && (t.timeMinutes ?? 0) > t.estimateMinutes ? 'font-medium text-danger-foreground' : 'text-foreground'}>
                              {t.timeMinutes ? formatMinutes(t.timeMinutes) : '—'}</span>}
                          </td>
                        )
                      })}
                    </tr>
                  ))}
                  {table.data.rows.length === 0 && <tr><td colSpan={columns.length} className="px-3 py-6 text-center text-muted-foreground">Nessuna attività.</td></tr>}
                </tbody>
              </table>
              {table.data.nextCursor && <p className="px-[22px] py-2 text-[13px] text-muted-foreground">Mostrate le prime 500 di {table.data.total}: restringi con i filtri.</p>}
            </div>
          )}
      {columnsOpen && <ColumnsDialog all={allColumns} chosen={columns} onClose={() => setColumnsOpen(false)} onSave={(c) => { update({ columns: c }); setColumnsOpen(false) }} />}
    </div>
  )
}

function StatusCell({ project, taskId, version, value, disabled, label }: { project: ProjectDetail; taskId: number; version: number; value: string; disabled: boolean; label: string }) {
  const move = useTaskMutation((statusId: string) => apiPatch<TaskDetail>(`/tasks/${taskId}`, { projectStatusId: statusId, confirmOpenSubtasks: true }, version))
  if (disabled) return <span>{label}</span>
  return (
    <Select value={value} onValueChange={(v) => move.mutate(v)}>
      <SelectTrigger className="h-8 w-40" aria-label="Stato"><SelectValue /></SelectTrigger>
      <SelectContent>{project.statuses.map((s) => <SelectItem key={s.id} value={s.id}>{s.name}</SelectItem>)}</SelectContent>
    </Select>
  )
}

function FilterBar({ fields, project, filters, onChange }: { fields: CustomField[]; project: ProjectDetail; filters: TableFilter[]; onChange: (f: TableFilter[]) => void }) {
  const [column, setColumn] = useState('')
  const [value, setValue] = useState('')
  const options: [string, string][] = [['status', 'Stato'], ['priority', 'Priorità'], ['title', 'Titolo'], ...fields.map((f) => [f.id, f.name] as [string, string])]
  const label = (f: TableFilter) => {
    const name = options.find(([k]) => k === f.column)?.[1] ?? f.column
    const field = fields.find((x) => x.id === f.column)
    const shown = f.column === 'status' ? project.statuses.find((s) => s.id === f.value)?.name
      : f.column === 'priority' ? priorityLabels[f.value as keyof typeof priorityLabels]
        : field?.options.find((o) => o.id === f.value)?.label ?? f.value
    return f.op === 'empty' ? `${name}: vuoto` : `${name}: ${shown}`
  }
  const choices = column === 'status' ? project.statuses.map((s) => [s.id, s.name] as [string, string])
    : column === 'priority' ? (Object.keys(priorityLabels) as (keyof typeof priorityLabels)[]).map((p) => [p, priorityLabels[p]] as [string, string])
      : fields.find((f) => f.id === column)?.options.map((o) => [o.id, o.label] as [string, string])
  const add = () => {
    if (!column) return
    const op = choices ? 'eq' : value ? 'contains' : 'empty'
    onChange([...filters, { column, op, value: value || null }])
    setColumn(''); setValue('')
  }
  return (
    <div className="flex flex-wrap items-center gap-2">
      {filters.map((f, i) => (
        <span key={i} className="inline-flex items-center gap-1 rounded-full bg-[#e2edfc] px-2.5 py-0.5 text-[13px] text-primary">
          {label(f)}
          <button type="button" aria-label={`Togli il filtro ${label(f)}`} onClick={() => onChange(filters.filter((_, j) => j !== i))}><RiCloseLine className="size-3.5" aria-hidden /></button>
        </span>
      ))}
      <Select value={column} onValueChange={(v) => { setColumn(v); setValue('') }}>
        <SelectTrigger className="h-8 w-40" aria-label="Filtra per"><SelectValue placeholder="Filtra per…" /></SelectTrigger>
        <SelectContent>{options.map(([k, l]) => <SelectItem key={k} value={k}>{l}</SelectItem>)}</SelectContent>
      </Select>
      {column && (choices ? (
        <Select value={value} onValueChange={setValue}>
          <SelectTrigger className="h-8 w-40" aria-label="Valore"><SelectValue placeholder="Valore" /></SelectTrigger>
          <SelectContent>{choices.map(([k, l]) => <SelectItem key={k} value={k}>{l}</SelectItem>)}</SelectContent>
        </Select>
      ) : <Input className="h-8 w-40" aria-label="Contiene" placeholder="Contiene (vuoto = campo vuoto)" value={value} onChange={(e) => setValue(e.target.value)} />)}
      {column && <Button variant="outline" size="sm" disabled={!!choices && !value} onClick={add}>Aggiungi filtro</Button>}
    </div>
  )
}

function ColumnsDialog({ all, chosen, onClose, onSave }: { all: [string, string][]; chosen: string[]; onClose: () => void; onSave: (c: string[]) => void }) {
  const [rows, setRows] = useState(() => [...chosen, ...all.map(([k]) => k).filter((k) => !chosen.includes(k))])
  const [on, setOn] = useState(() => new Set(chosen))
  const swap = (i: number, j: number) => setRows((r) => { const c = [...r]; [c[i], c[j]] = [c[j], c[i]]; return c })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader><DialogTitle>Colonne della tabella</DialogTitle><DialogDescription>La scelta vale solo per te, in questo progetto.</DialogDescription></DialogHeader>
        <ul className="flex flex-col gap-1">
          {rows.map((k, i) => (
            <li key={k} className="flex items-center gap-2">
              <Checkbox checked={on.has(k)} disabled={k === 'title'} aria-label={all.find(([x]) => x === k)?.[1]}
                onCheckedChange={(v) => setOn((s) => { const n = new Set(s); if (v === true) n.add(k); else n.delete(k); return n })} />
              <span className="flex-1 text-sm text-title">{all.find(([x]) => x === k)?.[1]}</span>
              <Button variant="ghost" size="icon" aria-label="Sposta su" disabled={i === 0} onClick={() => swap(i, i - 1)}><RiArrowUpLine /></Button>
              <Button variant="ghost" size="icon" aria-label="Sposta giù" disabled={i === rows.length - 1} onClick={() => swap(i, i + 1)}><RiArrowDownLine /></Button>
            </li>
          ))}
        </ul>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button onClick={() => onSave(rows.filter((k) => on.has(k) || k === 'title'))}>Salva</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

type FieldDraft = { name: string; type: CustomFieldType; options: FieldOption[] }

/** Custom fields of the project (REQ-PRJ-105): the type never changes; removing an option still in use asks first. */
export function FieldsEditor({ project, onClose }: { project: ProjectDetail; onClose: () => void }) {
  const id = project.project.id
  const fields = useProjectFields(id)
  const [draft, setDraft] = useState<FieldDraft>({ name: '', type: 'Text', options: [] })
  const [key, setKey] = useState(() => crypto.randomUUID())
  const create = useProjectMutation(() => apiPost<CustomField>('/custom-fields', { projectId: id, ...draft, options: draft.options.length ? draft.options : null }, { idempotencyKey: key }),
    'Campo creato', () => { setDraft({ name: '', type: 'Text', options: [] }); setKey(crypto.randomUUID()) })
  const withOptions = draft.type === 'Dropdown' || draft.type === 'MultiSelect'
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Campi personalizzati</DialogTitle>
          <DialogDescription>Quelli dello spazio valgono per tutti i suoi progetti e li gestisce un Super Amministratore; qui si aggiungono quelli del progetto.</DialogDescription>
        </DialogHeader>
        {fields.isPending ? <ListMessage>Caricamento…</ListMessage> : fields.isError ? <ListMessage error>{errorMessage(fields.error)}</ListMessage> : (
          <ul className="flex flex-col divide-y rounded-[10px] border">
            {fields.data.length === 0 && <li className="px-3 py-3 text-sm text-muted-foreground">Nessun campo.</li>}
            {fields.data.map((f) => <FieldRow key={f.id} field={f} />)}
          </ul>
        )}
        <form className="flex flex-col gap-2 rounded-[10px] bg-muted/50 p-3" onSubmit={(e) => { e.preventDefault(); create.mutate(undefined) }}>
          <div className="flex gap-2">
            <Input aria-label="Nome del nuovo campo" placeholder="Nome del campo" maxLength={100} value={draft.name} onChange={(e) => setDraft({ ...draft, name: e.target.value })} />
            <Select value={draft.type} onValueChange={(v) => setDraft({ ...draft, type: v as CustomFieldType })}>
              <SelectTrigger className="w-44" aria-label="Tipo"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(fieldTypeLabels) as CustomFieldType[]).map((t) => <SelectItem key={t} value={t}>{fieldTypeLabels[t]}</SelectItem>)}</SelectContent>
            </Select>
            <Button type="submit" disabled={!draft.name.trim() || (withOptions && draft.options.length === 0) || create.isPending}><RiAddLine aria-hidden /> Aggiungi</Button>
          </div>
          {withOptions && <OptionsEditor options={draft.options} onChange={(options) => setDraft({ ...draft, options })} />}
        </form>
        <DialogFooter><Button variant="outline" onClick={onClose}>Chiudi</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function FieldRow({ field }: { field: CustomField }) {
  const [options, setOptions] = useState(field.options)
  const [confirm, setConfirm] = useState<string | null>(null)
  const save = useProjectMutation((body: Record<string, unknown>) => apiPatch<CustomField>(`/custom-fields/${field.id}`, body, field.version), 'Campo aggiornato')
  const send = (body: Record<string, unknown>) => save.mutate(body, {
    onError: (e) => { if (e instanceof ApiError && e.status === 409) setConfirm(e.problem.detail ?? e.message) },
  })
  const readOnly = field.spaceId !== null
  return (
    <li className="flex flex-col gap-2 px-3 py-2">
      <div className="flex items-center gap-2">
        <span className={`flex-1 text-sm ${field.isArchived ? 'text-muted-foreground line-through' : 'text-title'}`}>{field.name}</span>
        <span className="text-[12px] text-muted-foreground">{fieldTypeLabels[field.type]}{readOnly ? ' · dello spazio' : ''} · {field.values} valori</span>
        {!readOnly && <Button variant="ghost" size="sm" onClick={() => send({ isArchived: !field.isArchived })}>{field.isArchived ? 'Ripristina' : 'Archivia'}</Button>}
      </div>
      {!readOnly && field.options.length > 0 && (
        <>
          <OptionsEditor options={options} onChange={setOptions} />
          {JSON.stringify(options) !== JSON.stringify(field.options) && (
            <div className="flex gap-2"><Button size="sm" onClick={() => send({ options })}>Salva opzioni</Button><Button size="sm" variant="outline" onClick={() => setOptions(field.options)}>Annulla</Button></div>
          )}
        </>
      )}
      {confirm && (
        <div className="flex items-center gap-2 rounded-[8px] bg-[#fff6e0] px-3 py-2 text-sm text-[#8a5a00]">
          <span className="flex-1">{confirm}</span>
          <Button size="sm" onClick={() => { save.mutate({ options, confirmRemovedOptions: true }); setConfirm(null) }}>Conferma</Button>
          <Button size="sm" variant="outline" onClick={() => setConfirm(null)}>Annulla</Button>
        </div>
      )}
    </li>
  )
}

function OptionsEditor({ options, onChange }: { options: FieldOption[]; onChange: (o: FieldOption[]) => void }) {
  const [label, setLabel] = useState('')
  return (
    <div className="flex flex-wrap items-center gap-1.5">
      {options.map((o) => (
        <span key={o.id} className="inline-flex items-center gap-1 rounded-full bg-card px-2.5 py-0.5 text-[13px] text-title ring-1 ring-border">
          {o.label}
          <button type="button" aria-label={`Togli l'opzione ${o.label}`} onClick={() => onChange(options.filter((x) => x.id !== o.id))}><RiDeleteBinLine className="size-3.5" aria-hidden /></button>
        </span>
      ))}
      <Input className="h-8 w-40" aria-label="Nuova opzione" placeholder="Nuova opzione" maxLength={60} value={label} onChange={(e) => setLabel(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Enter' && label.trim()) { e.preventDefault(); onChange([...options, { id: crypto.randomUUID().slice(0, 8), label: label.trim(), color: null }]); setLabel('') }
        }} />
    </div>
  )
}

/** One task from a task template (REQ-PRJ-107), into this project; due dates count from the chosen day. */
export function FromTemplateDialog({ project, onClose }: { project: ProjectDetail; onClose: () => void }) {
  const templates = useTemplates('Task', project.project.spaceId)
  const [templateId, setTemplateId] = useState('')
  const [startDate, setStartDate] = useState(() => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Rome' }).format(new Date()))
  const [key] = useState(() => crypto.randomUUID())
  const make = useProjectMutation(() => apiPost<TaskDetail>(`/task-templates/${templateId}/instantiate`, { projectId: project.project.id, startDate }, { idempotencyKey: key }),
    'Attività creata dal modello', onClose)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader><DialogTitle>Attività da modello</DialogTitle><DialogDescription>Crea una sola attività, con sotto-attività e checklist del modello.</DialogDescription></DialogHeader>
        <TemplateSelect templates={templates.data ?? []} value={templateId} onChange={setTemplateId} />
        <div className="grid gap-1.5"><Label htmlFor="template-start">Le scadenze contano da</Label><Input id="template-start" type="date" value={startDate} onChange={(e) => setStartDate(e.target.value)} /></div>
        {templates.data?.length === 0 && <p className="text-sm text-muted-foreground">Non ci sono ancora modelli di attività per questo spazio.</p>}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button disabled={!templateId || !startDate || make.isPending} onClick={() => make.mutate(undefined)}>Crea</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function TemplateSelect({ templates, value, onChange }: { templates: TemplateSummary[]; value: string; onChange: (v: string) => void }) {
  return (
    <div className="grid gap-1.5">
      <Label htmlFor="template-pick">Modello</Label>
      <Select value={value} onValueChange={onChange}>
        <SelectTrigger id="template-pick" className="w-full"><SelectValue placeholder="Scegli il modello" /></SelectTrigger>
        <SelectContent>{templates.map((t) => <SelectItem key={t.id} value={t.id}>{t.name}{t.spaceId ? '' : ' (tutti gli spazi)'}</SelectItem>)}</SelectContent>
      </Select>
    </div>
  )
}

/** "Salva come modello" for the project, and a new task template written by hand. */
export function SaveTemplatesDialog({ project, onClose }: { project: ProjectDetail; onClose: () => void }) {
  const [name, setName] = useState(project.project.name)
  const [taskTitle, setTaskTitle] = useState('')
  const [subtasks, setSubtasks] = useState('')
  const [keys] = useState(() => [crypto.randomUUID(), crypto.randomUUID()])
  const saveProject = useProjectMutation(() => apiPost(`/projects/${project.project.id}/save-as-template`, { name }, { idempotencyKey: keys[0] }), 'Modello di progetto salvato', onClose)
  const saveTask = useProjectMutation(() => apiPost('/task-templates', {
    spaceId: project.project.spaceId, name: taskTitle,
    content: { title: taskTitle, subtasks: subtasks.split('\n').map((s) => s.trim()).filter(Boolean).map((title) => ({ title })) },
  }, { idempotencyKey: keys[1] }), 'Modello di attività salvato', onClose)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader><DialogTitle>Modelli</DialogTitle><DialogDescription>I modelli salvati qui valgono per lo spazio {project.project.spaceName}.</DialogDescription></DialogHeader>
        <section className="flex flex-col gap-2">
          <h3 className="text-sm font-medium text-title">Salva il progetto come modello</h3>
          <p className="text-[13px] text-muted-foreground">Stati, campi del progetto e attività con le scadenze relative all'inizio.</p>
          <div className="flex gap-2"><Input aria-label="Nome del modello di progetto" maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
            <Button disabled={!name.trim() || saveProject.isPending} onClick={() => saveProject.mutate(undefined)}>Salva</Button></div>
        </section>
        <section className="flex flex-col gap-2 border-t pt-4">
          <h3 className="text-sm font-medium text-title">Nuovo modello di attività</h3>
          <Input aria-label="Titolo dell'attività del modello" placeholder="Titolo" maxLength={100} value={taskTitle} onChange={(e) => setTaskTitle(e.target.value)} />
          <textarea aria-label="Sotto-attività, una per riga" placeholder="Sotto-attività, una per riga" className="min-h-20 rounded-[9px] border bg-card px-3 py-2 text-sm"
            value={subtasks} onChange={(e) => setSubtasks(e.target.value)} />
          <div><Button variant="outline" disabled={!taskTitle.trim() || saveTask.isPending} onClick={() => saveTask.mutate(undefined)}>Salva modello di attività</Button></div>
        </section>
      </DialogContent>
    </Dialog>
  )
}
