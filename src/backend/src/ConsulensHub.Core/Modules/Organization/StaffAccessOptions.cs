namespace ConsulensHub.Core.Modules.Organization;

/// <summary>Configuration section "StaffAccess" (docs/SECURITY.md §2).</summary>
public sealed class StaffAccessOptions
{
    public const string SectionName = "StaffAccess";

    /// <summary>Google Workspace domains allowed to sign in (e.g. "consulens.online"). Empty = nobody can sign in.</summary>
    public string[] AllowedDomains { get; set; } = [];

    /// <summary>
    /// Email of the first Super Administrator. Used only while no Super Administrator exists:
    /// at first login this person is created as Super Administrator; afterwards the setting is ignored.
    /// </summary>
    public string? BootstrapSuperAdminEmail { get; set; }
}
