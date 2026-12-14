using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Support;

public sealed record CannedResponseView(Guid Id, string Title, string Body, string? UpdatedByName, DateTimeOffset UpdatedAt, int Version);

/// <summary>The text ready to insert; <see cref="Missing"/> lists the variables left as {name} because the data is not there (D-102).</summary>
public sealed record RenderedCannedResponse(string Body, IReadOnlyList<string> Missing);

/// <summary>
/// Canned responses (REQ-SUP-009, D-102): every operator creates, edits and deletes them; each change goes in the audit log.
/// Variables are filled from the conversation: name and surname from the Platform when the customer is linked (otherwise from
/// the requester's name), the commercialista from the customer's assignment. Subscription and renewal have no source until
/// D-081 (`hub.Subscriptions`): they are reported as missing.
/// </summary>
public sealed class CannedResponseService(HubDbContext db, AuditTrail audit, TimeProvider clock, PlatformDbContext? platform = null)
{
    public async Task<IReadOnlyList<CannedResponseView>> ListAsync(string? q, CancellationToken ct)
    {
        var query = db.Set<CannedResponse>().AsNoTracking().Where(r => r.IsActive);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            query = query.Where(r => r.Title.Contains(text) || r.Body.Contains(text));
        }
        var rows = await query.OrderBy(r => r.Title).Take(500).ToListAsync(ct);
        return await ViewsAsync(rows, ct);
    }

    public async Task<CannedResponseView> CreateAsync(Guid me, string? title, string? body, CancellationToken ct)
    {
        var response = CannedResponse.Create(me, title ?? "", body ?? "", clock.GetUtcNow());
        db.Set<CannedResponse>().Add(response);
        audit.Record(me, "support.canned_created", "CannedResponse", response.Id, after: response.AuditView());
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([response], ct))[0];
    }

    public async Task<CannedResponseView> UpdateAsync(Guid me, Guid id, int? expectedVersion, string? title, string? body, CancellationToken ct)
    {
        var response = await LoadAsync(id, ct);
        VersionCheck.Ensure(response, expectedVersion);
        var before = response.AuditView();
        response.Update(me, title, body, clock.GetUtcNow());
        audit.Record(me, "support.canned_updated", "CannedResponse", id, before, response.AuditView());
        await SaveAsync(ct);
        return (await ViewsAsync([response], ct))[0];
    }

    /// <summary>Logical deletion: the text stays in the database and in the audit log.</summary>
    public async Task DeleteAsync(Guid me, Guid id, int? expectedVersion, CancellationToken ct)
    {
        var response = await LoadAsync(id, ct);
        VersionCheck.Ensure(response, expectedVersion);
        var before = response.AuditView();
        response.Delete(me, clock.GetUtcNow());
        audit.Record(me, "support.canned_deleted", "CannedResponse", id, before, response.AuditView());
        await SaveAsync(ct);
    }

    public async Task<RenderedCannedResponse> RenderAsync(Guid id, long conversationId, CancellationToken ct)
    {
        var response = await LoadAsync(id, ct);
        var conversation = await db.Set<SupportConversation>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == conversationId, ct)
                           ?? throw HubException.NotFound("Conversazione");
        var (text, missing) = CannedResponse.Render(response.Body, await VariablesAsync(conversation, ct));
        return new RenderedCannedResponse(text, missing);
    }

    private async Task<IReadOnlyDictionary<string, string?>> VariablesAsync(SupportConversation conversation, CancellationToken ct)
    {
        string? firstName = null, lastName = null, advisor = null;
        if (platform is not null && conversation.CustomerId is { } customerId)
        {
            var customer = await platform.Customers.SingleOrDefaultAsync(c => c.CustomerId == customerId, ct);
            firstName = customer?.FirstName;
            lastName = customer?.LastName;
            var assignment = await platform.CustomerAdvisors.SingleOrDefaultAsync(a => a.CustomerId == customerId, ct);
            if (assignment is not null && await platform.Advisors.SingleOrDefaultAsync(a => a.AdvisorId == assignment.AdvisorId, ct) is { } a)
                advisor = $"{a.FirstName} {a.LastName}".Trim();
        }
        if (string.IsNullOrWhiteSpace(firstName))
        {
            // Not a Platform customer (or not reachable): the name the person gave. "Laura Bianchi" → nome Laura, cognome Bianchi.
            var parts = conversation.RequesterName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            firstName = parts.ElementAtOrDefault(0);
            lastName = parts.ElementAtOrDefault(1);
        }
        return new Dictionary<string, string?>
        {
            ["nome"] = firstName?.Trim(), ["cognome"] = lastName?.Trim(), ["commercialista"] = advisor,
            ["abbonamento"] = null, ["rinnovo"] = null, // D-081: subscriptions are not readable yet
        };
    }

    private async Task<CannedResponse> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Set<CannedResponse>().SingleOrDefaultAsync(r => r.Id == id && r.IsActive, ct) ?? throw HubException.NotFound("Risposta predefinita");

    private async Task<IReadOnlyList<CannedResponseView>> ViewsAsync(IReadOnlyList<CannedResponse> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.UpdatedByStaffUserId).ToHashSet();
        var names = ids.Count == 0 ? [] : await db.StaffUsers.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return rows.Select(r => new CannedResponseView(r.Id, r.Title, r.Body, names.GetValueOrDefault(r.UpdatedByStaffUserId), r.UpdatedAt, r.Version)).ToList();
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw HubException.Stale();
        }
    }
}
