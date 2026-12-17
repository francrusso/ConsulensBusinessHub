import { useState, type FormEvent } from 'react'
import { RiAddLine, RiArrowDownLine, RiArrowUpLine, RiDeleteBinLine } from '@remixicon/react'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCan } from '@/features/auth/useCurrentUser'
import { formatDate } from '@/features/customers/api'
import { apiDelete, apiPatch, apiPost, apiPut, errorMessage } from '@/lib/api'
import {
  type CaseProduct, type CaseType, type ProductCandidate, platformEventLabels, useCaseMutation, useCaseProducts, useCaseTypes, useProductCandidates,
} from './api'

type Tab = 'stages' | 'products'

/** Configurazione pratiche (REQ-PRA-001, 002, 004): stages of each type and WooCommerce products that open a plus-service case. Super Admin only. */
export function CaseSettingsPage() {
  const [tab, setTab] = useState<Tab>('stages')
  const canConfigure = useCan('cases.configure')
  return (
    <Page>
      <PageHeader title="Configurazione pratiche" />
      <FilterTabs label="Sezione" value={tab} onChange={setTab} className="px-[22px] pt-2.5"
        tabs={[{ id: 'stages', label: 'Tipi e fasi' }, { id: 'products', label: 'Prodotti dei servizi plus' }]} />
      {!canConfigure && <p className="px-[22px] pt-4 text-[14px] text-muted-foreground">Solo il Super Amministratore può modificare questa configurazione.</p>}
      {tab === 'stages' ? <TypesSection canConfigure={canConfigure} /> : <ProductsSection canConfigure={canConfigure} />}
    </Page>
  )
}

type DraftStage = { key: string; id: string | null; name: string; isFinal: boolean; waitingOnCustomer: boolean; platformStep: string | null; isActive: boolean }

function TypesSection({ canConfigure }: { canConfigure: boolean }) {
  const types = useCaseTypes(true)
  if (types.isPending) return <ListMessage>Caricamento…</ListMessage>
  if (types.isError) return <ListMessage error>{errorMessage(types.error)}</ListMessage>
  return (
    <div className="grid items-start gap-5 px-[22px] py-5 xl:grid-cols-2">
      {types.data.map((t) => <StagesEditor key={`${t.id}:${t.version}`} type={t} canConfigure={canConfigure} />)}
    </div>
  )
}

