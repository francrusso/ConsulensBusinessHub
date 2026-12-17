import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, Page, PageHeader, StatusChip, Toolbar } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { errorMessage } from '@/lib/api'
import { Avatar } from './Avatar'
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
        <Link to={`/clienti/${c.customerId}`} className="flex items-center gap-3 rounded text-title no-underline hover:text-primary">
          <Avatar name={customerName(c)} />
          <span className="min-w-0">
            <span className="block text-[14px] font-medium">{customerName(c)}</span>
            {c.businessName && <span className="block truncate text-[12px] text-muted-foreground">{c.businessName}</span>}
          </span>
        </Link>
      )
    },
  },
  { id: 'email', header: 'Email', accessorFn: (c) => c.email, cell: ({ row }) => <span className="text-[14px] text-foreground">{row.original.email}</span> },
  { id: 'vat', header: 'Partita IVA', accessorFn: (c) => c.vatNumber ?? '', cell: ({ row }) => <span className="text-[14px] text-foreground tabular-nums">{row.original.vatNumber ?? '—'}</span> },
  {
    id: 'advisor', header: 'Commercialista', accessorFn: (c) => c.advisorName ?? '',
    cell: ({ row }) => row.original.advisorName
      ? <span className="text-[14px] text-foreground">{row.original.advisorName}</span>
      : <span className="text-[14px] text-[#c2410c]">Non assegnato</span>,
  },
  {
    id: 'status', header: 'Account', accessorFn: (c) => (c.isDisabled ? 0 : 1),
    cell: ({ row }) => <StatusChip tone={row.original.isDisabled ? 'danger' : 'success'}>{row.original.isDisabled ? 'Disattivato' : 'Attivo'}</StatusChip>,
  },
  { id: 'since', header: 'Cliente dal', accessorFn: (c) => c.acquiredAt ?? '', cell: ({ row }) => <span className="text-[14px] whitespace-nowrap text-foreground">{formatDate(row.original.acquiredAt)}</span> },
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

  const total = s ? { all: s.total, active: s.active, disabled: s.disabled, unassigned: s.unassigned }[filter] : undefined

  return (
    <Page>
      <PageHeader title="Clienti" subtitle="Chi ha acquistato almeno un servizio. I contatti che non hanno ancora acquistato sono in Lead." />
      <FilterTabs label="Filtra i clienti" value={filter} onChange={setFilter} tabs={[
        { id: 'all', label: 'Tutti', count: s?.total },
        { id: 'active', label: 'Attivi', count: s?.active, dot: 'green' },
        { id: 'disabled', label: 'Disattivati', count: s?.disabled, dot: 'red' },
        { id: 'unassigned', label: 'Senza commercialista', count: s?.unassigned, dot: 'yellow' },
      ]} />
      <Toolbar search={search} onSearch={setSearch} placeholder="Cerca per nome, email, telefono, codice fiscale o P.IVA" />
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : (
            <>
              <div className="px-[22px]">
                <DataTable label="Clienti" data={rows} columns={columns}
                  empty={q ? 'Nessun cliente corrisponde alla ricerca.' : 'Nessun cliente in questo elenco.'} />
              </div>
              <div className="mt-auto flex flex-wrap items-center gap-3 px-[22px] py-4">
                <p className="text-[12px] text-subtle" aria-live="polite">
                  {rows.length === 0 ? 'Nessun cliente' : `1–${rows.length}${!q && total !== undefined ? ` di ${total}` : ''} clienti`}
                </p>
                <div className="flex-1" />
                {list.hasNextPage && (
                  <Button variant="outline" size="sm" onClick={() => list.fetchNextPage()} disabled={list.isFetchingNextPage}>
                    {list.isFetchingNextPage ? 'Caricamento…' : 'Mostra altri clienti'}
                  </Button>
                )}
              </div>
            </>
          )}
    </Page>
  )
}
