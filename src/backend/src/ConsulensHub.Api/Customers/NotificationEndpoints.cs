using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Notifications;

namespace ConsulensHub.Api.Customers;

/// <summary>Notification centre (REQ-HUB-003): only the signed-in person's notifications.</summary>
public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/notifications");

        group.MapGet("", async (string? filter, string? cursor, int? limit, NotificationService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var parsed = filter switch
            {
                null or "" or "all" => NotificationFilter.All,
                "unread" => NotificationFilter.Unread,
                "mentions" => NotificationFilter.Mentions,
                _ => throw HubException.Validation("Filtro non valido: usa all, unread o mentions."),
            };
            long? before = null;
            if (!string.IsNullOrEmpty(cursor))
            {
                if (!long.TryParse(cursor, out var c)) throw HubException.Validation("Cursore non valido.");
                before = c;
            }
            return TypedResults.Ok(await service.ListAsync(user.StaffId(), parsed, before, limit ?? 30, ct));
        });

        group.MapGet("/unread-count", async (NotificationService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(new { count = await service.UnreadCountAsync(user.StaffId(), ct) }));

        group.MapPost("/{id:long}/read", async (long id, NotificationService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await service.MarkReadAsync(user.StaffId(), id, ct);
            return TypedResults.NoContent();
        });

        group.MapPost("/read-all", async (NotificationService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await service.MarkAllReadAsync(user.StaffId(), ct);
            return TypedResults.NoContent();
        });
    }
}
