using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Sync;

namespace ConsulensHub.Api.Sync;

/// <summary>Status of the alignment with ActiveCampaign and ClickUp and runs on request (API_SPECIFICATION "Allineamento", REQ-SYN-006/007). Super Admins only.</summary>
public static class SyncEndpoints
{
    public static void MapSyncEndpoints(this RouteGroupBuilder api)
    {
        var sync = api.MapGroup("/admin/sync");
        sync.MapGet("", async (SyncRunner runner, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await runner.StatusAsync(user.StaffId(), ct)));

        sync.MapPost("/{system}/run", async (string system, SyncRunRequest body, SyncRunner runner, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var name = SyncSystems.All.FirstOrDefault(s => s.Equals(system, StringComparison.OrdinalIgnoreCase)) ?? throw HubException.NotFound("Sistema");
            var kind = body.Kind?.ToLowerInvariant() switch
            {
                null or "incremental" => SyncKind.Incremental,
                "full" => SyncKind.Full,
                _ => throw HubException.Validation("Il tipo di giro è \"incremental\" o \"full\"."),
            };
            await runner.RequestAsync(user.StaffId(), name, kind, ct);
            return TypedResults.Accepted((string?)null);
        });
    }
}

public sealed record SyncRunRequest(string? Kind);
