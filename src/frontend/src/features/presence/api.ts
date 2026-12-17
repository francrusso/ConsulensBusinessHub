import { useEffect } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiGet, apiPost } from '@/lib/api'

/** People with the Hub open (REQ-HUB-004): in memory on the server, nothing is stored. */
export type OnlinePerson = { staffUserId: string; displayName: string }

const presenceKey = ['presence'] as const

export const useOnlinePeople = () =>
  useQuery({
    queryKey: presenceKey,
    queryFn: ({ signal }) => apiGet<{ items: OnlinePerson[] }>('/presence', signal),
    refetchInterval: 60_000,
    select: (d) => d.items,
  })

/** Signals every 60 seconds while the tab is visible; mounted once by the app shell. */
export function usePresenceHeartbeat() {
  useEffect(() => {
    const beat = () => { if (document.visibilityState === 'visible') apiPost('/presence/heartbeat').catch(() => {}) }
    beat()
    const timer = window.setInterval(beat, 60_000)
    document.addEventListener('visibilitychange', beat)
    return () => { window.clearInterval(timer); document.removeEventListener('visibilitychange', beat) }
  }, [])
}
