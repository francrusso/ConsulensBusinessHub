import { useState } from 'react'
import { RiAtLine, RiChat3Line, RiMoreFill, RiPhoneLine } from '@remixicon/react'
import { ConfirmDialog } from '@/components/common/ConfirmDialog'
import { FilterTabs, Panel, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from '@/components/ui/dialog'
import {
  DropdownMenu, DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { FormError } from '@/features/admin/FormError'
import { formatDateTime, useStaff } from '@/features/admin/api'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { errorMessage } from '@/lib/api'
import {
  type ContactChannel, type ContactOutcome, type ContactReason, type TimelineFilter, type TimelineItem, type TimelineNote,
  channelLabels, outcomeLabels, reasonLabels, useCreateNote, useDeleteNote, useEditNote, useLogContact, useTimeline,
} from './timelineApi'
import { FeedBox, FeedEntry } from './DetailPanels'

const MAX_NOTE = 10_000
const textareaClass = 'min-h-24 w-full resize-y rounded-[9px] border bg-card px-3 py-2 text-[15px] text-title outline-none placeholder:text-[#8b9fb9] focus-visible:ring-2 focus-visible:ring-ring/40'

/** Who to mention: active staff except me (D-034: the mentioned person gets a notification). */
export function MentionPicker({ selected, onChange }: { selected: string[]; onChange: (ids: string[]) => void }) {
  const staff = useStaff().data ?? []
  const me = useCurrentUser().data
  const people = staff.filter((s) => s.isActive && s.id !== me?.id).sort((a, b) => a.displayName.localeCompare(b.displayName, 'it'))
  const names = new Map(staff.map((s) => [s.id, s.displayName]))
  return (
    <div className="flex flex-wrap items-center gap-2">
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button type="button" variant="outline" size="sm"><RiAtLine aria-hidden /> Menziona</Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start" className="max-h-72 min-w-56 overflow-y-auto">
          <DropdownMenuLabel>Riceveranno una notifica</DropdownMenuLabel>
          {people.map((s) => (
            <DropdownMenuCheckboxItem key={s.id} checked={selected.includes(s.id)} onSelect={(e) => e.preventDefault()}
              onCheckedChange={(on) => onChange(on ? [...selected, s.id] : selected.filter((x) => x !== s.id))}>
              {s.displayName}
            </DropdownMenuCheckboxItem>
          ))}
          {people.length === 0 && <p className="px-2 py-1.5 text-sm text-muted-foreground">Nessun'altra persona attiva.</p>}
        </DropdownMenuContent>
      </DropdownMenu>
      {selected.map((id) => (
        <span key={id} className="inline-flex items-center gap-1 rounded-[5px] bg-[#eaf3ff] px-2 py-0.5 text-[13px] text-[#4b72ab]">
          @{names.get(id) ?? '…'}
          <button type="button" aria-label={`Togli ${names.get(id) ?? ''}`} className="text-[#4b72ab] hover:text-title"
            onClick={() => onChange(selected.filter((x) => x !== id))}>×</button>
        </span>
      ))}
    </div>
  )
}

function NoteComposer({ customerId }: { customerId: number }) {
  const [body, setBody] = useState('')
  const [mentions, setMentions] = useState<string[]>([])
  const [key, setKey] = useState(() => crypto.randomUUID())
  const create = useCreateNote(customerId)
  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    create.mutate({ body, mentionedStaffUserIds: mentions, idempotencyKey: key }, {
      onSuccess: () => { setBody(''); setMentions([]); setKey(crypto.randomUUID()) },
    })
  }
  return (
    <form onSubmit={submit} className="grid gap-2 rounded-[12px] border bg-card p-3 focus-within:ring-2 focus-within:ring-ring/40">
      <label htmlFor="new-note" className="sr-only">Nuova nota interna</label>
      <textarea id="new-note" className="min-h-12 w-full resize-y bg-transparent text-[13px] text-title outline-none placeholder:text-subtle"
        value={body} maxLength={MAX_NOTE} onChange={(e) => setBody(e.target.value)} placeholder="Scrivi una nota interna: il cliente non la vede mai" />
      <FormError error={create.error} />
      <div className="flex flex-wrap items-center gap-2">
        <MentionPicker selected={mentions} onChange={setMentions} />
        <div className="flex-1" />
        <Button type="submit" size="sm" disabled={!body.trim() || create.isPending}>{create.isPending ? 'Salvataggio…' : 'Aggiungi nota'}</Button>
      </div>
    </form>
  )
}

function NoteEntry({ customerId, note }: { customerId: number; note: TimelineNote }) {
  const me = useCurrentUser().data
  const [editing, setEditing] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)
  const [body, setBody] = useState(note.body)
  const [mentions, setMentions] = useState(note.mentions.map((m) => m.staffUserId))
  const edit = useEditNote(customerId)
  const remove = useDeleteNote(customerId)
  const canChange = !note.deletedAt && note.source === 'Hub' && (note.author?.staffUserId === me?.id || me?.isSuperAdmin)

  if (editing) {
    return (
      <form className="grid gap-2.5" onSubmit={(e) => {
        e.preventDefault()
        edit.mutate({ note, body, mentionedStaffUserIds: mentions }, { onSuccess: () => setEditing(false) })
      }}>
        <label htmlFor={`edit-${note.id}`} className="sr-only">Modifica la nota</label>
        <textarea id={`edit-${note.id}`} className={textareaClass} value={body} maxLength={MAX_NOTE} onChange={(e) => setBody(e.target.value)} />
        <FormError error={edit.error} />
        <div className="flex flex-wrap items-center gap-2">
          <MentionPicker selected={mentions} onChange={setMentions} />
          <div className="flex-1" />
          <Button type="button" variant="outline" onClick={() => { setEditing(false); setBody(note.body); edit.reset() }}>Annulla</Button>
          <Button type="submit" disabled={!body.trim() || edit.isPending}>Salva</Button>
        </div>
      </form>
    )
  }

  return (
    <>
      <div className="flex items-start gap-2">
        <p className={`min-w-0 flex-1 rounded-[10px] bg-[#f2f5fa] px-3.5 py-2.5 text-[13px] break-words whitespace-pre-wrap ${note.deletedAt ? 'text-muted-foreground line-through' : 'text-title'}`}>
          {note.body}
        </p>
        {canChange && (
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <Button variant="ghost" size="icon" aria-label="Azioni sulla nota"><RiMoreFill /></Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuItem onSelect={() => setEditing(true)}>Modifica</DropdownMenuItem>
              <DropdownMenuItem variant="destructive" onSelect={() => setConfirmDelete(true)}>Cancella</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        )}
      </div>
      {note.mentions.length > 0 && (
        <p className="mt-1.5 flex flex-wrap gap-1.5">
          {note.mentions.map((m) => <span key={m.staffUserId} className="rounded-[5px] bg-[#eaf3ff] px-2 py-0.5 text-[12px] text-[#4b72ab]">@{m.name}</span>)}
        </p>
      )}
      <ConfirmDialog
        open={confirmDelete} onOpenChange={setConfirmDelete}
        title="Cancellare la nota?"
        description="La nota sparisce dalla cronologia. Un Super Amministratore può recuperarla."
        confirmLabel="Cancella" pending={remove.isPending}
        onConfirm={() => remove.mutate(note, { onSettled: () => setConfirmDelete(false) })}
      />
    </>
  )
}

function Entry({ customerId, item }: { customerId: number; item: TimelineItem }) {
  const isNote = item.type === 'Note'
  const who = isNote ? item.note.author?.name ?? (item.note.source === 'ActiveCampaign' ? 'ActiveCampaign' : '—') : item.contact.staff.name
  return (
    <FeedEntry icon={isNote ? <RiChat3Line /> : <RiPhoneLine />} color={isNote ? '#8b5cf6' : '#1f9d6b'}
      at={<time dateTime={item.at}>{formatDateTime(item.at)}</time>}
      head={<>
        <strong className="font-medium text-title">{who}</strong> {isNote ? 'ha scritto una nota' : <>ha registrato un contatto · <span className="font-medium text-title">{channelLabels[item.contact.channel]}</span></>}
        {isNote && item.note.editedAt && ' · modificata'}
        {isNote && item.note.deletedAt && <span className="text-danger-foreground"> · cancellata</span>}
      </>}>
      {isNote ? <NoteEntry customerId={customerId} note={item.note} /> : (
        <div className="flex flex-col items-start gap-2">
          <div className="flex flex-wrap items-center gap-2">
            <StatusChip tone={item.contact.outcome === 'Reached' ? 'success' : item.contact.outcome === 'NoAnswer' ? 'warning' : 'neutral'}>{outcomeLabels[item.contact.outcome]}</StatusChip>
            <span className="text-[12px] text-muted-foreground">{reasonLabels[item.contact.reason]}</span>
          </div>
          {item.contact.notes && <div className="self-stretch"><FeedBox>{item.contact.notes}</FeedBox></div>}
        </div>
      )}
    </FeedEntry>
  )
}

export function ContactDialog({ customerId, defaultReason = 'Other', onClose }: { customerId: number; defaultReason?: ContactReason; onClose: () => void }) {
  const [reason, setReason] = useState<ContactReason>(defaultReason)
  const [channel, setChannel] = useState<ContactChannel>('Phone')
  const [outcome, setOutcome] = useState<ContactOutcome>('Reached')
  const [notes, setNotes] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const log = useLogContact(customerId)
  const field = <T extends string>(id: string, label: string, value: T, set: (v: T) => void, labels: Record<T, string>) => (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <Select value={value} onValueChange={(v) => set(v as T)}>
        <SelectTrigger id={id} className="w-full"><SelectValue /></SelectTrigger>
        <SelectContent>
          {(Object.keys(labels) as T[]).map((k) => <SelectItem key={k} value={k}>{labels[k]}</SelectItem>)}
        </SelectContent>
      </Select>
    </div>
  )
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-md">
        <form onSubmit={(e) => { e.preventDefault(); log.mutate({ reason, channel, outcome, notes, idempotencyKey: key }, { onSuccess: onClose }) }} className="grid gap-4">
          <DialogHeader>
            <DialogTitle>Registra contatto</DialogTitle>
            <DialogDescription>Il contatto compare nella cronologia del cliente.</DialogDescription>
          </DialogHeader>
          {field('contact-reason', 'Motivo', reason, setReason, reasonLabels)}
          <div className="grid gap-4 sm:grid-cols-2">
            {field('contact-channel', 'Canale', channel, setChannel, channelLabels)}
            {field('contact-outcome', 'Esito', outcome, setOutcome, outcomeLabels)}
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="contact-notes">Note (facoltative)</Label>
            <textarea id="contact-notes" className={textareaClass} maxLength={2000} value={notes} onChange={(e) => setNotes(e.target.value)} />
          </div>
          <FormError error={log.error} />
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            <Button type="submit" disabled={log.isPending}>{log.isPending ? 'Salvataggio…' : 'Registra'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

/** Cronologia della scheda, "Attività recente" (REQ-CLI-004): notes and contacts now; payments and practices join with D-081 and Phase 3. */
export function Timeline({ customerId }: { customerId: number }) {
  const [filter, setFilter] = useState<TimelineFilter>('all')
  const [contactOpen, setContactOpen] = useState(false)
  const timeline = useTimeline(customerId, filter)
  const items = timeline.data?.pages.flatMap((p) => p.items) ?? []

  return (
    <Panel title="Attività recente" bodyClassName="px-[22px] pb-6"
      actions={<Button variant="outline" size="sm" onClick={() => setContactOpen(true)}><RiPhoneLine aria-hidden /> Registra contatto</Button>}>
      <FilterTabs label="Filtra la cronologia" value={filter} onChange={setFilter} className="pt-4" tabs={[
        { id: 'all', label: 'Tutto' }, { id: 'note', label: 'Note' }, { id: 'contact', label: 'Contatti' },
      ]} />
      <div className="mt-4"><NoteComposer customerId={customerId} /></div>
      <div className="mt-5">
        {timeline.isPending ? <p className="text-[13px] text-muted-foreground">Caricamento…</p>
          : timeline.isError ? <p role="alert" className="text-[13px] text-danger-foreground">{errorMessage(timeline.error)}</p>
            : items.length === 0 ? <p className="text-[13px] text-muted-foreground">Nessuna voce in cronologia.</p>
              : (
                <ol>
                  {items.map((item) => <Entry key={`${item.type}-${item.note?.id ?? item.contact?.id}`} customerId={customerId} item={item} />)}
                </ol>
              )}
      </div>
      {timeline.hasNextPage && (
        <div className="mt-4 flex justify-center">
          <Button variant="outline" size="sm" onClick={() => timeline.fetchNextPage()} disabled={timeline.isFetchingNextPage}>
            {timeline.isFetchingNextPage ? 'Caricamento…' : 'Mostra voci precedenti'}
          </Button>
        </div>
      )}
      {contactOpen && <ContactDialog customerId={customerId} onClose={() => setContactOpen(false)} />}
    </Panel>
  )
}
