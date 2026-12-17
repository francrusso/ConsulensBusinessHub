import { useState, type ReactNode } from 'react'
import { RiArrowDownSLine } from '@remixicon/react'
import { cn } from '@/lib/utils'

/*
 * Small building blocks of the support pages (D-163, Figma "Assistenza" and "Impostazioni assistenza").
 * Kept here, not in components/common, because only the support pages use them.
 */

/** Square 32–36px button with only an icon (Figma "Icona pulsante"): the name goes in aria-label. */
export function IconButton({ label, active, size = 32, outline = true, className, children, ...props }: {
  label: string; active?: boolean; size?: 28 | 32 | 36 | 38 | 40; outline?: boolean; children: ReactNode
} & Omit<React.ComponentProps<'button'>, 'children'>) {
  const sizes = { 28: 'size-7', 32: 'size-8', 36: 'size-9', 38: 'size-[38px]', 40: 'size-10' }
  return (
    <button type="button" aria-label={label} title={label} {...props}
      className={cn('inline-flex shrink-0 items-center justify-center rounded-[10px] text-foreground transition-colors hover:bg-[#eef3fb] disabled:pointer-events-none disabled:opacity-50 [&_svg]:size-4',
        sizes[size], outline && 'border bg-white', active && 'border-[#c9daf8] bg-[#eef3fb] text-secondary', className)}>
      {children}
    </button>
  )
}

/** On/off switch (Figma "Interruttore"), used for the opening days. */
export function Switch({ checked, onChange, label, disabled }: { checked: boolean; onChange: (on: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <button type="button" role="switch" aria-checked={checked} aria-label={label} disabled={disabled} onClick={() => onChange(!checked)}
      className={cn('relative inline-flex h-5 w-[30px] shrink-0 items-center rounded-full transition-colors focus-visible:ring-2 focus-visible:ring-ring/50 focus-visible:outline-none disabled:opacity-60',
        checked ? 'bg-primary' : 'bg-[#d9e1ec]')}>
      <span aria-hidden className={cn('size-4 rounded-full bg-white shadow-sm transition-transform', checked ? 'translate-x-3' : 'translate-x-0.5')} />
    </button>
  )
}

/** Inner card of a settings section (white, 14px radius, title + one grey line). */
export function SubCard({ title, text, actions, children, className = '', labelledBy }: {
  title: ReactNode; text?: ReactNode; actions?: ReactNode; children?: ReactNode; className?: string; labelledBy?: string
}) {
  return (
    <section aria-labelledby={labelledBy} className={cn('flex min-w-0 flex-col gap-3 rounded-[14px] border bg-card px-4 py-4', className)}>
      <div className="flex flex-wrap items-start gap-3">
        <div className="min-w-0 flex-1">
          <h2 id={labelledBy} className="text-[16px] leading-6 font-medium text-title">{title}</h2>
          {text && <p className="mt-0.5 text-[12px] leading-[18px] text-subtle">{text}</p>}
        </div>
        {actions}
      </div>
      {children}
    </section>
  )
}

/** Collapsible block of the details panel (Figma "Sezione"): icon, title, chevron. */
export function DetailsSection({ icon, title, children, defaultOpen = true }: { icon: ReactNode; title: string; children: ReactNode; defaultOpen?: boolean }) {
  const [open, setOpen] = useState(defaultOpen)
  return (
    <section className="flex flex-col gap-2.5 border-b border-line px-[18px] py-3.5">
      <h3>
        <button type="button" aria-expanded={open} onClick={() => setOpen(!open)}
          className="flex w-full items-center gap-2 text-left text-[14px] leading-5 font-medium text-title [&>svg:first-child]:size-4 [&>svg:first-child]:text-foreground">
          {icon}
          <span className="flex-1">{title}</span>
          <RiArrowDownSLine aria-hidden className={cn('size-4 text-muted-foreground transition-transform', open && 'rotate-180')} />
        </button>
      </h3>
      {open && children}
    </section>
  )
}

/** Label/value rows of the details panel. */
export function InfoRows({ rows, labelWidth = 'w-14' }: { rows: [string, ReactNode, string?][]; labelWidth?: string }) {
  return (
    <dl className="flex flex-col gap-2 text-[12px] leading-[18px]">
      {rows.map(([label, value, tone]) => (
        <div key={label} className="flex items-start gap-2">
          <dt className={cn('shrink-0 text-subtle', labelWidth)}>{label}</dt>
          <dd className={cn('min-w-0 flex-1 break-words', tone ?? 'text-title')}>{value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** Variables written as {name} (canned responses) or {{name}} (bulk emails) shown in blue. */
export function HighlightVariables({ text }: { text: string }) {
  const parts = text.split(/(\{\{?[a-zà-ÿ_]+\}?\})/gi)
  return <>{parts.map((p, i) => (i % 2 === 1 ? <span key={i} className="font-medium text-primary">{p}</span> : p))}</>
}
