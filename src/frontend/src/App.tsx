import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { apiGet } from '@/lib/api'

/** Placeholder home: confirms the frontend reaches the API. Replaced by the Hub shell (wireframe D-030). */
export default function App() {
  const ping = useQuery({
    queryKey: ['ping'],
    queryFn: ({ signal }) => apiGet<{ status: string }>('/ping', signal),
  })

  return (
    <main className="mx-auto flex min-h-screen max-w-xl flex-col justify-center gap-6 p-8">
      <div>
        <p className="text-sm tracking-widest text-muted-foreground">CONSULENS</p>
        <h1 className="text-3xl font-semibold">Business Hub</h1>
      </div>
      <section className="rounded-xl border bg-card p-6 shadow-card">
        <h2 className="mb-2 text-base font-semibold">Stato del collegamento</h2>
        {ping.isPending && <p>Verifica in corso…</p>}
        {ping.isError && <p className="text-danger-foreground">API non raggiungibile: {ping.error.message}</p>}
        {ping.isSuccess && <p className="text-success-foreground">API raggiungibile</p>}
        <Button className="mt-4" variant="outline" onClick={() => ping.refetch()}>
          Verifica di nuovo
        </Button>
      </section>
    </main>
  )
}
