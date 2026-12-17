import { initials } from '@/features/admin/api'

/** Avatar colours of the Figma lists (Clienti, Lead): one per person, always the same for the same name. */
const palette = ['#f97316', '#244a81', '#8b5cf6', '#1f9d6b', '#0ea5e9', '#d946ef', '#64748b', '#eab308', '#ef4444', '#3864a0']

function avatarColor(name: string) {
  let hash = 0
  for (const ch of name) hash = (hash * 31 + ch.charCodeAt(0)) | 0
  return palette[Math.abs(hash) % palette.length]
}

/** Round avatar with initials (decorative: the name is always written next to it). */
export function Avatar({ name, size = 32, color }: { name: string; size?: number; color?: string }) {
  return (
    <span aria-hidden style={{ backgroundColor: color ?? avatarColor(name), width: size, height: size, fontSize: Math.round(size * 0.34) }}
      className="flex shrink-0 items-center justify-center rounded-full font-semibold text-white">
      {initials(name)}
    </span>
  )
}