function StagesEditor({ type, canConfigure }: { type: CaseType; canConfigure: boolean }) {
  const [stages, setStages] = useState<DraftStage[]>(() => type.stages.filter((s) => s.isActive).map((s) => ({ ...s, key: s.id, id: s.id })))
  const [name, setName] = useState(type.name)
  const save = useCaseMutation(async () => {
    let version = type.version
    if (name.trim() !== type.name) version = (await apiPatch<CaseType>(`/case-types/${type.id}`, { name }, version)).version
    return apiPut<CaseType>(`/case-types/${type.id}/stages`, stages.map(({ id, name, isFinal, waitingOnCustomer, platformStep }) =>
      ({ id, name, isFinal, waitingOnCustomer, platformStep, isActive: true })), version)
  }, 'Fasi salvate')
  const update = (i: number, change: Partial<DraftStage>) => setStages((s) => s.map((x, j) => (j === i ? { ...x, ...change } : change.isFinal ? { ...x, isFinal: false } : x)))
  const move = (i: number, d: -1 | 1) => setStages((s) => { const c = [...s]; [c[i], c[i + d]] = [c[i + d], c[i]]; return c })
  const isTax = type.code === 'TaxReturn'

  return (
    <form className="flex min-w-0 flex-col rounded-[12px] border bg-card" onSubmit={(e: FormEvent) => { e.preventDefault(); save.mutate(undefined) }}>
      <div className="flex items-center gap-3 border-b px-4 py-3">
        <Input aria-label="Nome del tipo" value={name} onChange={(e) => setName(e.target.value)} disabled={!canConfigure}
          className="h-8 max-w-[320px] rounded-[15px] text-[14px] text-foreground" />
        {!type.isActive && <StatusChip>Disattivato</StatusChip>}
        <span className="ml-auto text-[12px] leading-[18px] text-muted-foreground">{type.code}</span>
      </div>
      <ol className="flex flex-col">
        {stages.map((s, i) => (
          <li key={s.key} className="flex flex-col gap-2 border-b px-4 py-2.5">
            <div className="flex flex-wrap items-center gap-2">
              <span className="w-5 text-[13px] text-muted-foreground">{i + 1}</span>
              <Input aria-label={`Nome fase ${i + 1}`} value={s.name} required maxLength={100} disabled={!canConfigure}
                onChange={(e) => update(i, { name: e.target.value })} className="h-8 w-[180px] min-w-40 rounded-[15px] text-[14px] text-foreground" />
              <label className="flex items-center gap-1.5 text-[13px] text-foreground">
                <Checkbox checked={s.isFinal} disabled={!canConfigure} onCheckedChange={(v) => v === true && update(i, { isFinal: true })} /> Finale
              </label>
              <label className="flex items-center gap-1.5 text-[13px] text-foreground">
                <Checkbox checked={s.waitingOnCustomer} disabled={!canConfigure} onCheckedChange={(v) => update(i, { waitingOnCustomer: v === true })} /> Attesa cliente
              </label>
            </div>
            {(isTax || canConfigure) && (
              <div className="flex flex-wrap items-center gap-2">
                {isTax && (
                  <Select value={s.platformStep ?? 'none'} disabled={!canConfigure} onValueChange={(v) => update(i, { platformStep: v === 'none' ? null : v })}>
                    <SelectTrigger aria-label={`Evento della Piattaforma, fase ${i + 1}`} className="w-48"><SelectValue /></SelectTrigger>
                    <SelectContent>
                      <SelectItem value="none">Nessun evento</SelectItem>
                      {Object.entries(platformEventLabels).map(([k, label]) => <SelectItem key={k} value={k}>{label}</SelectItem>)}
                    </SelectContent>
                  </Select>
                )}
                {canConfigure && (
                  <div className="flex">
                    <Button type="button" size="icon-sm" variant="ghost" aria-label={`Sposta su la fase ${i + 1}`} disabled={i === 0} onClick={() => move(i, -1)}><RiArrowUpLine /></Button>
                    <Button type="button" size="icon-sm" variant="ghost" aria-label={`Sposta giù la fase ${i + 1}`} disabled={i === stages.length - 1} onClick={() => move(i, 1)}><RiArrowDownLine /></Button>
                    <Button type="button" size="icon-sm" variant="ghost" aria-label={`Togli la fase ${i + 1}`} disabled={stages.length <= 2}
                      onClick={() => setStages((x) => x.filter((_, j) => j !== i))}><RiDeleteBinLine /></Button>
                  </div>
                )}
              </div>
            )}
          </li>
        ))}
      </ol>
      {canConfigure && (
        <div className="flex flex-wrap items-center gap-3 px-4 py-3">
          <Button type="button" variant="outline" onClick={() => setStages((s) => [...s.slice(0, -1),
            { key: crypto.randomUUID(), id: null, name: '', isFinal: false, waitingOnCustomer: false, platformStep: null, isActive: true }, ...s.slice(-1)])}>
            <RiAddLine aria-hidden /> Aggiungi fase
          </Button>
          <p className="max-w-[200px] text-[12px] leading-[18px] text-muted-foreground">Una sola fase finale, l'ultima. Una fase già usata da pratiche viene disattivata, non cancellata.</p>
          <Button type="submit" disabled={save.isPending}>{save.isPending ? 'Salvataggio…' : 'Salva'}</Button>
        </div>
      )}
    </form>
  )
}

