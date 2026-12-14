import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { RiNotification3Line } from '@remixicon/react'
import { FilterTabs } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Sheet, SheetContent, SheetDescription, SheetTitle } from '@/components/ui/sheet'
import { formatDateTime } from '@/features/admin/api'
import { apiGet, apiPost, errorMessage } from '@/lib/api'

/** Shapes of /api/v1/notifications (REQ-HUB-003, D-072). */
type NotificationItem = {
  id: number
  kind: 'Mention' | 'FailedRenewal' | 'MicroTeamSyncError' | 'AdvisorChanged'
  title: string
  body: string | null
  linkUrl: string | null
  createdAt: string
  readAt: string | null
}
type Filter = 'all' | 'unread' | 'mentions'

const keys = { all: ['notifications'] as const, count: ['notifications', 'count'] as const }

/** Unread count: refreshed every 30 seconds and when the window regains focus (real time via SignalR comes later). */
function useUnreadCount() {
  return useQuery({
    queryKey: keys.count,
    queryFn: ({ signal }) => apiGet<{ count: number }>('/notifications/unread-count', signal),
    refetchInterval: 30_000,
    select: (d) => d.count,
  })
}

function useNotifications(filter: Filter, enabled: boolean) {
  return useInfiniteQuery({
    queryKey: [...keys.all, 'list', filter],
    enabled,
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const params = new URLSearchParams({ filter, limit: '30' })
      if (pageParam) params.set('cursor', pageParam)
      return apiGet<{ items: NotificationItem[]; nextCursor: string | null; unreadCount: number }>(`/notifications?${params}`, signal)
    },
    getNextPageParam: (last) => last.nextCursor,
  })
}

/** Bell with the unread count, opening the notification centre on the right. */
export function NotificationCenter() {
  const [open, setOpen] = useState(false)
  const [filter, setFilter] = useState<Filter>('all')
  const count = useUnreadCount().data ?? 0
  const list = useNotifications(filter, open)
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const refresh = () => queryClient.invalidateQueries({ queryKey: keys.all })
  const markRead = useMutation({ mutationFn: (id: number) => apiPost(`/notifications/${id}/read`), onSettled: refresh })
  const markAll = useMutation({ mutationFn: () => apiPost('/notifications/read-all'), onSettled: refresh })
  const items = list.data?.pages.flatMap((p) => p.items) ?? []

  const openItem = (n: NotificationItem) => {
    if (!n.readAt) markRead.mutate(n.id)
    if (n.linkUrl?.startsWith('/')) { setOpen(false); navigate(n.linkUrl) }
  }

  return (
    <>
      <button type="button" onClick={() => setOpen(true)} aria-label={count === 0 ? 'Notifiche' : count === 1 ? 'Notifiche, 1 non letta' : `Notifiche, ${count} non lette`}
        className="relative flex size-9 items-center justify-center rounded-[9px] text-foreground hover:bg-[#e2edfc]">
        <RiNotification3Line className="size-5" aria-hidden />
        {count > 0 && (
          <span aria-hidden className="absolute -top-0.5 -right-0.5 flex h-[18px] min-w-[18px] items-center justify-center rounded-full bg-primary px-1 text-[11px] font-semibold text-white">
            {count > 99 ? '99+' : count}
          </span>
        )}
      </button>
      <Sheet open={open} onOpenChange={setOpen}>
        <SheetContent side="right" className="w-full gap-0 p-0 sm:max-w-[420px]">
          <div className="flex items-center gap-2 border-b px-5 py-4 pr-12">
            <SheetTitle className="text-[20px] font-medium text-title">Notifiche</SheetTitle>
            <SheetDescription className="sr-only">Menzioni e avvisi che ti riguardano</SheetDescription>
            <div className="flex-1" />
            <Button variant="ghost" size="sm" disabled={count === 0 || markAll.isPending} onClick={() => markAll.mutate()}>Segna tutte come lette</Button>
          </div>
          <FilterTabs label="Filtra le notifiche" value={filter} onChange={setFilter} tabs={[
            { id: 'all', label: 'Tutte' }, { id: 'unread', label: 'Non lette' }, { id: 'mentions', label: 'Menzioni' },
          ]} />
          <div className="min-h-0 flex-1 overflow-y-auto">
            {list.isPending ? <p className="px-5 py-6 text-muted-foreground">Caricamento…</p>
              : list.isError ? <p role="alert" className="px-5 py-6 text-danger-foreground">{errorMessage(list.error)}</p>
                : items.length === 0 ? <p className="px-5 py-6 text-[15px] text-muted-foreground">Nessuna notifica.</p>
                  : (
                    <ul>
                      {items.map((n) => (
                        <li key={n.id} className="border-b border-[#edf2f8]">
                          <button type="button" onClick={() => openItem(n)}
                            className={`flex w-full gap-3 px-5 py-3.5 text-left hover:bg-[#f5f9ff] ${n.readAt ? '' : 'bg-[#f5f9ff]'}`}>
                            <span aria-hidden className={`mt-2 size-2 shrink-0 rounded-full ${n.readAt ? 'bg-transparent' : 'bg-primary'}`} />
                            <span className="min-w-0 flex-1">
                              <span className={`block text-[14px] text-title ${n.readAt ? '' : 'font-medium'}`}>{n.title}</span>
                              {n.body && <span className="mt-0.5 line-clamp-2 block text-[13px] text-foreground">{n.body}</span>}
                              <span className="mt-1 block text-[12px] text-muted-foreground">
                                {formatDateTime(n.createdAt)}{n.readAt ? '' : ' · non letta'}
                              </span>
                            </span>
                          </button>
                        </li>
                      ))}
                    </ul>
                  )}
            {list.hasNextPage && (
              <div className="flex justify-center py-4">
                <Button variant="outline" onClick={() => list.fetchNextPage()} disabled={list.isFetchingNextPage}>Mostra altre</Button>
              </div>
            )}
          </div>
        </SheetContent>
      </Sheet>
    </>
  )
}
