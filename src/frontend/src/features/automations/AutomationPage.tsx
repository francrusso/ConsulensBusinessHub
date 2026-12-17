import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router'
import { RiFlaskLine, RiPauseLine, RiPlayLine, RiRefreshLine, RiSettings3Line } from '@remixicon/react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { FilterTabs, ListMessage, Page, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import { useCan } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPatch, apiPost, errorMessage } from '@/lib/api'
import { DetailHeader } from '@/features/projects/ui'
import { AutomationEditor } from './AutomationEditor'
import { selectClass } from './styles'
import {
  type AutomationDetail, type Catalog, type Graph, type RunDetail, type RunState, type Simulation, formatDateTime, outcomeLabels, pauseLabels,
  runStateLabels, stateLabels, stateTone, useAutomation, useAutomationMutation, useCatalog, useRun, useRuns, useVersions,
} from './api'

type Tab = 'design' | 'runs' | 'versions'

/** One automation (REQ-AUT-001, 002, 010, 011): its drawing, the simulation that must come before the activation, its runs and versions. */
export function AutomationPage() {
  const id = Number(useParams().automationId)
  const detail = useAutomation(id)
  const catalog = useCatalog()
  const canManage = useCan('automations.manage')
  const [tab, setTab] = useState<Tab>('design')
  const [dirty, setDirty] = useState(false)
  const [simulating, setSimulating] = useState(false)
  const [editing, setEditing] = useState(false)
  const [archiving, setArchiving] = useState(false)

  const version = detail.data?.automation.version
  const save = useAutomationMutation((graph: Graph) => apiPatch<AutomationDetail>(`/automations/${id}`, { graph }, version), 'Bozza salvata')
  const pause = useAutomationMutation(() => apiPost<AutomationDetail>(`/automations/${id}/pause`), 'Automazione sospesa')
  const resume = useAutomationMutation(() => apiPost<AutomationDetail>(`/automations/${id}/resume`), 'Automazione ripresa')
  const archive = useAutomationMutation(() => apiPost<AutomationDetail>(`/automations/${id}/archive`), 'Automazione archiviata', () => setArchiving(false))
  const refresh = useAutomationMutation(() => apiPost<Catalog>('/automations/catalog/refresh'), 'Elenchi aggiornati')

  if (detail.isPending) return <Page><ListMessage>Caricamento…</ListMessage></Page>
  if (detail.isError) return <Page><ListMessage error>{errorMessage(detail.error)}</ListMessage></Page>
  const { automation: a, draft, problems } = detail.data
  const archived = a.state === 'Archived'
  const readOnly = !canManage || archived

  return (
    <Page>
      <DetailHeader back={{ to: '/automazioni', label: 'Automazioni' }}>
        <div className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-2">
          <span className="text-[14px] text-muted-foreground">{a.number}</span>
          <h1 className="font-sans text-[20px] leading-7 font-semibold text-title">{a.name}</h1>
          <StatusChip tone={stateTone(a.state)}>{stateLabels[a.state]}</StatusChip>
          {a.activeVersionNumber && <span className="text-[14px] text-muted-foreground">Versione attiva {a.activeVersionNumber}</span>}
          <span className="flex-1" />
          {canManage && !archived && <div className="flex flex-wrap items-center gap-2">
            <Button variant="ghost" size="sm" onClick={() => setEditing(true)}><RiSettings3Line aria-hidden /> Impostazioni</Button>
            {a.state === 'Active' && <Button variant="outline" size="sm" disabled={pause.isPending} onClick={() => pause.mutate(undefined)}>
              <RiPauseLine aria-hidden /> Sospendi subito</Button>}
            {a.state === 'Paused' && <Button variant="outline" size="sm" disabled={resume.isPending} onClick={() => resume.mutate(undefined)}>
              <RiPlayLine aria-hidden /> Riprendi</Button>}
          </div>}
        </div>
        {canManage && !archived && (
          <div className="mt-3">
            <TintedButton disabled={dirty} title={dirty ? 'Salva prima la bozza' : undefined} onClick={() => setSimulating(true)}>
              <RiFlaskLine aria-hidden /> {a.state === 'Draft' ? 'Simula e attiva' : 'Simula'}</TintedButton>
          </div>
        )}
        {a.description && <p className="mt-2 max-w-3xl text-[14px] leading-5 text-foreground">{a.description}</p>}
        <p className="mt-2 text-[14px] leading-5 text-muted-foreground">
          {a.state === 'Paused' && a.pausedReason && <span className="text-[#8a5a00]">In pausa: {pauseLabels[a.pausedReason]}. </span>}
          {a.draftDiffers && a.state !== 'Draft' && 'La bozza ha modifiche non ancora attivate: simulala e attivala per usarle. '}
          Al massimo {detail.data.hourlyLimit} esecuzioni in un'ora · creata da {detail.data.createdBy}, ultima modifica di {detail.data.updatedBy}.
        </p>
      </DetailHeader>
      <FilterTabs label="Sezione" value={tab} onChange={setTab} className="px-[22px] pt-3" tabs={[
        { id: 'design', label: 'Disegno' }, { id: 'runs', label: 'Esecuzioni' }, { id: 'versions', label: 'Versioni' },
      ]} />
      {tab === 'design' && (
        <>
          {catalog.data && canManage && !archived && (
            <div className="flex flex-wrap items-center gap-2 px-[22px] pt-3 text-[12px] text-muted-foreground">
              Elenchi di ActiveCampaign e Calendly: {catalog.data.externalRefreshedAt ? `aggiornati il ${formatDateTime(catalog.data.externalRefreshedAt)}` : 'mai letti'}
              {(catalog.data.activeCampaignConfigured || catalog.data.calendlyConfigured) &&
                <Button variant="ghost" size="sm" disabled={refresh.isPending} onClick={() => refresh.mutate(undefined)}><RiRefreshLine aria-hidden /> Aggiorna</Button>}
            </div>
          )}
          {catalog.isError ? <ListMessage error>{errorMessage(catalog.error)}</ListMessage> : catalog.isPending ? <ListMessage>Caricamento…</ListMessage> : (
            <AutomationEditor key={`${a.id}:${a.version}`} graph={draft} problems={problems} catalog={catalog.data} readOnly={readOnly}
              saving={save.isPending} onSave={(g) => save.mutate(g)} onDirtyChange={setDirty} />
          )}
        </>
      )}
      {tab === 'runs' && <RunsTab automationId={a.id} canManage={canManage} />}
      {tab === 'versions' && <VersionsTab automationId={a.id} />}
      {simulating && <SimulationDialog detail={detail.data} onClose={() => setSimulating(false)} />}
      {editing && <SettingsDialog detail={detail.data} onClose={() => setEditing(false)} onArchive={() => { setEditing(false); setArchiving(true) }} />}
      <ConfirmDialog open={archiving} onOpenChange={setArchiving} title="Archiviare l'automazione?" pending={archive.isPending}
        description="Smette di partire e le esecuzioni in attesa vengono annullate. Resta consultabile con il suo storico." confirmLabel="Archivia"
        onConfirm={() => archive.mutate(undefined)} />
    </Page>
  )
}

