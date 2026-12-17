import { MyTimePage } from '@/features/time/MyTimePage'
import { ChatPage } from '@/features/chat/ChatPage'
import { GoalPage, GoalsPage } from '@/features/projects/Goals'
import { ProjectDashboardPage, SpaceDashboardPage } from '@/features/projects/Dashboard'
import { TimeReportPage } from '@/features/time/TimeReportPage'
import { AutomationPage } from '@/features/automations/AutomationPage'
import { AutomationsPage } from '@/features/automations/AutomationsPage'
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
import { CasePage } from '@/features/cases/CasePage'
import { CaseSettingsPage } from '@/features/cases/CaseSettingsPage'
import { CasesPage } from '@/features/cases/CasesPage'
import { LeadsPage } from '@/features/crm/LeadsPage'
import { OpportunitiesPage } from '@/features/crm/OpportunitiesPage'
import { OpportunityPage } from '@/features/crm/OpportunityPage'
import { SalesRepsPage } from '@/features/crm/SalesRepsPage'
import { SyncPage } from '@/features/sync/SyncPage'
import { CampaignPage } from '@/features/email/CampaignPage'
import { EmailPage } from '@/features/email/EmailPage'
import { ProjectPage } from '@/features/projects/ProjectPage'
import { ProjectsPage } from '@/features/projects/ProjectsPage'
import { SpacesPage } from '@/features/projects/SpacesPage'
import { TaskPage } from '@/features/tasks/TaskPage'
import { TasksPage } from '@/features/tasks/TasksPage'
import { WorkTodayPage } from '@/features/tasks/WorkTodayPage'
import { useCurrentUser } from '@/features/auth/useCurrentUser'

export default function App() {
  const me = useCurrentUser()

  if (me.isPending) return <p className="p-8 text-muted-foreground">Caricamento…</p>
  if (me.isError) return <p role="alert" className="p-8 text-danger-foreground">Il Business Hub non è raggiungibile: {me.error.message}</p>
  if (me.data === null) return <LoginPage />

  const canSell = me.data.isSuperAdmin || me.data.permissions.includes('crm.read')

  return (
    <>
      <Routes>
        <Route element={<AppShell user={me.data} />}>
          <Route index element={<Navigate to="/dashboard" replace />} />
          <Route path="login" element={<Navigate to="/" replace />} />
          <Route path="dashboard" element={<WorkTodayPage />} />
          <Route path="clienti" element={<CustomersPage />} />
          <Route path="clienti/:customerId" element={<CustomerPage />} />
          {canSell && <Route path="lead" element={<LeadsPage />} />}
          <Route path="vendite" element={<OpportunitiesPage />} />
          <Route path="vendite/:opportunityId" element={<OpportunityPage />} />
          <Route path="pratiche" element={<CasesPage />} />
          <Route path="pratiche/:caseId" element={<CasePage />} />
          <Route path="attivita" element={<TasksPage />} />
          <Route path="attivita/:taskId" element={<TaskPage />} />
          <Route path="progetti" element={<ProjectsPage />} />
          <Route path="email" element={<EmailPage />} />
          <Route path="email/invii/:campaignId" element={<CampaignPage />} />
          <Route path="progetti/:projectId" element={<ProjectPage />} />
          <Route path="progetti/:projectId/dashboard" element={<ProjectDashboardPage />} />
          <Route path="spazi/:spaceId/dashboard" element={<SpaceDashboardPage />} />
          <Route path="obiettivi" element={<GoalsPage />} />
          <Route path="obiettivi/:goalId" element={<GoalPage />} />
          <Route path="tempo" element={<MyTimePage />} />
          <Route path="chat" element={<ChatPage />} />
          <Route path="chat/:channelId" element={<ChatPage />} />
          <Route path="rapporti/tempo" element={<TimeReportPage />} />
          <Route path="automazioni" element={<AutomationsPage />} />
          <Route path="automazioni/:automationId" element={<AutomationPage />} />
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
            <Route path="pratiche" element={<CaseSettingsPage />} />
            <Route path="commerciali" element={<SalesRepsPage />} />
            <Route path="spazi" element={<SpacesPage />} />
            <Route path="allineamento" element={<SyncPage />} />
            {me.data.modules.support && <Route path="assistenza" element={<SupportSettingsPage />} />}
          </Route>
          <Route path="*" element={<ComingSoon title="Pagina non trovata" text="L'indirizzo non corrisponde a nessuna pagina del Business Hub." />} />
        </Route>
      </Routes>
      <Toaster position="bottom-right" richColors={false} />
    </>
  )
}
