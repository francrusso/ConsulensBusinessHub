import { useEffect, useRef, useState } from 'react'
import { RiAttachment2, RiCloseLine, RiErrorWarningLine, RiFileLine, RiLoader4Line } from '@remixicon/react'
import { fileSize, type Attachment, type AttachmentDraft } from '../features/support/attachmentDrafts'
import { fileUrl, WidgetError } from './api'

/** Thumbnail of a verified image, fetched with the chat session. */
function Thumbnail({ id }: { id: string }) {
  const [src, setSrc] = useState<string | null>(null)
  useEffect(() => {
    let url: string | null = null
    let alive = true
    fileUrl(id, true).then((u) => { url = u; if (alive) setSrc(u); else URL.revokeObjectURL(u) }, () => undefined)
    return () => { alive = false; if (url) URL.revokeObjectURL(url) }
  }, [id])
  return src ? <img src={src} alt="" className="size-10 rounded object-cover" /> : <RiFileLine size={18} aria-hidden />
}

/** Files of a message in the chat: a click downloads them. */
export function WidgetFiles({ files, mine }: { files: Attachment[]; mine: boolean }) {
  const [error, setError] = useState<string | null>(null)
  if (files.length === 0) return null
  const download = async (f: Attachment) => {
    setError(null)
    try {
      const url = await fileUrl(f.id)
      const link = document.createElement('a')
      link.href = url
      link.download = f.fileName
      link.click()
      setTimeout(() => URL.revokeObjectURL(url), 30_000)
    } catch (e) {
      setError(e instanceof WidgetError ? e.message : 'File non disponibile.')
    }
  }
  return (
    <div className={`flex flex-col gap-1 ${mine ? 'items-end' : 'items-start'}`}>
      {files.map((f) => f.scanStatus === 'Clean'
        ? (
          <button key={f.id} type="button" onClick={() => void download(f)} title={`Scarica ${f.fileName}`}
            className="flex max-w-full items-center gap-2 rounded-md border bg-white px-2 py-1.5 text-left text-[13px] text-title hover:bg-[#f7fbff]">
            {f.isImage ? <Thumbnail id={f.id} /> : <RiFileLine size={18} aria-hidden />}
            <span className="truncate">{f.fileName}</span>
            <span className="shrink-0 text-muted-foreground">{fileSize(f.sizeBytes)}</span>
          </button>
        )
        : <span key={f.id} className="text-[12px] text-[#b42318]">{f.fileName}: file bloccato dal controllo antivirus</span>)}
      {error && <span role="alert" className="text-[12px] text-destructive">{error}</span>}
    </div>
  )
}

/** Paperclip button with the hidden file input. */
export function WidgetAttach({ onFiles, disabled }: { onFiles: (files: FileList) => void; disabled?: boolean }) {
  const input = useRef<HTMLInputElement>(null)
  return (
    <>
      <button type="button" aria-label="Allega file" disabled={disabled} onClick={() => input.current?.click()}
        className="grid size-10 shrink-0 place-items-center rounded-md border text-muted-foreground hover:bg-[#f7fbff] disabled:opacity-50">
        <RiAttachment2 size={18} />
      </button>
      <input ref={input} type="file" multiple hidden onChange={(e) => { if (e.target.files?.length) onFiles(e.target.files); e.target.value = '' }} />
    </>
  )
}

/** Files chosen for the message being written. */
export function WidgetDrafts({ drafts, onRemove }: { drafts: AttachmentDraft[]; onRemove: (key: string) => void }) {
  if (drafts.length === 0) return null
  return (
    <ul className="flex flex-wrap gap-1.5 px-2 pt-2" aria-label="File da inviare">
      {drafts.map((d) => {
        const bad = d.state === 'blocked' || d.state === 'error'
        return (
          <li key={d.key} className={`flex max-w-full items-center gap-1 rounded-md border px-2 py-1 text-[12px] ${bad ? 'border-[#f3c7c7] bg-[#fdf2f2] text-[#b42318]' : 'bg-white text-title'}`}>
            {d.state === 'uploading' ? <RiLoader4Line size={14} className="animate-spin" aria-hidden /> : bad ? <RiErrorWarningLine size={14} aria-hidden /> : <RiFileLine size={14} aria-hidden />}
            <span className="max-w-40 truncate">{d.name}</span>
            {d.message && <span>· {d.message}</span>}
            <button type="button" onClick={() => onRemove(d.key)} aria-label={`Togli ${d.name}`}><RiCloseLine size={14} /></button>
          </li>
        )
      })}
    </ul>
  )
}
