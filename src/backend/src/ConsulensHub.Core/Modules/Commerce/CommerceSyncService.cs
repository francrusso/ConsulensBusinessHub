using System.Globalization;
using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Integration;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Commerce;

public sealed record CommerceSyncResult(int Orders, int Subscriptions, int Events);

public sealed record SubscriptionView(long Id, string Status, string? PlanName, string? BillingPeriod, int BillingInterval, decimal Total,
    string? PaymentMethodTitle, DateTimeOffset? StartDate, DateTimeOffset? NextPaymentDate, DateTimeOffset? LastPaymentDate,
    DateTimeOffset? PaymentRetryDate, DateTimeOffset? EndDate);
public sealed record OrderView(long Id, string? Number, string Status, decimal Total, string? PaymentMethodTitle, DateTimeOffset CreatedAt,
    DateTimeOffset? PaidAt, IReadOnlyList<string> Items);
public sealed record CustomerCommerce(bool Configured, DateTimeOffset? SyncedAt, IReadOnlyList<SubscriptionView> Subscriptions, IReadOnlyList<OrderView> Orders);

/// <summary>
/// Keeps the copy of orders and subscriptions (D-129, REQ-AUT-009): every few minutes the Worker reads what changed since the last point, the
/// webhooks refresh one object at once. Applying the same object twice changes nothing and raises no event twice.
/// </summary>
public sealed class CommerceSyncService(HubDbContext db, PlatformDbContext platform, ICommerceFeed feed, CrmService crm, IOptions<CommerceOptions> options,
    TimeProvider clock, AcOutbox acOutbox)
{
    public const string Job = "CommerceSync";
    internal const string OrdersMark = "Commerce:Orders:ModifiedAfter";
    internal const string SubscriptionsMark = "Commerce:Subscriptions:ModifiedAfter";
    private const int MaxPagesPerRun = 20;
    private static readonly string[] CancelledStatuses = ["cancelled", "pending-cancel"];
    private readonly CommerceOptions _o = options.Value;
    /// <summary>True while the first read copies the history: what happened before the Hub starts no automation.</summary>
    private bool _history;

    public bool IsConfigured => feed.IsConfigured;

    public async Task<CommerceSyncResult> SyncAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var run = IntegrationRun.Start(Job, now);
        db.Set<IntegrationRun>().Add(run);
        int subscriptions = 0, orders = 0, events = 0;
        try
        {
            // Subscriptions first: their parent order is then linked when it arrives (and vice versa).
            subscriptions = await PullAsync(SubscriptionsMark, DateTimeOffset.UnixEpoch, feed.SubscriptionsModifiedAfterAsync, s => s.ModifiedAt,
                async (s, c) => events += await ApplySubscriptionAsync(s, c), ct);
            orders = await PullAsync(OrdersMark, now.AddDays(-_o.FirstOrderLookBackDays), feed.OrdersModifiedAfterAsync, o => o.ModifiedAt,
                async (o, c) => events += await ApplyOrderAsync(o, c), ct);
            events += await RaiseRenewalsDueAsync(ct);
            await LinkCustomersAsync(ct);
            run.Finish(orders + subscriptions, events, 0, null, null, clock.GetUtcNow());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Finish(orders + subscriptions, events, 0, null, ex.Message, clock.GetUtcNow());
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        await db.SaveChangesAsync(ct);
        return new CommerceSyncResult(orders, subscriptions, events);
    }

    /// <summary>A webhook said this object changed: read it again from the source (never trust the body) and apply it.</summary>
    public async Task<bool> RefreshAsync(string resource, long id, CancellationToken ct)
    {
        int raised;
        if (resource.StartsWith("subscription", StringComparison.OrdinalIgnoreCase))
        {
            if (await feed.SubscriptionAsync(id, ct) is not { } s) return false;
            raised = await ApplySubscriptionAsync(s, ct);
        }
        else if (resource.StartsWith("order", StringComparison.OrdinalIgnoreCase))
        {
            if (await feed.OrderAsync(id, ct) is not { } o) return false;
            raised = await ApplyOrderAsync(o, ct);
        }
        else return false;
        await db.SaveChangesAsync(ct);
        return raised >= 0;
    }

    public async Task<CustomerCommerce> ForCustomerAsync(int customerId, CancellationToken ct)
    {
        var subs = await db.Set<WooSubscription>().AsNoTracking().Where(s => s.CustomerId == customerId)
            .OrderBy(s => s.Status == "active" ? 0 : s.Status == "on-hold" ? 1 : 2).ThenByDescending(s => s.StartDate).Take(20).ToListAsync(ct);
        var orders = await db.Set<WooOrder>().AsNoTracking().Where(o => o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt).Take(20).ToListAsync(ct);
        var synced = await db.Set<IntegrationRun>().AsNoTracking().Where(r => r.Job == Job && r.Error == null)
            .OrderByDescending(r => r.StartedAt).Select(r => r.EndedAt).FirstOrDefaultAsync(ct);
        return new CustomerCommerce(feed.IsConfigured, synced,
            subs.Select(s => new SubscriptionView(s.Id, s.Status, s.PlanName, s.BillingPeriod, s.BillingInterval, s.Total, s.PaymentMethodTitle, s.StartDate,
                s.NextPaymentDate, s.LastPaymentDate, s.PaymentRetryDate, s.EndDate)).ToList(),
            orders.Select(o => new OrderView(o.Id, o.Number, o.Status, o.Total, o.PaymentMethodTitle, o.CreatedAt, o.PaidAt,
                o.Items.Select(i => i.Quantity > 1 ? $"{i.Name} × {i.Quantity}" : i.Name).ToList())).ToList());
    }

    // ---------------------------------------------------------------- apply

    internal async Task<int> ApplyOrderAsync(WooOrderData d, CancellationToken ct)
    {
        if (d.Id <= 0) return 0;
        var order = await db.Set<WooOrder>().SingleOrDefaultAsync(o => o.Id == d.Id, ct);
        if (order is not null && order.ModifiedAt > d.ModifiedAt) return 0; // an older copy arrived late
        var isNew = order is null;
        order ??= WooOrder.Create(d.Id);
        var now = clock.GetUtcNow();
        var becamePaid = order.Apply(d, await CustomerOfAsync(d.WooCustomerId, d.Email, ct), now);
        if (isNew)
        {
            db.Set<WooOrder>().Add(order);
            var parentOf = await db.Set<WooSubscription>().Where(s => s.ParentOrderId == d.Id).Select(s => (long?)s.Id).FirstOrDefaultAsync(ct);
            if (parentOf is { } sid) order.LinkSubscription(sid);
        }
        if (!becamePaid || _history) return 0;
        db.Raise(AutomationEventKinds.OrderPaid, AutomationSubject.Order, order.Id, order.CustomerId, await ContactOfAsync(order.Email, ct),
            new Dictionary<string, object?>
            {
                ["email"] = order.Email, ["total"] = order.Total,
                ["productIds"] = order.Items.Select(i => i.ProductId).Distinct().ToArray(),
                ["variationIds"] = order.Items.Where(i => i.VariationId != null).Select(i => i.VariationId!.Value).Distinct().ToArray(),
            }, now);
        return 1;
    }

    internal async Task<int> ApplySubscriptionAsync(WooSubscriptionData d, CancellationToken ct)
    {
        if (d.Id <= 0) return 0;
        var sub = await db.Set<WooSubscription>().SingleOrDefaultAsync(s => s.Id == d.Id, ct);
        if (sub is not null && sub.ModifiedAt > d.ModifiedAt) return 0;
        var isNew = sub is null;
        sub ??= WooSubscription.Create(d.Id);
        if (isNew) db.Set<WooSubscription>().Add(sub);
        var now = clock.GetUtcNow();
        var nextBefore = sub.NextPaymentDate;
        var before = sub.Apply(d, await CustomerOfAsync(d.WooCustomerId, d.Email, ct), isNew, now);
        if (!_history && (before != sub.Status || nextBefore != sub.NextPaymentDate)) QueueRenewalFields(sub);
        if (d.ParentOrderId is { } parent && await db.Set<WooOrder>().SingleOrDefaultAsync(o => o.Id == parent, ct) is { } order) order.LinkSubscription(sub.Id);
        if (before == sub.Status) return 0;

        var kind = sub.Status switch
        {
            "on-hold" => AutomationEventKinds.SubscriptionRenewalFailed,
            "expired" => AutomationEventKinds.SubscriptionExpired,
            _ when CancelledStatuses.Contains(sub.Status) && !CancelledStatuses.Contains(before ?? "") => AutomationEventKinds.SubscriptionCancelled,
            _ => null,
        };
        // A new subscription that is active is a purchase: the open sale of the same email is won (REQ-CRM-006).
        if (sub.Status == "active" && before is null or "pending" && !_history)
            await crm.WinFromPurchaseAsync(sub.Email, sub.CustomerId, sub.ParentOrderId, ct);
        // Imported history (first refresh) raises nothing: only changes seen by the Hub start automations.
        if (kind is null || isNew || _history) return 0;
        db.Raise(kind, AutomationSubject.Subscription, sub.Id, sub.CustomerId, await ContactOfAsync(sub.Email, ct), Payload(sub), now);
        return 1;
    }

    /// <summary>"Renewal due" once per renewal date (REQ-AUT-003): active subscriptions whose next payment is within the configured days.</summary>
    internal async Task<int> RaiseRenewalsDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var limit = now.AddDays(_o.RenewalDueDays);
        var due = await db.Set<WooSubscription>().Where(s => s.Status == "active" && s.NextPaymentDate != null && s.NextPaymentDate > now
            && s.NextPaymentDate <= limit && (s.RenewalDueRaisedFor == null || s.RenewalDueRaisedFor != s.NextPaymentDate)).Take(1000).ToListAsync(ct);
        foreach (var s in due)
        {
            s.RenewalDueRaised();
            var payload = Payload(s);
            payload["daysBefore"] = (int)Math.Ceiling((s.NextPaymentDate!.Value - now).TotalDays);
            db.Raise(AutomationEventKinds.SubscriptionRenewalDue, AutomationSubject.Subscription, s.Id, s.CustomerId, await ContactOfAsync(s.Email, ct), payload, now);
        }
        return due.Count;
    }

    /// <summary>
    /// Keeps the renewal fields of ActiveCampaign up to date (REQ-AUT-014), so its renewal automations keep working. Only the fields configured;
    /// the imported history sends nothing.
    /// </summary>
    private void QueueRenewalFields(WooSubscription s)
    {
        var o = acOutbox.Options;
        if (!acOutbox.IsConfigured || string.IsNullOrWhiteSpace(s.Email)
            || (string.IsNullOrWhiteSpace(o.RenewalDateFieldId) && string.IsNullOrWhiteSpace(o.SubscriptionStatusFieldId))) return;
        acOutbox.Upsert(s.Email, null, null, null, false, null);
        if (!string.IsNullOrWhiteSpace(o.RenewalDateFieldId))
            acOutbox.Add(s.Email, AcCommandKind.SetField, o.RenewalDateFieldId, s.NextPaymentDate is { } d
                ? TimeZoneInfo.ConvertTime(d, ItalianTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "", false, null);
        if (!string.IsNullOrWhiteSpace(o.SubscriptionStatusFieldId))
            acOutbox.Add(s.Email, AcCommandKind.SetField, o.SubscriptionStatusFieldId, s.Status, false, null);
    }

    private static readonly TimeZoneInfo ItalianTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    private static Dictionary<string, object?> Payload(WooSubscription s) => new()
    {
        ["email"] = s.Email, ["status"] = s.Status, ["productId"] = s.ProductId, ["planName"] = s.PlanName, ["billingPeriod"] = s.BillingPeriod,
        ["nextPaymentDate"] = s.NextPaymentDate,
    };

    // ---------------------------------------------------------------- helpers

    private async Task<int> PullAsync<T>(string markKey, DateTimeOffset firstAfter, Func<DateTimeOffset, int, CancellationToken, Task<FeedPage<T>>> page,
        Func<T, DateTimeOffset> modified, Func<T, CancellationToken, Task> apply, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var setting = await db.Set<AppSetting>().SingleOrDefaultAsync(s => s.Key == markKey, ct);
        // One second back: WooCommerce compares "after" strictly, and two objects may share the same second.
        var after = setting is not null && DateTimeOffset.TryParse(setting.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var m)
            ? m.AddSeconds(-1) : firstAfter;
        var newest = (DateTimeOffset?)null;
        var count = 0;
        _history = setting is null;
        for (var n = 1; n <= MaxPagesPerRun; n++)
        {
            var result = await page(after, n, ct);
            foreach (var item in result.Items)
            {
                await apply(item, ct);
                var at = modified(item);
                if (newest is null || at > newest) newest = at;
                count++;
            }
            await db.SaveChangesAsync(ct);
            if (!result.HasMore) break;
        }
        _history = false;
        // Nothing in the history either: from now on everything is new.
        if ((newest ?? (setting is null ? now : null)) is { } mark)
        {
            var value = mark.ToString("O", CultureInfo.InvariantCulture);
            if (setting is null) db.Set<AppSetting>().Add(AppSetting.Create(markKey, value, null, now));
            else setting.Set(value, null, now);
        }
        return count;
    }

    /// <summary>The Platform customer: the WordPress user of the order, otherwise the same email (D-129).</summary>
    private async Task<int?> CustomerOfAsync(long? wooCustomerId, string email, CancellationToken ct)
    {
        if (wooCustomerId is { } wp && wp <= int.MaxValue
            && await platform.Customers.Where(c => c.WordPressId == (int)wp).Select(c => (int?)c.CustomerId).FirstOrDefaultAsync(ct) is { } byUser)
            return byUser;
        if (string.IsNullOrWhiteSpace(email)) return null;
        return await platform.Customers.Where(c => c.Email == email).OrderBy(c => c.CustomerId).Select(c => (int?)c.CustomerId).FirstOrDefaultAsync(ct);
    }

    private async Task<long?> ContactOfAsync(string email, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(email) ? null
            : await db.Set<CrmContact>().Where(c => c.Email == email).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);

    /// <summary>Orders and subscriptions read before their buyer was a Platform customer.</summary>
    private async Task LinkCustomersAsync(CancellationToken ct)
    {
        foreach (var o in await db.Set<WooOrder>().Where(o => o.CustomerId == null && o.Email != "").Take(200).ToListAsync(ct))
            o.LinkCustomer(await CustomerOfAsync(o.WooCustomerId, o.Email, ct));
        foreach (var s in await db.Set<WooSubscription>().Where(s => s.CustomerId == null && s.Email != "").Take(200).ToListAsync(ct))
            s.LinkCustomer(await CustomerOfAsync(s.WooCustomerId, s.Email, ct));
    }
}
