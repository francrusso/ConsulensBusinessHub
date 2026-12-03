namespace ConsulensHub.Api.Auth;

/// <summary>Claims stored in the Hub session cookie. Only identifiers: authorization data is read from the database.</summary>
public static class HubClaims
{
    public const string StaffId = "hub:staff_id";
    public const string Email = "hub:email";
    public const string DisplayName = "hub:name";
    public const string SignedInAt = "hub:signed_in_at";
}

public static class HubClaimsPrincipalExtensions
{
    /// <summary>The signed-in staff member. Endpoints under /api/v1 require authentication, so it is always present there.</summary>
    public static Guid StaffId(this System.Security.Claims.ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(HubClaims.StaffId)?.Value, out var id)
            ? id
            : throw new InvalidOperationException("Sessione senza identificativo del personale.");
}
