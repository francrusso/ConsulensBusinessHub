using System.Globalization;
using System.Text;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.Search;

public sealed record SearchHit(string Type, string Id, string Title, string? Subtitle, string Url);

public sealed record SearchGroup(string Type, string Label, IReadOnlyList<SearchHit> Items);

public sealed record SearchResult(IReadOnlyList<SearchGroup> Groups, DateTimeOffset? IndexUpdatedAt);

/// <summary>
/// Global search (REQ-HUB-002): every word typed must appear in the item. Customers from the local index (B.6), so typing never
/// queries the Platform; practices (REQ-PRA-008) straight from the Hub tables, matched on number, service and the customer's indexed
/// text. Orders come with D-081, tickets later.
/// </summary>
public sealed class SearchService(HubDbContext db, TimeProvider clock)
{
    public const string CustomerType = "customer";
    public const string PracticeType = "practice";
    public const string OpportunityType = "opportunity";
    private static readonly Dictionary<string, string> Labels = new()
    {
        [CustomerType] = "Clienti", [PracticeType] = "Pratiche", [OpportunityType] = "Opportunità",
    };

    /// <param name="practices">Whether the person may see practices (`cases.read`): without it the type is left out, never refused.</param>
    /// <param name="opportunities">Whether the person may see sales (`crm.read`), same rule.</param>
    public async Task<SearchResult> SearchAsync(string? query, IReadOnlySet<string>? types, int limit, bool practices, CancellationToken ct,
        bool opportunities = false)
    {
        var terms = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(6).ToList();
        var updatedAt = await db.SearchIndex.MaxAsync(e => (DateTimeOffset?)e.UpdatedAt, ct);
        if (terms.Count == 0 || terms.Sum(t => t.Length) < 2) return new SearchResult([], updatedAt);

        var take = Math.Clamp(limit, 1, 20);
        var wanted = types is { Count: > 0 } ? types.Where(Labels.ContainsKey).ToList() : [.. Labels.Keys];
        if (types is { Count: > 0 } && wanted.Count == 0)
            throw HubException.Validation($"Tipo di ricerca non valido. Disponibili: {string.Join(", ", Labels.Keys)}.");

        if (!practices) wanted.Remove(PracticeType);
        if (!opportunities) wanted.Remove(OpportunityType);
        var groups = new List<SearchGroup>();
        foreach (var type in wanted)
        {
            if (type == PracticeType)
            {
                var hits = await SearchPracticesAsync(terms, take, ct);
                if (hits.Count > 0) groups.Add(new SearchGroup(type, Labels[type], hits));
                continue;
            }
            if (type == OpportunityType)
            {
                var hits = await SearchOpportunitiesAsync(terms, take, ct);
                if (hits.Count > 0) groups.Add(new SearchGroup(type, Labels[type], hits));
                continue;
            }
            var q = db.SearchIndex.AsNoTracking().Where(e => e.EntityType == type);
            foreach (var term in terms)
            {
                var t = term;
                q = q.Where(e => e.SearchText.Contains(t));
            }
            var rows = await q.OrderBy(e => e.Title).Take(take).ToListAsync(ct);
            if (rows.Count > 0)
                groups.Add(new SearchGroup(type, Labels[type], rows.Select(r => new SearchHit(type, r.EntityId, r.Title, r.Subtitle, UrlOf(type, r.EntityId))).ToList()));
        }
        return new SearchResult(groups, updatedAt);
    }

