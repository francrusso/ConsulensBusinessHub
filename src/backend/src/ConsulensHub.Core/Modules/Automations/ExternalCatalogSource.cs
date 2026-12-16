using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Calendly;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Automations;

/// <summary>
/// Names of tags, lists, fields and automations of ActiveCampaign and of the Calendly event types, for the editor (REQ-AUT-006). The copy is
/// replaced kind by kind: a kind whose reading fails keeps the previous names. Also answers the "has tag" condition at run time.
/// </summary>
public sealed class ExternalCatalogSource(HubDbContext db, IActiveCampaignClient ac, ICalendlyClient calendly, TimeProvider clock)
    : IExternalCatalogSource, IAcTagLookup
{
    public bool ActiveCampaignConfigured => ac.IsConfigured;
    public bool CalendlyConfigured => calendly.IsConfigured;

    public async Task RefreshAsync(CancellationToken ct)
    {
        var failures = new List<Exception>();
        async Task Kind(ExternalCatalogKind kind, Func<Task<IEnumerable<(string Id, string Name)>>> read)
        {
            try { await ReplaceAsync(kind, (await read()).ToList(), ct); }
            catch (Exception ex) when (ex is HttpRequestException or AcApiException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
            { failures.Add(ex); }
        }
        if (ac.IsConfigured)
        {
            await Kind(ExternalCatalogKind.AcTag, async () => (await ac.ListAsync("tags", ct)).Select(x => (x.Id, x.Name)));
            await Kind(ExternalCatalogKind.AcList, async () => (await ac.ListAsync("lists", ct)).Select(x => (x.Id, x.Name)));
            await Kind(ExternalCatalogKind.AcField, async () => (await ac.ListAsync("fields", ct)).Select(x => (x.Id, x.Name)));
            await Kind(ExternalCatalogKind.AcAutomation, async () => (await ac.ListAsync("automations", ct)).Select(x => (x.Id, x.Name)));
        }
        if (calendly.IsConfigured)
            await Kind(ExternalCatalogKind.CalendlyEventType, async () => (await calendly.EventTypesAsync(ct)).Select(x => (x.Uri, x.Name)));
        if (failures.Count > 0)
            throw new HttpRequestException($"Elenchi non aggiornati: {string.Join(" · ", failures.Select(f => f.Message))}", failures[0]);
    }

    public async Task<bool?> HasTagAsync(string email, string tagId, CancellationToken ct)
    {
        if (!ac.IsConfigured) return null;
        var clean = email.Trim().ToLowerInvariant();
        var id = await db.Set<AcContact>().Where(c => c.Email == clean).Select(c => (long?)c.AcContactId).SingleOrDefaultAsync(ct)
                 ?? await ac.FindContactAsync(clean, ct);
        return id is { } contact ? await ac.HasTagAsync(contact, tagId, ct) : false;
    }

    private async Task ReplaceAsync(ExternalCatalogKind kind, List<(string Id, string Name)> items, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var existing = await db.Set<ExternalCatalogItem>().Where(x => x.Kind == kind).ToDictionaryAsync(x => x.ExternalId, ct);
        var seen = new HashSet<string>();
        foreach (var (id, name) in items)
        {
            if (id.Length > 200 || !seen.Add(id)) continue;
            if (existing.TryGetValue(id, out var item)) item.Set(name, now);
            else db.Set<ExternalCatalogItem>().Add(ExternalCatalogItem.Create(kind, id, name, now));
        }
        db.Set<ExternalCatalogItem>().RemoveRange(existing.Values.Where(x => !seen.Contains(x.ExternalId)));
        await db.SaveChangesAsync(ct);
    }
}
