import { useMemo, useState } from 'react'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import type { Staff } from './api'

/** Checkbox list of active staff with a filter box, for team and micro team members. */
export function StaffPicker({ staff, selected, onChange, exclude = [], label }: {
  staff: Staff[]
  selected: string[]
  onChange: (ids: string[]) => void
  exclude?: string[]
  label: string
}) {
  const [filter, setFilter] = useState('')
  const people = useMemo(() => {
    const f = filter.trim().toLowerCase()
    return staff
      .filter((s) => s.isActive && !exclude.includes(s.id))
      .filter((s) => !f || s.displayName.toLowerCase().includes(f) || s.email.includes(f))
      .sort((a, b) => a.displayName.localeCompare(b.displayName, 'it'))
  }, [staff, exclude, filter])

  const toggle = (id: string, on: boolean) => onChange(on ? [...selected, id] : selected.filter((x) => x !== id))

  return (
    <fieldset className="grid gap-2">
      <legend className="mb-1.5 text-sm font-medium">{label} <span className="font-normal text-muted-foreground">({selected.length} selezionati)</span></legend>
      <Input placeholder="Filtra per nome o email" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filtra persone" />
      <div className="max-h-64 overflow-y-auto rounded-[10px] border">
        {people.map((s) => (
          <Label key={s.id} className="flex items-center gap-2.5 border-b border-[#edf2f8] px-3 py-2 font-normal last:border-b-0 hover:bg-muted">
            <Checkbox checked={selected.includes(s.id)} onCheckedChange={(v) => toggle(s.id, v === true)} />
            <span className="leading-tight">
              <span className="block text-sm text-title">{s.displayName}</span>
              <span className="text-xs text-muted-foreground">{s.email}</span>
            </span>
          </Label>
        ))}
        {people.length === 0 && <p className="px-3 py-4 text-sm text-muted-foreground">Nessuna persona attiva trovata.</p>}
      </div>
    </fieldset>
  )
}
