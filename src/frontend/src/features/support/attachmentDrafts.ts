import { useCallback, useState } from 'react'

// Kept free of the Hub's other modules: the website widget imports it too.
export type ScanStatus = 'Pending' | 'Clean' | 'Infected' | 'Failed'
/** A file of a message (REQ-SUP-015, D-094): downloadable only when the antivirus said Clean. */
export type Attachment = { id: string; fileName: string; sizeBytes: number; scanStatus: ScanStatus; isImage: boolean }
/** Largest file accepted (D-094). */
export const maxAttachmentBytes = 25 * 1024 * 1024
export const maxAttachmentsPerMessage = 10

/** "820 KB", "3,4 MB". */
export function fileSize(bytes: number): string {
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`
  return `${(bytes / (1024 * 1024)).toLocaleString('it-IT', { maximumFractionDigits: 1 })} MB`
}

/** A file chosen for the next message: uploaded at once, sent with the message (REQ-SUP-015). Shared by the Hub and the widget. */
export type AttachmentDraft = {
  key: string
  name: string
  size: number
  state: 'uploading' | 'ready' | 'blocked' | 'error'
  id?: string
  message?: string
}

export function useAttachmentDrafts(upload: (file: File) => Promise<Attachment>, errorText: (e: unknown) => string) {
  const [drafts, setDrafts] = useState<AttachmentDraft[]>([])
  const patch = (key: string, change: Partial<AttachmentDraft>) => setDrafts((all) => all.map((d) => (d.key === key ? { ...d, ...change } : d)))

  const add = useCallback((files: FileList | File[]) => {
    const chosen = Array.from(files)
    const room = Math.max(0, maxAttachmentsPerMessage - drafts.length)
    const next = chosen.slice(0, room).map((file) => {
      const problem = file.size > maxAttachmentBytes ? 'supera i 25 MB' : file.size === 0 ? 'file vuoto' : undefined
      const draft: AttachmentDraft = { key: crypto.randomUUID(), name: file.name, size: file.size, state: problem ? 'error' : 'uploading', message: problem }
      return { draft, file }
    })
    const overflow = chosen.length - next.length
    const extra: AttachmentDraft[] = overflow > 0
      ? [{ key: crypto.randomUUID(), name: `${overflow} file in più`, size: 0, state: 'error', message: `al massimo ${maxAttachmentsPerMessage} per messaggio` }]
      : []
    setDrafts((current) => [...current, ...next.map((x) => x.draft), ...extra])
    // Uploads start here, outside the state update: React may run an update twice, a file must go up once.
    for (const { draft, file } of next.filter((x) => x.draft.state === 'uploading')) {
      upload(file).then(
        (a) => patch(draft.key, a.scanStatus === 'Clean'
          ? { state: 'ready', id: a.id }
          : { state: 'blocked', message: a.scanStatus === 'Infected' ? "bloccato dall'antivirus" : 'controllo antivirus non riuscito' }),
        (e) => patch(draft.key, { state: 'error', message: errorText(e) }),
      )
    }
  }, [upload, errorText, drafts.length])

  const remove = (key: string) => setDrafts((all) => all.filter((d) => d.key !== key))
  const clear = () => setDrafts([])
  const ids = drafts.filter((d) => d.state === 'ready').map((d) => d.id!)
  const uploading = drafts.some((d) => d.state === 'uploading')
  const problems = drafts.some((d) => d.state === 'blocked' || d.state === 'error')
  return { drafts, add, remove, clear, ids, uploading, problems }
}
