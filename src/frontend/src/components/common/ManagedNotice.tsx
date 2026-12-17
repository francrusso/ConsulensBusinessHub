import { RiRefreshLine } from '@remixicon/react'

/** Data that comes from a system still aligned is read only in the Hub (REQ-SYN-005): this says where it changes. */
export type Managed = { managedBy?: string | null; readOnly?: boolean }

export function ManagedNotice({ managedBy, what = 'Questo dato' }: { managedBy?: string | null; what?: string }) {
  if (!managedBy) return null
  return (
    <p role="note" className="mb-3 flex items-center gap-2 rounded-[8px] border bg-muted/60 px-3 py-2 text-[13px] text-muted-foreground">
      <RiRefreshLine className="size-4 shrink-0" aria-hidden />
      <span>Aggiornato da {managedBy}. {what} si modifica lì; qui puoi aggiungere note, attività e commenti.</span>
    </p>
  )
}
