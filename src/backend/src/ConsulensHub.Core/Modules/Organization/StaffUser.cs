using ConsulensHub.Core.Common;

namespace ConsulensHub.Core.Modules.Organization;

/// <summary>
/// A member of Consulens staff who can use the Hub (docs/DATABASE_SCHEMA.md §B.1).
/// Never deleted: people who leave are marked with <see cref="LeftAt"/> and keep their history (D-077).
/// </summary>
public sealed class StaffUser : IVersioned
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
    public int Version { get; private set; } = 1;

    private StaffUser() { }

    public static StaffUser Create(string email, string displayName, bool isSuperAdmin = false)
    {
        var normalized = NormalizeEmail(email);
        if (!normalized.Contains('@') || normalized.StartsWith('@') || normalized.EndsWith('@'))
            throw HubException.Validation("Indirizzo email non valido.");
        if (string.IsNullOrWhiteSpace(displayName))
            throw HubException.Validation("Il nome è obbligatorio.");
        return new StaffUser { Email = normalized, DisplayName = displayName.Trim(), IsSuperAdmin = isSuperAdmin };
    }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>Snapshot for the audit log.</summary>
    public object AuditView() => new { Email, DisplayName, IsActive, IsSuperAdmin, LeftAt };

    internal void RecordLogin(string googleSubject, string displayName, DateTimeOffset now)
    {
        GoogleSubject ??= googleSubject;
        if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
        LastLoginAt = now;
        UpdatedAt = now;
    }

    internal void Rename(string displayName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(displayName)) throw HubException.Validation("Il nome è obbligatorio.");
        DisplayName = displayName.Trim();
        Touch(now);
    }

    internal void SetSuperAdmin(bool value, DateTimeOffset now)
    {
        IsSuperAdmin = value;
        Touch(now);
    }

    internal void Activate(DateTimeOffset now)
    {
        if (LeftAt is not null) throw HubException.Conflict("La persona è uscita dall'azienda: non può essere riattivata.");
        IsActive = true;
        Touch(now);
    }

    internal void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        Touch(now);
    }

    internal void MarkAsLeft(DateTimeOffset now)
    {
        IsActive = false;
        LeftAt = now;
        Touch(now);
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Version++;
    }
}
