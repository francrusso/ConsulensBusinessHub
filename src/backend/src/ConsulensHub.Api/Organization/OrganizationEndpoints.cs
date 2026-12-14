using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ConsulensHub.Api.Organization;

/// <summary>Staff, teams and micro teams (API_SPECIFICATION §1 "Organizzazione", REQ-ORG-001…003).</summary>
public static class OrganizationEndpoints
{
    public static void MapOrganizationEndpoints(this RouteGroupBuilder api)
    {
        // ---- Staff ----
        var staff = api.MapGroup("/staff").RequirePermissionForChanges(Permissions.OrganizationManage);
        staff.MapGet("", async (OrganizationService org, CancellationToken ct) =>
            TypedResults.Ok((await org.ListStaffAsync(ct)).Select(StaffDto.From)));

        staff.MapGet("/{id:guid}", async (Guid id, OrganizationService org, HttpResponse response, CancellationToken ct) =>
            Single(response, await org.GetStaffAsync(id, ct), StaffDto.From));

        staff.MapPost("", async (CreateStaffRequest body, OrganizationService org, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var created = await org.CreateStaffAsync(user.StaffId(), body.Email ?? "", body.DisplayName ?? "", body.IsSuperAdmin, ct);
            return TypedResults.Created($"/api/v1/staff/{created.Id}", StaffDto.From(created));
        }).AddEndpointFilter<IdempotencyFilter>();

        staff.MapPatch("/{id:guid}", async (Guid id, UpdateStaffRequest body, OrganizationService org, ClaimsPrincipal user,
            HttpRequest request, HttpResponse response, CancellationToken ct) =>
        {
            var version = request.IfMatchVersion();
            if (body.HasLeft == true)
            {
                if (body.DisplayName is not null || body.IsSuperAdmin is not null || body.IsActive is not null)
                    throw HubException.Validation("L'uscita si registra da sola, senza altre modifiche.");
                return Single(response, await org.MarkStaffAsLeftAsync(user.StaffId(), id, version, ct), StaffDto.From);
            }
            if (body.HasLeft == false) throw HubException.Validation("Un'uscita registrata non si annulla.");
            return Single(response, await org.UpdateStaffAsync(user.StaffId(), id, version, body.DisplayName, body.IsSuperAdmin, body.IsActive, ct), StaffDto.From);
        });

        // ---- Teams ----
        var teams = api.MapGroup("/teams").RequirePermissionForChanges(Permissions.OrganizationManage);
        teams.MapGet("", async (OrganizationService org, CancellationToken ct) =>
            TypedResults.Ok((await org.ListTeamsAsync(ct)).Select(TeamDto.From)));

        teams.MapPost("", async (CreateTeamRequest body, OrganizationService org, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var created = await org.CreateTeamAsync(user.StaffId(), body.Name ?? "", body.Kind, ct);
            return TypedResults.Created($"/api/v1/teams/{created.Id}", TeamDto.From(created));
        }).AddEndpointFilter<IdempotencyFilter>();

        teams.MapPatch("/{id:guid}", async (Guid id, UpdateTeamRequest body, OrganizationService org, ClaimsPrincipal user,
            HttpRequest request, HttpResponse response, CancellationToken ct) =>
            Single(response, await org.UpdateTeamAsync(user.StaffId(), id, request.IfMatchVersion(), body.Name, body.IsActive, ct), TeamDto.From));

        teams.MapPut("/{id:guid}/members", async (Guid id, SetMembersRequest body, OrganizationService org, ClaimsPrincipal user,
            HttpRequest request, HttpResponse response, CancellationToken ct) =>
            Single(response, await org.SetTeamMembersAsync(user.StaffId(), id, request.IfMatchVersion(), body.StaffUserIds ?? [], ct), TeamDto.From));

        // ---- Micro teams ----
        var micro = api.MapGroup("/micro-teams").RequirePermissionForChanges(Permissions.OrganizationManage);
        micro.MapGet("", async (OrganizationService org, CancellationToken ct) =>
            TypedResults.Ok((await org.ListMicroTeamsAsync(ct)).Select(MicroTeamDto.From)));

        micro.MapPost("", async (CreateMicroTeamRequest body, OrganizationService org, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (body.AdvisorPlatformUserId <= 0) throw HubException.Validation("Indica il commercialista della Piattaforma.");
            var created = await org.CreateMicroTeamAsync(user.StaffId(), body.Name ?? "", body.AdvisorStaffUserId,
                body.AdvisorPlatformUserId, body.TaxAnalystStaffUserIds ?? [], ct);
            return TypedResults.Created($"/api/v1/micro-teams/{created.Id}", MicroTeamDto.From(created));
        }).AddEndpointFilter<IdempotencyFilter>();

        micro.MapPatch("/{id:guid}", async (Guid id, UpdateMicroTeamRequest body, OrganizationService org, ClaimsPrincipal user,
            HttpRequest request, HttpResponse response, CancellationToken ct) =>
        {
            var version = request.IfMatchVersion();
            if (body.IsActive == true) throw HubException.Validation("Un micro team disattivato non si riattiva: creane uno nuovo.");
            if (body.IsActive == false)
            {
                if (body.Name is not null) throw HubException.Validation("La disattivazione si registra da sola, senza altre modifiche.");
                return Single(response, await org.DeactivateMicroTeamAsync(user.StaffId(), id, version, ct), MicroTeamDto.From);
            }
            if (body.Name is null) throw HubException.Validation("Nessuna modifica indicata.");
            return Single(response, await org.RenameMicroTeamAsync(user.StaffId(), id, version, body.Name, ct), MicroTeamDto.From);
        });

        micro.MapPut("/{id:guid}/members", async (Guid id, SetMicroTeamMembersRequest body, OrganizationService org, ClaimsPrincipal user,
            HttpRequest request, HttpResponse response, CancellationToken ct) =>
            Single(response, await org.SetTaxAnalystsAsync(user.StaffId(), id, request.IfMatchVersion(), body.TaxAnalystStaffUserIds ?? [], ct), MicroTeamDto.From));
    }

