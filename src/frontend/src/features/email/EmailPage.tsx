import { useEffect, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { RiAddLine, RiArrowDownSLine, RiMailLine, RiPencilLine, RiSendPlaneLine } from '@remixicon/react'
import { toast } from 'sonner'
import { ListMessage, Page, PageHeader, Pill, SearchBox, StatusChip, Tag } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCan } from '@/features/auth/useCurrentUser'
import { apiDelete, apiPost, errorMessage } from '@/lib/api'
import { cn } from '@/lib/utils'
import {
  type Campaign, type CampaignStatus, type Suppression, audienceLabels, campaignStatusLabels, kindLabels, suppressionLabels, useCampaigns, useCampaignStats,
  useEmailMutation, useGmail, useSuppressions,
} from './api'

type Filter = 'all' | 'drafts' | 'sent'
const isDraft = (s: CampaignStatus) => s === 'Draft' || s === 'Tested'

/**
 * Email (base of phase 6; layout D-163): the person's Gmail as a banner, then with campaigns.manage the list of bulk sends
 * (Tutti / Bozze / Inviati) and, at the bottom, the excluded addresses.
 */
export function EmailPage() {
  const canCampaigns = useCan('campaigns.manage')
  const [params, setParams] = useSearchParams()
  useEffect(() => {
    const outcome = params.get('gmail')
    if (!outcome) return
    if (outcome === 'collegato') toast.success('Gmail collegato')
    else toast.error('Collegamento a Gmail non riuscito: usa il tuo account di lavoro e riprova.')
    setParams({}, { replace: true })
  }, [params, setParams])
  return (
    <Page>
      <PageHeader title="Email" />
      <GmailBanner />
      {canCampaigns ? (
        <>
          <Campaigns />
          <Suppressions />
        </>
      ) : <ListMessage>Gli invii massivi sono riservati a chi ha il permesso dedicato.</ListMessage>}
    </Page>
  )
}

/** The person's Gmail (REQ-EML-001): green when connected, with the action on the right. */
function GmailBanner() {
  const gmail = useGmail()
  const connect = useEmailMutation(() => apiPost<{ url: string }>('/me/gmail/connect', {}), undefined, (r) => { window.location.href = r.url })
  const disconnect = useEmailMutation(() => apiPost('/me/gmail/disconnect', {}), 'Gmail scollegato')
  if (gmail.isError) return null
  const g = gmail.data
  const connected = !!g?.connected
  return (
    <section aria-label="Il tuo Gmail" className="px-[22px] pt-3.5">
      <div className={cn('flex flex-wrap items-center gap-x-3 gap-y-1 rounded-[12px] border px-3.5 py-2.5',
        connected ? 'border-[#bde5d2] bg-[#eaf7f1] text-[#16794f]' : 'border-[#c9daf8] bg-[#eef4ff] text-secondary')}>
        <RiMailLine className="size-4 shrink-0" aria-hidden />
        <div className="min-w-0 flex-1">
          <h2 className="inline text-[14px] leading-5 font-medium">Il tuo Gmail</h2>
          <span className="ml-2 text-[12px] leading-[18px] opacity-90">
            {!g ? 'Caricamento…' : connected ? `Collegato: le email dalle schede partono da ${g.googleEmail}.`
              : g.configured ? 'Non collegato: serve per scrivere ai clienti e ai lead dalle loro schede.' : 'Il collegamento a Google non è configurato sul server.'}
          </span>
          {g?.lastError && <p className="text-[12px] text-danger-foreground">{g.lastError}</p>}
        </div>
        {connected ? (
          <button type="button" disabled={disconnect.isPending} onClick={() => disconnect.mutate(undefined)}
            className="text-[12px] leading-[18px] font-medium hover:underline disabled:opacity-50">Scollega casella email</button>
        ) : g?.configured && <Button size="sm" disabled={connect.isPending} onClick={() => connect.mutate(undefined)}>Collega Gmail</Button>}
      </div>
    </section>
  )
}

const statusTone = (s: CampaignStatus) => (s === 'Sent' ? 'success' : s === 'Sending' || s === 'Tested' ? 'primary' : s === 'Failed' ? 'danger' : 'neutral')
const day = (iso: string) => new Date(iso).toLocaleDateString('it-IT')

