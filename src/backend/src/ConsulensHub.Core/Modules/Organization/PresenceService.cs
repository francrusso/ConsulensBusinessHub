using System.Collections.Concurrent;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Organization;

/// <summary>
/// Who is using the Hub right now (REQ-HUB-004, D-163). Kept only in memory: nothing is saved or audited,
/// and a restart simply empties the list until the next heartbeats.
/// </summary>
public sealed class PresenceTracker(TimeProvider clock)
{
    /// <summary>A person is online if their last heartbeat is at most this old.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastSeen = new();

    public void Touch(Guid staffId)
    {
        _lastSeen[staffId] = clock.GetUtcNow();
        Prune();
    }

    /// <summary>Staff ids with a heartbeat inside <see cref="Window"/>.</summary>
    public IReadOnlyCollection<Guid> OnlineIds()
    {
        Prune();
        return _lastSeen.Keys.ToArray();
    }

    private void Prune()
    {
        var cutoff = clock.GetUtcNow() - Window;
        foreach (var (id, seen) in _lastSeen)
            if (seen < cutoff)
                // Remove only the stale value: a concurrent heartbeat for the same person must not be lost.
                _lastSeen.TryRemove(new KeyValuePair<Guid, DateTimeOffset>(id, seen));
    }
}

public sealed record OnlinePerson(Guid StaffUserId, string DisplayName);

public sealed record OnlinePeople(IReadOnlyList<OnlinePerson> Items);

/// <summary>Turns the in-memory presence into the list of active staff shown in the Hub.</summary>
public sealed class PresenceService(HubDbContext db, PresenceTracker tracker)
{
    public void Heartbeat(Guid staffId) => tracker.Touch(staffId);

    public async Task<OnlinePeople> ListAsync(CancellationToken ct = default)
    {
        var ids = tracker.OnlineIds();
        if (ids.Count == 0) return new OnlinePeople([]);
        var people = await db.StaffUsers.AsNoTracking()
            .Where(s => ids.Contains(s.Id) && s.IsActive && s.LeftAt == null)
            .OrderBy(s => s.DisplayName)
            .Select(s => new OnlinePerson(s.Id, s.DisplayName))
            .ToListAsync(ct);
        return new OnlinePeople(people);
    }
}