function ProductsSection({ canConfigure }: { canConfigure: boolean }) {
  const products = useCaseProducts()
  const candidates = useProductCandidates(canConfigure)
  const [adding, setAdding] = useState<Partial<ProductCandidate> | null>(null)
  const remove = useCaseMutation((p: CaseProduct) => apiDelete(`/case-products/${p.id}`, p.version), 'Abbinamento tolto')
  const toggle = useCaseMutation((p: CaseProduct) => apiPatch(`/case-products/${p.id}`, { isActive: !p.isActive }, p.version), 'Abbinamento aggiornato')
  const known = new Set(products.data?.map((p) => `${p.wooProductId}:${p.wooVariationId ?? ''}`))

  const columns: HubColumn<CaseProduct>[] = [
    { id: 'product', header: 'Prodotto WooCommerce', accessorFn: (p) => p.wooProductId, cell: ({ row }) => <span>#{row.original.wooProductId}{row.original.wooVariationId ? ` / variante ${row.original.wooVariationId}` : ''}</span> },
    { id: 'service', header: 'Servizio della pratica', accessorFn: (p) => p.serviceName, cell: ({ row }) => <span className="font-medium text-title">{row.original.serviceName}</span> },
    { id: 'status', header: 'Stato', accessorFn: (p) => (p.isActive ? 1 : 0), cell: ({ row }) => <StatusChip tone={row.original.isActive ? 'success' : 'neutral'}>{row.original.isActive ? 'Attivo' : 'Sospeso'}</StatusChip> },
    {
      id: 'actions', header: '', enableSorting: false, accessorFn: () => '',
      cell: ({ row }) => canConfigure && (
        <div className="flex justify-end gap-2">
          <Button size="sm" variant="outline" onClick={() => toggle.mutate(row.original)}>{row.original.isActive ? 'Sospendi' : 'Riattiva'}</Button>
          <Button size="sm" variant="ghost" aria-label="Togli" onClick={() => remove.mutate(row.original)}><RiDeleteBinLine /></Button>
        </div>
      ),
    },
  ]

  return (
    <>
      <div className="flex flex-wrap items-center gap-3 px-[22px] py-4">
        <p className="flex-1 text-[14px] text-muted-foreground">Quando un ordine pagato contiene uno di questi prodotti, il Hub apre una pratica "Servizio plus" con il servizio indicato.</p>
        {canConfigure && <Button onClick={() => setAdding({})}><RiAddLine aria-hidden /> Abbina prodotto</Button>}
      </div>
      {products.isPending ? <ListMessage>Caricamento…</ListMessage>
        : products.isError ? <ListMessage error>{errorMessage(products.error)}</ListMessage>
          : <DataTable label="Prodotti abbinati" data={products.data} columns={columns} empty="Nessun prodotto abbinato: le pratiche dei servizi plus non si aprono da sole." />}
      {canConfigure && (
        <section className="mt-6 border-t border-line">
          <h2 className="px-[22px] pt-5 text-[16px] font-medium text-title">Venduti negli ultimi 90 giorni e non abbinati</h2>
          {candidates.isPending ? <ListMessage>Caricamento…</ListMessage>
            : candidates.isError ? <ListMessage>{errorMessage(candidates.error)}</ListMessage>
              : (
                <ul className="px-[22px] py-3">
                  {candidates.data.filter((c) => !known.has(`${c.wooProductId}:${c.wooVariationId ?? ''}`)).map((c) => (
                    <li key={`${c.wooProductId}:${c.wooVariationId}`} className="flex items-center gap-3 border-b border-line py-2.5 last:border-b-0">
                      <span className="flex-1 text-sm"><span className="font-medium text-title">{c.name}</span> <span className="text-muted-foreground">#{c.wooProductId}{c.wooVariationId ? `/${c.wooVariationId}` : ''}</span></span>
                      <span className="text-[13px] text-muted-foreground">{c.lines} righe · ultimo {formatDate(c.lastSoldAt)}</span>
                      <Button size="sm" variant="outline" onClick={() => setAdding(c)}>Abbina</Button>
                    </li>
                  ))}
                  {candidates.data.length === 0 && <li className="py-3 text-sm text-muted-foreground">Nessun prodotto da abbinare.</li>}
                </ul>
              )}
        </section>
      )}
      {adding && <ProductDialog initial={adding} onClose={() => setAdding(null)} />}
    </>
  )
}

function ProductDialog({ initial, onClose }: { initial: Partial<ProductCandidate>; onClose: () => void }) {
  const types = useCaseTypes()
  const plus = types.data?.find((t) => t.code === 'ServicePlus')
  const [productId, setProductId] = useState(initial.wooProductId ? String(initial.wooProductId) : '')
  const [variationId, setVariationId] = useState(initial.wooVariationId ? String(initial.wooVariationId) : '')
  const [service, setService] = useState(initial.name ?? '')
  const [key] = useState(() => crypto.randomUUID())
  const save = useCaseMutation(() => apiPost('/case-products', {
    wooProductId: Number(productId), wooVariationId: variationId ? Number(variationId) : null, caseTypeId: plus?.id, serviceName: service,
  }, { idempotencyKey: key }), 'Prodotto abbinato', onClose)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent>
        <form className="flex flex-col gap-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined) }}>
          <DialogHeader>
            <DialogTitle>Abbina un prodotto</DialogTitle>
            <DialogDescription>Gli ordini pagati di questo prodotto apriranno una pratica Servizio plus.</DialogDescription>
          </DialogHeader>
          <div className="grid grid-cols-2 gap-4">
            <div className="grid gap-1.5"><Label htmlFor="p-id">ID prodotto</Label>
              <Input id="p-id" required inputMode="numeric" pattern="[0-9]+" value={productId} onChange={(e) => setProductId(e.target.value)} /></div>
            <div className="grid gap-1.5"><Label htmlFor="p-var">ID variante (facoltativo)</Label>
              <Input id="p-var" inputMode="numeric" pattern="[0-9]*" value={variationId} onChange={(e) => setVariationId(e.target.value)} /></div>
          </div>
          <div className="grid gap-1.5"><Label htmlFor="p-service">Servizio</Label>
            <Input id="p-service" required maxLength={200} value={service} onChange={(e) => setService(e.target.value)} placeholder="es. Rateizzazione cartella" /></div>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={!plus || save.isPending}>Abbina</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