    private async Task<IReadOnlyList<SearchHit>> SearchPracticesAsync(IReadOnlyList<string> terms, int take, CancellationToken ct)
    {
        var q = from c in db.Set<Case>().AsNoTracking()
                join e in db.SearchIndex.AsNoTracking().Where(e => e.EntityType == CustomerType) on c.CustomerId.ToString() equals e.EntityId
                select new { Case = c, Customer = e.Title, Text = e.SearchText + " " + c.ServiceName.ToLower() + " pr-" + c.Id.ToString() + " " + c.Id.ToString() };
        foreach (var term in terms)
        {
            var t = term;
            q = q.Where(x => x.Text.Contains(t));
        }
        var rows = await q.OrderBy(x => x.Case.ClosedAt != null).ThenByDescending(x => x.Case.OpenedAt).Take(take)
            .Select(x => new { x.Case.Id, x.Case.ServiceName, x.Case.TaxYear, x.Case.CaseTypeId, x.Case.StageId, x.Customer }).ToListAsync(ct);
        if (rows.Count == 0) return [];
        var typeIds = rows.Select(r => r.CaseTypeId).Distinct().ToList();
        var stageIds = rows.Select(r => r.StageId).Distinct().ToList();
        var typeNames = await db.Set<CaseType>().AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var stageNames = await db.Set<CaseStage>().AsNoTracking().Where(s => stageIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return rows.Select(r =>
        {
            var id = r.Id.ToString(CultureInfo.InvariantCulture);
            var title = $"{Case.NumberPrefix}{id} · {r.ServiceName}{(r.TaxYear is { } y ? $" {y}" : "")}";
            var subtitle = string.Join(" · ", new[] { r.Customer, typeNames.GetValueOrDefault(r.CaseTypeId), stageNames.GetValueOrDefault(r.StageId) }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
            return new SearchHit(PracticeType, id, Cut(title, 300)!, Cut(subtitle, 300), UrlOf(PracticeType, id));
        }).ToList();
    }

    /// <summary>Opportunities (REQ-CRM-001) by number, email, name and phone of the contact; open ones first.</summary>
    private async Task<IReadOnlyList<SearchHit>> SearchOpportunitiesAsync(IReadOnlyList<string> terms, int take, CancellationToken ct)
    {
        var q = from o in db.Set<Opportunity>().AsNoTracking()
                join c in db.Set<CrmContact>().AsNoTracking() on o.ContactId equals c.Id
                select new
                {
                    o.Id, o.Stage, o.ClosedAt, o.OpenedAt, c.Email, c.FirstName, c.LastName,
                    Text = c.Email + " " + (c.FirstName ?? "").ToLower() + " " + (c.LastName ?? "").ToLower() + " " + (c.Phone ?? "") + " op-" + o.Id.ToString(),
                };
        foreach (var term in terms)
        {
            var t = term;
            q = q.Where(x => x.Text.Contains(t));
        }
        var rows = await q.OrderBy(x => x.ClosedAt != null).ThenByDescending(x => x.OpenedAt).Take(take).ToListAsync(ct);
        return rows.Select(r =>
        {
            var id = r.Id.ToString(CultureInfo.InvariantCulture);
            var name = $"{r.FirstName} {r.LastName}".Trim();
            var title = $"{Opportunity.NumberPrefix}{id} · {(name.Length > 0 ? name : r.Email)}";
            var subtitle = string.Join(" · ", new[] { name.Length > 0 ? r.Email : null, CrmService.StageLabel(r.Stage) }.Where(x => x is not null));
            return new SearchHit(OpportunityType, id, Cut(title, 300)!, Cut(subtitle, 300), UrlOf(OpportunityType, id));
        }).ToList();
    }

    /// <summary>Rebuilds the customer part of the index from `hub.CustomerSearch`: adds, updates, removes. Returns (added, updated, removed).</summary>
    public async Task<(int Added, int Updated, int Removed)> RefreshCustomersAsync(PlatformDbContext platform, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var source = await platform.CustomerSearch.ToListAsync(ct);
        var existing = await db.SearchIndex.Where(e => e.EntityType == CustomerType).ToDictionaryAsync(e => e.EntityId, ct);
        int added = 0, updated = 0;
        foreach (var c in source)
        {
            var id = c.CustomerId.ToString(CultureInfo.InvariantCulture);
            var name = $"{c.FirstName} {c.LastName}".Trim();
            var title = string.IsNullOrWhiteSpace(name) ? c.BusinessName ?? $"Cliente {id}" : name;
            var subtitle = string.Join(" · ", new[] { name.Length > 0 ? c.BusinessName : null, c.Email }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var text = BuildSearchText(c.FirstName, c.LastName, c.BusinessName, c.Email, c.Phone, c.TaxCode, c.VatNumber, id);
            if (existing.Remove(id, out var entry))
            {
                if (entry.Update(Cut(title, 300), Cut(subtitle, 300), text, now)) updated++;
            }
            else
            {
                db.SearchIndex.Add(SearchIndexEntry.Create(CustomerType, id, Cut(title, 300), Cut(subtitle, 300), text, now));
                added++;
            }
        }
        db.SearchIndex.RemoveRange(existing.Values); // customers no longer in the Platform view
        await db.SaveChangesAsync(ct);
        return (added, updated, existing.Count);
    }

    /// <summary>Lower case, accents removed, only letters, digits and single spaces: "Società  D'Amico" → "societa d amico".</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch) || ch is '@' or '.' or '_' or '-' or '+') sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    internal static string BuildSearchText(params string?[] values)
    {
        var parts = values.Select(Normalize).Where(v => v.Length > 0).ToList();
        // Digits only, so "333 123 4567" and "+39 3331234567" are found by any part of the number.
        parts.AddRange(values.Select(v => new string((v ?? "").Where(char.IsDigit).ToArray())).Where(d => d.Length >= 6));
        return Cut(string.Join(' ', parts.Distinct()), 2000)!;
    }

    private static string UrlOf(string type, string id) => type switch
    {
        CustomerType => $"/clienti/{id}",
        PracticeType => $"/pratiche/{id}",
        OpportunityType => $"/vendite/{id}",
        _ => "/",
    };

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}
