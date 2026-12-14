using System.Text.Json.Nodes;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Api.Organization;

/// <summary>Read-only audit consultation (REQ-ORG-006, D-024: visible to all staff). Newest first, cursor = last id seen.</summary>
public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/audit", async (string? entityType, string? entityId, long? cursor, int? limit, [FromServices] HubDbContext db, CancellationToken ct) =>
        {
            var take = Math.Clamp(limit ?? 50, 1, 100);
            var query = db.AuditLog.AsNoTracking();
            if (!string.IsNullOrEmpty(entityType)) query = query.Where(a => a.EntityType == entityType);
            if (!string.IsNullOrEmpty(entityId)) query = query.Where(a => a.EntityId == entityId);
            if (cursor is { } before) query = query.Where(a => a.Id < before);
            var rows = await query.OrderByDescending(a => a.Id).Take(take + 1).ToListAsync(ct);
            var items = rows.Take(take).Select(a => new AuditEntryDto(a.Id, a.At, a.StaffUserId, a.Action, a.EntityType, a.EntityId,
                Parse(a.BeforeJson), Parse(a.AfterJson), a.CorrelationId)).ToList();
            return TypedResults.Ok(new Page<AuditEntryDto>(items, rows.Count > take ? items[^1].Id.ToString() : null));
        }).RequirePermission(Permissions.AuditRead);
    }

    private static JsonNode? Parse(string? json) => json is null ? null : JsonNode.Parse(json);
}

public sealed record AuditEntryDto(long Id, DateTimeOffset At, Guid? StaffUserId, string Action, string EntityType, string EntityId,
    JsonNode? Before, JsonNode? After, string? CorrelationId);

public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);
