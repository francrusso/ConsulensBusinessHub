using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Customers;

namespace ConsulensHub.Api.Customers;

/// <summary>
/// Customers read from the Platform views (REQ-CLI-001…004, D-079). Read-only: the Platform stays the source.
/// Opening the card or the tax profile is recorded in the access log (REQ-CLI-009).
/// </summary>
public static class CustomerEndpoints
{
    public static void MapCustomerEndpoints(this RouteGroupBuilder api)
    {
        var customers = api.MapGroup("/customers").RequirePermission(Permissions.CustomersRead);

        customers.MapGet("", async (string? q, string? filter, string? cursor, int? limit, CustomerDirectory directory, CancellationToken ct) =>
        {
            var parsedFilter = ParseFilter(filter);
            int? before = null;
            if (!string.IsNullOrEmpty(cursor))
            {
                if (!int.TryParse(cursor, out var c)) throw HubException.Validation("Cursore non valido.");
                before = c;
            }
            return TypedResults.Ok(await directory.ListAsync(q, parsedFilter, before, limit ?? 50, ct));
        });

        customers.MapGet("/summary", async (CustomerDirectory directory, CancellationToken ct) =>
            TypedResults.Ok(await directory.GetSummaryAsync(ct)));

        // Opening the card re-reads the customer from the Platform first (at most once a minute, D-157); on failure it shows the copy.
        customers.MapGet("/{id:int}", async (int id, CustomerDirectory directory, PlatformCopyRefresher refresher, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await refresher.TryRefreshAsync(id, ct);
            return TypedResults.Ok(await directory.GetHeaderAsync(user.StaffId(), id, ct));
        });

        customers.MapGet("/{id:int}/links", async (int id, CustomerLinks links, CancellationToken ct) =>
            TypedResults.Ok(await links.GetAsync(id, ct)));

        customers.MapGet("/{id:int}/tax-profile", async (int id, CustomerDirectory directory, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await directory.GetTaxProfileAsync(user.StaffId(), id, ct)))
            .RequirePermission(Permissions.CustomersTaxProfile);
    }

    private static CustomerFilter ParseFilter(string? filter) => filter switch
    {
        null or "" or "all" => CustomerFilter.All,
        "active" => CustomerFilter.Active,
        "disabled" => CustomerFilter.Disabled,
        "unassigned" => CustomerFilter.Unassigned,
        _ => throw HubException.Validation("Filtro non valido: usa all, active, disabled o unassigned."),
    };
}
