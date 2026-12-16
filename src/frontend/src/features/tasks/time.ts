import { useEffect, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { apiGet } from '@/lib/api'
import { taskKeys } from './api'

/** Shapes of the time tracking (API "Progetti completi, secondo rilascio", REQ-PRJ-206…210). */
export type TimerView = { taskId: number; taskTitle: string; startedAt: string }
export type TimeEntry = { id: string; taskId: number; day: string; minutes: number; note: string | null; source: 'Timer' | 'Manual'; version: number }
export type TaskTime = { mine: TimeEntry[]; myMinutes: number; totalMinutes: number; estimateMinutes: number | null; myTimer: TimerView | null }

export const timeKeys = {
  all: ['time'] as const,
  timer: ['time', 'timer'] as const,
  task: (id: number) => ['time', 'task', id] as const,
}

export const useTimer = () =>
  useQuery({ queryKey: timeKeys.timer, queryFn: ({ signal }) => apiGet<{ timer: TimerView | null }>('/timer', signal), refetchInterval: 60_000 })

export const useTaskTime = (id: number) => useQuery({ queryKey: timeKeys.task(id), queryFn: ({ signal }) => apiGet<TaskTime>(`/tasks/${id}/time-entries`, signal) })

/** After any change to time: timer, entries and task totals are read again. */
export function useTimeRefresh() {
  const queryClient = useQueryClient()
  return () => Promise.all([queryClient.invalidateQueries({ queryKey: timeKeys.all }), queryClient.invalidateQueries({ queryKey: taskKeys.all })])
}

/** Elapsed time of a running timer, updated every second. */
export function useElapsed(startedAt: string | null | undefined) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!startedAt) return
    const handle = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(handle)
  }, [startedAt])
  if (!startedAt) return ''
  const s = Math.max(0, Math.floor((now - new Date(startedAt).getTime()) / 1000))
  return `${Math.floor(s / 3600)}:${String(Math.floor((s % 3600) / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`
}

