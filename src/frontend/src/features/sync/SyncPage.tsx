import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ListMessage, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { formatDateTime } from '@/features/admin/api'
import { apiGet, apiPost, errorMessage } from '@/lib/api'

type SyncRun = { id: number; kind: 'Incremental' | 'Full'; startedAt: string; endedAt: string | null; read: number; created: number; updated: number; removed: number; detail: string | null; error: string | null }
type SyncStatus = {
  system: 'ActiveCampaign' | 'ClickUp'; enabled: boolean; configured: boolean; lastSuccessAt: string | null; lastIncrementalAt: string | null
  lastFullAt: string | null; consecutiveFailures: number; lastError: string | null; stale: boolean; requestedKind: string | null; nextFullAt: string | null; runs: SyncRun[]
}

const key = ['admin', 'sync'] as const

/** Amministrazione › Allineamento (REQ-SYN-006, 007): how the copy of ActiveCampaign and ClickUp stands, and a run on request. Super Administrator only. */
export function SyncPage() {
  const status = useQuery({ queryKey: key, queryFn: ({ signal }) => apiGet<SyncStatus[]>('/admin/sync', signal), refetchInterval: 30_000 })
  return (
    <>
      <PageHeader title="Allineamento" />
      <p className="max-w-3xl px-5 pt-4 text-[15px] text-foreground">
        Finché ActiveCampaign e ClickUp restano accesi, il Hub ne copia i dati ogni 15 minuti e rilegge tutto ogni notte.
        Quello che arriva da loro si modifica lì: nel Hub si aggiungono note, attività e commenti.
      </p>
      {status.isPending ? <ListMessage>Caricamento…</ListMessage>
        : status.isError ? <ListMessage error>{errorMessage(status.error)}</ListMessage>
          : <div className="grid gap-4 px-5 py-4 xl:grid-cols-2">{status.data.map((s) => <SystemCard key={s.system} s={s} />)}</div>}
    </>
  )
}

function SystemCard({ s }: { s: SyncStatus }) {
  const queryClient = useQueryClient()
  const run = useMutation({
    mutationFn: (kind: 'incremental' | 'full') => apiPost(`/admin/sync/${s.system.toLowerCase()}/run`, { kind }),
    onSuccess: async () => { await queryClient.invalidateQueries({ queryKey: key }); toast.success('Allineamento richiesto: parte entro un minuto') },
    onError: (e) => toast.error(errorMessage(e)),
  })
  const state = !s.enabled ? <StatusChip>Spento</StatusChip>
    : !s.configured ? <StatusChip tone="danger">Configurazione mancante</StatusChip>
      : s.stale ? <StatusChip tone="danger">Non aggiornato</StatusChip>
        : s.consecutiveFailures > 0 ? <StatusChip tone="warning">Ultimo giro non riuscito</StatusChip>
          : <StatusChip tone="success">Aggiornato</StatusChip>
  const canRun = s.enabled && s.configured && !s.requestedKind && !run.isPending
  return (
    <section aria-labelledby={`sync-${s.system}`} className="flex flex-col rounded-[12px] border">
      <header className="flex flex-wrap items-center gap-3 border-b px-4 py-3">
        <h2 id={`sync-${s.system}`} className="text-[16px] font-medium text-title">{s.system}</h2>
        {state}
        <div className="ml-auto flex gap-2">
          <Button variant="outline" size="sm" disabled={!canRun} onClick={() => run.mutate('incremental')}>Aggiorna ora</Button>
          <Button variant="outline" size="sm" disabled={!canRun} onClick={() => run.mutate('full')}>Rileggi tutto</Button>
        </div>
      </header>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 px-4 py-3 text-sm">
        <dt className="text-muted-foreground">Ultimo riuscito</dt><dd>{s.lastSuccessAt ? formatDateTime(s.lastSuccessAt) : 'Mai'}</dd>
        <dt className="text-muted-foreground">Ultima rilettura completa</dt><dd>{s.lastFullAt ? formatDateTime(s.lastFullAt) : 'Mai'}</dd>
        {s.nextFullAt && <><dt className="text-muted-foreground">Prossima rilettura</dt><dd>{formatDateTime(s.nextFullAt)}</dd></>}
        {s.requestedKind && <><dt className="text-muted-foreground">In attesa</dt><dd>{s.requestedKind === 'Full' ? 'Rilettura completa' : 'Aggiornamento'}, entro un minuto</dd></>}
        {s.consecutiveFailures > 0 && <><dt className="text-muted-foreground">Errori di fila</dt><dd>{s.consecutiveFailures}</dd></>}
        {s.lastError && <><dt className="text-muted-foreground">Ultimo errore</dt><dd className="break-words text-danger-foreground">{s.lastError}</dd></>}
      </dl>
      <div className="overflow-x-auto border-t">
        <table className="w-full text-sm">
          <caption className="sr-only">Ultimi giri di {s.system}</caption>
          <thead className="text-left text-[13px] text-muted-foreground">
            <tr><th className="px-4 py-2 font-normal">Inizio</th><th className="px-2 py-2 font-normal">Tipo</th><th className="px-2 py-2 text-right font-normal">Letti</th>
              <th className="px-2 py-2 text-right font-normal">Nuovi</th><th className="px-2 py-2 text-right font-normal">Aggiornati</th><th className="px-2 py-2 text-right font-normal">Rimossi</th><th className="px-4 py-2 font-normal">Esito</th></tr>
          </thead>
          <tbody>
            {s.runs.length === 0 && <tr><td colSpan={7} className="px-4 py-3 text-muted-foreground">Nessun giro.</td></tr>}
            {s.runs.map((r) => (
              <tr key={r.id} className="border-t" title={r.detail ?? undefined}>
                <td className="px-4 py-2 whitespace-nowrap">{formatDateTime(r.startedAt)}</td>
                <td className="px-2 py-2">{r.kind === 'Full' ? 'Completo' : 'Modifiche'}</td>
                <td className="px-2 py-2 text-right tabular-nums">{r.read}</td>
                <td className="px-2 py-2 text-right tabular-nums">{r.created}</td>
                <td className="px-2 py-2 text-right tabular-nums">{r.updated}</td>
                <td className="px-2 py-2 text-right tabular-nums">{r.removed}</td>
                <td className="px-4 py-2">{!r.endedAt ? 'In corso' : r.error ? <span className="text-danger-foreground">Non riuscito</span> : 'Riuscito'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}
