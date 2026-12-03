using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.Organization;

public sealed class OrganizationServiceTests
{
    private readonly HubDbContext _db = new(new DbContextOptionsBuilder<HubDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
    private readonly OrganizationService _org;
    private readonly StaffUser _admin;

    public OrganizationServiceTests()
    {
        _org = new OrganizationService(_db, new AuditTrail(_db, _clock), _clock);
        _admin = StaffUser.Create("admin@consulens.test", "Anna Admin", isSuperAdmin: true);
        _db.StaffUsers.Add(_admin);
        _db.SaveChanges();
    }

    private Task<StaffUser> Staff(string email) => _org.CreateStaffAsync(_admin.Id, email, "Persona Prova", false, default);

    private static async Task<HubErrorKind> Refused(Func<Task> action) => (await Assert.ThrowsAsync<HubException>(action)).Kind;

    // ---------- Staff ----------

    [Fact]
    public async Task Creating_staff_is_audited_in_the_same_save()
    {
        var staff = await Staff("Sara@Consulens.test");

        Assert.Equal("sara@consulens.test", staff.Email);
        var entry = await _db.AuditLog.SingleAsync();
        Assert.Equal(("staff.created", _admin.Id, staff.Id.ToString()), (entry.Action, entry.StaffUserId, entry.EntityId));
    }

    [Fact]
    public async Task Duplicate_email_is_a_conflict()
    {
        await Staff("sara@consulens.test");

        Assert.Equal(HubErrorKind.Conflict, await Refused(() => Staff("SARA@consulens.test")));
    }

    [Fact]
    public async Task Only_a_super_admin_grants_super_admin()
    {
        var staff = await Staff("sara@consulens.test");
        var other = await Staff("luca@consulens.test");

        Assert.Equal(HubErrorKind.Forbidden, await Refused(() =>
            _org.UpdateStaffAsync(staff.Id, other.Id, other.Version, null, isSuperAdmin: true, null, default)));
        Assert.Equal(HubErrorKind.Forbidden, await Refused(() =>
            _org.CreateStaffAsync(staff.Id, "nuovo@consulens.test", "Nuovo", isSuperAdmin: true, default)));
    }

    [Fact]
    public async Task The_last_super_admin_cannot_be_removed_or_deactivated()
    {
        Assert.Equal(HubErrorKind.Conflict, await Refused(() =>
            _org.UpdateStaffAsync(_admin.Id, _admin.Id, _admin.Version, null, isSuperAdmin: false, null, default)));
        Assert.Equal(HubErrorKind.Conflict, await Refused(() =>
            _org.UpdateStaffAsync(_admin.Id, _admin.Id, _admin.Version, null, null, isActive: false, default)));
    }

    [Fact]
    public async Task Editing_an_old_version_is_refused()
    {
        var staff = await Staff("sara@consulens.test");
        var seen = staff.Version;
        await _org.UpdateStaffAsync(_admin.Id, staff.Id, seen, "Sara Ricci", null, null, default);

        Assert.Equal(HubErrorKind.PreconditionFailed, await Refused(() =>
            _org.UpdateStaffAsync(_admin.Id, staff.Id, seen, "Altro nome", null, null, default)));
        Assert.Equal(HubErrorKind.PreconditionRequired, await Refused(() =>
            _org.UpdateStaffAsync(_admin.Id, staff.Id, null, "Altro nome", null, null, default)));
    }

    [Fact]
    public async Task Leaving_ends_team_memberships_and_keeps_history()
    {
        var staff = await Staff("sara@consulens.test");
        var team = await _org.CreateTeamAsync(_admin.Id, "Operativo", TeamKind.Operational, default);
        await _org.SetTeamMembersAsync(_admin.Id, team.Id, team.Version, [staff.Id], default);

        var left = await _org.MarkStaffAsLeftAsync(_admin.Id, staff.Id, staff.Version, default);

        Assert.False(left.IsActive);
        Assert.NotNull(left.LeftAt);
        Assert.Empty(team.CurrentMemberIds);
        Assert.Single(team.Memberships, m => m.StaffUserId == staff.Id && m.ToDate != null);
        Assert.Equal(HubErrorKind.Conflict, await Refused(() =>
            _org.UpdateStaffAsync(_admin.Id, staff.Id, left.Version, null, null, isActive: true, default)));
    }

    // ---------- Teams ----------

    [Fact]
    public async Task Team_members_must_be_active_staff()
    {
        var team = await _org.CreateTeamAsync(_admin.Id, "Vendite", TeamKind.Sales, default);

        Assert.Equal(HubErrorKind.Validation, await Refused(() =>
            _org.SetTeamMembersAsync(_admin.Id, team.Id, team.Version, [Guid.NewGuid()], default)));
    }

    [Fact]
    public async Task Team_names_are_unique()
    {
        await _org.CreateTeamAsync(_admin.Id, "Vendite", TeamKind.Sales, default);

        Assert.Equal(HubErrorKind.Conflict, await Refused(() => _org.CreateTeamAsync(_admin.Id, " Vendite ", TeamKind.Custom, default)));
    }

    // ---------- Micro teams ----------

    private async Task<(MicroTeam Team, StaffUser Advisor, StaffUser Analyst)> MicroTeamAsync()
    {
        var advisor = await Staff("commercialista@consulens.test");
        var analyst = await Staff("analista@consulens.test");
        var team = await _org.CreateMicroTeamAsync(_admin.Id, "Team Conti", advisor.Id, 567, [analyst.Id], default);
        return (team, advisor, analyst);
    }

    [Fact]
    public async Task Creating_a_micro_team_queues_its_composition_for_the_platform()
    {
        var (team, _, analyst) = await MicroTeamAsync();

        var message = await _db.PlatformSyncOutbox.SingleAsync();
        Assert.Equal("MicroTeamChanged", message.Kind);
        Assert.Equal($"microteam:{team.Id}:v{team.Version}", message.IdempotencyKey);
        using var payload = JsonDocument.Parse(message.PayloadJson);
        Assert.Equal(567, payload.RootElement.GetProperty("advisorId").GetInt32());
        Assert.Equal(analyst.Email, payload.RootElement.GetProperty("memberEmails")[0].GetString());
    }

    [Fact]
    public async Task A_commercialista_leads_only_one_active_micro_team()
    {
        var (_, advisor, _) = await MicroTeamAsync();

        Assert.Equal(HubErrorKind.Conflict, await Refused(() =>
            _org.CreateMicroTeamAsync(_admin.Id, "Secondo", advisor.Id, 999, [], default)));
    }

    [Fact]
    public async Task The_commercialista_cannot_also_be_tax_analyst()
    {
        var (team, advisor, _) = await MicroTeamAsync();

        Assert.Equal(HubErrorKind.Validation, await Refused(() =>
            _org.SetTaxAnalystsAsync(_admin.Id, team.Id, team.Version, [advisor.Id], default)));
    }

    [Fact]
    public async Task Removing_a_tax_analyst_sends_a_priority_revocation()
    {
        var (team, _, analyst) = await MicroTeamAsync();

        await _org.SetTaxAnalystsAsync(_admin.Id, team.Id, team.Version, [], default);

        var revocation = await _db.PlatformSyncOutbox.SingleAsync(m => m.Kind == "MicroTeamMemberRevoked");
        Assert.True(revocation.Priority > 0);
        Assert.Contains(analyst.Email, revocation.PayloadJson);
        Assert.Equal(2, await _db.PlatformSyncOutbox.CountAsync(m => m.Kind == "MicroTeamChanged"));
    }

    [Fact]
    public async Task Setting_the_same_members_again_changes_nothing()
    {
        var (team, _, analyst) = await MicroTeamAsync();
        var version = team.Version;

        await _org.SetTaxAnalystsAsync(_admin.Id, team.Id, version, [analyst.Id], default);

        Assert.Equal(version, team.Version);
        Assert.Equal(1, await _db.PlatformSyncOutbox.CountAsync());
    }

    [Fact]
    public async Task Deactivating_a_tax_analyst_revokes_platform_access()
    {
        var (team, _, analyst) = await MicroTeamAsync();

        await _org.UpdateStaffAsync(_admin.Id, analyst.Id, analyst.Version, null, null, isActive: false, default);

        Assert.Empty(team.CurrentTaxAnalystIds);
        Assert.True(await _db.PlatformSyncOutbox.AnyAsync(m => m.Kind == "MicroTeamMemberRevoked" && m.Priority > 0));
    }

    [Fact]
    public async Task The_commercialista_of_an_active_micro_team_cannot_leave_before_reassignment()
    {
        var (team, advisor, _) = await MicroTeamAsync();

        Assert.Equal(HubErrorKind.Conflict, await Refused(() =>
            _org.MarkStaffAsLeftAsync(_admin.Id, advisor.Id, advisor.Version, default)));

        await _org.DeactivateMicroTeamAsync(_admin.Id, team.Id, team.Version, default);
        var left = await _org.MarkStaffAsLeftAsync(_admin.Id, advisor.Id, advisor.Version, default);
        Assert.NotNull(left.LeftAt);
    }
}
