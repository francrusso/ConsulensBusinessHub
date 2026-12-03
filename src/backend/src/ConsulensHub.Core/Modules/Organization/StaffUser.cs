namespace ConsulensHub.Core.Modules.Organization;

/// <summary>
/// A member of Consulens staff who can use the Hub (docs/DATABASE_SCHEMA.md §B.1).
/// Never deleted: people who leave are marked with <see cref="LeftAt"/> and keep their history (D-077).
/// </summary>
public sealed class StaffUser
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>Google account id ("sub" claim), linked at first login. Stable even if the email changes.</summary>
    public string? GoogleSubject { get; private set; }

    /// <summary>Lower-case Google Workspace email.</summary>
    public string Email { get; private set; } = "";

    public string DisplayName { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    public bool IsSuperAdmin { get; private set; }
    public DateTimeOffset? LeftAt { get; private set; }
    public DateTimeOffset? LastLoginAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public byte[] RowVersion { get; private set; } = [];

    private StaffUser() { }

    public static StaffUser Create(string email, string displayName, bool isSuperAdmin = false) => new()
    {
        Email = NormalizeEmail(email),
        DisplayName = displayName.Trim(),
        IsSuperAdmin = isSuperAdmin,
    };

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    internal void RecordLogin(string googleSubject, string displayName, DateTimeOffset now)
    {
        GoogleSubject ??= googleSubject;
        if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
        LastLoginAt = now;
        UpdatedAt = now;
    }

    public void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        UpdatedAt = now;
    }

    public void MarkAsLeft(DateTimeOffset now)
    {
        IsActive = false;
        LeftAt = now;
        UpdatedAt = now;
    }
}
