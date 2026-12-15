import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { RiSearchLine, RiUserLine } from '@remixicon/react'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/components/ui/dialog'
import { formatDateTime } from '@/features/admin/api'
import { apiGet, errorMessage } from '@/lib/api'

/** Shapes of GET /api/v1/search (REQ-HUB-002). */
type SearchHit = { type: string; id: string; title: string; subtitle: string | null; url: string }
type SearchResult = { groups: { type: string; label: string; items: SearchHit[] }[]; indexUpdatedAt: string | null }

function useDebounced(value: string, ms = 200) {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms)
    return () => clearTimeout(timer)
  }, [value, ms])
  return debounced
}

/** Opens the search with "/" (outside text fields) or Ctrl/⌘ K, anywhere in the Hub. */
export function useSearchShortcut(open: () => void) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null
      const typing = !!target && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))
      if ((e.key === 'k' || e.key === 'K') && (e.ctrlKey || e.metaKey)) { e.preventDefault(); open() }
      else if (e.key === '/' && !typing && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); open() }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open])
}

/** Global search: results grouped by type, keyboard navigation (↑ ↓ Invio), Esc to close. */
export function SearchDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
  const [text, setText] = useState('')
  const [active, setActive] = useState(0)
  const q = useDebounced(text.trim())
  const navigate = useNavigate()
  const search = useQuery({
    queryKey: ['search', q],
    enabled: open && q.length >= 2,
    queryFn: ({ signal }) => apiGet<SearchResult>(`/search?${new URLSearchParams({ q, limit: '8' })}`, signal),
    placeholderData: keepPreviousData,
    staleTime: 30_000,
  })
  const groups = q.length >= 2 ? search.data?.groups ?? [] : []
  const hits = groups.flatMap((g) => g.items)

  const close = (next: boolean) => {
    onOpenChange(next)
    if (!next) { setText(''); setActive(0) }
  }
  const go = (hit: SearchHit | undefined) => {
    if (!hit) return
    close(false)
    navigate(hit.url)
  }
  const onKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); setActive((i) => Math.min(i + 1, hits.length - 1)) }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((i) => Math.max(i - 1, 0)) }
    else if (e.key === 'Enter') { e.preventDefault(); go(hits[active]) }
  }

  let index = -1
  return (
    <Dialog open={open} onOpenChange={close}>
      <DialogContent showCloseButton={false} className="top-[15%] translate-y-0 gap-0 overflow-hidden p-0 sm:max-w-[600px]">
        <DialogTitle className="sr-only">Ricerca globale</DialogTitle>
        <DialogDescription className="sr-only">Cerca clienti per nome, email, telefono, codice fiscale o partita IVA</DialogDescription>
        <div className="flex items-center gap-3 border-b px-4">
          <RiSearchLine className="size-5 shrink-0 text-[#8496ab]" aria-hidden />
          <input autoFocus value={text} onChange={(e) => { setText(e.target.value); setActive(0) }} onKeyDown={onKeyDown}
            role="combobox" aria-expanded={hits.length > 0} aria-controls="search-results" aria-label="Cerca"
            aria-activedescendant={hits[active] ? `hit-${hits[active].type}-${hits[active].id}` : undefined}
            placeholder="Nome, email, telefono, CF, P.IVA o numero di pratica"
            className="h-14 min-w-0 flex-1 bg-transparent text-[16px] text-title outline-none placeholder:text-[#8b9fb9]" />
          <kbd className="rounded-[5px] border px-1.5 font-sans text-xs text-muted-foreground">Esc</kbd>
        </div>
        <div id="search-results" role="listbox" aria-label="Risultati" className="max-h-[60vh] overflow-y-auto py-2">
          {q.length < 2 ? <p className="px-4 py-3 text-[14px] text-muted-foreground">Scrivi almeno due caratteri.</p>
            : search.isError ? <p role="alert" className="px-4 py-3 text-[14px] text-danger-foreground">{errorMessage(search.error)}</p>
              : search.isPending ? <p className="px-4 py-3 text-[14px] text-muted-foreground">Ricerca…</p>
                : hits.length === 0 ? <p className="px-4 py-3 text-[14px] text-muted-foreground">Nessun risultato per “{q}”.</p>
                  : groups.map((g) => (
                    <div key={g.type} role="group" aria-label={g.label}>
                      <p className="px-4 pt-2 pb-1 text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase">{g.label}</p>
                      {g.items.map((hit) => {
                        index += 1
                        const i = index
                        return (
                          <div key={hit.id} id={`hit-${hit.type}-${hit.id}`} role="option" aria-selected={i === active}
                            onMouseMove={() => setActive(i)} onClick={() => go(hit)}
                            className={`mx-2 flex cursor-pointer items-center gap-3 rounded-[7px] px-3 py-2 ${i === active ? 'bg-[#e2edfc]' : ''}`}>
                            <RiUserLine className="size-[18px] shrink-0 text-[#7190b7]" aria-hidden />
                            <span className="min-w-0">
                              <span className="block truncate text-[15px] text-title">{hit.title}</span>
                              {hit.subtitle && <span className="block truncate text-[13px] text-muted-foreground">{hit.subtitle}</span>}
                            </span>
                          </div>
                        )
                      })}
                    </div>
                  ))}
        </div>
        <p className="border-t px-4 py-2 text-[12px] text-muted-foreground">
          ↑ ↓ per scegliere · Invio per aprire
          {search.data?.indexUpdatedAt && <> · dati aggiornati al {formatDateTime(search.data.indexUpdatedAt)}</>}
        </p>
      </DialogContent>
    </Dialog>
  )
}
