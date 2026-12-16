import { useQuery } from '@tanstack/react-query'
import { StatusChip } from '@/components/common/PageHeader'
import { apiGet, errorMessage } from '@/lib/api'
import { formatDate } from './api'

type Subscription = {
  id: number; status: string; planName: string | null; billingPeriod: string | null; billingInterval: number; total: number
  paymentMethodTitle: string | null; startDate: string | null; nextPaymentDate: string | null; lastPaymentDate: string | null
  paymentRetryDate: string | null; endDate: string | null
}
type Order = { id: number; number: string | null; status: string; total: number; paymentMethodTitle: string | null; createdAt: string; paidAt: string | null; items: string[] }
type Commerce = { configured: boolean; syncedAt: string | null; subscriptions: Subscription[]; orders: Order[] }

const subscriptionLabels: Record<string, string> = {
  active: 'Attivo', 'on-hold': 'Rinnovo non riuscito', cancelled: 'Annullato', 'pending-cancel': 'In annullamento', expired: 'Scaduto', pending: 'In attesa',
}
const orderLabels: Record<string, string> = {
  completed: 'Completato', processing: 'In lavorazione', 'on-hold': 'In sospeso', pending: 'In attesa di pagamento', cancelled: 'Annullato', refunded: 'Rimborsato', failed: 'Non riuscito',
}
const euro = (n: number) => n.toLocaleString('it-IT', { style: 'currency', currency: 'EUR' })

/** Subscriptions and orders of the customer, read from WooCommerce (D-129, REQ-AUT-009). Card data is never stored nor shown. */
export function CustomerCommerce({ customerId }: { customerId: number }) {
  const data = useQuery({ queryKey: ['customers', customerId, 'commerce'], queryFn: ({ signal }) => apiGet<Commerce>(`/customers/${customerId}/commerce`, signal) })
  if (data.isPending) return <p className="text-muted-foreground">Caricamento…</p>
  if (data.isError) return <p role="alert" className="text-danger-foreground">{errorMessage(data.error)}</p>
  const { subscriptions, orders, configured, syncedAt } = data.data
  if (subscriptions.length === 0 && orders.length === 0)
    return <p className="text-[15px] text-muted-foreground">{configured ? 'Nessun abbonamento o ordine in WooCommerce.' : 'Il collegamento con WooCommerce non è ancora configurato.'}</p>
  return (
    <div className="space-y-4 text-[14px]">
      {subscriptions.map((s) => (
        <div key={s.id} className="flex flex-wrap items-center gap-x-4 gap-y-1">
          <span className="font-medium text-title">{s.planName ?? `Abbonamento ${s.id}`}</span>
          <span>{euro(s.total)}{s.billingPeriod ? ` ogni ${s.billingInterval > 1 ? `${s.billingInterval} ` : ''}${({ year: 'anno', month: 'mese', week: 'settimana', day: 'giorno' } as Record<string, string>)[s.billingPeriod] ?? s.billingPeriod}` : ''}</span>
          {s.nextPaymentDate && s.status === 'active' && <span className="text-muted-foreground">Prossimo rinnovo il {formatDate(s.nextPaymentDate)}</span>}
          {s.paymentRetryDate && <span className="text-[#8a5a00]">Prossimo tentativo il {formatDate(s.paymentRetryDate)}</span>}
          {s.endDate && s.status !== 'active' && <span className="text-muted-foreground">Fine il {formatDate(s.endDate)}</span>}
          {s.paymentMethodTitle && <span className="text-muted-foreground">{s.paymentMethodTitle}</span>}
          <span className="ml-auto"><StatusChip tone={s.status === 'active' ? 'success' : s.status === 'on-hold' ? 'warning' : 'neutral'}>{subscriptionLabels[s.status] ?? s.status}</StatusChip></span>
        </div>
      ))}
      {orders.length > 0 && (
        <table className="w-full border-collapse" aria-label="Ordini">
          <thead>
            <tr className="text-left text-[12px] tracking-[.08em] text-[#8496ab] uppercase">
              <th className="border-b py-2 pr-4 font-medium">Ordine</th><th className="border-b py-2 pr-4 font-medium">Prodotti</th>
              <th className="border-b py-2 pr-4 font-medium">Data</th><th className="border-b py-2 pr-4 text-right font-medium">Totale</th><th className="border-b py-2 font-medium">Stato</th>
            </tr>
          </thead>
          <tbody>
            {orders.slice(0, 20).map((o) => (
              <tr key={o.id}>
                <td className="py-2 pr-4 whitespace-nowrap">#{o.number ?? o.id}</td>
                <td className="py-2 pr-4">{o.items.join(', ')}</td>
                <td className="py-2 pr-4 whitespace-nowrap">{formatDate(o.paidAt ?? o.createdAt)}</td>
                <td className="py-2 pr-4 text-right whitespace-nowrap">{euro(o.total)}</td>
                <td className="py-2"><StatusChip tone={o.status === 'completed' ? 'success' : o.status === 'failed' || o.status === 'refunded' ? 'danger' : 'neutral'}>{orderLabels[o.status] ?? o.status}</StatusChip></td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {syncedAt && <p className="text-xs text-muted-foreground">Copia aggiornata il {formatDate(syncedAt)}.</p>}
    </div>
  )
}