function SettingsDialog({ detail, onClose, onArchive }: { detail: AutomationDetail; onClose: () => void; onArchive: () => void }) {
  const a = detail.automation
  const [name, setName] = useState(a.name)
  const [description, setDescription] = useState(a.description ?? '')
  const [limit, setLimit] = useState(String(detail.hourlyLimit))
  const save = useAutomationMutation(() => apiPatch<AutomationDetail>(`/automations/${a.id}`,
    { name, description, hourlyLimit: Number(limit) }, a.version), 'Impostazioni salvate', onClose)
  const submit = (e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <form onSubmit={submit} className="space-y-4">
          <DialogHeader><DialogTitle>Impostazioni</DialogTitle><DialogDescription>Nome, descrizione e limite di esecuzioni orarie.</DialogDescription></DialogHeader>
          <div className="space-y-1.5"><Label htmlFor="a-name">Nome</Label>
            <Input id="a-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required /></div>
          <div className="space-y-1.5"><Label htmlFor="a-desc">Descrizione</Label>
            <textarea id="a-desc" className={textareaClass} rows={3} value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} /></div>
          <div className="space-y-1.5"><Label htmlFor="a-limit">Al massimo esecuzioni in un'ora</Label>
            <Input id="a-limit" type="number" min={1} max={10000} value={limit} onChange={(e) => setLimit(e.target.value)} required />
            <p className="text-xs text-muted-foreground">Oltre questo numero l'automazione si sospende da sola e avvisa chi l'ha creata.</p></div>
          {save.isError && <p className="text-sm text-danger-foreground">{errorMessage(save.error)}</p>}
          <DialogFooter className="sm:justify-between">
            <Button type="button" variant="ghost" className="text-danger-foreground" onClick={onArchive}>Archivia</Button>
            <div className="flex gap-2">
              <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
              <Button type="submit" disabled={!name.trim() || save.isPending}>Salva</Button>
            </div>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

/** The simulation (REQ-AUT-010, SECURITY §14.2): what the drawing would have done in the last days, without doing it; then the activation. */
function SimulationDialog({ detail, onClose }: { detail: AutomationDetail; onClose: () => void }) {
  const a = detail.automation
  const [days, setDays] = useState('30')
  const last = detail.lastSimulation && detail.lastSimulation.isForDraft && !detail.lastSimulation.expired ? detail.lastSimulation : null
  const [result, setResult] = useState<Simulation | null>(last)
  const simulate = useAutomationMutation(() => apiPost<Simulation>(`/automations/${a.id}/simulate`, { days: Number(days) }), undefined, setResult)
  const activate = useAutomationMutation(() => apiPost<AutomationDetail>(`/automations/${a.id}/activate`, { simulationId: result!.id }, { version: a.version }),
    a.state === 'Draft' ? 'Automazione attivata' : 'Modifiche attivate', onClose)
  const blocked = detail.problems.length > 0

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Simulazione</DialogTitle>
          <DialogDescription>
            Il Hub ripercorre gli eventi dei giorni scelti e mostra cosa avrebbe fatto la bozza, senza fare nulla. Per attivarla serve una simulazione
            di questo stesso disegno fatta nelle ultime 24 ore.
          </DialogDescription>
        </DialogHeader>
        {blocked ? (
          <div className="rounded-[10px] bg-[#fdecee] px-3 py-2 text-sm text-danger-foreground">
            Prima di simulare correggi i problemi del disegno:
            <ul className="mt-1 list-disc pl-5">{detail.problems.slice(0, 8).map((p, i) => <li key={i}>{p.message}</li>)}</ul>
          </div>
        ) : (
          <div className="flex items-end gap-3">
            <div className="space-y-1.5">
              <Label htmlFor="sim-days">Periodo</Label>
              <select id="sim-days" className={selectClass} value={days} onChange={(e) => setDays(e.target.value)}>
                <option value="7">Ultimi 7 giorni</option><option value="30">Ultimi 30 giorni</option><option value="90">Ultimi 90 giorni</option>
              </select>
            </div>
            <Button variant="outline" disabled={simulate.isPending} onClick={() => simulate.mutate(undefined)}>
              {simulate.isPending ? 'Simulazione…' : result ? 'Simula di nuovo' : 'Simula'}
            </Button>
          </div>
        )}
        {result && !blocked && <SimulationResult simulation={result} />}
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Chiudi</Button>
          {result && !blocked && (
            <Button disabled={activate.isPending} onClick={() => activate.mutate(undefined)}>
              {a.state === 'Draft' ? 'Attiva l\'automazione' : 'Attiva le modifiche'}
            </Button>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function SimulationResult({ simulation: s }: { simulation: Simulation }) {
  const counts = Object.entries(s.actionCounts)
  return (
    <div className="space-y-3 text-sm">
      <p>
        Negli ultimi {s.days} giorni sarebbe partita per <strong>{s.matches}</strong> {s.matches === 1 ? 'persona' : 'persone'}
        <span className="text-muted-foreground"> · simulata da {s.runBy} il {formatDateTime(s.runAt)}</span>
      </p>
      {s.warnings.length > 0 && <ul className="space-y-1 rounded-[10px] bg-[#fff8e6] px-3 py-2 text-[#8a5a00]">{s.warnings.map((w) => <li key={w}>{w}</li>)}</ul>}
      {counts.length > 0 && (
        <table className="w-full text-left"><tbody>
          {counts.map(([label, n]) => <tr key={label} className="border-b last:border-0"><td className="py-1">{label}</td><td className="py-1 text-right">{n}</td></tr>)}
        </tbody></table>
      )}
      {s.sample.length > 0 && (
        <details>
          <summary className="cursor-pointer text-muted-foreground">Esempi ({s.sample.length})</summary>
          <ul className="mt-2 max-h-56 space-y-2 overflow-y-auto">
            {s.sample.map((p, i) => (
              <li key={i} className="rounded-[10px] border px-3 py-2">
                <div className="flex justify-between gap-2"><span className="font-medium">{p.label}</span><span className="text-muted-foreground">{formatDateTime(p.at)}</span></div>
                <div className="text-muted-foreground">{p.actions.join(' → ') || 'Nessuna azione'}</div>
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  )
}

function RunsTab({ automationId, canManage }: { automationId: number; canManage: boolean }) {
  const [state, setState] = useState<'all' | RunState>('all')
  const [open, setOpen] = useState<number | null>(null)
  const runs = useRuns(automationId, state === 'all' ? null : state)
  const items = runs.data?.items ?? []
  return (
    <>
      <FilterTabs label="Esito" value={state} onChange={setState} className="border-b px-[22px] py-3" tabs={[
        { id: 'all', label: 'Tutte' }, { id: 'Waiting', label: 'In attesa' }, { id: 'Completed', label: 'Completate' }, { id: 'Failed', label: 'Non riuscite' },
        { id: 'Cancelled', label: 'Annullate' },
      ]} />
      {runs.isPending ? <ListMessage>Caricamento…</ListMessage>
        : runs.isError ? <ListMessage error>{errorMessage(runs.error)}</ListMessage>
          : items.length === 0 ? <ListMessage>Nessuna esecuzione.</ListMessage>
            : (
              <ul>
                {items.map((r) => (
                  <li key={r.id} className="border-b border-line">
                    <button type="button" onClick={() => setOpen(r.id)} className="flex w-full flex-wrap items-center gap-x-4 gap-y-1 px-[22px] py-3 text-left hover:bg-[#f5f9ff]">
                      <span className="w-36 text-[13px] text-muted-foreground">{formatDateTime(r.startedAt)}</span>
                      <span className="min-w-0 flex-1 truncate text-[14px] text-title">
                        {r.personLabel ?? (r.customerId ? `Cliente ${r.customerId}` : r.contactId ? `Contatto ${r.contactId}` : `${r.subjectType} ${r.subjectId}`)}
                        {r.state === 'Waiting' && r.waitingUntil && <span className="text-muted-foreground"> · fino al {formatDateTime(r.waitingUntil)}</span>}
                        {r.error && <span className="text-danger-foreground"> · {r.error}</span>}
                      </span>
                      <span className="text-[13px] text-muted-foreground">v{r.versionNumber}</span>
                      <StatusChip tone={r.state === 'Completed' ? 'success' : r.state === 'Failed' ? 'danger' : r.state === 'Cancelled' ? 'neutral' : 'primary'}>
                        {runStateLabels[r.state]}
                      </StatusChip>
                    </button>
                  </li>
                ))}
              </ul>
            )}
      <RunSheet runId={open} canManage={canManage} onClose={() => setOpen(null)} />
    </>
  )
}

function RunSheet({ runId, canManage, onClose }: { runId: number | null; canManage: boolean; onClose: () => void }) {
  const run = useRun(runId)
  const cancel = useAutomationMutation(() => apiPost<RunDetail>(`/automation-runs/${runId}/cancel`), 'Esecuzione annullata')
  const r = run.data?.run
  return (
    <Sheet open={runId !== null} onOpenChange={(o) => !o && onClose()}>
      <SheetContent className="w-full overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>Esecuzione {runId}{r?.personLabel ? ` · ${r.personLabel}` : ''}</SheetTitle>
          <SheetDescription>{r ? `${runStateLabels[r.state]} · iniziata il ${formatDateTime(r.startedAt)}` : 'Caricamento…'}</SheetDescription>
        </SheetHeader>
        <div className="space-y-3 px-4 pb-4">
          {r?.customerId && <Link className="text-sm text-secondary underline" to={`/clienti/${r.customerId}`}>Apri la scheda del cliente</Link>}
          {run.isError && <p className="text-sm text-danger-foreground">{errorMessage(run.error)}</p>}
          <ol className="space-y-2">
            {run.data?.steps.map((s, i) => (
              <li key={i} className="rounded-[10px] border px-3 py-2 text-sm">
                <div className="flex justify-between gap-2">
                  <span className="font-medium">{s.label ?? s.stepKey}</span>
                  <span className={s.outcome === 'Failed' ? 'text-danger-foreground' : 'text-muted-foreground'}>{outcomeLabels[s.outcome]}</span>
                </div>
                <div className="text-muted-foreground">{formatDateTime(s.at)}{s.detail ? ` · ${s.detail}` : ''}</div>
              </li>
            ))}
          </ol>
          {canManage && r && (r.state === 'Running' || r.state === 'Waiting') &&
            <Button variant="outline" disabled={cancel.isPending} onClick={() => cancel.mutate(undefined)}>Annulla l'esecuzione</Button>}
        </div>
      </SheetContent>
    </Sheet>
  )
}

function VersionsTab({ automationId }: { automationId: number }) {
  const versions = useVersions(automationId)
  if (versions.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (versions.isError) return <ListMessage error>{errorMessage(versions.error)}</ListMessage>
  if (versions.data.length === 0) return <ListMessage>Non è ancora stata attivata nessuna versione.</ListMessage>
  return (
    <ul className="mt-3 border-t">
      {versions.data.map((v) => (
        <li key={v.number} className="flex flex-wrap items-center gap-4 border-b border-line px-[22px] py-3 text-[14px]">
          <span className="w-24 font-medium text-title">Versione {v.number}</span>
          <span className="flex-1 text-muted-foreground">Parte con: {v.trigger}</span>
          <span className="text-muted-foreground">attivata da {v.publishedBy} il {formatDateTime(v.publishedAt)}</span>
        </li>
      ))}
    </ul>
  )
}
