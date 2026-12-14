using ConsulensHub.Core.Common;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Notifications;

public enum NotificationFilter { All, Unread, Mentions }

public sealed record NotificationItem(long Id, NotificationKind Kind, string Title, string? Body, string? LinkUrl, int? CustomerId,
    Guid? ActorStaffUserId, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, string? NextCursor, int UnreadCount);

/// <summary>Notification centre (REQ-HUB-003, D-072). Each person only ever sees their own notifications.</summary>
public sealed class NotificationService(HubDbContext db, TimeProvider clock)
{
    /// <summary>Adds a notification to the current unit of work (saved with the change that caused it). Skips duplicates: false.</summary>
    internal async Task<bool> NotifyAsync(Guid recipient, NotificationKind kind, string title, string? body, string? linkUrl,
        int? customerId, Guid? actorId, string? dedupKey, CancellationToken ct)
    {
        if (dedupKey is not null &&
            (db.Notifications.Local.Any(n => n.DedupKey == dedupKey) || await db.Notifications.AnyAsync(n => n.DedupKey == dedupKey, ct)))
            return false;
        db.Notifications.Add(Notification.Create(recipient, kind, Truncate(title, 200)!, Truncate(body, 500), linkUrl, customerId, actorId,
            dedupKey, clock.GetUtcNow()));
        return true;
    }

    public async Task<NotificationPage> ListAsync(Guid me, NotificationFilter filter, long? cursor, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, 100);
        var q = db.Notifications.AsNoTracking().Where(n => n.RecipientStaffUserId == me);
        q = filter switch
        {
            NotificationFilter.Unread => q.Where(n => n.ReadAt == null),
            NotificationFilter.Mentions => q.Where(n => n.Kind == NotificationKind.Mention),
            _ => q,
        };
        if (cursor is { } before) q = q.Where(n => n.Id < before);
        var rows = await q.OrderByDescending(n => n.Id).Take(take + 1).ToListAsync(ct);
        var items = rows.Take(take).Select(n => new NotificationItem(n.Id, n.Kind, n.Title, n.Body, n.LinkUrl, n.CustomerId,
            n.ActorStaffUserId, n.CreatedAt, n.ReadAt)).ToList();
        return new NotificationPage(items, rows.Count > take ? items[^1].Id.ToString() : null, await UnreadCountAsync(me, ct));
    }

    public Task<int> UnreadCountAsync(Guid me, CancellationToken ct) =>
        db.Notifications.CountAsync(n => n.RecipientStaffUserId == me && n.ReadAt == null, ct);

    public async Task MarkReadAsync(Guid me, long id, CancellationToken ct)
    {
        // Someone else's notification is "not found": its existence is not revealed.
        var n = await db.Notifications.SingleOrDefaultAsync(x => x.Id == id && x.RecipientStaffUserId == me, ct)
            ?? throw HubException.NotFound("Notifica");
        n.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(Guid me, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        foreach (var n in await db.Notifications.Where(x => x.RecipientStaffUserId == me && x.ReadAt == null).ToListAsync(ct))
            n.MarkRead(now);
        await db.SaveChangesAsync(ct);
    }

    internal static string? Truncate(string? text, int max) =>
        text is null || text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");
}
