using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.Organization;

public sealed class StaffDirectoryTests
{
    private const string Domain = "consulens.test";
    private readonly HubDbContext _db = new(new DbContextOptionsBuilder<HubDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));

    private StaffDirectory Directory(string? bootstrap = null) => new(_db, new AuditTrail(_db, _clock),
        Options.Create(new StaffAccessOptions { AllowedDomains = [Domain], BootstrapSuperAdminEmail = bootstrap }),
        _clock, NullLogger<StaffDirectory>.Instance);

    private static GoogleIdentity Google(string email, string sub = "sub-1", bool verified = true, string? hd = Domain) =>
        new(sub, email, verified, hd, "Mario Rossi");

    private async Task<StaffUser> AddStaff(string email)
    {
        var staff = StaffUser.Create(email, "Mario Rossi");
        _db.StaffUsers.Add(staff);
        await _db.SaveChangesAsync();
        return staff;
    }

    [Fact]
    public async Task Enabled_staff_of_the_company_domain_can_sign_in_and_google_account_is_linked()
    {
        await AddStaff($"mario@{Domain}");

        var decision = await Directory().SignInAsync(Google($"Mario@{Domain}"));

        Assert.Equal(SignInOutcome.Allowed, decision.Outcome);
        Assert.Equal("sub-1", decision.Staff!.GoogleSubject);
        Assert.Equal(_clock.GetUtcNow(), decision.Staff.LastLoginAt);
    }

    [Theory]
    [InlineData("mario@gmail.com", null)]            // personal account
    [InlineData("mario@altro.it", "altro.it")]        // other Workspace
    [InlineData("mario@consulens.test", null)]       // company address without Workspace "hd" claim
    public async Task Accounts_outside_the_company_workspace_are_refused(string email, string? hd)
    {
        await AddStaff(email);

        var decision = await Directory().SignInAsync(Google(email, hd: hd));

        Assert.Equal(SignInOutcome.DomainNotAllowed, decision.Outcome);
    }

    [Fact]
    public async Task Unverified_email_is_refused()
    {
        await AddStaff($"mario@{Domain}");

        var decision = await Directory().SignInAsync(Google($"mario@{Domain}", verified: false));

        Assert.Equal(SignInOutcome.EmailNotVerified, decision.Outcome);
    }

    [Fact]
    public async Task Company_account_not_enabled_in_the_hub_is_refused()
    {
        var decision = await Directory().SignInAsync(Google($"nuovo@{Domain}"));

        Assert.Equal(SignInOutcome.NotEnabled, decision.Outcome);
        Assert.Empty(_db.StaffUsers);
    }

    [Fact]
    public async Task Deactivated_or_departed_staff_is_refused()
    {
        var staff = await AddStaff($"mario@{Domain}");
        staff.MarkAsLeft(_clock.GetUtcNow());
        await _db.SaveChangesAsync();

        var decision = await Directory().SignInAsync(Google($"mario@{Domain}"));

        Assert.Equal(SignInOutcome.Disabled, decision.Outcome);
    }

    [Fact]
    public async Task A_different_google_account_with_the_same_email_is_refused()
    {
        await AddStaff($"mario@{Domain}");
        await Directory().SignInAsync(Google($"mario@{Domain}", sub: "sub-1"));

        var decision = await Directory().SignInAsync(Google($"mario@{Domain}", sub: "sub-2"));

        Assert.Equal(SignInOutcome.AccountMismatch, decision.Outcome);
    }

    [Fact]
    public async Task First_super_admin_is_created_from_configuration_only_once()
    {
        var first = await Directory(bootstrap: $"admin@{Domain}").SignInAsync(Google($"admin@{Domain}"));
        Assert.Equal(SignInOutcome.Allowed, first.Outcome);
        Assert.True(first.Staff!.IsSuperAdmin);

        // Once a Super Administrator exists, the setting no longer creates accounts.
        var second = await Directory(bootstrap: $"altro@{Domain}").SignInAsync(Google($"altro@{Domain}", sub: "sub-2"));
        Assert.Equal(SignInOutcome.NotEnabled, second.Outcome);
        Assert.Single(_db.StaffUsers);
    }
}
