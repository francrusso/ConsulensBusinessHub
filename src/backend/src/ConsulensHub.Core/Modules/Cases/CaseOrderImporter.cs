using System.Globalization;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Integration;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Cases;

public sealed record ProductCandidate(int WooProductId, int? WooVariationId, string Name, int Lines, DateTime LastSoldAt);

public sealed record OrderImportResult(int Read, int Created, int Skipped);

/// <summary>
/// Cases from paid orders (REQ-PRA-001, API §1 "Creazione automatica"): every 5 minutes the Worker reads the paid orders (Status processing or
/// completed, D-081) since the last point read, with one day of overlap, and opens one case per line of a matched product. Reading twice never
/// creates a second case (SourceKey). Lines without a customer are reported to the Super Administrators once a day.
/// </summary>
public sealed class CaseOrderImporter(HubDbContext db, PlatformDbContext platform, CaseService cases, NotificationService notifications, TimeProvider clock)
{
    public const string Job = "CasesFromOrders";
    internal const string WatermarkKey = "Cases:Orders:PaidSince";
    private static readonly string[] PaidStatuses = ["processing", "completed", "wc-processing", "wc-completed"];
    private static readonly TimeSpan Overlap = TimeSpan.FromDays(1);
    /// <summary>The first run looks back this far: older orders were delivered with ActiveCampaign.</summary>
    private static readonly TimeSpan FirstLookBack = TimeSpan.FromDays(7);

    public async Task<OrderImportResult> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var run = IntegrationRun.Start(Job, now);
        db.Set<IntegrationRun>().Add(run);
        var setting = await db.Set<AppSetting>().SingleOrDefaultAsync(s => s.Key == WatermarkKey, ct);
        var since = setting is not null && DateTime.TryParse(setting.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var w)
            ? w - Overlap
            : now.UtcDateTime - FirstLookBack;

        var products = await db.Set<CaseProduct>().AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        var productIds = products.Select(p => p.WooProductId).Distinct().ToList();
        var orders = await platform.Orders.Where(o => o.PaidAt != null && o.PaidAt >= since && o.Status != null && PaidStatuses.Contains(o.Status))
            .OrderBy(o => o.PaidAt).Take(2000).ToListAsync(ct);
        var orderIds = orders.Select(o => o.OrderId).ToList();
        var lines = productIds.Count == 0 ? []
            : await platform.OrderLines.Where(l => orderIds.Contains(l.OrderId) && productIds.Contains(l.ProductId)).ToListAsync(ct);

        int created = 0, skipped = 0;
        var withoutCustomer = new List<string>();
        foreach (var line in lines)
        {
            var order = orders.Single(o => o.OrderId == line.OrderId);
            var product = products.FirstOrDefault(p => p.WooProductId == line.ProductId && p.WooVariationId == line.VariationId)
                          ?? products.FirstOrDefault(p => p.WooProductId == line.ProductId && p.WooVariationId == null);
            if (product is null) { skipped++; continue; }
            if (order.CustomerId is not { } customerId || !await platform.Customers.AnyAsync(c => c.CustomerId == customerId, ct))
            {
                skipped++;
                withoutCustomer.Add(order.Number ?? order.OrderId.ToString(CultureInfo.InvariantCulture));
                continue;
            }
            var taxYear = order.PaidAt is { } paid ? paid.Year - 1 : (int?)null;
            if (await cases.OpenFromOrderLineAsync(customerId, order.OrderId, line.OrderLineId, product, taxYear, ct) is not null) created++;
        }

        var newest = orders.Count == 0 ? (DateTime?)null : orders.Max(o => o.PaidAt);
        var mark = (newest ?? since + (setting is null ? TimeSpan.Zero : Overlap)).ToString("O", CultureInfo.InvariantCulture);
        if (setting is null) db.Set<AppSetting>().Add(AppSetting.Create(WatermarkKey, mark, null, now));
        else if (newest is not null) setting.Set(mark, null, now);

        var detail = withoutCustomer.Count == 0 ? null : $"Ordini senza cliente nella Piattaforma: {string.Join(", ", withoutCustomer.Distinct().Take(50))}";
        run.Finish(lines.Count, created, skipped, detail, null, clock.GetUtcNow());
        if (withoutCustomer.Count > 0) await NotifyAdminsAsync(detail!, ct);
        await db.SaveChangesAsync(ct);
        return new OrderImportResult(lines.Count, created, skipped);
    }

    /// <summary>Products sold in the last 90 days that open no case yet: what an administrator may want to match (REQ-PRA-001).</summary>
    public async Task<IReadOnlyList<ProductCandidate>> CandidatesAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-90);
        var matched = await db.Set<CaseProduct>().AsNoTracking().Select(p => new { p.WooProductId, p.WooVariationId }).ToListAsync(ct);
        var rows = await (from l in platform.OrderLines
                          join o in platform.Orders on l.OrderId equals o.OrderId
                          where o.CreatedAt >= since
                          group new { l, o } by new { l.ProductId, l.VariationId } into g
                          select new { g.Key.ProductId, g.Key.VariationId, Name = g.Max(x => x.l.Name), Lines = g.Count(), Last = g.Max(x => x.o.CreatedAt) })
            .ToListAsync(ct);
        return rows.Where(r => !matched.Any(m => m.WooProductId == r.ProductId && (m.WooVariationId == r.VariationId || m.WooVariationId == null)))
            .OrderByDescending(r => r.Lines).Take(200)
            .Select(r => new ProductCandidate(r.ProductId, r.VariationId, r.Name, r.Lines, r.Last)).ToList();
    }

    private async Task NotifyAdminsAsync(string detail, CancellationToken ct)
    {
        var day = clock.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var admin in await db.StaffUsers.Where(s => s.IsActive && s.IsSuperAdmin).Select(s => s.Id).ToListAsync(ct))
            await notifications.NotifyAsync(admin, NotificationKind.CaseOrderUnmatched, "Ordini pagati senza pratica: manca il cliente", detail,
                "/amministrazione/pratiche", null, null, $"case-orders:{day}:{admin}", ct);
    }
}
