using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Search;

namespace ConsulensHub.Api.Customers;

/// <summary>Global search (REQ-HUB-002): results grouped by type, from the local index.</summary>
public static class SearchEndpoints
{
    public static void MapSearchEndpoints(this RouteGroupBuilder api) =>
        api.MapGet("/search", async (string? q, string? types, int? limit, SearchService search, HttpContext http, CancellationToken ct) =>
        {
            var set = string.IsNullOrWhiteSpace(types)
                ? null
                : types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
            var permissions = await PermissionFilter.GetPermissionsAsync(http, http.User.StaffId());
            return TypedResults.Ok(await search.SearchAsync(q, set, limit ?? 8, permissions.Contains(Permissions.CasesRead), ct,
                permissions.Contains(Permissions.CrmRead)));
        }).RequirePermission(Permissions.CustomersRead);
}
