import { createContext, useCallback, useContext, useState, type ReactNode } from 'react'
import { NavLink, Outlet } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import {
  RiArrowDownSLine, RiArrowUpSLine, RiBarChartBoxLine, RiMenuFoldLine, RiMenuUnfoldLine, RiUserAddLine, RiChat3Line, RiChatSettingsLine, RiDashboardLine, RiFilter3Line, RiFlowChart,
  RiFolderLine, RiFolderSettingsLine, RiKanbanView, RiLayoutGridLine, RiGroupLine, RiLogoutBoxRLine, RiMailLine, RiMenuLine, RiMore2Fill, RiSearchLine, RiTaskLine, RiTimeLine, RiTimerLine, RiFlagLine,
  RiHistoryLine, RiShieldUserLine, RiTeamLine, RiUserSettingsLine, RiUserStarLine, RiRefreshLine, type RemixiconComponentType,
} from '@remixicon/react'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Sheet, SheetContent, SheetTitle } from '@/components/ui/sheet'
import { HeaderTimer } from '@/features/tasks/Planning'
import { useChatUnread } from '@/features/chat/api'
import { SearchDialog, useSearchShortcut } from '@/features/search/SearchDialog'
import type { CurrentUser } from '@/features/auth/useCurrentUser'
import { initials } from '@/features/admin/api'
import { apiPost } from '@/lib/api'
import { usePresenceHeartbeat } from '@/features/presence/api'
import { MobileMenuContext } from './MobileMenu'

/*
 * Hub layout (D-089, D-163 — Figma "Menu laterale"): side navigation on #f0f7ff that folds to icons only (72px) or opens
 * (300px), the choice kept in the browser; work area #f2f5fa where every page sits in white cards.
 */

type Icon = RemixiconComponentType

const COLLAPSED_KEY = 'hub.menu.collapsed'
const CollapsedContext = createContext(false)

function NavItem({ to, icon: Icon, children, onNavigate, badge }: { to: string; icon: Icon; children: string; onNavigate?: () => void; badge?: number }) {
  const collapsed = useContext(CollapsedContext)
  return (
    <NavLink to={to} onClick={onNavigate} title={collapsed ? children : undefined} aria-label={collapsed ? children : undefined}
      className={({ isActive }) =>
        `relative flex h-[38px] items-center gap-3 rounded-[9px] px-2.5 text-[15px] no-underline transition-colors ${
          isActive
            ? 'bg-card font-medium text-title shadow-[0_1px_1.5px_rgba(29,45,68,.08)]'
            : 'text-[#53769a] hover:bg-[#e2edfc] hover:text-title'
        }`}>
      <Icon className="size-5 shrink-0" aria-hidden />
      {!collapsed && <span className="truncate">{children}</span>}
      {!!badge && (
        <span className={collapsed
          ? 'absolute -top-0.5 right-0 rounded-full bg-primary px-1.5 text-[11px] leading-[16.5px] font-medium text-white'
          : 'ml-auto rounded-full bg-primary px-1.5 text-[11px] leading-[16.5px] font-medium text-white'} aria-label={`${badge} non letti`}>
          {badge > 99 ? '99+' : badge}
        </span>
      )}
    </NavLink>
  )
}

/** Modules of later phases: visible so people know what is coming (D-030), not clickable. */
function LaterItem({ icon: Icon, label, phase }: { icon: Icon; label: string; phase: number }) {
  const collapsed = useContext(CollapsedContext)
  return (
    <div className="flex h-[38px] items-center gap-3 rounded-[9px] px-2.5 text-[15px] text-[#8b9fb9]" aria-disabled="true" title={collapsed ? `${label} (Fase ${phase})` : undefined}>
      <Icon className="size-5 shrink-0" aria-hidden />
      {!collapsed && <span className="truncate">{label}</span>}
      {!collapsed && <span className="ml-auto rounded-[5px] border bg-card px-1.5 text-[11px] font-medium whitespace-nowrap text-muted-foreground">Fase {phase}</span>}
    </div>
  )
}