function Campaigns() {
  const campaigns = useCampaigns()
  const navigate = useNavigate()
  const [filter, setFilter] = useState<Filter>('all')
  const [search, setSearch] = useState('')
  const [key] = useState(() => crypto.randomUUID())
  const create = useEmailMutation(() => apiPost<Campaign>('/campaigns', { name: 'Nuovo invio', kind: 'Service', audience: 'Customers' }, { idempotencyKey: key }),
    undefined, (c) => navigate(`/email/invii/${c.id}`))
  const q = search.trim().toLowerCase()
  const rows = (campaigns.data ?? []).filter((c) =>
    (filter === 'all' || (filter === 'drafts') === isDraft(c.status)) && (!q || c.name.toLowerCase().includes(q) || c.subject.toLowerCase().includes(q)))
  return (
    <section aria-label="Invii massivi" className="flex flex-col">
      <div className="flex flex-wrap items-center gap-2.5 px-[22px] py-4">
        <div role="tablist" aria-label="Invii" className="flex gap-1.5">
          {([['all', 'Tutti'], ['drafts', 'Bozze'], ['sent', 'Inviati']] as [Filter, string][]).map(([id, label]) => (
            <Pill key={id} role="tab" selected={filter === id} onClick={() => setFilter(id)}>{label}</Pill>
          ))}
        </div>
        <SearchBox value={search} onChange={setSearch} placeholder="Cerca un invio" />
        <Button disabled={create.isPending} onClick={() => create.mutate(undefined)}><RiAddLine aria-hidden /> Nuovo invio</Button>
      </div>
      {campaigns.isPending ? <ListMessage>Caricamento…</ListMessage>
        : campaigns.isError ? <ListMessage error>{errorMessage(campaigns.error)}</ListMessage>
          : rows.length === 0 ? <ListMessage>{q || filter !== 'all' ? 'Nessun invio corrisponde.' : 'Nessun invio massivo.'}</ListMessage>
            : (
              <ul className="flex flex-col gap-2.5 px-[22px] pb-5">
                {rows.map((c) => <CampaignCard key={c.id} c={c} />)}
              </ul>
            )}
    </section>
  )
}

/** One send (Figma "Invio"): icon, name and state, subject, type and audience, outcome or "Continua la bozza". */
function CampaignCard({ c }: { c: Campaign }) {
  const draft = isDraft(c.status)
  return (
    <li className={cn('flex gap-3.5 rounded-[14px] border px-4 py-3.5', !draft && 'bg-[#fbfcfe]')}>
      <span className={cn('flex size-[38px] shrink-0 items-center justify-center rounded-[10px]',
        c.status === 'Sent' ? 'bg-[#eaf7f1] text-[#1f9d6b]' : c.status === 'Failed' ? 'bg-[#fdf2f2] text-[#d93c4a]' : draft ? 'bg-canvas text-muted-foreground' : 'bg-[#eef4ff] text-primary')}>
        <RiSendPlaneLine className="size-[18px]" aria-hidden />
      </span>
      <div className="flex min-w-0 flex-1 flex-col gap-1.5">
        <div className="flex flex-wrap items-center gap-2">
          <Link to={`/email/invii/${c.id}`} className="min-w-0 truncate text-[16px] leading-6 font-medium text-title no-underline hover:text-primary">{c.name}</Link>
          <StatusChip tone={statusTone(c.status)}>{campaignStatusLabels[c.status]}</StatusChip>
          <span className="ml-auto text-[12px] leading-[18px] text-subtle">
            {c.sentAt ? `Inviato il ${day(c.sentAt)}` : c.startedAt ? `Partito il ${day(c.startedAt)}` : `Creato il ${day(c.createdAt)}`}
          </span>
        </div>
        <p className="truncate text-[13px] leading-5 text-foreground">Oggetto: {c.subject || <span className="text-subtle">da scrivere</span>}</p>
        <div className="flex flex-wrap items-center gap-1.5">
          <Tag tone={c.kind === 'Marketing' ? 'violet' : 'info'}>{kindLabels[c.kind]}</Tag>
          <Tag>{audienceLabels[c.audience]}</Tag>
          {draft ? (
            <>
              <span className="text-[12px] leading-[18px] text-subtle">Destinatari calcolati all&apos;invio</span>
              <Button variant="outline" size="sm" className="ml-auto" asChild>
                <Link to={`/email/invii/${c.id}`}><RiPencilLine aria-hidden /> Continua la bozza</Link>
              </Button>
            </>
          ) : <SentSummary c={c} />}
        </div>
      </div>
    </li>
  )
}

