import { useQuery } from '@tanstack/react-query'
import type { CustomerRef } from '@/features/cases/api'
import { apiGet } from '@/lib/api'

/** Shapes of the time pages (REQ-PRJ-208…210). */
export type MyTimeRow = {
  id: string; day: string; minutes: number; note: string | null; taskId: number; taskTitle: string; projectId: number | null; projectName: string | null
  customer: CustomerRef | null; version: number
}
export type MyTime = { from: string; to: string; entries: MyTimeRow[]; totalMinutes: number }
export type NamedMinutes = { key: string; name: string; minutes: number }
export type CustomerTime = { monthMinutes: number; last12MonthsMinutes: number; byMonth: NamedMinutes[]; byProject: NamedMinutes[] }
export type TimeReportRow = { staffUserId: string; staffName: string; customerId: number | null; customerName: string; minutes: number }
export type TimeReport = { month: string; rows: TimeReportRow[]; totalMinutes: number }

export const useMyTime = (from: string, to: string) =>
  useQuery({ queryKey: ['time', 'me', from, to], queryFn: ({ signal }) => apiGet<MyTime>(`/me/time?from=${from}&to=${to}`, signal) })

export const useCustomerTime = (customerId: number) =>
  useQuery({ queryKey: ['time', 'customer', customerId], queryFn: ({ signal }) => apiGet<CustomerTime>(`/customers/${customerId}/time`, signal) })

/** Every reading is logged (SECURITY §16.3): not refetched on focus, kept only while the page is open. */
export const useTimeReport = (month: string, enabled: boolean) =>
  useQuery({
    queryKey: ['time', 'report', month], enabled, refetchOnWindowFocus: false, gcTime: 0, retry: false,
    queryFn: ({ signal }) => apiGet<TimeReport>(`/reports/time?month=${month}`, signal),
  })
