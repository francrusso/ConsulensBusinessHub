import { useOnlinePeople } from '@/features/presence/api'
import { initials } from './api'

const colors = ['#244a81', '#3864a0', '#5078ae', '#6b798c']

/** Small overlapping avatars, "+N" for the rest (D-089, Figma "Intestazione/Persone attive"). */
export function AvatarStack({ people, max = 4, online }: { people: { id: string; displayName: string }[]; max?: number; online?: boolean }) {
  if (people.length === 0) return null
  const shown = people.slice(0, max)
  const names = people.map((p) => p.displayName).join(', ')
  return (
    <div className="flex items-center rounded-full border bg-card py-1 pr-2.5 pl-1" title={names}
      aria-label={online ? `${people.length} ${people.length === 1 ? 'persona online' : 'persone online'}: ${names}` : `${people.length} persone`}>
      {online && (
        <span aria-hidden className="flex items-center gap-[3px] px-[5px] text-[10px] text-[#1f9d6b]">
          <span className="size-[3px] rounded-full bg-[#1f9d6b]" />online
        </span>
      )}
      <span className="flex items-center">
      {shown.map((p, i) => (
        <span key={p.id} title={p.displayName} aria-hidden
          style={{ backgroundColor: colors[i % colors.length] }}
          className="-ml-1.5 flex size-8 items-center justify-center rounded-full border-2 border-white text-[11px] font-semibold text-white first:ml-0">
          {initials(p.displayName)}
        </span>
      ))}
      </span>
      {people.length > max && <span aria-hidden className="ml-1.5 text-[13px] font-medium text-title">+{people.length - max}</span>}
    </div>
  )
}

/** People with the Hub open now (REQ-HUB-004). */
export function OnlinePeople() {
  const online = useOnlinePeople()
  if (!online.data?.length) return null
  return <AvatarStack online people={online.data.map((p) => ({ id: p.staffUserId, displayName: p.displayName }))} />
}
