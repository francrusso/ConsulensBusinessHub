using System.Diagnostics;
using System.Text.Json;
using ConsulensHub.Core.Persistence;

namespace ConsulensHub.Core.Modules.Audit;

/// <summary>
/// Adds audit entries to the current unit of work: they are saved in the same transaction as the change,
/// so a change can never be stored without its audit line.
/// </summary>
public sealed class AuditTrail(HubDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Record(Guid? actorId, string action, string entityType, object entityId, object? before = null, object? after = null) =>
        db.AuditLog.Add(AuditEntry.Create(
            clock.GetUtcNow(), actorId, action, entityType, entityId.ToString()!,
            before is null ? null : JsonSerializer.Serialize(before, Json),
            after is null ? null : JsonSerializer.Serialize(after, Json),
            Activity.Current?.TraceId.ToString()));
}
