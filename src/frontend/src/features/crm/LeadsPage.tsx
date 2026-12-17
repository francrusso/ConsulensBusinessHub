import { useEffect, useState } from 'react'
import { RiAddLine, RiInformationLine } from '@remixicon/react'
import { DataTable, type HubColumn } from '@/components/common/DataTable'
import { FilterTabs, ListMessage, Page, PageHeader, SearchBox, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { useCan } from '@/features/auth/useCurrentUser'
import { daysAgo } from '@/features/cases/api'
import { errorMessage } from '@/lib/api'
import { ChannelSelect, OwnerSelect } from './CrmFilters'
import { LeadCell, NewOpportunityDialog } from './OpportunitiesPage'
import { type Channel, type Filters, type Opportunity, channelLabels, formatEuro, lostReasonLabels, stageLabels, useOpportunities } from './api'

type Tab = 'all' | 'ToContact' | 'InContact' | 'Lost'

function useDebounced(value: string, ms = 300) {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

const stageChip = { ToContact: 'neutral', InContact: 'primary', Won: 'success', Lost: 'danger' } as const

const columns: HubColumn<Opportunity>[] = [
  { id: 'lead', header: 'Lead', accessorFn: (o) => o.contact.name, cell: ({ row }) => <LeadCell o={row.original} /> },
  {
    id: 'source', header: 'Fonte', accessorFn: (o) => o.source.campaign ?? channelLabels[o.source.channel],
    cell: ({ row }) => <span className="text-[14px] text-foreground">{row.original.source.campaign ?? channelLabels[row.original.source.channel]}</span>,
  },
  {
    id: 'owner', header: 'Commerciale', accessorFn: (o) => o.owner?.name ?? '',
    cell: ({ row }) => row.original.owner
      ? <span className="text-[14px] text-foreground">{row.original.owner.name}</span>
      : <span className="text-[14px] text-danger-foreground">Senza commerciale</span>,
  },
  {
    id: 'stage', header: 'Fase', accessorFn: (o) => o.stage,
    cell: ({ row }) => {
      const o = row.original
      return (
        <div className="flex flex-col items-start gap-1 py-1">
          <StatusChip tone={stageChip[o.stage]}>{o.stage === 'Lost' ? 'Persa' : stageLabels[o.stage]}</StatusChip>
          {o.stage === 'Lost' && o.lostReason && <span className="text-[12px] text-muted-foreground">{lostReasonLabels[o.lostReason]}</span>}
        </div>
      )
    },
  },
  { id: 'value', header: 'Valore', accessorFn: (o) => o.value ?? -1, cell: ({ row }) => <span className="text-[14px] whitespace-nowrap">{formatEuro(row.original.value)}</span> },
  {
    id: 'activity', header: 'Ultima attività', accessorFn: (o) => o.lastActivityAt,
    cell: ({ row }) => <span className="text-[14px] whitespace-nowrap text-muted-foreground">{daysAgo(row.original.lastActivityAt)}</span>,
  },
]

/**
 * Lead (REQ-CRM-010, D-163): the contacts that are not customers yet, i.e. their opportunity is open or lost. Won ones never appear.
 * Two reads of the opportunity list (open, lost) with the same filters; the counts of the tabs come from them.
 */
export function LeadsPage() {
  const [tab, setTab] = useState<Tab>('all')
  const [owner, setOwner] = useState<Filters['owner']>('anyone')
  const [channel, setChannel] = useState<Channel | 'all'>('all')
  const [search, setSearch] = useState('')
  const [creating, setCreating] = useState(false)
  const q = useDebounced(search)
  const canWrite = useCan('crm.write')
  const filters: Filters = { owner, channel: channel === 'all' ? undefined : channel, q }
  const open = useOpportunities(filters, 'open')
  const lost = useOpportunities(filters, 'Lost')

  const openItems = open.data?.items ?? []
  const lostItems = lost.data?.items ?? []
  const all = [...openItems, ...lostItems].sort((a, b) => b.lastActivityAt.localeCompare(a.lastActivityAt))
  const rows = tab === 'all' ? all : all.filter((o) => o.stage === tab)
  const count = (stage: Tab) => (open.data && lost.data ? (stage === 'all' ? all.length : all.filter((o) => o.stage === stage).length) : undefined)
  const truncated = !!open.data?.nextCursor || !!lost.data?.nextCursor
  const error = open.error ?? lost.error

  return (
    <Page>
      <PageHeader title="Lead" actions={canWrite && <Button onClick={() => setCreating(true)}><RiAddLine aria-hidden /> Nuovo lead</Button>} />
      <div className="px-[22px] pt-4">
        <p className="flex items-center gap-2.5 rounded-[10px] bg-[#eef4ff] px-3.5 py-2.5 text-[13px] text-secondary">
          <RiInformationLine className="size-4 shrink-0 text-primary" aria-hidden />
          Qui trovi i contatti che non sono ancora clienti. Quando un lead acquista, passa in Clienti.
        </p>
      </div>
      <FilterTabs label="Fase dei lead" value={tab} onChange={setTab} tabs={[
        { id: 'all', label: 'Tutti', count: count('all') },
        { id: 'ToContact', label: 'Da contattare', count: count('ToContact'), dot: 'gray' },
        { id: 'InContact', label: 'In contatto', count: count('InContact'), dot: 'blue' },
        { id: 'Lost', label: 'Persi', count: count('Lost'), dot: 'red' },
      ]} />
      <div className="flex flex-wrap items-center gap-2.5 px-[22px] py-4">
        <SearchBox value={search} onChange={setSearch} placeholder="Cerca nome, email o telefono" />
        <ChannelSelect value={channel} onChange={setChannel} />
        <OwnerSelect value={owner} onChange={setOwner} />
      </div>
      {open.isPending || lost.isPending ? <ListMessage>Caricamento…</ListMessage>
        : error ? <ListMessage error>{errorMessage(error)}</ListMessage>
          : (
            <>
              <div className="px-[22px]">
                <DataTable label="Lead" data={rows} columns={columns}
                  empty={q.trim() ? 'Nessun lead corrisponde alla ricerca.' : 'Nessun lead in questo elenco.'} />
              </div>
              <p className="px-[22px] py-4 text-[12px] text-subtle">
                {rows.length} lead · le opportunità vinte non compaiono qui
                {truncated && ' · sono mostrati i più recenti: usa la ricerca o i filtri per trovare gli altri'}
              </p>
            </>
          )}
      {creating && <NewOpportunityDialog onClose={() => setCreating(false)} />}
    </Page>
  )
}
