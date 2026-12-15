import { useState, type FormEvent } from 'react'
import { RiMailSendLine } from '@remixicon/react'
import { TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useCan } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPost, errorMessage } from '@/lib/api'
import { type DirectEmail, useDirectEmails, useEmailMutation, useGmail } from './api'

type Link = { customerId?: number; contactId?: number; opportunityId?: number }

/** Email 1:1 of a customer or a lead (REQ-EML-001): sent with the person's Gmail, with the replies of the same threads. */
export function DirectEmails({ link, defaultTo, title = 'Email', heading = 'h2' }: { link: Link; defaultTo: string; title?: string; heading?: 'h2' | 'h3' }) {
  const canSend = useCan('email.send')
  const emails = useDirectEmails(link)
  const [writing, setWriting] = useState<{ subject: string } | null>(null)
  const [open, setOpen] = useState<number | null>(null)
  if (!canSend) return null
  const H = heading
  return (
    <section className="border-b px-5 py-5" aria-label={title}>
      <div className="mb-3 flex items-center gap-2">
        <H className={heading === 'h2' ? 'text-[12px] font-medium tracking-[.08em] text-[#8496ab] uppercase' : 'text-[15px] font-medium text-title'}>{title}</H>
        <div className="flex-1" />
        <TintedButton onClick={() => setWriting({ subject: '' })}><RiMailSendLine aria-hidden /> Scrivi email</TintedButton>
      </div>
      {emails.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p>
        : emails.isError ? <p role="alert" className="text-sm text-danger-foreground">{errorMessage(emails.error)}</p>
          : emails.data.length === 0 ? <p className="text-sm text-muted-foreground">Nessuna email scritta dal Hub.</p>
            : (
              <ul className="flex flex-col divide-y rounded-[10px] border">
                {emails.data.map((e) => (
                  <li key={e.id}>
                    <button type="button" aria-expanded={open === e.id} onClick={() => setOpen(open === e.id ? null : e.id)}
                      className="flex w-full items-center gap-3 px-3 py-2.5 text-left hover:bg-accent/50">
                      <span className={`w-16 shrink-0 text-[12px] font-medium ${e.direction === 'In' ? 'text-success-foreground' : 'text-secondary'}`}>
                        {e.direction === 'In' ? 'Ricevuta' : 'Inviata'}
                      </span>
                      <span className="min-w-0 flex-1 truncate text-[14px] text-title">{e.subject || '(senza oggetto)'}</span>
                      {e.status === 'Failed' && <span className="text-[12px] font-medium text-danger-foreground">Non inviata</span>}
                      <span className="shrink-0 text-[12px] text-muted-foreground">{new Date(e.at).toLocaleString('it-IT', { dateStyle: 'short', timeStyle: 'short' })}</span>
                    </button>
                    {open === e.id && <EmailBody email={e} onReply={() => setWriting({ subject: e.subject.startsWith('Re: ') ? e.subject : `Re: ${e.subject}` })} />}
                  </li>
                ))}
              </ul>
            )}
      {writing && <ComposeDialog link={link} defaultTo={defaultTo} defaultSubject={writing.subject} onClose={() => setWriting(null)} />}
    </section>
  )
}

function EmailBody({ email: e, onReply }: { email: DirectEmail; onReply: () => void }) {
  return (
    <div className="border-t bg-muted/30 px-3 py-3 text-sm">
      <div className="mb-2 text-[12px] text-muted-foreground">
        Da {e.fromEmail} a {e.toEmail}{e.staffName && e.direction === 'Out' ? ` · ${e.staffName}` : ''}
      </div>
      {e.error && <p className="mb-2 text-danger-foreground">{e.error}</p>}
      <p className="whitespace-pre-wrap text-foreground">{e.bodyText}</p>
      <Button variant="outline" size="sm" className="mt-3" onClick={onReply}>Rispondi</Button>
    </div>
  )
}

function ComposeDialog({ link, defaultTo, defaultSubject, onClose }: { link: Link; defaultTo: string; defaultSubject: string; onClose: () => void }) {
  const gmail = useGmail()
  const [to, setTo] = useState(defaultTo)
  const [subject, setSubject] = useState(defaultSubject)
  const [body, setBody] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const send = useEmailMutation(() => apiPost<DirectEmail>('/direct-emails', { ...link, to, subject, body }, { idempotencyKey: key }), 'Email inviata', onClose)
  const connect = useEmailMutation(() => apiPost<{ url: string }>('/me/gmail/connect', {}), undefined, (r) => { window.location.href = r.url })
  const submit = (ev: FormEvent) => { ev.preventDefault(); send.mutate(undefined) }
  const connected = gmail.data?.connected
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-xl">
        <form onSubmit={submit} className="flex flex-col gap-4">
          <DialogHeader>
            <DialogTitle>Nuova email</DialogTitle>
            <DialogDescription>
              {connected ? `Parte dal tuo account ${gmail.data!.googleEmail}; le risposte compaiono qui.` : 'Per scrivere dal Hub collega una volta il tuo account Gmail.'}
            </DialogDescription>
          </DialogHeader>
          {gmail.isPending ? <p className="text-sm text-muted-foreground">Caricamento…</p> : !connected ? (
            <div className="flex flex-col items-start gap-2 rounded-[10px] bg-muted/50 p-4 text-sm">
              <p>Il Hub invierà le email a tuo nome e leggerà solo le risposte alle email partite da qui.</p>
              {gmail.data?.configured === false ? <p className="text-danger-foreground">Il collegamento a Google non è configurato sul server.</p>
                : <Button type="button" onClick={() => connect.mutate(undefined)} disabled={connect.isPending}>Collega Gmail</Button>}
            </div>
          ) : (
            <>
              <div className="grid gap-1.5">
                <Label htmlFor="mail-to">A</Label>
                <Input id="mail-to" type="email" required value={to} onChange={(ev) => setTo(ev.target.value)} />
              </div>
              <div className="grid gap-1.5">
                <Label htmlFor="mail-subject">Oggetto</Label>
                <Input id="mail-subject" required maxLength={300} value={subject} onChange={(ev) => setSubject(ev.target.value)} />
              </div>
              <div className="grid gap-1.5">
                <Label htmlFor="mail-body">Testo</Label>
                <textarea id="mail-body" required className={`${textareaClass} min-h-40`} maxLength={50000} value={body} onChange={(ev) => setBody(ev.target.value)} />
              </div>
            </>
          )}
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>Annulla</Button>
            {connected && <Button type="submit" disabled={!to.trim() || !subject.trim() || !body.trim() || send.isPending}>{send.isPending ? 'Invio…' : 'Invia'}</Button>}
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
