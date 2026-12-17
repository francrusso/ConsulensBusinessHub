using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Organization;

namespace ConsulensHub.Api.Customers;

/// <summary>People online (REQ-HUB-004, D-163): any signed-in staff member, no extra permission.</summary>
public static class PresenceEndpoints
{
    public static void MapPresenceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/presence");

        group.MapGet("", async (PresenceService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListAsync(ct)));

        group.MapPost("/heartbeat", (PresenceService service, ClaimsPrincipal user) =>
        {
            service.Heartbeat(user.StaffId());
            return TypedResults.NoContent();
        });
    }
}
