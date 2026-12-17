import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { RiArrowLeftLine, RiSearchLine } from '@remixicon/react'
import { MobileMenuButton } from '@/app/AppShell'
import { useOpenMobileMenu } from '@/app/MobileMenu'
import { OnlinePeople } from '@/features/admin/AvatarStack'
import { NotificationCenter } from '@/features/notifications/NotificationCenter'

/*
 * Page building blocks (D-089, D-163 — Figma "Schermate attuali"). Every page lives in white cards on the #f2f5fa work area:
 * a list page is one <Page> card (header + tabs + toolbar + table); a detail page puts a standalone header card
 * (<PageHeader standalone back=…>) above its own <Panel> cards.
 */

/** White card that fills the work area. */
export function Page({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <section className={`flex min-h-[calc(100vh-24px)] min-w-0 flex-col overflow-hidden rounded-2xl border bg-card ${className}`}>{children}</section>
}

/** Card for a block of a page (detail sections, dashboard boxes). */
export function Panel({ title, count, actions, children, className = '', bodyClassName = '' }: {
  title?: ReactNode; count?: number; actions?: ReactNode; children?: ReactNode; className?: string; bodyClassName?: string
}) {
  return (
    <section className={`min-w-0 overflow-hidden rounded-2xl border bg-card ${className}`}>
      {title !== undefined && (
        <div className="flex min-h-14 items-center gap-2 border-b border-line px-[22px] py-3">
          <h2 className="text-[16px] leading-6 font-medium">{title}</h2>
          {count !== undefined && <CountTag>{count}</CountTag>}
          <div className="flex-1" />
          {actions}
        </div>
      )}
      <div className={bodyClassName}>{children}</div>
    </section>
  )
}

/** Small grey number next to a title ("Il mio lavoro di oggi 3"). */
export function CountTag({ children }: { children: ReactNode }) {
  return <span className="rounded-[6px] border bg-canvas px-2 py-0.5 text-[11px] leading-4 font-medium text-muted-foreground">{children}</span>
}

/**
 * Page header: title with subtitle (or a "← Section / Name" path), then the page actions, the bell and the people online.
 * Inside a <Page> it is the top band; with `standalone` it is a card of its own (detail pages, dashboard).
 */
export function PageHeader({ title, subtitle, count, actions, back, standalone }: {
  title: ReactNode; subtitle?: ReactNode; count?: number; actions?: ReactNode; back?: { to: string; label: string }; standalone?: boolean
}) {
  const openMenu = useOpenMobileMenu()
  return (
    <header className={`flex min-h-[64px] flex-wrap items-center gap-2.5 px-[22px] py-3.5 ${standalone ? 'rounded-2xl border bg-card' : 'border-b border-line'}`}>
      <MobileMenuButton onOpen={openMenu} />
      {back ? (
        <nav aria-label="Percorso" className="flex min-w-0 flex-1 items-center gap-2 text-[14px]">
          <Link to={back.to} className="flex items-center gap-1.5 text-muted-foreground no-underline hover:text-title">
            <RiArrowLeftLine className="size-4" aria-hidden />{back.label}
          </Link>
          <span aria-hidden className="text-[#b6c6de]">/</span>
          <h1 className="truncate font-sans text-[14px] font-medium">{title}</h1>
        </nav>
      ) : (
        <div className="flex min-w-0 flex-1 flex-col gap-0.5">
          <h1 className="font-sans text-[20px] leading-7 font-medium">
            {title}
            {count !== undefined && <span className="ml-3 text-[16px] font-normal text-subtle">{count}</span>}
          </h1>
          {subtitle && <p className="text-[12px] leading-[18px] text-subtle">{subtitle}</p>}
        </div>
      )}
      {/* As in the Figma: list pages put their actions before the bell, detail pages (with a path) after the people online. */}
      {actions && !back && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      <NotificationCenter />
      <div className="hidden sm:block"><OnlinePeople /></div>
      {actions && back && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </header>
  )
}

export type Stat = { label: string; value: number | string; hint?: string; icon?: ReactNode; tone?: 'blue' | 'red' | 'green' | 'violet' | 'orange' }

const statTones = { blue: 'bg-[#eef4ff] text-primary', red: 'bg-[#fdf2f2] text-[#d93c4a]', green: 'bg-[#eaf7f1] text-[#1f9d6b]', violet: 'bg-[#f3eeff] text-[#7c4dff]', orange: 'bg-[#fff4e5] text-[#c2410c]' }

/** Indicator cards (Figma "Indicatore"): icon in a tinted square, label, number, hint. `inset` = inside a <Page>. */
export function StatStrip({ stats, inset = true }: { stats: Stat[]; inset?: boolean }) {
  return (
    <div className={`grid gap-3 sm:grid-cols-2 xl:grid-cols-4 ${inset ? 'px-[22px] pt-4' : ''}`}>
      {stats.map((s) => (
        <div key={s.label} className="flex gap-3.5 rounded-2xl border bg-card px-[18px] py-4">
          {s.icon && <div className={`flex size-11 shrink-0 items-center justify-center rounded-[12px] [&_svg]:size-[18px] ${statTones[s.tone ?? 'blue']}`}>{s.icon}</div>}
          <div className="min-w-0">
            <div className="text-[13px] leading-5 text-muted-foreground">{s.label}</div>
            <div className="text-[24px] leading-8 font-medium text-title">{s.value}</div>
            {s.hint && <div className="text-[12px] leading-[18px] text-subtle">{s.hint}</div>}
          </div>
        </div>
      ))}
    </div>
  )
}

export type TabDot = 'green' | 'red' | 'yellow' | 'blue' | 'gray' | 'violet' | 'orange'
export const dotColors: Record<TabDot, string> = {
  green: '#1f9d6b', red: '#d93c4a', yellow: '#f0a020', blue: '#2c6bff', gray: '#8496ab', violet: '#8b5cf6', orange: '#f97316',
}

/** Filter tabs as pills (Figma "Badge scheda"): "Tutti (9)", optional coloured dot. */
export function FilterTabs<T extends string>({ tabs, value, onChange, label, className = 'px-[22px] pt-4' }: {
  tabs: { id: T; label: string; count?: number; dot?: TabDot }[]; value: T; onChange: (id: T) => void; label: string; className?: string
}) {
  return (
    <div role="tablist" aria-label={label} className={`flex flex-wrap gap-2 ${className}`}>
      {tabs.map((t) => <Pill key={t.id} role="tab" selected={t.id === value} onClick={() => onChange(t.id)} dot={t.dot}>
        {t.label}{t.count !== undefined && <span className="font-normal"> ({t.count})</span>}
      </Pill>)}
    </div>
  )
}

/** One pill: selected = blue tint, otherwise grey (also for view switches like Bacheca / Elenco). */
export function Pill({ selected, dot, children, role, ...props }: { selected: boolean; dot?: TabDot; children: ReactNode } & Omit<React.ComponentProps<'button'>, 'children'>) {
  return (
    <button type="button" role={role} aria-selected={role === 'tab' ? selected : undefined} aria-pressed={role === 'tab' ? undefined : selected} {...props}
      className={`inline-flex h-[34px] items-center gap-1.5 rounded-full px-3.5 text-[14px] font-medium whitespace-nowrap transition-colors [&_svg]:size-4 ${
        selected ? 'bg-[#dce9ff] text-primary' : 'bg-[#f1f5fb] text-[#475569] hover:bg-[#e2edfc]'}`}>
      {dot && <span aria-hidden className="size-2 rounded-full" style={{ backgroundColor: dotColors[dot] }} />}
      {children}
    </button>
  )
}

/** Search box filling the row, then filters and actions on the right. */
export function Toolbar({ search, onSearch, placeholder = 'Cerca', children }: {
  search: string; onSearch: (value: string) => void; placeholder?: string; children?: ReactNode
}) {
  return (
    <div className="flex flex-wrap items-center gap-2.5 px-[22px] py-4">
      <SearchBox value={search} onChange={onSearch} placeholder={placeholder} />
      {children}
    </div>
  )
}

export function SearchBox({ value, onChange, placeholder = 'Cerca', className = 'min-w-[220px] flex-1' }: {
  value: string; onChange: (value: string) => void; placeholder?: string; className?: string
}) {
  return (
    <label className={`flex h-9 items-center gap-2.5 rounded-[10px] bg-[#f1f5fb] px-3 text-subtle focus-within:ring-2 focus-within:ring-ring/40 ${className}`}>
      <RiSearchLine className="size-4 shrink-0" aria-hidden />
      <input type="search" aria-label={placeholder} value={value} onChange={(e) => onChange(e.target.value)} placeholder={placeholder}
        className="min-w-0 flex-1 bg-transparent text-[14px] text-title outline-none placeholder:text-subtle" />
    </label>
  )
}

/** Uppercase outlined status chip (Figma "Etichetta stato"). */
export function StatusChip({ children, tone = 'neutral' }: { children: ReactNode; tone?: 'neutral' | 'success' | 'danger' | 'primary' | 'warning' }) {
  const tones = {
    neutral: 'border-border text-[#59697e]',
    success: 'border-[#bfe8d6] bg-[#f4fffa] text-success-foreground',
    danger: 'border-[#f5c6cc] bg-[#fff8f8] text-danger-foreground',
    primary: 'border-[#c4d8f8] bg-[#f7faff] text-secondary',
    warning: 'border-[#f1d79b] bg-[#fffaf0] text-[#8a5a00]',
  }
  return (
    <span className={`inline-flex h-6 items-center rounded-[5px] border px-2 text-[12px] font-medium tracking-[.06em] whitespace-nowrap uppercase ${tones[tone]}`}>
      {children}
    </span>
  )
}

/** Small tinted tag (Figma "Tag": priority, regime, type). */
export function Tag({ children, tone = 'neutral' }: { children: ReactNode; tone?: 'neutral' | 'danger' | 'warning' | 'success' | 'info' | 'violet' }) {
  const tones = {
    neutral: 'border-border bg-[#f2f5fa] text-muted-foreground',
    danger: 'border-[#f5c6cc] bg-[#fdf2f2] text-[#b42318]',
    warning: 'border-[#f5d9a8] bg-[#fff4e5] text-[#9a3412]',
    success: 'border-[#bfe8d6] bg-[#eaf7f1] text-[#23765c]',
    info: 'border-[#c4d8f8] bg-[#eef4ff] text-secondary',
    violet: 'border-[#ddd0fb] bg-[#f3eeff] text-[#6d28d9]',
  }
  return <span className={`inline-flex items-center rounded-[6px] border px-2 py-0.5 text-[11px] leading-4 font-medium whitespace-nowrap ${tones[tone]}`}>{children}</span>
}

/** Empty state of a card (Figma "Vuoto"): tinted icon, title, one line. */
export function EmptyState({ icon, title, text }: { icon?: ReactNode; title: string; text?: string }) {
  return (
    <div className="flex flex-1 flex-col items-center justify-center gap-2.5 p-10 text-center">
      {icon && <div className="flex size-14 items-center justify-center rounded-[12px] bg-[#eaf7f1] text-[#1f9d6b] [&_svg]:size-[18px]">{icon}</div>}
      <p className="text-[16px] leading-6 font-medium text-title">{title}</p>
      {text && <p className="text-[13px] leading-5 text-muted-foreground">{text}</p>}
    </div>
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
  return <p role={error ? 'alert' : undefined} className={`px-[22px] py-10 text-center text-sm ${error ? 'text-danger-foreground' : 'text-muted-foreground'}`}>{children}</p>
}