function Section({ title, defaultOpen = true, children }: { title: string; defaultOpen?: boolean; children: ReactNode }) {
  const [open, setOpen] = useState(defaultOpen)
  const collapsed = useContext(CollapsedContext)
  if (collapsed) return <div role="group" aria-label={title} className="flex flex-col gap-0.5 pb-2">{children}</div>
  const Chevron = open ? RiArrowUpSLine : RiArrowDownSLine
  return (
    <div className="flex flex-col gap-0.5">
      <button type="button" onClick={() => setOpen(!open)} aria-expanded={open}
        className="flex h-9 items-center gap-2.5 rounded-[7px] px-2.5 text-left text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase hover:text-foreground">
        <Chevron className="size-4" aria-hidden />
        {title}
      </button>
      {open && <div className="flex flex-col gap-0.5 pb-2">{children}</div>}
    </div>
  )
}

function UserFooter({ user, onLogout, loggingOut }: { user: CurrentUser; onLogout: () => void; loggingOut: boolean }) {
  const collapsed = useContext(CollapsedContext)
  const avatar = (
    <span aria-hidden className="relative flex size-10 shrink-0 items-center justify-center rounded-full bg-secondary text-sm font-semibold text-white">
      {initials(user.displayName)}
      <span className="absolute right-0 bottom-0 size-2.5 rounded-full border-2 border-[#f0f7ff] bg-[#2d8a6c]" />
    </span>
  )
  return (
    <div className={`flex items-center gap-3 border-t py-4 ${collapsed ? 'justify-center' : 'px-4'}`}>
      {!collapsed && avatar}
      {!collapsed && (
        <div className="min-w-0 flex-1 leading-tight">
          <div className="truncate text-[15px] font-medium text-title">{user.displayName}</div>
          <div className="truncate text-[13px] text-muted-foreground">{user.email}</div>
        </div>
      )}
      <DropdownMenu>
        <DropdownMenuTrigger aria-label="Menu utente" className={collapsed ? 'rounded-full outline-none focus-visible:ring-2 focus-visible:ring-ring'
          : 'flex size-8 items-center justify-center rounded-[7px] text-muted-foreground hover:bg-[#e2edfc] hover:text-title'}>
          {collapsed ? avatar : <RiMore2Fill className="size-5 rotate-90" aria-hidden />}
        </DropdownMenuTrigger>
        <DropdownMenuContent align={collapsed ? 'start' : 'end'} side={collapsed ? 'right' : 'top'} className="min-w-60">
          <DropdownMenuLabel className="font-normal">
            <div className="text-sm font-medium text-title">{user.displayName}</div>
            <div className="text-xs text-muted-foreground">{user.email}</div>
            {user.isSuperAdmin && <div className="mt-1 text-xs text-secondary">Super Amministratore</div>}
          </DropdownMenuLabel>
          <DropdownMenuSeparator />
          <DropdownMenuItem onSelect={onLogout} disabled={loggingOut}>
            <RiLogoutBoxRLine aria-hidden /> Esci
          </DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>
    </div>
  )
}

