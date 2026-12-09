import { initials, type Staff } from './api'

const colors = ['#244a81', '#3864a0', '#5078ae', '#6b798c']

/** Small overlapping avatars of active people, "+N" for the rest (D-089). */
export function AvatarStack({ people, max = 4 }: { people: Staff[]; max?: number }) {
  const active = people.filter((p) => p.isActive)
  if (active.length === 0) return null
  const shown = active.slice(0, max)
  return (
    <div className="flex items-center rounded-full border bg-card py-1 pr-2.5 pl-1" aria-label={`${active.length} persone attive`}>
      {shown.map((p, i) => (
        <span key={p.id} title={p.displayName} aria-hidden
          style={{ backgroundColor: colors[i % colors.length] }}
          className="-ml-1.5 flex size-8 items-center justify-center rounded-full border-2 border-white text-[11px] font-semibold text-white first:ml-0">
          {initials(p.displayName)}
        </span>
      ))}
      {active.length > max && <span className="ml-1.5 text-[13px] font-medium text-title">+{active.length - max}</span>}
    </div>
  )
}
