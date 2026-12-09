import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, PageHeader, StatStrip, StatusChip, Toolbar } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { initials } from '@/features/admin/api'
import { errorMessage } from '@/lib/api'
import { type CustomerFilter, type CustomerListItem, customerName, formatDate, useCustomerList, useCustomerSummary } from './api'

/** Waits for the user to stop typing before asking the server. */
function useDebounced(value: string, ms = 300) {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

const columns: HubColumn<CustomerListItem>[] = [
  {
    id: 'name', header: 'Cliente', accessorFn: (c) => customerName(c),
    cell: ({ row }) => {
      const c = row.original
      return (
        <Link to={`/clienti/${c.customerId}`} className="flex items-center gap-3 rounded hover:text-primary">
          <span aria-hidden className="flex size-8 shrink-0 items-center justify-center rounded-full bg-[#3864a0] text-[11px] font-semibold text-white">
            {initials(customerName(c))}
          </span>
          <span className="min-w-0">
            <span className="block font-medium">{customerName(c)}</span>
            {c.businessName && <span className="block truncate text-[13px] text-muted-foreground">{c.businessName}</span>}
          </span>
        </Link>
      )
    },
  },
  { id: 'email', header: 'Email', accessorFn: (c) => c.email, cell: ({ row }) => <span className="text-foreground">{row.original.email}</span> },
  { id: 'vat', header: 'Partita IVA', accessorFn: (c) => c.vatNumber ?? '', cell: ({ row }) => <span className="text-foreground">{row.original.vatNumber ?? '—'}</span> },
  {
    id: 'advisor', header: 'Commercialista', accessorFn: (c) => c.advisorName ?? '',
    cell: ({ row }) => row.original.advisorName
      ? <span className="text-foreground">{row.original.advisorName}</span>
      : <span className="text-muted-foreground">Non assegnato</span>,
  },
  {
    id: 'status', header: 'Account', accessorFn: (c) => (c.isDisabled ? 0 : 1),
    cell: ({ row }) => <StatusChip tone={row.original.isDisabled ? 'danger' : 'success'}>{row.original.isDisabled ? 'Disattivato' : 'Attivo'}</StatusChip>,
  },
  { id: 'since', header: 'Cliente dal', accessorFn: (c) => c.acquiredAt ?? '', cell: ({ row }) => <span className="whitespace-nowrap text-foreground">{formatDate(row.original.acquiredAt)}</span> },
]

/** Elenco clienti (REQ-CLI, D-079): read from the Platform, newest first, searched on the server. */
export function CustomersPage() {
  const [filter, setFilter] = useState<CustomerFilter>('all')
  const [search, setSearch] = useState('')
  const q = useDebounced(search.trim())
  const summary = useCustomerSummary()
  const list = useCustomerList(q, filter)
  const rows = list.data?.pages.flatMap((p) => p.items) ?? []
  const s = summary.data

  return (
    <>
      <PageHeader title="Clienti" count={s?.total} />
      {s && (
        <StatStrip stats={[
          { label: 'Clienti', value: s.total },
          { label: 'Account attivi', value: s.active },
          { label: 'Account disattivati', value: s.disabled },
          { label: 'Senza commercialista', value: s.unassigned },
        ]} />
      )}
      <FilterTabs label="Filtra i clienti" value={filter} onChange={setFilter} tabs={[
        { id: 'all', label: 'Tutti' }, { id: 'active', label: 'Attivi' },
        { id: 'disabled', label: 'Disattivati' }, { id: 'unassigned', label: 'Senza commercialista' },
      ]} />
      <Toolbar search={search} onSearch={setSearch} placeholder="Nome, email, telefono, CF o P.IVA" />
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : (
            <>
              <DataTable label="Clienti" data={rows} columns={columns}
                empty={q ? 'Nessun cliente corrisponde alla ricerca.' : 'Nessun cliente in questo elenco.'} />
              {list.hasNextPage && (
                <div className="flex justify-center border-t py-4">
                  <Button variant="outline" onClick={() => list.fetchNextPage()} disabled={list.isFetchingNextPage}>
                    {list.isFetchingNextPage ? 'Caricamento…' : 'Mostra altri clienti'}
                  </Button>
                </div>
              )}
            </>
          )}
    </>
  )
}
