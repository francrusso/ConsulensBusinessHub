import type { ReactNode } from 'react'
import { formatDateTime } from '@/features/admin/api'
import { Avatar } from '@/features/customers/Avatar'
import { staffColor } from './staffColor'

/** A note or a comment as a speech bubble with the author's avatar (Figma "Fumetto"); renders an <li>. */
export function NoteBubble({ author, at, suffix, children }: { author: string; at: string; suffix?: string; children: ReactNode }) {
  return (
    <li className="flex items-start gap-2.5">
      <Avatar name={author} size={32} color={staffColor(author)} />
      <div className="max-w-[min(100%,580px)] min-w-0 rounded-[4px_14px_14px_14px] bg-[#f1f5fb] px-3.5 py-2.5">
        <p className="text-[12px] leading-[18px] text-[#8b9fb9]">
          <span className="mr-1.5 text-[13px] font-medium text-title">{author}</span>{formatDateTime(at)}{suffix}
        </p>
        <div className="mt-1 text-[14px] leading-5 break-words whitespace-pre-wrap text-title">{children}</div>
      </div>
    </li>
  )
}
