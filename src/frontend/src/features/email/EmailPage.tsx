import { useEffect, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { RiAddLine } from '@remixicon/react'
import { toast } from 'sonner'
import { FilterTabs, ListMessage, PageHeader, StatusChip, TintedButton } from '@/components/common/PageHeader'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCan } from '@/features/auth/useCurrentUser'
import { apiDelete, apiPost, errorMessage } from '@/lib/api'
import {
  type Campaign, type CampaignStatus, type Suppression, audienceLabels, campaignStatusLabels, kindLabels, suppressionLabels, useCampaigns, useEmailMutation, useGmail,
  useSuppressions,
} from './api'

type Tab = 'campaigns' | 'suppressions'

/** Email (base of phase 6): the person's Gmail for email 1:1, and with campaigns.manage the bulk emails and the excluded addresses. */
export function EmailPage() {
  const canCampaigns = useCan('campaigns.manage')
  const [tab, setTab] = useState<Tab>('campaigns')
  const [params, setParams] = useSearchParams()
  useEffect(() => {
    const outcome = params.get('gmail')
    if (!outcome) return
    if (outcome === 'collegato') toast.success('Gmail collegato')
    else toast.error('Collegamento a Gmail non riuscito: usa il tuo account di lavoro e riprova.')
    setParams({}, { replace: true })
  }, [params, setParams])
  return (
    <>
      <PageHeader title="Email" />
      <GmailCard />
      {canCampaigns ? (
        <>
          <FilterTabs label="Sezione" value={tab} onChange={setTab} tabs={[{ id: 'campaigns', label: 'Invii massivi' }, { id: 'suppressions', label: 'Indirizzi esclusi' }]} />
          {tab === 'campaigns' ? <Campaigns /> : <Suppressions />}
        </>
      ) : <ListMessage>Gli invii massivi sono riservati a chi ha il permesso dedicato.</ListMessage>}
    </>
  )
}

function GmailCard() {
  const gmail = useGmail()
  const connect = useEmailMutation(() => apiPost<{ url: string }>('/me/gmail/connect', {}), undefined, (r) => { window.location.href = r.url })
  const disconnect = useEmailMutation(() => apiPost('/me/gmail/disconnect', {}), 'Gmail scollegato')
  if (gmail.isError) return null
  const g = gmail.data
  return (
    <section aria-label="Il tuo Gmail" className="flex flex-wrap items-center gap-3 border-b px-5 py-4">
      <div className="min-w-0 flex-1">
        <h2 className="text-[15px] font-medium text-title">Il tuo Gmail</h2>
        <p className="text-sm text-muted-foreground">
          {!g ? 'Caricamento…' : g.connected ? `Collegato: le email dalle schede partono da ${g.googleEmail}.`
            : g.configured ? 'Non collegato: serve per scrivere ai clienti e ai lead dalle loro schede.' : 'Il collegamento a Google non è configurato sul server.'}
        </p>
        {g?.lastError && <p className="text-sm text-danger-foreground">{g.lastError}</p>}
      </div>
      {g?.connected ? <Button variant="outline" disabled={disconnect.isPending} onClick={() => disconnect.mutate(undefined)}>Scollega</Button>
        : g?.configured && <Button disabled={connect.isPending} onClick={() => connect.mutate(undefined)}>Collega Gmail</Button>}
    </section>
  )
}

const statusTone = (s: CampaignStatus) => (s === 'Sent' ? 'success' : s === 'Sending' || s === 'Tested' ? 'primary' : s === 'Failed' ? 'danger' : 'neutral')

