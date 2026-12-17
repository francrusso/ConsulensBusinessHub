import { errorMessage } from '@/lib/api'

/** Error of a save, shown inside the dialog where the person is working. */
export function FormError({ error }: { error: unknown }) {
  if (!error) return null
  return <p role="alert" className="rounded-[10px] border border-[#f5c6cc] bg-[#fff8f8] px-3 py-2 text-[14px] text-danger-foreground">{errorMessage(error)}</p>
}
