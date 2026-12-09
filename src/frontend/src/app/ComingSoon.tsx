import { ListMessage, PageHeader } from '@/components/common/PageHeader'

/** Placeholder for pages of Phase 1 that depend on data not yet connected (Platform views D-079). */
export function ComingSoon({ title, text }: { title: string; text: string }) {
  return (
    <>
      <PageHeader title={title} />
      <ListMessage>{text}</ListMessage>
    </>
  )
}