function Campaigns() {
  const campaigns = useCampaigns()
  const navigate = useNavigate()
  const [key] = useState(() => crypto.randomUUID())
  const create = useEmailMutation(() => apiPost<Campaign>('/campaigns', { name: 'Nuovo invio', kind: 'Service', audience: 'Customers' }, { idempotencyKey: key }),
    undefined, (c) => navigate(`/email/invii/${c.id}`))
  return (
    <>
      <div className="flex px-5 py-3"><div className="flex-1" /><TintedButton disabled={create.isPending} onClick={() => create.mutate(undefined)}><RiAddLine aria-hidden /> Nuovo invio</TintedButton></div>
      {campaigns.isPending ? <ListMessage>Caricamento…</ListMessage>
        : campaigns.isError ? <ListMessage error>{errorMessage(campaigns.error)}</ListMessage>
          : campaigns.data.length === 0 ? <ListMessage>Nessun invio massivo.</ListMessage>
            : (
              <ul className="border-t">
                {campaigns.data.map((c) => (
                  <li key={c.id} className="flex items-center gap-4 border-b px-5 py-3">
                    <div className="min-w-0 flex-1">
                      <Link to={`/email/invii/${c.id}`} className="block truncate text-[15px] font-medium text-title">{c.name}</Link>
                      <div className="text-[13px] text-muted-foreground">{kindLabels[c.kind]} · {audienceLabels[c.audience]}{c.subject && ` · ${c.subject}`}</div>
                    </div>
                    {c.recipientCount > 0 && <span className="text-[13px] text-foreground">{c.recipientCount} destinatari</span>}
                    <StatusChip tone={statusTone(c.status)}>{campaignStatusLabels[c.status]}</StatusChip>
                    <span className="w-24 text-right text-[13px] text-muted-foreground">{new Date(c.sentAt ?? c.createdAt).toLocaleDateString('it-IT')}</span>
                  </li>
                ))}
              </ul>
            )}
    </>
  )
}

function Suppressions() {
  const [q, setQ] = useState('')
  const [email, setEmail] = useState('')
  const [scope, setScope] = useState<Suppression['scope']>('All')
  const list = useSuppressions(q)
  const add = useEmailMutation(() => apiPost('/email-suppressions', { email, scope }), 'Indirizzo escluso', () => setEmail(''))
  const remove = useEmailMutation((e: string) => apiDelete(`/email-suppressions/${encodeURIComponent(e)}`), 'Esclusione tolta')
  return (
    <>
      <div className="flex flex-wrap items-center gap-2 px-5 py-3">
        <Input aria-label="Cerca un indirizzo" placeholder="Cerca un indirizzo" value={q} onChange={(e) => setQ(e.target.value)} className="w-64" />
        <div className="flex-1" />
        <Input aria-label="Indirizzo da escludere" type="email" placeholder="indirizzo@esempio.it" value={email} onChange={(e) => setEmail(e.target.value)} className="w-64" />
        <Select value={scope} onValueChange={(v) => setScope(v as Suppression['scope'])}>
          <SelectTrigger aria-label="Da cosa" className="w-48"><SelectValue /></SelectTrigger>
          <SelectContent><SelectItem value="All">Da tutti gli invii</SelectItem><SelectItem value="Marketing">Solo dalle offerte</SelectItem></SelectContent>
        </Select>
        <Button disabled={!email.trim() || add.isPending} onClick={() => add.mutate(undefined)}>Escludi</Button>
      </div>
      {list.isPending ? <ListMessage>Caricamento…</ListMessage>
        : list.isError ? <ListMessage error>{errorMessage(list.error)}</ListMessage>
          : list.data.length === 0 ? <ListMessage>Nessun indirizzo escluso.</ListMessage>
            : (
              <ul className="border-t">
                {list.data.map((s) => (
                  <li key={s.email} className="flex items-center gap-4 border-b px-5 py-2.5 text-sm">
                    <span className="min-w-0 flex-1 truncate text-title">{s.email}</span>
                    <span className="text-foreground">{suppressionLabels[s.reason]}</span>
                    <span className="w-36 text-muted-foreground">{s.scope === 'All' ? 'Da tutti gli invii' : 'Dalle offerte'}</span>
                    <span className="w-24 text-muted-foreground">{new Date(s.at).toLocaleDateString('it-IT')}</span>
                    <Button variant="ghost" size="sm" disabled={s.reason === 'Unsubscribed' || remove.isPending} onClick={() => remove.mutate(s.email)}
                      title={s.reason === 'Unsubscribed' ? 'Torna a ricevere offerte solo dando di nuovo il consenso' : undefined}>Togli</Button>
                  </li>
                ))}
              </ul>
            )}
    </>
  )
}