function SentSummary({ c }: { c: Campaign }) {
  const stats = useCampaignStats(c.id, true)
  const s = stats.data
  return (
    <>
      <span className="text-[12px] leading-[18px] text-subtle">
        {c.recipientCount} destinatari{s && s.skipped > 0 && ` · ${s.skipped} esclusi`}
      </span>
      {s && (
        <span className="ml-auto flex gap-2.5 text-[12px] leading-[18px] text-subtle">
          <span>Consegnate <strong className="font-medium text-title">{s.delivered}/{s.recipients}</strong></span>
          <span>Aperte <strong className="font-medium text-title">{s.opened}</strong></span>
          <span>Click <strong className="font-medium text-title">{s.clicked}</strong></span>
        </span>
      )}
    </>
  )
}

/** Excluded addresses (REQ-EML-004): a secondary block at the bottom of the page, closed until needed. */
function Suppressions() {
  const [open, setOpen] = useState(false)
  return (
    <section aria-labelledby="suppressions-title" className="mt-auto border-t border-line">
      <h2 id="suppressions-title">
        <button type="button" aria-expanded={open} onClick={() => setOpen(!open)}
          className="flex w-full items-center gap-2 px-[22px] py-4 text-left hover:bg-[#f7faff]">
          <span className="flex-1">
            <span className="block text-[16px] leading-6 font-medium text-title">Indirizzi esclusi</span>
            <span className="block text-[12px] leading-[18px] font-normal text-subtle">Chi non riceve più gli invii massivi: iscrizioni annullate, indirizzi inesistenti, segnalazioni di spam ed esclusioni a mano.</span>
          </span>
          <RiArrowDownSLine className={cn('size-5 text-muted-foreground transition-transform', open && 'rotate-180')} aria-hidden />
        </button>
      </h2>
      {open && <SuppressionList />}
    </section>
  )
}

function SuppressionList() {
  const [q, setQ] = useState('')
  const [email, setEmail] = useState('')
  const [scope, setScope] = useState<Suppression['scope']>('All')
  const list = useSuppressions(q)
  const add = useEmailMutation(() => apiPost('/email-suppressions', { email, scope }), 'Indirizzo escluso', () => setEmail(''))
  const remove = useEmailMutation((e: string) => apiDelete(`/email-suppressions/${encodeURIComponent(e)}`), 'Esclusione tolta')
  return (
    <div className="pb-5">
      <div className="flex flex-wrap items-center gap-2 px-[22px] pb-3">
        <SearchBox value={q} onChange={setQ} placeholder="Cerca un indirizzo" className="min-w-[200px] flex-1" />
        <form className="flex flex-wrap items-center gap-2" onSubmit={(e) => { e.preventDefault(); if (email.trim()) add.mutate(undefined) }}>
          <Input aria-label="Indirizzo da escludere" type="email" placeholder="indirizzo@esempio.it" value={email} onChange={(e) => setEmail(e.target.value)} className="w-60" />
          <Select value={scope} onValueChange={(v) => setScope(v as Suppression['scope'])}>
            <SelectTrigger aria-label="Da cosa" className="w-44"><SelectValue /></SelectTrigger>
            <SelectContent><SelectItem value="All">Da tutti gli invii</SelectItem><SelectItem value="Marketing">Solo dalle offerte</SelectItem></SelectContent>
          </Select>
          <Button type="submit" variant="outline" disabled={!email.trim() || add.isPending}>Escludi</Button>
        </form>
      </div>
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : list.data.length === 0 ? <ListMessage>Nessun indirizzo escluso.</ListMessage>
            : (
              <ul className="mx-[22px] overflow-hidden rounded-[14px] border">
                {list.data.map((s) => (
                  <li key={s.email} className="flex flex-wrap items-center gap-x-4 gap-y-1 border-b border-line px-4 py-2.5 text-[13px] last:border-b-0">
                    <span className="min-w-0 flex-1 truncate font-medium text-title">{s.email}</span>
                    <Tag tone={s.reason === 'Manual' ? 'neutral' : s.reason === 'Unsubscribed' ? 'warning' : 'danger'}>{suppressionLabels[s.reason]}</Tag>
                    <span className="w-32 text-muted-foreground">{s.scope === 'All' ? 'Da tutti gli invii' : 'Dalle offerte'}</span>
                    <span className="w-20 text-subtle">{day(s.at)}</span>
                    <Button variant="ghost" size="sm" disabled={s.reason === 'Unsubscribed' || remove.isPending} onClick={() => remove.mutate(s.email)}
                      title={s.reason === 'Unsubscribed' ? 'Torna a ricevere offerte solo dando di nuovo il consenso' : undefined}>Togli</Button>
                  </li>
                ))}
              </ul>
            )}
    </div>
  )
}
