using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using Microsoft.Extensions.Caching.Memory;

namespace ConsulensHub.Api.Infrastructure;

/// <summary>
/// Granular permissions on endpoints (REQ-ORG-004). Permissions are read at most once a minute per person,
/// like the "still active" check: a change takes effect within a minute.
/// </summary>
public static class PermissionFilter
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);

    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var granted = await GetPermissionsAsync(http, http.User.StaffId());
            if (!granted.Contains(permission))
            {
                var label = Permissions.All.Single(p => p.Code == permission).Label.ToLowerInvariant();
                throw HubException.Forbidden($"Non hai il permesso di {label}.");
            }
            return await next(context);
        });

    /// <summary>Reading stays open (lists are needed everywhere, e.g. mentions); changes need the permission.</summary>
    public static TBuilder RequirePermissionForChanges<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
                && !(await GetPermissionsAsync(http, http.User.StaffId())).Contains(permission))
            {
                var label = Permissions.All.Single(p => p.Code == permission).Label.ToLowerInvariant();
                throw HubException.Forbidden($"Non hai il permesso di {label}.");
            }
            return await next(context);
        });

    public static async Task<IReadOnlySet<string>> GetPermissionsAsync(HttpContext http, Guid staffId)
    {
        var cache = http.RequestServices.GetRequiredService<IMemoryCache>();
        return (await cache.GetOrCreateAsync($"staff-permissions:{staffId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDuration;
            return await http.RequestServices.GetRequiredService<AccessService>().GetPermissionsAsync(staffId, http.RequestAborted);
        }))!;
    }

    /// <summary>After a change to roles: the person making it sees the effect at once (others within a minute).</summary>
    public static void Forget(HttpContext http, Guid staffId) =>
        http.RequestServices.GetRequiredService<IMemoryCache>().Remove($"staff-permissions:{staffId}");
}