function Sidebar({ user, onNavigate, onLogout, loggingOut, onSearch, onToggle }: {
  user: CurrentUser; onNavigate?: () => void; onLogout: () => void; loggingOut: boolean; onSearch: () => void; onToggle?: () => void
}) {
  const collapsed = useContext(CollapsedContext)
  const canReadAudit = user.isSuperAdmin || user.permissions.includes('audit.read')
  const canSell = user.isSuperAdmin || user.permissions.includes('crm.read')
  const canProjects = user.isSuperAdmin || user.permissions.includes('projects.read')
  const chatUnread = useChatUnread(canProjects)
  const canEmail = user.isSuperAdmin || user.permissions.includes('email.send') || user.permissions.includes('campaigns.manage')
  const canAutomations = user.isSuperAdmin || user.permissions.includes('automations.read')
  // Not implied by being a Super Administrator (SECURITY §16.2).
  const canTimeReport = user.permissions.includes('time.report')
  return (
    <div className="flex h-full flex-col bg-[#f0f7ff]">
      <div className={collapsed ? 'flex flex-col items-center gap-2.5 pt-[18px] pb-2' : 'flex items-center gap-3 px-5 pt-5 pb-4'}>
        {/* Logo: one image, the mark alone when the menu is folded. */}
        <div role="img" aria-label="Consulens Business Hub"
          className={`h-[38px] shrink-0 bg-[url(/business-hub-logo.png)] bg-no-repeat ${collapsed ? 'w-[34px] bg-[length:auto_38px] bg-left' : 'w-[227px] max-w-[200px] bg-contain bg-left'}`} />
        {onToggle && (
          <>
            {!collapsed && <div className="flex-1" />}
            <button type="button" onClick={onToggle} aria-label={collapsed ? 'Apri il menu' : 'Chiudi il menu'} title={collapsed ? 'Apri il menu' : 'Chiudi il menu'}
              className="flex size-8 shrink-0 items-center justify-center rounded-[8px] text-[#53769a] hover:bg-[#e2edfc] hover:text-title">
              {collapsed ? <RiMenuUnfoldLine className="size-5" aria-hidden /> : <RiMenuFoldLine className="size-5" aria-hidden />}
            </button>
          </>
        )}
      </div>
      {/* Global search (REQ-HUB-002): also "/" and Ctrl/⌘ K. */}
      <div className={`pb-3 ${collapsed ? 'px-3.5' : 'px-5'}`}>
        <button type="button" onClick={onSearch} aria-label={collapsed ? 'Cerca' : undefined} title={collapsed ? 'Cerca (/)' : undefined}
          className={`flex h-10 w-full items-center gap-2.5 rounded-[9px] bg-[#e2edfc] text-left text-[#8496ab] hover:bg-[#cfdef6] ${collapsed ? 'justify-center' : 'px-3'}`}>
          <RiSearchLine className="size-[18px]" aria-hidden />
          {!collapsed && <span className="flex-1 text-[15px]">Cerca</span>}
          {!collapsed && <kbd className="rounded-[5px] border bg-card px-1.5 font-sans text-xs text-muted-foreground">/</kbd>}
        </button>
      </div>
      <nav aria-label="Navigazione principale" className={`flex flex-1 flex-col overflow-y-auto pb-4 ${collapsed ? 'gap-2.5 px-3.5 [scrollbar-width:none]' : 'px-4'}`}>
        <Section title="CRM">
          <NavItem to="/dashboard" icon={RiDashboardLine} onNavigate={onNavigate}>Dashboard</NavItem>
          <NavItem to="/clienti" icon={RiTeamLine} onNavigate={onNavigate}>Clienti</NavItem>
          {canSell && <NavItem to="/lead" icon={RiUserAddLine} onNavigate={onNavigate}>Lead</NavItem>}
          {canSell && <NavItem to="/vendite" icon={RiFilter3Line} onNavigate={onNavigate}>Pipeline contatti</NavItem>}
          {user.modules.support && <NavItem to="/assistenza" icon={RiChat3Line} onNavigate={onNavigate}>Chat Assistenza</NavItem>}
          {canEmail && <NavItem to="/email" icon={RiMailLine} onNavigate={onNavigate}>Email</NavItem>}
        </Section>
        <Section title="Operatività">
          <NavItem to="/pratiche" icon={RiFolderLine} onNavigate={onNavigate}>Pratiche</NavItem>
          <NavItem to="/attivita" icon={RiTaskLine} onNavigate={onNavigate}>Attività</NavItem>
          {canProjects && <NavItem to="/progetti" icon={RiKanbanView} onNavigate={onNavigate}>Progetti</NavItem>}
          {canProjects && <NavItem to="/obiettivi" icon={RiFlagLine} onNavigate={onNavigate}>Obiettivi</NavItem>}
          {canProjects && <NavItem to="/chat" icon={RiChat3Line} onNavigate={onNavigate} badge={chatUnread.data?.count}>Chat</NavItem>}
          <NavItem to="/tempo" icon={RiTimerLine} onNavigate={onNavigate}>Il mio tempo</NavItem>
          {canAutomations && <NavItem to="/automazioni" icon={RiFlowChart} onNavigate={onNavigate}>Automazioni</NavItem>}
        </Section>
        <Section title="Analisi">
          <NavItem to="/statistiche" icon={RiBarChartBoxLine} onNavigate={onNavigate}>Statistiche</NavItem>
          {canTimeReport && <NavItem to="/rapporti/tempo" icon={RiTimeLine} onNavigate={onNavigate}>Rapporto tempo</NavItem>}
        </Section>
        {!user.modules.support && (
          <Section title="Prossime fasi" defaultOpen={false}>
            <LaterItem icon={RiChat3Line} label="Assistenza" phase={2} />
          </Section>
        )}
        <Section title="Amministrazione">
          <NavItem to="/amministrazione/personale" icon={RiUserSettingsLine} onNavigate={onNavigate}>Personale</NavItem>
          <NavItem to="/amministrazione/team" icon={RiGroupLine} onNavigate={onNavigate}>Team</NavItem>
          <NavItem to="/amministrazione/micro-team" icon={RiUserStarLine} onNavigate={onNavigate}>Micro team</NavItem>
          <NavItem to="/amministrazione/ruoli" icon={RiShieldUserLine} onNavigate={onNavigate}>Ruoli e permessi</NavItem>
          {user.modules.support && <NavItem to="/amministrazione/assistenza" icon={RiChatSettingsLine} onNavigate={onNavigate}>Assistenza</NavItem>}
          {user.isSuperAdmin && <NavItem to="/amministrazione/pratiche" icon={RiFolderSettingsLine} onNavigate={onNavigate}>Pratiche</NavItem>}
          {user.isSuperAdmin && <NavItem to="/amministrazione/commerciali" icon={RiUserStarLine} onNavigate={onNavigate}>Commerciali</NavItem>}
          {user.isSuperAdmin && <NavItem to="/amministrazione/spazi" icon={RiLayoutGridLine} onNavigate={onNavigate}>Spazi</NavItem>}
          {user.isSuperAdmin && <NavItem to="/amministrazione/allineamento" icon={RiRefreshLine} onNavigate={onNavigate}>Allineamento</NavItem>}
          {canReadAudit && <NavItem to="/amministrazione/registro" icon={RiHistoryLine} onNavigate={onNavigate}>Registro modifiche</NavItem>}
        </Section>
      </nav>
      <UserFooter user={user} onLogout={onLogout} loggingOut={loggingOut} />
    </div>
  )
}

