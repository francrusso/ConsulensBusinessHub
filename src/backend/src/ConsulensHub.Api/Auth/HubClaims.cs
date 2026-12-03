namespace ConsulensHub.Api.Auth;

/// <summary>Claims stored in the Hub session cookie. Only identifiers: authorization data is read from the database.</summary>
public static class HubClaims
{
    public const string StaffId = "hub:staff_id";
    public const string Email = "hub:email";
    public const string DisplayName = "hub:name";
    public const string SignedInAt = "hub:signed_in_at";
}
