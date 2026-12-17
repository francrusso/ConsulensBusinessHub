import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { RiDeleteBinLine, RiErrorWarningLine, RiFileLine, RiLoader4Line } from '@remixicon/react'
import { toast } from 'sonner'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { AttachButton } from '@/features/support/Attachments'
import { fileSize, maxAttachmentBytes, type ScanStatus } from '@/features/support/attachmentDrafts'
import { apiDelete, apiGet, apiUpload, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'

/** Shape of /cases/{id}/attachments and /tasks/{id}/attachments (B.12, REQ-PRA-008, REQ-ATT-005). */
export type WorkAttachment = { id: string; fileName: string; sizeBytes: number; scanStatus: ScanStatus; isImage: boolean; uploadedByStaffUserId: string; uploadedAt: string }

const fileUrl = (id: string, preview = false) => `/api/v1/work-attachments/${id}${preview ? '?preview=true' : ''}`

/**
 * Files of a case or a task: same rules as support attachments (D-094, D-111). Upload at once onto the owner, antivirus before any
 * download, images previewed only when their bytes prove it; removal asks for confirmation.
 */
export function WorkAttachments({ owner, ownerId, canWrite, variant }: { owner: 'cases' | 'tasks'; ownerId: number; canWrite: boolean; variant: 'panel' | 'section' }) {
  const queryClient = useQueryClient()
  const key = ['work-attachments', owner, ownerId]
  const files = useQuery({ queryKey: key, queryFn: ({ signal }) => apiGet<WorkAttachment[]>(`/${owner}/${ownerId}/attachments`, signal) })
  const [uploading, setUploading] = useState(0)
  const [removing, setRemoving] = useState<WorkAttachment | null>(null)
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: key })
    if (owner === 'cases') void queryClient.invalidateQueries({ queryKey: ['cases', ownerId, 'events'] })
  }
  const remove = useMutation({
    mutationFn: (id: string) => apiDelete(`/work-attachments/${id}`),
    onSuccess: () => { toast.success('Allegato eliminato'); refresh() },
    onError: (e) => toast.error(errorMessage(e)),
  })

  async function upload(list: FileList) {
    for (const file of Array.from(list)) {
      if (file.size > maxAttachmentBytes) { toast.error(`«${file.name}» supera i 25 MB.`); continue }
      setUploading((n) => n + 1)
      try {
        const saved = await apiUpload<WorkAttachment>(`/${owner}/${ownerId}/attachments`, file)
        if (saved.scanStatus === 'Infected') toast.error(`«${file.name}» è stato bloccato dall'antivirus.`)
      } catch (e) {
        toast.error(`«${file.name}»: ${errorMessage(e)}`)
      } finally {
        setUploading((n) => n - 1)
        refresh()
      }
    }
  }

  const items = files.data ?? []
  const action = canWrite && <AttachButton onFiles={(l) => void upload(l)} disabled={uploading > 0} />
  return (
    <section className={variant === 'panel' ? 'border-b border-line px-5 py-4 last:border-b-0' : 'pt-7'} aria-label="Allegati">
      <div className="mb-3 flex min-h-6 items-center gap-2">
        {variant === 'panel'
          ? <h3 className="font-sans text-[15px] leading-[22.5px] font-medium text-title">Allegati</h3>
          : <h2 className="font-sans text-[15px] leading-[22.5px] font-medium text-title">Allegati</h2>}
        <div className="flex-1" />
        {action}
      </div>
      {files.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
        : files.isError ? <p className="text-sm text-destructive">{errorMessage(files.error)}</p>
          : items.length === 0 && uploading === 0 ? <p className="text-sm text-muted-foreground">Nessun file.</p>
            : (
              <ul className="flex flex-col gap-1.5">
                {items.map((f) => (
                  <li key={f.id} className="flex items-center gap-2">
                    {f.scanStatus === 'Clean' ? (
                      <a href={fileUrl(f.id)} download={f.fileName} title={`Scarica ${f.fileName}`}
                        className="flex min-w-0 flex-1 items-center gap-2 rounded-[10px] bg-[#f6f8fc] px-3 py-2 text-[13px] text-title hover:bg-accent">
                        {f.isImage
                          ? <img src={fileUrl(f.id, true)} alt="" className="size-8 shrink-0 rounded object-cover" loading="lazy" />
                          : <RiFileLine size={18} className="shrink-0 text-muted-foreground" aria-hidden />}
                        <span className="min-w-0 flex-1 truncate">{f.fileName}</span>
                        <span className="shrink-0 text-muted-foreground">{fileSize(f.sizeBytes)}</span>
                      </a>
                    ) : (
                      <span className={cn('flex min-w-0 flex-1 items-center gap-1.5 rounded-[10px] border px-3 py-2 text-[13px]',
                        'border-[#f3c7c7] bg-[#fdf2f2] text-[#b42318]')}>
                        <RiErrorWarningLine size={16} className="shrink-0" aria-hidden />
                        <span className="min-w-0 flex-1 truncate">{f.fileName}</span>
                        <span className="shrink-0">{f.scanStatus === 'Pending' ? 'controllo in corso' : f.scanStatus === 'Infected' ? "bloccato dall'antivirus" : 'controllo non riuscito'}</span>
                      </span>
                    )}
                    {canWrite && (
                      <button type="button" aria-label={`Elimina ${f.fileName}`} onClick={() => setRemoving(f)}
                        className="grid size-8 shrink-0 place-items-center rounded-md text-muted-foreground hover:bg-muted hover:text-title">
                        <RiDeleteBinLine size={16} aria-hidden />
                      </button>
                    )}
                  </li>
                ))}
                {uploading > 0 && (
                  <li className="flex items-center gap-1.5 text-[13px] text-muted-foreground">
                    <RiLoader4Line size={15} className="animate-spin" aria-hidden /> Caricamento e controllo antivirus…
                  </li>
                )}
              </ul>
            )}
      <ConfirmDialog open={removing !== null} onOpenChange={(o) => !o && setRemoving(null)} title="Eliminare l'allegato?"
        description={removing ? `«${removing.fileName}» sarà eliminato. Resta traccia nello storico.` : ''}
        confirmLabel="Elimina" pending={remove.isPending} onConfirm={() => { if (removing) remove.mutate(removing.id); setRemoving(null) }} />
    </section>
  )
}
