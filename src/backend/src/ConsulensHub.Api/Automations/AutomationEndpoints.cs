using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Automations;

namespace ConsulensHub.Api.Automations;

/// <summary>Automations (API_SPECIFICATION "Automazioni (Fase 4 completa)", REQ-AUT-001…003, 010…012).</summary>
public static class AutomationEndpoints
{
    public static void MapAutomationEndpoints(this RouteGroupBuilder api)
    {
        var automations = api.MapGroup("/automations").RequirePermission(Permissions.AutomationsRead);
        automations.MapGet("", async (AutomationState? state, string? q, AutomationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListAsync(state, q, ct)));
        automations.MapGet("/catalog", async (AutomationService service, CancellationToken ct) => TypedResults.Ok(await service.CatalogAsync(ct)));
        automations.MapPost("/catalog/refresh", async (AutomationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.RefreshCatalogAsync(ct))).RequirePermission(Permissions.AutomationsManage);
        automations.MapPost("", async (AutomationRequest body, AutomationService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
                Versioned(http, await service.CreateAsync(user.StaffId(), body.Name ?? "", body.Description, ct)))
            .RequirePermission(Permissions.AutomationsManage).AddEndpointFilter<IdempotencyFilter>();
        automations.MapGet("/{id:long}", async (long id, AutomationService service, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.GetAsync(id, ct)));
        automations.MapPatch("/{id:long}", async (long id, AutomationRequest body, AutomationService service, ClaimsPrincipal user, HttpContext http,
                CancellationToken ct) => Versioned(http, await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Name, body.Description,
                body.Graph, body.HourlyLimit, ct)))
            .RequirePermission(Permissions.AutomationsManage);
        automations.MapPost("/{id:long}/simulate", async (long id, SimulateRequest body, AutomationService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.SimulateAsync(user.StaffId(), id, body.Days ?? 30, ct))).RequirePermission(Permissions.AutomationsManage);
        automations.MapPost("/{id:long}/activate", async (long id, ActivateRequest body, AutomationService service, ClaimsPrincipal user, HttpContext http,
                CancellationToken ct) => Versioned(http, await service.ActivateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.SimulationId, ct)))
            .RequirePermission(Permissions.AutomationsManage);
        automations.MapPost("/{id:long}/pause", async (long id, AutomationService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.PauseAsync(user.StaffId(), id, ct))).RequirePermission(Permissions.AutomationsManage);
        automations.MapPost("/{id:long}/resume", async (long id, AutomationService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.ResumeAsync(user.StaffId(), id, ct))).RequirePermission(Permissions.AutomationsManage);
        automations.MapPost("/{id:long}/archive", async (long id, AutomationService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.ArchiveAsync(user.StaffId(), id, ct))).RequirePermission(Permissions.AutomationsManage);
        automations.MapGet("/{id:long}/versions", async (long id, AutomationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.VersionsAsync(id, ct)));
        automations.MapGet("/{id:long}/runs", async (long id, RunState? state, string? cursor, AutomationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.RunsAsync(id, state, cursor, ct)));
        automations.MapPost("/{id:long}/start", async (long id, StartRequest body, AutomationService service, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await service.StartManualAsync(user.StaffId(), id, body.CustomerId, body.ContactId, ct);
                return TypedResults.Accepted((string?)null);
            })
            .RequirePermission(Permissions.AutomationsManage).AddEndpointFilter<IdempotencyFilter>();

        var runs = api.MapGroup("/automation-runs").RequirePermission(Permissions.AutomationsRead);
        runs.MapGet("", async (int? customerId, long? contactId, long? opportunityId, AutomationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.RunsForPersonAsync(customerId, contactId, opportunityId, ct)));
        runs.MapGet("/{runId:long}", async (long runId, AutomationService service, CancellationToken ct) => TypedResults.Ok(await service.RunAsync(runId, ct)));
        runs.MapPost("/{runId:long}/cancel", async (long runId, AutomationService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CancelRunAsync(user.StaffId(), runId, ct))).RequirePermission(Permissions.AutomationsManage);
    }

    private static AutomationDetail Versioned(HttpContext http, AutomationDetail detail)
    {
        http.Response.Headers.ETag = Versioning.ETagOf(detail.Automation.Version);
        return detail;
    }
}

public sealed record AutomationRequest(string? Name, string? Description, AutomationGraph? Graph, int? HourlyLimit);
public sealed record SimulateRequest(int? Days);
public sealed record ActivateRequest(long SimulationId);
public sealed record StartRequest(int? CustomerId, long? ContactId);
