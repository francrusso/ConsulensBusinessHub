import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { LoginPage } from '@/features/auth/LoginPage'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { apiPost } from '@/lib/api'

export default function App() {
  const me = useCurrentUser()
  const queryClient = useQueryClient()
  const logout = useMutation({
    mutationFn: () => apiPost<void>('/auth/logout'),
    onSettled: () => {
      queryClient.clear()
      window.location.assign('/login')
    },
  })

  if (me.isPending) return <p className="p-8 text-muted-foreground">Caricamento…</p>
  if (me.isError) return <p className="p-8 text-danger-foreground">Il Business Hub non è raggiungibile: {me.error.message}</p>
  if (me.data === null) return <LoginPage />

  // Placeholder until the Hub shell (wireframe D-030) is built.
  return (
    <main className="mx-auto flex min-h-screen max-w-xl flex-col justify-center gap-6 p-8">
      <div>
        <p className="text-xs tracking-[0.2em] text-muted-foreground">CONSULENS</p>
        <h1 className="text-3xl font-semibold">Business Hub</h1>
      </div>
      <section className="rounded-xl border bg-card p-6 shadow-card">
        <h2 className="mb-1 text-base font-semibold">Ciao, {me.data.displayName}</h2>
        <p className="text-sm text-muted-foreground">
          {me.data.email}
          {me.data.isSuperAdmin && ' · Super Amministratore'}
        </p>
        <Button className="mt-4" variant="outline" onClick={() => logout.mutate()} disabled={logout.isPending}>
          Esci
        </Button>
      </section>
    </main>
  )
}
