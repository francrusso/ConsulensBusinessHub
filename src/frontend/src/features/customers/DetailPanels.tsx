import { useId, useState, type ReactNode } from 'react'
import { RiArrowDownSLine, RiArrowUpSLine } from '@remixicon/react'
import { CountTag } from '@/components/common/PageHeader'

/*
 * Blocks of the detail pages (Figma "Cliente — dettaglio", "Vendite — dettaglio opportunità"): the left column is a stack of white cards
 * that open and close; the fields inside are a two-column grid of small grey labels and values.
 */

export function CollapsiblePanel({ title, icon, count, aside, defaultOpen = true, children, bodyClassName = 'px-[22px] pb-5' }: {
  title: string; icon?: ReactNode; count?: number; aside?: ReactNode; defaultOpen?: boolean; children: ReactNode; bodyClassName?: string
}) {
  const [open, setOpen] = useState(defaultOpen)
  const bodyId = useId()
  return (
    <section aria-label={title} className="min-w-0 rounded-2xl border bg-card">
      <div className="flex min-h-14 items-center gap-2 px-[22px] py-3">
        <h2 className="flex min-w-0 items-center gap-2 text-[15px] leading-6 font-medium text-title">
          {icon && <span aria-hidden className="text-primary [&_svg]:size-4">{icon}</span>}
          <button type="button" aria-expanded={open} aria-controls={bodyId} onClick={() => setOpen((v) => !v)} className="truncate text-left hover:text-primary">
            {title}
          </button>
        </h2>
        {count !== undefined && <CountTag>{count}</CountTag>}
        <div className="flex-1" />
        {aside}
        <button type="button" aria-hidden tabIndex={-1} onClick={() => setOpen((v) => !v)} className="text-subtle hover:text-title">
          {open ? <RiArrowUpSLine className="size-4" /> : <RiArrowDownSLine className="size-4" />}
        </button>
      </div>
      {open && <div id={bodyId} className={bodyClassName}>{children}</div>}
    </section>
  )
}

/** Two-column grid of fields: small grey label, value under it. Empty values show a dash. */
export function InfoGrid({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-2 gap-x-6 gap-y-3">
      {items.map(([label, value]) => (
        <div key={label} className="min-w-0">
          <dt className="text-[11px] leading-4 text-subtle">{label}</dt>
          <dd className="text-[13px] leading-5 break-words text-title">{value === null || value === undefined || value === '' ? '—' : value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** One line of the identity card: small icon, text. */
export function IconLine({ icon, children }: { icon: ReactNode; children: ReactNode }) {
  return (
    <li className="flex min-w-0 items-center gap-2 text-[13px] text-foreground">
      <span aria-hidden className="text-subtle [&_svg]:size-4">{icon}</span>
      <span className="min-w-0 truncate">{children}</span>
    </li>
  )
}

/** Timeline entry of "Attività recente": coloured round icon on a vertical line, who did what, when, then the content. */
export function FeedEntry({ icon, color, head, at, children }: { icon: ReactNode; color: string; head: ReactNode; at: ReactNode; children?: ReactNode }) {
  return (
    <li className="relative flex gap-3 pb-5 last:pb-0 [&:last-child>.feed-line]:hidden">
      <span aria-hidden className="feed-line absolute top-6 bottom-0 left-[11px] w-px bg-border" />
      <span aria-hidden style={{ backgroundColor: color }} className="relative z-[1] flex size-6 shrink-0 items-center justify-center rounded-full text-white [&_svg]:size-3.5">
        {icon}
      </span>
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-baseline gap-x-2 text-[13px] text-muted-foreground">
          <span className="min-w-0 flex-1">{head}</span>
          <span className="text-[11px] whitespace-nowrap text-subtle">{at}</span>
        </div>
        {children && <div className="mt-2">{children}</div>}
      </div>
    </li>
  )
}

/** Grey box for the text of a note or of an email in the timeline. */
export function FeedBox({ children }: { children: ReactNode }) {
  return <div className="rounded-[10px] bg-[#f2f5fa] px-3.5 py-2.5 text-[13px] break-words whitespace-pre-wrap text-title">{children}</div>
}
