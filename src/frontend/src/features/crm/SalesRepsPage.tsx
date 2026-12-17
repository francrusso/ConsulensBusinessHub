import { useState } from 'react'
import { RiAddLine, RiArrowDownLine, RiArrowUpLine, RiDeleteBinLine } from '@remixicon/react'
import { ListMessage, Page, PageHeader, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useStaff } from '@/features/admin/api'
import { apiPut, errorMessage } from '@/lib/api'
import { type SalesRep, useCrmMutation, useSalesReps } from './api'

type Row = { staffUserId: string; name: string; isActive: boolean; awayFrom: string; awayTo: string }

/** Amministrazione › Vendite (D-064): who takes the new leads in turn, in this order, and their absences. Super Administrator only. */
export function SalesRepsPage() {
  const reps = useSalesReps()
  return (
    <Page>
      <PageHeader title="Commerciali" />
      <p className="max-w-[600px] px-[22px] pt-4 text-[15px] leading-[22.5px] text-foreground">
        I nuovi lead senza commerciale vanno a turno, in quest'ordine, alle persone attive e non assenti oggi. Chi lascia l'azienda esce dal turno da solo.
      </p>
      {reps.isPending ? <ListMessage>Caricamento…</ListMessage>
        : reps.isError ? <ListMessage error>{errorMessage(reps.error)}</ListMessage>
          : <RepsEditor key={reps.dataUpdatedAt} reps={reps.data} />}
    </Page>
  )
}

function RepsEditor({ reps }: { reps: SalesRep[] }) {
  const staff = useStaff()
  const [rows, setRows] = useState<Row[]>(() =>
    reps.map((r) => ({ staffUserId: r.staffUserId, name: r.name, isActive: r.isActive, awayFrom: r.awayFrom ?? '', awayTo: r.awayTo ?? '' })))
  const [adding, setAdding] = useState('')
  const save = useCrmMutation(
    () => apiPut('/crm/sales-reps', rows.map((r) => ({ staffUserId: r.staffUserId, isActive: r.isActive, awayFrom: r.awayFrom || null, awayTo: r.awayTo || null })), 0),
    'Commerciali salvati',
  )
  const set = (i: number, patch: Partial<Row>) => setRows((rs) => rs.map((r, j) => (j === i ? { ...r, ...patch } : r)))
  const move = (i: number, d: number) => setRows((rs) => {
    const next = [...rs]
    ;[next[i], next[i + d]] = [next[i + d], next[i]]
    return next
  })
  const available = (staff.data ?? []).filter((s) => s.isActive && !rows.some((r) => r.staffUserId === s.id))
  const status = new Map(reps.map((r) => [r.staffUserId, r.availableToday]))
  return (
    <div className="flex flex-col gap-3 px-[22px] py-3">
      {rows.length === 0 && <p className="text-[14px] text-muted-foreground">Nessun commerciale: i nuovi lead restano senza assegnazione.</p>}
      <ol className="flex flex-col gap-2">
        {rows.map((r, i) => (
          <li key={r.staffUserId} className="flex flex-col gap-2 rounded-[12px] border bg-card px-4 py-2.5">
            <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
              <span className="w-5 text-[13px] text-muted-foreground">{i + 1}</span>
              <span className="w-40 min-w-0 truncate text-[15px] font-medium text-title">{r.name}</span>
              {status.has(r.staffUserId) && (status.get(r.staffUserId)
                ? <StatusChip tone="success">Disponibile oggi</StatusChip> : <StatusChip>Non disponibile</StatusChip>)}
              <label className="flex items-center gap-2 text-[13px] text-foreground"><Checkbox checked={r.isActive} onCheckedChange={(v) => set(i, { isActive: v === true })} /> Nel turno</label>
              <label className="flex items-center gap-1.5 text-[13px] text-foreground">Assente dal
                <Input type="date" className="h-8 w-[150px] rounded-[15px] text-[14px] text-foreground" value={r.awayFrom} onChange={(e) => set(i, { awayFrom: e.target.value })} /></label>
              <label className="flex items-center gap-1.5 text-[13px] text-foreground">al
                <Input type="date" className="h-8 w-[150px] rounded-[15px] text-[14px] text-foreground" value={r.awayTo} onChange={(e) => set(i, { awayTo: e.target.value })} /></label>
            </div>
            <div className="flex pl-2">
              <Button type="button" variant="ghost" size="icon-sm" aria-label={`Sposta su ${r.name}`} disabled={i === 0} onClick={() => move(i, -1)}><RiArrowUpLine /></Button>
              <Button type="button" variant="ghost" size="icon-sm" aria-label={`Sposta giù ${r.name}`} disabled={i === rows.length - 1} onClick={() => move(i, 1)}><RiArrowDownLine /></Button>
              <Button type="button" variant="ghost" size="icon-sm" aria-label={`Togli ${r.name}`} onClick={() => setRows(rows.filter((_, j) => j !== i))}><RiDeleteBinLine /></Button>
            </div>
          </li>
        ))}
      </ol>
      <div className="flex flex-wrap items-center gap-2">
        <Select value={adding} onValueChange={setAdding}>
          <SelectTrigger aria-label="Persona da aggiungere" className="w-[208px]"><SelectValue placeholder="Aggiungi una persona" /></SelectTrigger>
          <SelectContent>{available.map((s) => <SelectItem key={s.id} value={s.id}>{s.displayName}</SelectItem>)}</SelectContent>
        </Select>
        <Button type="button" variant="outline" size="sm" className="h-8" disabled={!adding} onClick={() => {
          const s = staff.data?.find((x) => x.id === adding)
          if (s) setRows([...rows, { staffUserId: s.id, name: s.displayName, isActive: true, awayFrom: '', awayTo: '' }])
          setAdding('')
        }}><RiAddLine aria-hidden /> Aggiungi</Button>
        <div className="flex-1" />
        <Button type="button" onClick={() => save.mutate(undefined)} disabled={save.isPending}>{save.isPending ? 'Salvataggio…' : 'Salva'}</Button>
      </div>
    </div>
  )
}
