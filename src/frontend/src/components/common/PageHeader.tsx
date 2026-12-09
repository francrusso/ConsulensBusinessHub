import type { ReactNode } from 'react'
import { RiNotification3Line, RiSearchLine } from '@remixicon/react'
import { MobileMenuButton } from '@/app/AppShell'
import { useOpenMobileMenu } from '@/app/MobileMenu'
import { AvatarStack } from '@/features/admin/AvatarStack'
import { useStaff } from '@/features/admin/api'

/*
 * Page building blocks (D-089): header bar with title and count, strip of indicators, underlined filter tabs,
 * toolbar with search and actions, then the table edge to edge.
 */

export function PageHeader({ title, count, actions }: { title: string; count?: number; actions?: ReactNode }) {
  const openMenu = useOpenMobileMenu()
  const staff = useStaff()
  return (
    <header className="flex min-h-[66px] flex-wrap items-center gap-3 border-b px-5 py-3">
      <MobileMenuButton onOpen={openMenu} />
      <h1 className="text-[24px] leading-tight font-medium">
        {title}
        {count !== undefined && <span className="ml-1.5 text-[18px] font-normal text-[#8b9fb9]">{count}</span>}
      </h1>
      <div className="flex-1" />
      <button type="button" disabled title="Il centro notifiche arriva con le note e le menzioni" aria-label="Notifiche (in arrivo)"
        className="flex size-9 items-center justify-center rounded-[9px] text-foreground disabled:opacity-60">
        <RiNotification3Line className="size-5" aria-hidden />
      </button>
      {staff.data && <div className="hidden sm:block"><AvatarStack people={staff.data} /></div>}
      {actions}
    </header>
  )
}

export type Stat = { label: string; value: number | string; hint?: string }

/** Indicators side by side, separated by vertical lines. */
export function StatStrip({ stats }: { stats: Stat[] }) {
  return (
    <div className="grid border-b sm:grid-cols-2 xl:grid-cols-4">
      {stats.map((s) => (
        <div key={s.label} className="border-b px-5 py-6 last:border-b-0 sm:border-r xl:border-b-0 xl:last:border-r-0">
          <div className="text-[15px] text-foreground">{s.label}</div>
          <div className="mt-1 flex items-baseline gap-2">
            <span className="text-[30px] leading-none font-medium text-title">{s.value}</span>
            {s.hint && <span className="text-[13px] text-muted-foreground">{s.hint}</span>}
          </div>
        </div>
      ))}
    </div>
  )
}

/** Underlined filter tabs ("Tutti", "Attivi", …). */
export function FilterTabs<T extends string>({ tabs, value, onChange, label }: {
  tabs: { id: T; label: string; count?: number }[]; value: T; onChange: (id: T) => void; label: string
}) {
  return (
    <div role="tablist" aria-label={label} className="flex gap-1 overflow-x-auto border-b px-5">
      {tabs.map((t) => {
        const selected = t.id === value
        return (
          <button key={t.id} type="button" role="tab" aria-selected={selected} onClick={() => onChange(t.id)}
            className={`-mb-px border-b-2 px-4 py-4 text-[15px] whitespace-nowrap transition-colors ${
              selected ? 'border-primary text-primary' : 'border-transparent text-foreground hover:text-title'
            }`}>
            {t.label}
            {t.count !== undefined && <span className={`ml-1.5 text-[13px] ${selected ? 'text-primary/70' : 'text-muted-foreground'}`}>{t.count}</span>}
          </button>
        )
      })}
    </div>
  )
}

/** Search box on the left, actions on the right. */
export function Toolbar({ search, onSearch, placeholder = 'Cerca', children }: {
  search: string; onSearch: (value: string) => void; placeholder?: string; children?: ReactNode
}) {
  return (
    <div className="flex flex-wrap items-center gap-3 px-5 py-4">
      <label className="flex h-10 w-full max-w-[300px] items-center gap-2.5 rounded-[9px] bg-muted px-3 text-[#8496ab] focus-within:ring-2 focus-within:ring-ring/40">
        <RiSearchLine className="size-[18px] shrink-0" aria-hidden />
        <input type="search" aria-label={placeholder} value={search} onChange={(e) => onSearch(e.target.value)} placeholder={placeholder}
          className="min-w-0 flex-1 bg-transparent text-[15px] text-title outline-none placeholder:text-[#8496ab]" />
      </label>
      <div className="flex-1" />
      {children}
    </div>
  )
}

/** Uppercase outlined status chip, as in the reference tables. */
export function StatusChip({ children, tone = 'neutral' }: { children: ReactNode; tone?: 'neutral' | 'success' | 'danger' | 'primary' }) {
  const tones = {
    neutral: 'border-border text-[#59697e]',
    success: 'border-[#bfe8d6] text-success-foreground',
    danger: 'border-[#f5c6cc] text-danger-foreground',
    primary: 'border-[#c4d8f8] text-secondary',
  }
  return (
    <span className={`inline-flex h-6 items-center rounded-[5px] border px-2 text-[12px] font-medium tracking-[.06em] whitespace-nowrap uppercase ${tones[tone]}`}>
      {children}
    </span>
  )
}

/** Main action of a list (e.g. "Abilita persona"): tinted with the accent color. */
export function TintedButton({ children, ...props }: React.ComponentProps<'button'>) {
  return (
    <button type="button" {...props}
      className="inline-flex h-10 items-center gap-2 rounded-[9px] bg-[#e2edfc] px-4 text-[15px] font-medium text-primary hover:bg-[#cfdef6] disabled:opacity-50 [&_svg]:size-5">
      {children}
    </button>
  )
}

export function ListMessage({ children, error }: { children: ReactNode; error?: boolean }) {
  return <p role={error ? 'alert' : undefined} className={`px-5 py-10 text-center text-sm ${error ? 'text-danger-foreground' : 'text-muted-foreground'}`}>{children}</p>
}

