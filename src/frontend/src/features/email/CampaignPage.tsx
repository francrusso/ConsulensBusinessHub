import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router'
import { RiArrowDownSLine } from '@remixicon/react'
import { ListMessage, Page, PageHeader, Panel, StatusChip } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCurrentUser } from '@/features/auth/useCurrentUser'
import { textareaClass } from '@/features/tasks/NewTaskDialog'
import { apiPatch, apiPost, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import { HighlightVariables } from '@/features/support/ui'
import {
  type Campaign, type CampaignAudience, type CampaignKind, type CampaignStats, type LeadRegime, type RecipientPreview, audienceLabels, campaignStatusLabels, kindLabels,
  useAudienceOptions, useCampaign, useCampaignStats, useEmailMutation,
} from './api'

const leadRegimes: [LeadRegime, string][] = [['Forfettario', 'Forfettario'], ['Semplificato', 'Semplificato'], ['Ordinario', 'Ordinario'], ['Other', 'Altro']]

/** One bulk email (REQ-EML-002…004): write, see who receives it, test, send with the exact count, then the outcomes. */
export function CampaignPage() {
  const id = Number(useParams().campaignId)
  const campaign = useCampaign(id)
  if (campaign.isPending) return <Page><PageHeader title="Invio" back={{ to: '/email', label: 'Email' }} /><ListMessage>Caricamento…</ListMessage></Page>
  if (campaign.isError) return <Page><PageHeader title="Invio" back={{ to: '/email', label: 'Email' }} /><ListMessage error>{errorMessage(campaign.error)}</ListMessage></Page>
  const c = campaign.data
  const editable = c.status === 'Draft' || c.status === 'Tested'
  return (
    <>
      <PageHeader standalone title={c.name} back={{ to: '/email', label: 'Email' }} actions={
        <StatusChip tone={c.status === 'Sent' ? 'success' : c.status === 'Failed' ? 'danger' : c.status === 'Draft' || c.status === 'Cancelled' ? 'neutral' : 'primary'}>
          {campaignStatusLabels[c.status]}
        </StatusChip>
      } />
      {editable ? <Editor key={c.version} c={c} /> : <Outcome c={c} />}
    </>
  )
}

function Editor({ c }: { c: Campaign }) {
  const options = useAudienceOptions()
  const me = useCurrentUser().data
  const [name, setName] = useState(c.name)
  const [kind, setKind] = useState<CampaignKind>(c.kind)
  const [audience, setAudience] = useState<CampaignAudience>(c.audience)
  const [codes, setCodes] = useState<string[]>(c.filter.regimeCodes ?? [])
  const [regimes, setRegimes] = useState<LeadRegime[]>(c.filter.leadRegimes ?? [])
  const [includeCustomers, setIncludeCustomers] = useState(c.filter.includeCustomersAmongLeads ?? false)
  const [fromName, setFromName] = useState(c.fromName)
  const [fromEmail, setFromEmail] = useState(c.fromEmail)
  const [subject, setSubject] = useState(c.subject)
  const [body, setBody] = useState(c.body)
  const [testTo, setTestTo] = useState(me?.email ?? '')
  const [preview, setPreview] = useState<RecipientPreview | null>(null)
  const [confirming, setConfirming] = useState(false)
  const input = { name, kind, audience, filter: { regimeCodes: codes, leadRegimes: regimes, includeCustomersAmongLeads: includeCustomers }, fromName, fromEmail, subject, body }
  const dirty = JSON.stringify(input) !== JSON.stringify({
    name: c.name, kind: c.kind, audience: c.audience,
    filter: { regimeCodes: c.filter.regimeCodes ?? [], leadRegimes: c.filter.leadRegimes ?? [], includeCustomersAmongLeads: c.filter.includeCustomersAmongLeads ?? false },
    fromName: c.fromName, fromEmail: c.fromEmail, subject: c.subject, body: c.body,
  })
  const save = useEmailMutation(() => apiPatch<Campaign>(`/campaigns/${c.id}`, input, c.version), 'Invio salvato')
  const loadPreview = useEmailMutation(() => apiPost<RecipientPreview>(`/campaigns/${c.id}/preview-recipients`, {}), undefined, setPreview)
  const test = useEmailMutation(() => apiPost<Campaign>(`/campaigns/${c.id}/test`, { to: testTo.split(/[\s,;]+/).filter(Boolean) }, { version: c.version }),
    'Prova inviata: controllala nella tua casella')
  const toggle = <T,>(list: T[], v: T) => (list.includes(v) ? list.filter((x) => x !== v) : [...list, v])

  return (
    <div className="grid items-start gap-3 xl:grid-cols-[1fr_380px]">
      {c.lastError && <p role="alert" className="rounded-[12px] border border-[#f5c6cc] bg-[#fdf2f2] px-4 py-2.5 text-[13px] text-danger-foreground xl:col-span-2">{c.lastError}</p>}
      <Panel title="Contenuto" bodyClassName="flex min-w-0 flex-col gap-4 px-[22px] py-5">
        <div className="grid gap-1.5">
          <Label htmlFor="c-name">Nome interno</Label>
          <Input id="c-name" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-4 sm:grid-cols-2">
          <div className="grid gap-1.5">
            <Label htmlFor="c-kind">Tipo</Label>
            <Select value={kind} onValueChange={(v) => setKind(v as CampaignKind)}>
              <SelectTrigger id="c-kind" className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(kindLabels) as CampaignKind[]).map((k) => <SelectItem key={k} value={k}>{kindLabels[k]}</SelectItem>)}</SelectContent>
            </Select>
            <p className="text-[12px] text-muted-foreground">
              {kind === 'Marketing' ? 'Solo a chi ha dato il consenso; con il link per annullare l\'iscrizione.' : 'Comunicazioni sul servizio, mai contenuti promozionali.'}
            </p>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="c-audience">Destinatari</Label>
            <Select value={audience} onValueChange={(v) => setAudience(v as CampaignAudience)}>
              <SelectTrigger id="c-audience" className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>{(Object.keys(audienceLabels) as CampaignAudience[]).map((a) => <SelectItem key={a} value={a}>{audienceLabels[a]}</SelectItem>)}</SelectContent>
            </Select>
          </div>
        </div>
        <fieldset className="rounded-[14px] border p-3.5">
          <legend className="px-1 text-sm text-muted-foreground">Filtri</legend>
          {audience === 'Customers' ? (
            <div className="flex flex-wrap gap-x-4 gap-y-2">
              {(options.data?.customerRegimes ?? []).length === 0 && <span className="text-sm text-muted-foreground">Tutti i clienti attivi.</span>}
              {(options.data?.customerRegimes ?? []).map((r) => (
                <label key={r.code} className="flex items-center gap-2 text-sm">
                  <Checkbox checked={codes.includes(r.code)} onCheckedChange={() => setCodes(toggle(codes, r.code))} /> Regime {r.code} <span className="text-muted-foreground">({r.customers})</span>
                </label>
              ))}
            </div>
          ) : (
            <div className="flex flex-col gap-2">
              <div className="flex flex-wrap gap-x-4 gap-y-2">
                {leadRegimes.map(([r, label]) => (
                  <label key={r} className="flex items-center gap-2 text-sm"><Checkbox checked={regimes.includes(r)} onCheckedChange={() => setRegimes(toggle(regimes, r))} /> {label}</label>
                ))}
              </div>
              <label className="flex items-center gap-2 text-sm"><Checkbox checked={includeCustomers} onCheckedChange={(v) => setIncludeCustomers(v === true)} /> Anche i lead già diventati clienti</label>
            </div>
          )}
          <p className="mt-2 text-[12px] text-muted-foreground">Nessuna casella spuntata: nessun filtro.</p>
        </fieldset>
        <div className="grid gap-4 sm:grid-cols-2">
          <div className="grid gap-1.5">
            <Label htmlFor="c-from-name">Nome del mittente</Label>
            <Input id="c-from-name" maxLength={100} value={fromName} onChange={(e) => setFromName(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="c-from">Indirizzo del mittente</Label>
            <Select value={fromEmail} onValueChange={setFromEmail}>
              <SelectTrigger id="c-from" className="w-full"><SelectValue placeholder="Nessun mittente configurato" /></SelectTrigger>
              <SelectContent>{(options.data?.senders ?? []).map((s) => <SelectItem key={s} value={s.toLowerCase()}>{s}</SelectItem>)}</SelectContent>
            </Select>
          </div>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="c-subject">Oggetto</Label>
          <Input id="c-subject" maxLength={300} value={subject} onChange={(e) => setSubject(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="c-body">Testo</Label>
          <textarea id="c-body" className={`${textareaClass} min-h-64`} maxLength={100000} value={body} onChange={(e) => setBody(e.target.value)} />
          <p className="text-[12px] text-muted-foreground">Riga vuota = nuovo paragrafo · **grassetto** · [testo](https://indirizzo) · {'{{nome}}'} = nome del destinatario</p>
        </div>
        <div className="flex gap-2">
          <Button disabled={!dirty || save.isPending} onClick={() => save.mutate(undefined)}>{save.isPending ? 'Salvataggio…' : 'Salva'}</Button>
          {c.status === 'Tested' && !dirty && <span className="self-center text-sm text-success-foreground">Prova inviata a {c.testSentTo}</span>}
        </div>
      </Panel>
      <Panel title="Invio" bodyClassName="flex flex-col gap-5 px-[22px] py-5">
        <section aria-label="Destinatari" className="flex flex-col gap-2">
          <h2 className="text-[15px] font-medium text-title">1. Destinatari</h2>
          <Button variant="outline" disabled={dirty || loadPreview.isPending} onClick={() => loadPreview.mutate(undefined)}>Calcola i destinatari</Button>
          {preview && (
            <div className="text-sm">
              <p><strong>{preview.count}</strong> riceveranno l'email{preview.skipped > 0 && `, ${preview.skipped} esclusi`}.</p>
              {Object.entries(preview.skippedByReason).map(([reason, n]) => <p key={reason} className="text-muted-foreground">{reason}: {n}</p>)}
              <ul className="mt-2 max-h-48 overflow-y-auto rounded-[10px] border text-[13px]">
                {preview.first.map((r) => (
                  <li key={r.email} className={`flex gap-2 border-b px-2 py-1 last:border-b-0 ${r.skipReason ? 'text-muted-foreground line-through' : ''}`}>
                    <span className="min-w-0 flex-1 truncate">{r.email}</span>{r.skipReason && <span className="no-underline">{r.skipReason}</span>}
                  </li>
                ))}
              </ul>
            </div>
          )}
        </section>
        <section aria-label="Prova" className="flex flex-col gap-2">
          <h2 className="text-[15px] font-medium text-title">2. Invio di prova</h2>
          <p className="text-[13px] text-muted-foreground">Solo a indirizzi interni ({(options.data?.testDomains ?? []).join(', ') || 'dominio del mittente'}); obbligatorio, e di nuovo dopo ogni modifica.</p>
          <Input aria-label="Indirizzi di prova" value={testTo} onChange={(e) => setTestTo(e.target.value)} />
          <Button variant="outline" disabled={dirty || !testTo.trim() || test.isPending} onClick={() => test.mutate(undefined)}>{test.isPending ? 'Invio…' : 'Invia la prova'}</Button>
        </section>
        <section aria-label="Invio" className="flex flex-col gap-2">
          <h2 className="text-[15px] font-medium text-title">3. Invio</h2>
          <Button disabled={dirty || c.status !== 'Tested' || options.data?.brevoConfigured === false} onClick={() => setConfirming(true)}>Invia a tutti…</Button>
          {options.data?.brevoConfigured === false && <p className="text-[13px] text-danger-foreground">Brevo non è configurato sul server.</p>}
        </section>
      </Panel>
      {confirming && <ConfirmSend c={c} onClose={() => setConfirming(false)} />}
    </div>
  )
}

/** Second protection against mistakes (SECURITY §13.5): the exact number of recipients is typed in. */
function ConfirmSend({ c, onClose }: { c: Campaign; onClose: () => void }) {
  const [count, setCount] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  // Counted again when the dialog opens: the number to type is the one the server will check.
  const preview = useQuery({ queryKey: ['email', 'confirm', c.id, c.version], gcTime: 0, staleTime: 0,
    queryFn: () => apiPost<RecipientPreview>(`/campaigns/${c.id}/preview-recipients`, {}) })
  const send = useEmailMutation(() => apiPost<Campaign>(`/campaigns/${c.id}/send`, { confirmRecipientCount: Number(count) }, { version: c.version, idempotencyKey: key }),
    'Invio partito', onClose)
  const expected = preview.data?.count
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>Inviare «{c.subject}»?</DialogTitle>
          <DialogDescription>
            {expected === undefined ? 'Calcolo dei destinatari…' : `Partirà a ${expected} persone e non si potrà ritirare. Per confermare scrivi il numero dei destinatari.`}
          </DialogDescription>
        </DialogHeader>
        <Input aria-label="Numero dei destinatari" inputMode="numeric" value={count} onChange={(e) => setCount(e.target.value.replace(/\D/g, ''))} />
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Annulla</Button>
          <Button disabled={expected === undefined || Number(count) !== expected || send.isPending} onClick={() => send.mutate(undefined)}>
            {send.isPending ? 'Invio…' : `Invia a ${expected ?? '…'}`}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

const tiles: { key: keyof CampaignStats; label: string; tone: string }[] = [
  { key: 'recipients', label: 'Destinatari', tone: 'bg-[#f2f5fa] text-title' },
  { key: 'sent', label: 'Inviate', tone: 'bg-[#eef4ff] text-primary' },
  { key: 'pending', label: 'In coda', tone: 'bg-[#f2f5fa] text-muted-foreground' },
  { key: 'delivered', label: 'Consegnate', tone: 'bg-[#eaf7f1] text-[#16794f]' },
  { key: 'opened', label: 'Aperte', tone: 'bg-[#f3eeff] text-[#7c4dff]' },
  { key: 'clicked', label: 'Click', tone: 'bg-[#fff4e5] text-[#c2410c]' },
]
const problems: { key: keyof CampaignStats; label: string }[] = [
  { key: 'softBounces', label: 'Rimbalzi temporanei' }, { key: 'hardBounces', label: 'Indirizzi inesistenti' }, { key: 'complaints', label: 'Segnalate come spam' },
  { key: 'unsubscribed', label: 'Iscrizioni annullate' }, { key: 'failed', label: 'Non inviate' },
]

/** A send that has left (Figma "Email — dettaglio invio"): who and when, progress, problems and exclusions, the text sent. */
function Outcome({ c }: { c: Campaign }) {
  const stats = useCampaignStats(c.id, true)
  const cancel = useEmailMutation(() => apiPost<Campaign>(`/campaigns/${c.id}/cancel`, {}), 'Invio annullato')
  const [textOpen, setTextOpen] = useState(true)
  const s = stats.data
  const when = c.startedAt ?? c.sentAt
  const box = 'rounded-[14px] border bg-card px-4 py-4'
  return (
    <section aria-label="Esito dell'invio" className="flex flex-col gap-3 rounded-2xl border bg-card p-[18px]">
      <dl className="grid gap-3 rounded-[14px] border px-4 py-3 sm:grid-cols-2 xl:grid-cols-4">
        {([
          ['Tipo', kindLabels[c.kind]],
          ['Pubblico', `${audienceLabels[c.audience]}${c.kind === 'Marketing' ? ' con consenso' : ''}`],
          ['Mittente', `${c.fromName} <${c.fromEmail}>`],
          ['Inviato', when ? `${new Date(when).toLocaleString('it-IT', { dateStyle: 'short', timeStyle: 'short' })}${c.sentBy ? ` · ${c.sentBy}` : ''}` : '—'],
        ] as [string, string][]).map(([label, value]) => (
          <div key={label} className="min-w-0">
            <dt className="text-[11px] leading-4 text-subtle">{label}</dt>
            <dd className="truncate text-[13px] leading-5 text-title" title={value}>{value}</dd>
          </div>
        ))}
      </dl>
      {c.lastError && <p role="alert" className="rounded-[12px] border border-[#f5c6cc] bg-[#fdf2f2] px-4 py-2.5 text-[13px] text-danger-foreground">{c.lastError}</p>}
      <section aria-labelledby="progress-title" className={box}>
        <div className="mb-3 flex flex-wrap items-center gap-2">
          <h2 id="progress-title" className="flex-1 text-[16px] leading-6 font-medium text-title">Andamento</h2>
          <span className="text-[12px] text-subtle">Aggiornato ogni 30 secondi</span>
          {c.status === 'Sending' && <Button variant="outline" size="sm" disabled={cancel.isPending} onClick={() => cancel.mutate(undefined)}>Ferma l&apos;invio</Button>}
        </div>
        <dl className="grid grid-cols-2 gap-2.5 sm:grid-cols-3 xl:grid-cols-6">
          {tiles.map((t) => (
            <div key={t.key} className={cn('rounded-[12px] px-3 py-2.5', t.tone)}>
              <dt className="text-[12px] leading-[18px] text-muted-foreground">{t.label}</dt>
              <dd className="text-[22px] leading-8 font-medium">{s ? s[t.key] : '…'}</dd>
            </div>
          ))}
        </dl>
        {s && (
          <>
            <div className="mt-3.5 h-1.5 overflow-hidden rounded-full bg-[#e8eef7]" role="progressbar" aria-label="Email inviate al servizio di posta"
              aria-valuemin={0} aria-valuemax={s.recipients} aria-valuenow={s.sent}>
              <div className="h-full rounded-full bg-primary" style={{ width: `${s.recipients === 0 ? 0 : Math.min(100, (s.sent / s.recipients) * 100)}%` }} />
            </div>
            <p className="mt-2.5 text-[12px] leading-[18px] text-muted-foreground">
              {s.sent} su {s.recipients} email inviate al servizio di posta. Le consegne e le aperture arrivano quando il servizio le comunica.
            </p>
          </>
        )}
      </section>
      <section aria-labelledby="problems-title" className={box}>
        <h2 id="problems-title" className="mb-3 text-[16px] leading-6 font-medium text-title">Problemi ed esclusioni</h2>
        <ul className="flex flex-wrap gap-2">
          {problems.map((p) => (
            <li key={p.key} className="inline-flex items-center gap-2 rounded-[10px] border bg-canvas px-2.5 py-1.5 text-[12px] leading-[18px] text-muted-foreground">
              {p.label} <strong className="font-medium text-title">{s ? s[p.key] : '…'}</strong>
            </li>
          ))}
          <li className={cn('inline-flex items-center gap-2 rounded-[10px] border px-2.5 py-1.5 text-[12px] leading-[18px]',
            s && s.skipped > 0 ? 'border-[#f5d9a8] bg-[#fff4e5] text-[#9a3412]' : 'bg-canvas text-muted-foreground')}>
            Esclusi <strong className="font-medium">{s ? s.skipped : '…'}</strong>
          </li>
        </ul>
        <p className="mt-2.5 text-[12px] leading-[18px] text-subtle">
          Esclusi: {c.kind === 'Marketing' ? 'destinatari senza consenso alle offerte o presenti negli indirizzi esclusi.' : 'destinatari presenti negli indirizzi esclusi.'}
        </p>
      </section>
      <section className={box}>
        <h2>
          <button type="button" aria-expanded={textOpen} onClick={() => setTextOpen(!textOpen)}
            className="flex w-full items-center gap-2 text-left text-[16px] leading-6 font-medium text-title">
            <span className="flex-1">Testo inviato</span>
            <RiArrowDownSLine className={cn('size-4 text-muted-foreground transition-transform', textOpen && 'rotate-180')} aria-hidden />
          </button>
        </h2>
        {textOpen && (
          <div className="mt-3 flex flex-col gap-2 rounded-[10px] bg-canvas px-3.5 py-3">
            <p className="text-[14px] leading-[22px] font-medium text-title"><HighlightVariables text={c.subject} /></p>
            <p className="text-[13px] leading-5 whitespace-pre-wrap text-foreground"><HighlightVariables text={c.body} /></p>
          </div>
        )}
      </section>
    </section>
  )
}
