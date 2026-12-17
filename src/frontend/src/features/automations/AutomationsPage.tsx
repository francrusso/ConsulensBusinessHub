import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { RiAddLine } from '@remixicon/react'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useCan } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPost, errorMessage } from '@/lib/api'
import {
  type AutomationDetail, type AutomationState, type AutomationSummary, formatDateTime, pauseLabels, stateLabels, stateTone, useAutomationMutation, useAutomations,
} from './api'

type Filter = 'all' | AutomationState

/** Automazioni (REQ-AUT-001, 002, 011): what starts them, their state and how they went in the last 7 days. */
export function AutomationsPage() {
  const [filter, setFilter] = useState<Filter>('all')
  const [creating, setCreating] = useState(false)
  const canManage = useCan('automations.manage')
  const list = useAutomations(filter === 'all' ? null : filter)
  const items = list.data ?? []

  return (
    <Page>
      <PageHeader title="Automazioni" count={list.data?.length}
        actions={canManage && <Button onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuova automazione</Button>} />
      <FilterTabs label="Stato" value={filter} onChange={setFilter} className="border-b px-[22px] py-3" tabs={[
        { id: 'all', label: 'Tutte' }, { id: 'Active', label: 'Attive', dot: 'green' }, { id: 'Draft', label: 'Bozze', dot: 'gray' },
        { id: 'Paused', label: 'In pausa', dot: 'yellow' }, { id: 'Archived', label: 'Archiviate', dot: 'gray' },
      ]} />
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : items.length === 0 ? <ListMessage>{filter === 'all' ? 'Non ci sono ancora automazioni.' : 'Nessuna automazione in questo stato.'}</ListMessage>
            : <ul>{items.map((a) => <AutomationRow key={a.id} automation={a} />)}</ul>}
      {creating && <NewAutomationDialog onClose={() => setCreating(false)} />}
    </Page>
  )
}

function AutomationRow({ automation: a }: { automation: AutomationSummary }) {
  return (
    <li className="border-b border-line">
      <Link to={`/automazioni/${a.id}`} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-[22px] py-3 no-underline hover:bg-[#f5f9ff]">
        <span className="w-[76px] text-[13px] text-muted-foreground">{a.number}</span>
        <span className="min-w-0 flex-1">
          <span className="block truncate text-[15px] leading-[22px] font-medium text-title">{a.name}</span>
          <span className="block truncate text-[13px] leading-5 text-muted-foreground">
            {a.triggerLabel ? `Parte con: ${a.triggerLabel}` : 'Inizio non ancora scelto'}
            {a.state === 'Paused' && a.pausedReason ? ` · ${pauseLabels[a.pausedReason]}` : ''}
            {a.draftDiffers && a.state !== 'Draft' ? ' · modifiche non ancora attivate' : ''}
          </span>
        </span>
        <span className="text-[13px] text-foreground" title="Esecuzioni negli ultimi 7 giorni">
          {a.runsLast7Days} esecuzioni{a.failedLast7Days > 0 && <span className="text-danger-foreground"> · {a.failedLast7Days} non riuscite</span>}
        </span>
        <span className="hidden w-32 text-[13px] text-foreground md:block">{formatDateTime(a.updatedAt)}</span>
        <span className="flex w-[76px] justify-end"><StatusChip tone={stateTone(a.state)}>{stateLabels[a.state]}</StatusChip></span>
      </Link>
    </li>
  )
}

function NewAutomationDialog({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const create = useAutomationMutation(() => apiPost<AutomationDetail>('/automations', { name, description: description || null }, { idempotencyKey: key }),
    'Automazione creata', (d) => navigate(`/automazioni/${d.automation.id}`))
  const submit = (e: FormEvent) => { e.preventDefault(); create.mutate(undefined) }
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <form onSubmit={submit} className="space-y-4">
          <DialogHeader>
            <DialogTitle>Nuova automazione</DialogTitle>
            <DialogDescription>Nasce come bozza: la disegni, la provi con la simulazione e poi la attivi.</DialogDescription>
          </DialogHeader>
          <div className="space-y-1.5">
            <Label htmlFor="automation-name">Nome</Label>
            <Input id="automation-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required autoFocus />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="automation-description">Descrizione</Label>
            <textarea id="automation-description" className={textareaClass} rows={3} value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} />
          </div>
          {create.isError && <p className="text-sm text-danger-foreground">{errorMessage(create.error)}</p>}
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!name.trim() || create.isPending}>Crea</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
