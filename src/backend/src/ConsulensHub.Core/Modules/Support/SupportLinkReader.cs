using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Support;

public sealed record LinkedConversation(Guid LinkId, long ConversationId, string ConversationLabel);

/// <summary>
/// Which conversations are linked to a record of another module (a case: REQ-PRA-010). Reading only, so other modules
/// show the links without depending on the whole support service.
/// </summary>
public sealed class SupportLinkReader(HubDbContext db)
{
    /// <summary>Whether the conversation exists, and its customer (null when not tied to one): a task created from a ticket inherits it (D-047).</summary>
    public async Task<(bool Exists, int? CustomerId)> CustomerOfConversationAsync(long conversationId, CancellationToken ct)
    {
        var row = await db.Set<SupportConversation>().AsNoTracking().Where(c => c.Id == conversationId).Select(c => new { c.CustomerId }).SingleOrDefaultAsync(ct);
        return (row is not null, row?.CustomerId);
    }

    public async Task<IReadOnlyList<LinkedConversation>> LinkedToAsync(LinkTargetType type, string targetId, CancellationToken ct)
    {
        var rows = await (from l in db.Set<SupportConversationLink>().AsNoTracking()
                          join c in db.Set<SupportConversation>().AsNoTracking() on l.ConversationId equals c.Id
                          where l.TargetType == type && l.TargetId == targetId
                          orderby l.CreatedAt
                          select new { LinkId = l.Id, ConversationId = c.Id, c.Subject, c.RequesterName }).ToListAsync(ct);
        return rows.Select(r => new LinkedConversation(r.LinkId, r.ConversationId,
            $"#{r.ConversationId} · {(string.IsNullOrWhiteSpace(r.Subject) ? r.RequesterName : r.Subject)}")).ToList();
    }
}
