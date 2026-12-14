using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;

namespace ConsulensHub.Api.Organization;

/// <summary>Roles and permissions (REQ-ORG-004, 005): everyone can see them, only a Super Administrator changes them.</summary>
public static class RoleEndpoints
{
    public static void MapRoleEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/permissions", () => TypedResults.Ok(Permissions.All));

        api.MapGet("/roles", async (AccessService access, CancellationToken ct) => TypedResults.Ok(await access.ListRolesAsync(ct)));

        api.MapPut("/roles/{id:guid}/permissions", async (Guid id, SetPermissionsRequest body, AccessService access, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var role = await access.SetRolePermissionsAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Permissions ?? [], ct);
            PermissionFilter.Forget(http, user.StaffId());
            http.Response.Headers.ETag = Versioning.ETagOf(role.Version);
            return TypedResults.Ok(role);
        });
    }
}

public sealed record SetPermissionsRequest(IReadOnlyCollection<string>? Permissions);
