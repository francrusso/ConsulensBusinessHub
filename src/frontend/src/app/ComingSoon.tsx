import { RiCompass3Line } from '@remixicon/react'
import { Page, PageHeader } from '@/components/common/PageHeader'

/** Page with only a message: "Pagina non trovata" (Figma "Altro") and placeholders for pages not yet available. */
export function ComingSoon({ title, text }: { title: string; text: string }) {
  return (
    <Page>
      <PageHeader title={title} />
      <div className="flex flex-col items-center gap-4 px-[22px] pt-20 pb-10 text-center">
        <div aria-hidden className="flex size-[72px] items-center justify-center rounded-full bg-accent text-primary">
          <RiCompass3Line className="size-9" />
        </div>
        <h2 className="text-[20px] font-medium text-title">{title}</h2>
        <p className="text-[14px] leading-5 text-muted-foreground">{text}</p>
      </div>
    </Page>
  )
}