    private static Ok<TDto> Single<TEntity, TDto>(HttpResponse response, TEntity entity, Func<TEntity, TDto> map) where TEntity : IVersioned
    {
        response.SetETag(entity);
        return TypedResults.Ok(map(entity));
    }
}

// ---- Requests ----
public sealed record CreateStaffRequest(string? Email, string? DisplayName, bool IsSuperAdmin = false);
public sealed record UpdateStaffRequest(string? DisplayName, bool? IsSuperAdmin, bool? IsActive, bool? HasLeft);
public sealed record CreateTeamRequest(string? Name, TeamKind Kind = TeamKind.Custom);
public sealed record UpdateTeamRequest(string? Name, bool? IsActive);
public sealed record SetMembersRequest(Guid[]? StaffUserIds);
public sealed record CreateMicroTeamRequest(string? Name, Guid AdvisorStaffUserId, int AdvisorPlatformUserId, Guid[]? TaxAnalystStaffUserIds);
public sealed record UpdateMicroTeamRequest(string? Name, bool? IsActive);
public sealed record SetMicroTeamMembersRequest(Guid[]? TaxAnalystStaffUserIds);

// ---- Responses ----
public sealed record StaffDto(Guid Id, string Email, string DisplayName, bool IsActive, bool IsSuperAdmin,
    DateTimeOffset? LeftAt, DateTimeOffset? LastLoginAt, int Version)
{
    public static StaffDto From(StaffUser s) => new(s.Id, s.Email, s.DisplayName, s.IsActive, s.IsSuperAdmin, s.LeftAt, s.LastLoginAt, s.Version);
}

public sealed record TeamDto(Guid Id, string Name, TeamKind Kind, bool IsActive, IReadOnlyList<Guid> MemberStaffUserIds, int Version)
{
    public static TeamDto From(Team t) => new(t.Id, t.Name, t.Kind, t.IsActive, t.CurrentMemberIds.ToList(), t.Version);
}

public sealed record MicroTeamDto(Guid Id, string Name, Guid AdvisorStaffUserId, int AdvisorPlatformUserId, bool IsActive,
    IReadOnlyList<Guid> TaxAnalystStaffUserIds, int Version)
{
    public static MicroTeamDto From(MicroTeam t) =>
        new(t.Id, t.Name, t.AdvisorStaffUserId, t.AdvisorPlatformUserId, t.IsActive, t.CurrentTaxAnalystIds.ToList(), t.Version);
}
