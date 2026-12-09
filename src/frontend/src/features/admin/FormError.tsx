import { errorMessage } from '@/lib/api'

/** Error of a save, shown inside the dialog where the person is working. */
export function FormError({ error }: { error: unknown }) {
  if (!error) return null
  return <p role="alert" className="rounded-[10px] bg-danger px-3 py-2 text-sm text-danger-foreground">{errorMessage(error)}</p>
}