export function AppShell({ user }: { user: CurrentUser }) {
  const queryClient = useQueryClient()
  const [menuOpen, setMenuOpen] = useState(false)
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem(COLLAPSED_KEY) !== '0')
  const toggleCollapsed = () => setCollapsed((c) => { localStorage.setItem(COLLAPSED_KEY, c ? '0' : '1'); return !c })
  const [searchOpen, setSearchOpen] = useState(false)
  usePresenceHeartbeat()
  const openSearch = useCallback(() => { setMenuOpen(false); setSearchOpen(true) }, [])
  useSearchShortcut(openSearch)
  const logout = useMutation({
    mutationFn: () => apiPost<void>('/auth/logout'),
    onSettled: () => {
      queryClient.clear()
      window.location.assign('/login')
    },
  })
  const sidebar = (onNavigate?: () => void, onToggle?: () => void) => (
    <Sidebar user={user} onNavigate={onNavigate} onLogout={() => logout.mutate()} loggingOut={logout.isPending} onSearch={openSearch} onToggle={onToggle} />
  )

  return (
    <MobileMenuContext.Provider value={() => setMenuOpen(true)}>
      <div className="flex min-h-screen bg-canvas">
        <aside className={`sticky top-0 hidden h-screen shrink-0 border-r transition-[width] lg:block ${collapsed ? 'w-[72px]' : 'w-[300px]'}`}>
          <CollapsedContext.Provider value={collapsed}>{sidebar(undefined, toggleCollapsed)}</CollapsedContext.Provider>
        </aside>
        <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
          <SheetContent side="left" className="w-[300px] p-0" showCloseButton={false}>
            <SheetTitle className="sr-only">Menu</SheetTitle>
            {sidebar(() => setMenuOpen(false))}
          </SheetContent>
        </Sheet>
        <main className="flex min-w-0 flex-1 flex-col gap-3 p-3">
          <Outlet />
        </main>
        <SearchDialog open={searchOpen} onOpenChange={setSearchOpen} />
        <HeaderTimer />
      </div>
    </MobileMenuContext.Provider>
  )
}

/** Button that opens the side navigation on narrow screens (shown in the page header). */
export function MobileMenuButton({ onOpen }: { onOpen: () => void }) {
  return (
    <button type="button" onClick={onOpen} aria-label="Apri il menu"
      className="flex size-9 shrink-0 items-center justify-center rounded-[9px] border text-foreground hover:bg-accent lg:hidden">
      <RiMenuLine className="size-5" aria-hidden />
    </button>
  )
}
