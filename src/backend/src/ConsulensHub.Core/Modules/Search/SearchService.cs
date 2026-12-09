using System.Globalization;
using System.Text;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.Search;

public sealed record SearchHit(string Type, string Id, string Title, string? Subtitle, string Url);

public sealed record SearchGroup(string Type, string Label, IReadOnlyList<SearchHit> Items);

public sealed record SearchResult(IReadOnlyList<SearchGroup> Groups, DateTimeOffset? IndexUpdatedAt);

/// <summary>
/// Global search (REQ-HUB-002): every word typed must appear in the item. Customers today; orders come with D-081,
/// practices and tickets with their phases. The index is local (B.6): typing never queries the Platform.
/// </summary>
public sealed class SearchService(HubDbContext db, TimeProvider clock)
{
    public const string CustomerType = "customer";
    private static readonly Dictionary<string, string> Labels = new() { [CustomerType] = "Clienti" };

    public async Task<SearchResult> SearchAsync(string? query, IReadOnlySet<string>? types, int limit, CancellationToken ct)
    {
        var terms = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(6).ToList();
        var updatedAt = await db.SearchIndex.MaxAsync(e => (DateTimeOffset?)e.UpdatedAt, ct);
        if (terms.Count == 0 || terms.Sum(t => t.Length) < 2) return new SearchResult([], updatedAt);

        var take = Math.Clamp(limit, 1, 20);
        var wanted = types is { Count: > 0 } ? types.Where(Labels.ContainsKey).ToList() : [.. Labels.Keys];
        if (types is { Count: > 0 } && wanted.Count == 0)
            throw HubException.Validation($"Tipo di ricerca non valido. Disponibili: {string.Join(", ", Labels.Keys)}.");

        var groups = new List<SearchGroup>();
        foreach (var type in wanted)
        {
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
        _ => "/",
    };

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}
