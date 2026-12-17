import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { RiArrowLeftLine, RiStackLine } from '@remixicon/react'
import { MobileMenuButton } from '@/app/AppShell'
import { useOpenMobileMenu } from '@/app/MobileMenu'

/*
 * Pieces shared by the Operatività pages (projects, goals, automations) after the Figma "Schermate attuali" (D-163).
 */

/** Coloured square of a space (Figma "Icona spazio"). The API has a colour but no icon per space: one generic icon for all. */
export function SpaceIcon({ color, size = 24 }: { color: string | null; size?: number }) {
  return (
    <span aria-hidden style={{ backgroundColor: color ?? '#8496ab', width: size, height: size }}
      className="flex shrink-0 items-center justify-center rounded-[6px] text-white">
      <RiStackLine style={{ width: Math.round(size * 0.55), height: Math.round(size * 0.55) }} />
    </span>
  )
}

/** Thin progress bar (Figma "Barra"): `tone` green for tasks done, blue for goals. */
export function Bar({ value, tone = 'green', className = 'h-2 w-full', label }: { value: number; tone?: 'green' | 'blue'; className?: string; label?: string }) {
  const pct = Math.max(0, Math.min(100, value))
  return (
    <span role="progressbar" aria-valuenow={Math.round(pct)} aria-valuemin={0} aria-valuemax={100} aria-label={label}
      className={`block overflow-hidden rounded-full bg-[#e2e8f0] ${className}`}>
      <span className={`block h-full rounded-full ${tone === 'green' ? 'bg-[#1f9d6b]' : 'bg-primary'}`} style={{ width: `${pct}%` }} />
    </span>
  )
}

/**
 * Top band of a detail page that lives in one white card (Figma "Progetto — dettaglio", "Obiettivo — dettaglio", "Automazione — dettaglio"):
 * "← Section" link, then the title row and whatever follows.
 */
export function DetailHeader({ back, children }: { back: { to: string; label: string }; children: ReactNode }) {
  const openMenu = useOpenMobileMenu()
  return (
    <header className="border-b border-line px-[22px] py-4">
      <div className="flex items-center gap-2">
        <MobileMenuButton onOpen={openMenu} />
        <Link to={back.to} className="inline-flex items-center gap-1 text-[13px] leading-5 text-muted-foreground no-underline hover:text-title">
          <RiArrowLeftLine className="size-4" aria-hidden />{back.label}
        </Link>
      </div>
      {children}
    </header>
  )
}

/** "Label value" pair of a detail header (Spazio, Responsabile, Scadenza…). */
export function HeaderField({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="flex items-center gap-2 text-[14px]">
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="flex items-center gap-2 font-medium text-title">{children}</dd>
    </div>
  )
}
