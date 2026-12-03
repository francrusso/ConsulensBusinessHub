using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Organization;

/// <summary>Identity data received from Google after a successful sign-in.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool EmailVerified, string? HostedDomain, string DisplayName);

public enum SignInOutcome
{
    Allowed,
    DomainNotAllowed,
    EmailNotVerified,
    NotEnabled,
    Disabled,
    AccountMismatch,
}

public sealed record SignInDecision(SignInOutcome Outcome, StaffUser? Staff = null);

/// <summary>Decides who may use the Hub (REQ-ORG-001, D-023).</summary>
public sealed class StaffDirectory(HubDbContext db, AuditTrail audit, IOptions<StaffAccessOptions> options, TimeProvider clock, ILogger<StaffDirectory> logger)
{
    public async Task<SignInDecision> SignInAsync(GoogleIdentity identity, CancellationToken ct = default)
    {
        var email = StaffUser.NormalizeEmail(identity.Email);
        var domain = email[(email.LastIndexOf('@') + 1)..];
        var allowed = options.Value.AllowedDomains.Select(d => d.Trim().ToLowerInvariant()).ToHashSet();

        // The "hd" claim is set by Google only for Workspace accounts: it must match the email domain and the allow list.
        if (!allowed.Contains(domain) || !string.Equals(identity.HostedDomain, domain, StringComparison.OrdinalIgnoreCase))
            return Reject(SignInOutcome.DomainNotAllowed, email);
        if (!identity.EmailVerified)
            return Reject(SignInOutcome.EmailNotVerified, email);

        var staff = await db.StaffUsers.SingleOrDefaultAsync(s => s.Email == email, ct)
                    ?? await TryBootstrapSuperAdminAsync(email, identity.DisplayName, ct);
        if (staff is null)
            return Reject(SignInOutcome.NotEnabled, email);
        if (!staff.IsActive)
            return Reject(SignInOutcome.Disabled, email);
        if (staff.GoogleSubject is not null && staff.GoogleSubject != identity.Subject)
            return Reject(SignInOutcome.AccountMismatch, email);

        staff.RecordLogin(identity.Subject, identity.DisplayName, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Staff sign-in allowed for {StaffId}", staff.Id);
        return new SignInDecision(SignInOutcome.Allowed, staff);
    }

    /// <summary>Active staff member for an authenticated session, or null if disabled/left/removed.</summary>
    public Task<StaffUser?> FindActiveAsync(Guid staffId, CancellationToken ct = default) =>
        db.StaffUsers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == staffId && s.IsActive, ct);

    private async Task<StaffUser?> TryBootstrapSuperAdminAsync(string email, string displayName, CancellationToken ct)
    {
        var bootstrap = options.Value.BootstrapSuperAdminEmail;
        if (string.IsNullOrWhiteSpace(bootstrap) || StaffUser.NormalizeEmail(bootstrap) != email)
            return null;
        if (await db.StaffUsers.AnyAsync(s => s.IsSuperAdmin, ct))
            return null;

        var staff = StaffUser.Create(email, displayName, isSuperAdmin: true);
        db.StaffUsers.Add(staff);
        audit.Record(null, "staff.bootstrap_super_admin", "StaffUser", staff.Id, after: staff.AuditView());
        logger.LogWarning("First Super Administrator created from StaffAccess:BootstrapSuperAdminEmail");
        return staff;
    }

    private SignInDecision Reject(SignInOutcome outcome, string email)
    {
        // Do not log the full address (docs/SECURITY.md §8): domain only.
        logger.LogWarning("Staff sign-in refused ({Outcome}) for domain {Domain}", outcome, email[(email.LastIndexOf('@') + 1)..]);
        return new SignInDecision(outcome);
    }
}
