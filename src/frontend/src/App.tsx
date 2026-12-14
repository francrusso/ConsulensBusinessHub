import { SupportPage } from '@/features/support/SupportPage'
import { SupportSettingsPage } from '@/features/support/SupportSettingsPage'
import { SupportStatsPage } from '@/features/support/SupportStatsPage'
import { Navigate, Route, Routes } from 'react-router'
import { AppShell } from '@/app/AppShell'
import { ComingSoon } from '@/app/ComingSoon'
import { Toaster } from '@/components/ui/sonner'
import { AuditPage } from '@/features/admin/AuditPage'
import { MicroTeamsPage } from '@/features/admin/MicroTeamsPage'
import { RolesPage } from '@/features/admin/RolesPage'
import { StaffPage } from '@/features/admin/StaffPage'
import { TeamsPage } from '@/features/admin/TeamsPage'
import { CustomerPage } from '@/features/customers/CustomerPage'
import { CustomersPage } from '@/features/customers/CustomersPage'
import { LoginPage } from '@/features/auth/LoginPage'
import { useCurrentUser } from '@/features/auth/useCurrentUser'

export default function App() {
  const me = useCurrentUser()

  if (me.isPending) return <p className="p-8 text-muted-foreground">Caricamento…</p>
  if (me.isError) return <p role="alert" className="p-8 text-danger-foreground">Il Business Hub non è raggiungibile: {me.error.message}</p>
  if (me.data === null) return <LoginPage />

  return (
    <>
      <Routes>
        <Route element={<AppShell user={me.data} />}>
          <Route index element={<Navigate to="/clienti" replace />} />
          <Route path="login" element={<Navigate to="/" replace />} />
          <Route path="dashboard" element={<ComingSoon title="Dashboard" text="La dashboard arriva quando il Hub leggerà i dati dei clienti dalla Piattaforma." />} />
          <Route path="clienti" element={<CustomersPage />} />
          <Route path="clienti/:customerId" element={<CustomerPage />} />
          {me.data.modules.support && <Route path="assistenza" element={<SupportPage />} />}
          {me.data.modules.support && <Route path="assistenza/:conversationId" element={<SupportPage />} />}
          <Route path="statistiche" element={me.data.modules.support ? <SupportStatsPage />
            : <ComingSoon title="Statistiche" text="Le statistiche sono previste nelle fasi successive." />} />
          <Route path="amministrazione">
            <Route index element={<Navigate to="personale" replace />} />
            <Route path="personale" element={<StaffPage />} />
            <Route path="team" element={<TeamsPage />} />
            <Route path="micro-team" element={<MicroTeamsPage />} />
            <Route path="ruoli" element={<RolesPage />} />
            <Route path="registro" element={<AuditPage />} />
            {me.data.modules.support && <Route path="assistenza" element={<SupportSettingsPage />} />}
          </Route>
          <Route path="*" element={<ComingSoon title="Pagina non trovata" text="L'indirizzo non corrisponde a nessuna pagina del Business Hub." />} />
        </Route>
      </Routes>
      <Toaster position="bottom-right" richColors={false} />
    </>
  )
}
