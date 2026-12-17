import type { ReactNode } from 'react'

/** Title of a block of the task page (Figma: 15px medium, then the content). */
export function SectionTitle({ children, className = 'mb-2.5' }: { children: ReactNode; className?: string }) {
  return <h2 className={`font-sans text-[15px] leading-[22.5px] font-medium text-title ${className}`}>{children}</h2>
}
