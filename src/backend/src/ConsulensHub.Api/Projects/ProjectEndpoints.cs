using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Projects;

namespace ConsulensHub.Api.Projects;

/// <summary>Spaces and projects (API_SPECIFICATION "Progetti (base Fase 5)", REQ-PRJ-001…004). Tasks of a project: /tasks?projectId=.</summary>
public static class ProjectEndpoints
{
    public static void MapProjectEndpoints(this RouteGroupBuilder api)
    {
        var spaces = api.MapGroup("/spaces").RequirePermission(Permissions.ProjectsRead);
        spaces.MapGet("", async (ProjectService service, CancellationToken ct) => TypedResults.Ok(await service.SpacesAsync(ct)));
        spaces.MapPost("", async (SpaceRequest body, ProjectService service, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await service.CreateSpaceAsync(user.StaffId(), body.Name ?? "", body.TeamId, body.Color, body.Members, ct)))
            .RequirePermission(Permissions.ProjectsManage).AddEndpointFilter<IdempotencyFilter>();
        spaces.MapPatch("/{id:guid}", async (Guid id, SpaceRequest body, ProjectService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            var space = await service.UpdateSpaceAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Name, body.Color, body.IsArchived, null, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(space.Version);
            return TypedResults.Ok(space);
        }).RequirePermission(Permissions.ProjectsManage);
        spaces.MapPut("/{id:guid}/members", async (Guid id, IReadOnlyCollection<Guid> body, ProjectService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.UpdateSpaceAsync(user.StaffId(), id, null, null, null, null, body, ct))).RequirePermission(Permissions.ProjectsManage);

        var projects = api.MapGroup("/projects").RequirePermission(Permissions.ProjectsRead);
        projects.MapGet("", async (Guid? spaceId, ProjectState? status, ProjectService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListAsync(spaceId, status, ct)));
        projects.MapGet("/{id:long}", async (long id, ProjectService service, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.GetAsync(id, ct)));
        projects.MapPost("", async (ProjectRequest body, ProjectService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                if (body.SpaceId is not { } spaceId) throw HubException.Validation("Indica lo spazio del progetto.");
                return Versioned(http, await service.CreateAsync(user.StaffId(), new NewProject(spaceId, body.Name ?? "", body.Description,
                    body.OwnerStaffUserId, body.StartDate, body.DueDate), ct));
            })
            .RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
        projects.MapPatch("/{id:long}", async (long id, ProjectRequest body, ProjectService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => Versioned(http, await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), new ProjectChange(body.Name,
                body.Description, body.ClearDescription == true, body.OwnerStaffUserId, body.ChangeOwner == true, body.StartDate, body.DueDate,
                body.ChangeDates == true, body.Status, body.SpaceId), ct)))
            .RequirePermission(Permissions.ProjectsWrite);
        projects.MapPut("/{id:long}/statuses", async (long id, StatusesRequest body, ProjectService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => Versioned(http, await service.SetStatusesAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Statuses ?? [],
                body.Moves, ct)))
            .RequirePermission(Permissions.ProjectsWrite);
    }

    private static ProjectDetail Versioned(HttpContext http, ProjectDetail detail)
    {
        http.Response.Headers.ETag = Versioning.ETagOf(detail.Project.Version);
        return detail;
    }
}

public sealed record SpaceRequest(string? Name, Guid? TeamId, string? Color, bool? IsArchived, IReadOnlyCollection<Guid>? Members);
public sealed record ProjectRequest(Guid? SpaceId, string? Name, string? Description, bool? ClearDescription, Guid? OwnerStaffUserId, bool? ChangeOwner,
    DateOnly? StartDate, DateOnly? DueDate, bool? ChangeDates, ProjectState? Status);
public sealed record StatusesRequest(IReadOnlyList<ProjectStatusInput>? Statuses, IReadOnlyDictionary<Guid, int>? Moves);
