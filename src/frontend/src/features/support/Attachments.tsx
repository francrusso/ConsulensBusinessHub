import { useRef } from 'react'
import { RiAttachment2, RiCloseLine, RiErrorWarningLine, RiFileLine, RiLoader4Line } from '@remixicon/react'
import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'
import { fileSize, type Attachment } from './api'
import type { AttachmentDraft } from './attachmentDrafts'
import { IconButton } from './ui'

const url = (id: string, preview = false) => `/api/v1/support/attachments/${id}${preview ? '?preview=true' : ''}`

/** Files of a message in the Hub: downloads only; images with a preview; blocked files shown as such (SECURITY §11.4). */
export function AttachmentList({ files, alignEnd }: { files: Attachment[]; alignEnd?: boolean }) {
  if (files.length === 0) return null
  return (
    <ul className={cn('flex flex-wrap gap-2', alignEnd && 'justify-end')} aria-label="Allegati">
      {files.map((f) => {
        if (f.scanStatus !== 'Clean')
          return (
            <li key={f.id} className="inline-flex items-center gap-1.5 rounded-md border border-[#f3c7c7] bg-[#fdf2f2] px-2.5 py-1.5 text-[13px] text-[#b42318]">
              <RiErrorWarningLine size={16} aria-hidden />
              <span className="max-w-56 truncate">{f.fileName}</span>
              <span>· {f.scanStatus === 'Pending' ? 'controllo antivirus in corso' : f.scanStatus === 'Infected' ? "bloccato dall'antivirus" : 'controllo antivirus non riuscito'}</span>
            </li>
          )
        return (
          <li key={f.id}>
            <a href={url(f.id)} download={f.fileName} title={`Scarica ${f.fileName}`}
              className="inline-flex items-center gap-2 rounded-md border bg-white px-2.5 py-1.5 text-[13px] text-title hover:bg-[#f7fbff]">
              {f.isImage
                ? <img src={url(f.id, true)} alt="" className="size-10 rounded object-cover" loading="lazy" />
                : <RiFileLine size={18} className="text-muted-foreground" aria-hidden />}
              <span className="max-w-56 truncate">{f.fileName}</span>
              <span className="text-muted-foreground">{fileSize(f.sizeBytes)}</span>
            </a>
          </li>
        )
      })}
    </ul>
  )
}

/** "Allega file" button with the hidden file input. */
export function AttachButton({ onFiles, disabled, compact }: { onFiles: (files: FileList) => void; disabled?: boolean; compact?: boolean }) {
  const input = useRef<HTMLInputElement>(null)
  return (
    <>
      {compact ? (
        <IconButton label="Allega file" outline={false} disabled={disabled} onClick={() => input.current?.click()}><RiAttachment2 aria-hidden /></IconButton>
      ) : (
        <Button type="button" variant="outline" size="sm" disabled={disabled} onClick={() => input.current?.click()}>
          <RiAttachment2 aria-hidden /> Allega file
        </Button>
      )}
      <input ref={input} type="file" multiple hidden onChange={(e) => { if (e.target.files?.length) onFiles(e.target.files); e.target.value = '' }} />
    </>
  )
}

/** The files chosen for the message being written, with their upload and antivirus state. */
export function DraftChips({ drafts, onRemove }: { drafts: AttachmentDraft[]; onRemove: (key: string) => void }) {
  if (drafts.length === 0) return null
  return (
    <ul className="flex flex-wrap gap-2" aria-label="File da inviare">
      {drafts.map((d) => (
        <li key={d.key} className={cn('inline-flex items-center gap-1.5 rounded-md border px-2.5 py-1 text-[13px]',
          d.state === 'ready' && 'bg-white text-title', d.state === 'uploading' && 'bg-white text-muted-foreground',
          (d.state === 'blocked' || d.state === 'error') && 'border-[#f3c7c7] bg-[#fdf2f2] text-[#b42318]')}>
          {d.state === 'uploading' ? <RiLoader4Line size={15} className="animate-spin" aria-hidden /> : d.state === 'ready'
            ? <RiFileLine size={15} aria-hidden /> : <RiErrorWarningLine size={15} aria-hidden />}
          <span className="max-w-48 truncate">{d.name}</span>
          {d.size > 0 && d.state !== 'error' && <span className="text-muted-foreground">{fileSize(d.size)}</span>}
          {d.state === 'uploading' && <span>· controllo in corso</span>}
          {d.message && <span>· {d.message}</span>}
          <button type="button" onClick={() => onRemove(d.key)} aria-label={`Togli ${d.name}`} className="rounded p-0.5 hover:bg-black/5">
            <RiCloseLine size={15} />
          </button>
        </li>
      ))}
    </ul>
  )
}
