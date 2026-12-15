import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { RiCloseLine } from '@remixicon/react'
import { Input } from '@/components/ui/input'
import { apiGet } from '@/lib/api'
import { type CustomerPage, customerName } from '@/features/customers/api'

export type PickedCustomer = { customerId: number; name: string }

/** Search a customer by name, email, tax code or VAT number and pick one (read from the Platform views). */
export function CustomerPicker({ id, value, onChange, disabled }: {
  id: string; value: PickedCustomer | null; onChange: (c: PickedCustomer | null) => void; disabled?: boolean
}) {
  const [text, setText] = useState('')
  const [q, setQ] = useState('')
  useEffect(() => {
    const timer = setTimeout(() => setQ(text.trim()), 300)
    return () => clearTimeout(timer)
  }, [text])
  const results = useQuery({
    queryKey: ['customers', 'picker', q],
    enabled: q.length >= 2,
    queryFn: ({ signal }) => apiGet<CustomerPage>(`/customers?${new URLSearchParams({ q, limit: '8' })}`, signal),
  })

  if (value) {
    return (
      <div className="flex h-9 items-center gap-2 rounded-[7px] border bg-muted px-3 text-sm">
        <span className="flex-1 truncate font-medium text-title">{value.name}</span>
        <span className="text-xs text-muted-foreground">#{value.customerId}</span>
        {!disabled && (
          <button type="button" aria-label="Togli il cliente" onClick={() => onChange(null)} className="text-muted-foreground hover:text-title">
            <RiCloseLine className="size-4" aria-hidden />
          </button>
        )}
      </div>
    )
  }
  return (
    <div className="relative">
      <Input id={id} value={text} onChange={(e) => setText(e.target.value)} placeholder="Nome, email, CF o P.IVA" autoComplete="off" disabled={disabled} />
      {q.length >= 2 && (
        <ul role="listbox" className="absolute z-50 mt-1 max-h-64 w-full overflow-y-auto rounded-[9px] border bg-card py-1 shadow-lg">
          {results.isPending && <li className="px-3 py-2 text-sm text-muted-foreground">Ricerca…</li>}
          {results.data?.items.length === 0 && <li className="px-3 py-2 text-sm text-muted-foreground">Nessun cliente trovato.</li>}
          {results.data?.items.map((c) => (
            <li key={c.customerId}>
              <button type="button" role="option" aria-selected="false"
                onClick={() => { onChange({ customerId: c.customerId, name: c.businessName || customerName(c) }); setText('') }}
                className="flex w-full flex-col px-3 py-2 text-left hover:bg-accent">
                <span className="text-sm font-medium text-title">{c.businessName || customerName(c)}</span>
                <span className="text-xs text-muted-foreground">{c.email}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
