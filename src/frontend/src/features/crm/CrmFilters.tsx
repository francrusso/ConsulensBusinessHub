import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { type Channel, type Filters, type TaxRegime, channelLabels, regimeLabels, useSalesReps } from './api'

/** Filters of the Pipeline contatti and Lead pages (Figma: rounded drop-downs after the search box). */
export function OwnerSelect({ value, onChange }: { value: Filters['owner']; onChange: (v: Filters['owner']) => void }) {
  const reps = useSalesReps()
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger aria-label="Commerciale" className="w-[180px]"><SelectValue /></SelectTrigger>
      <SelectContent>
        <SelectItem value="anyone">Tutti i commerciali</SelectItem>
        <SelectItem value="me">Le mie</SelectItem>
        <SelectItem value="unassigned">Senza commerciale</SelectItem>
        {(reps.data ?? []).map((r) => <SelectItem key={r.staffUserId} value={r.staffUserId}>{r.name}</SelectItem>)}
      </SelectContent>
    </Select>
  )
}

export function RegimeSelect({ value, onChange }: { value: TaxRegime | 'all'; onChange: (v: TaxRegime | 'all') => void }) {
  return (
    <Select value={value} onValueChange={(v) => onChange(v as TaxRegime | 'all')}>
      <SelectTrigger aria-label="Regime" className="w-[160px]"><SelectValue /></SelectTrigger>
      <SelectContent>
        <SelectItem value="all">Tutti i regimi</SelectItem>
        {Object.entries(regimeLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
      </SelectContent>
    </Select>
  )
}

export function ChannelSelect({ value, onChange }: { value: Channel | 'all'; onChange: (v: Channel | 'all') => void }) {
  return (
    <Select value={value} onValueChange={(v) => onChange(v as Channel | 'all')}>
      <SelectTrigger aria-label="Fonte" className="w-[180px]"><SelectValue /></SelectTrigger>
      <SelectContent>
        <SelectItem value="all">Tutte le fonti</SelectItem>
        {Object.entries(channelLabels).map(([k, v]) => <SelectItem key={k} value={k}>{v}</SelectItem>)}
      </SelectContent>
    </Select>
  )
}
