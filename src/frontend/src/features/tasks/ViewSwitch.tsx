import type { ReactNode } from 'react'

/** Segmented view switch of the Figma ("Vista": Bacheca / Elenco / Calendario, Settimana / Mese): bordered group, selected = blue tint. */
export function ViewSwitch<T extends string>({ value, onChange, options, label }: {
  value: T; onChange: (v: T) => void; options: { id: T; label: string; icon?: ReactNode }[]; label: string
}) {
  return (
    <div role="group" aria-label={label} className="flex shrink-0 rounded-[9px] border bg-card p-0.5">
      {options.map((o) => {
        const selected = o.id === value
        return (
          <button key={o.id} type="button" aria-pressed={selected} onClick={() => onChange(o.id)}
            className={`flex h-8 items-center gap-1.5 rounded-[7px] px-3 text-[14px] whitespace-nowrap transition-colors [&_svg]:size-4 ${
              selected ? 'bg-accent font-medium text-primary' : 'text-foreground hover:text-title'}`}>
            {o.icon}{o.label}
          </button>
        )
      })}
    </div>
  )
}
