using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Organization;

/// <summary>
/// Staff, teams and micro teams (REQ-ORG-001…005). Every change is audited in the same transaction (D-025);
/// micro team changes are queued for the Platform in the same transaction (D-022).
/// Permissions are open to all active staff (D-024); only Super Administrators grant the Super Administrator role.
/// </summary>
public sealed class OrganizationService(HubDbContext db, AuditTrail audit, TimeProvider clock)
{
    // ---------- Staff ----------

    public Task<List<StaffUser>> ListStaffAsync(CancellationToken ct) =>
        db.StaffUsers.AsNoTracking().OrderBy(s => s.DisplayName).ToListAsync(ct);

    public async Task<StaffUser> GetStaffAsync(Guid id, CancellationToken ct) =>
        await db.StaffUsers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw HubException.NotFound("Utente");

    public async Task<StaffUser> CreateStaffAsync(Guid actorId, string email, string displayName, bool isSuperAdmin, CancellationToken ct)
    {
        if (isSuperAdmin) await EnsureSuperAdminAsync(actorId, ct);
        var staff = StaffUser.Create(email, displayName, isSuperAdmin);
        if (await db.StaffUsers.AnyAsync(s => s.Email == staff.Email, ct))
            throw HubException.Conflict("Esiste già un utente con questa email.");

        db.StaffUsers.Add(staff);
        audit.Record(actorId, "staff.created", "StaffUser", staff.Id, after: staff.AuditView());
        await SaveAsync(ct);
        return staff;
    }

    public async Task<StaffUser> UpdateStaffAsync(Guid actorId, Guid id, int? expectedVersion,
        string? displayName, bool? isSuperAdmin, bool? isActive, CancellationToken ct)
    {
        var staff = await db.StaffUsers.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw HubException.NotFound("Utente");
        VersionCheck.Ensure(staff, expectedVersion);
        var before = staff.AuditView();
        var now = clock.GetUtcNow();

        if (displayName is not null && displayName != staff.DisplayName) staff.Rename(displayName, now);
        if (isSuperAdmin is { } admin && admin != staff.IsSuperAdmin)
        {
            await EnsureSuperAdminAsync(actorId, ct);
            if (!admin) await EnsureAnotherSuperAdminAsync(staff.Id, ct);
            staff.SetSuperAdmin(admin, now);
        }
        if (isActive is { } active && active != staff.IsActive)
        {
            if (active) staff.Activate(now);
            else
            {
                await EnsureCanLoseAccessAsync(staff, ct);
                staff.Deactivate(now);
                await RequestGmailRevokeAsync(staff.Id, now, ct);
                await RevokeMicroTeamMembershipsAsync(staff, now, ct);
            }
        }

        audit.Record(actorId, "staff.updated", "StaffUser", staff.Id, before, staff.AuditView());
        await SaveAsync(ct);
        return staff;
    }

    /// <summary>Their Gmail consent for email 1:1 is never used again; the Worker revokes it at Google and deletes it (SECURITY §13.4).</summary>
    private async Task RequestGmailRevokeAsync(Guid staffId, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.Set<Email.StaffGmailGrant>().SingleOrDefaultAsync(g => g.StaffUserId == staffId, ct) is { } grant) grant.RequestRevoke(now);
    }

    /// <summary>
    /// The person left the company (D-077): access revoked, team and micro team memberships ended,
    /// all data and history kept and still attributed to them.
    /// </summary>
    public async Task<StaffUser> MarkStaffAsLeftAsync(Guid actorId, Guid id, int? expectedVersion, CancellationToken ct)
    {
        var staff = await db.StaffUsers.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw HubException.NotFound("Utente");
        VersionCheck.Ensure(staff, expectedVersion);
        if (staff.LeftAt is not null) throw HubException.Conflict("La persona risulta già uscita.");
        await EnsureCanLoseAccessAsync(staff, ct);

        var before = staff.AuditView();
        var now = clock.GetUtcNow();
        staff.MarkAsLeft(now);
        await RequestGmailRevokeAsync(staff.Id, now, ct);
        foreach (var team in await db.Teams.Include(t => t.Memberships)
                     .Where(t => t.Memberships.Any(m => m.StaffUserId == id && m.ToDate == null)).ToListAsync(ct))
            team.EndMembership(id, now);
        await RevokeMicroTeamMembershipsAsync(staff, now, ct);

        audit.Record(actorId, "staff.left", "StaffUser", staff.Id, before, staff.AuditView());
        await SaveAsync(ct);
        return staff;
    }

    // ---------- Teams ----------

    public Task<List<Team>> ListTeamsAsync(CancellationToken ct) =>
        db.Teams.AsNoTracking().Include(t => t.Memberships).OrderBy(t => t.Name).ToListAsync(ct);

    public async Task<Team> CreateTeamAsync(Guid actorId, string name, TeamKind kind, CancellationToken ct)
    {
        var team = Team.Create(name, kind, clock.GetUtcNow());
        if (await db.Teams.AnyAsync(t => t.Name == team.Name, ct)) throw HubException.Conflict("Esiste già un team con questo nome.");
        db.Teams.Add(team);
        audit.Record(actorId, "team.created", "Team", team.Id, after: team.AuditView());
        await SaveAsync(ct);
        return team;
    }

    public async Task<Team> UpdateTeamAsync(Guid actorId, Guid id, int? expectedVersion, string? name, bool? isActive, CancellationToken ct)
    {
        var team = await LoadTeamAsync(id, ct);
        VersionCheck.Ensure(team, expectedVersion);
        var before = team.AuditView();
        var newName = name ?? team.Name;
        if (newName.Trim() != team.Name && await db.Teams.AnyAsync(t => t.Id != id && t.Name == newName.Trim(), ct))
            throw HubException.Conflict("Esiste già un team con questo nome.");
        team.Update(newName, isActive ?? team.IsActive, clock.GetUtcNow());
        audit.Record(actorId, "team.updated", "Team", team.Id, before, team.AuditView());
        await SaveAsync(ct);
        return team;
    }

    public async Task<Team> SetTeamMembersAsync(Guid actorId, Guid id, int? expectedVersion, IReadOnlyCollection<Guid> staffIds, CancellationToken ct)
    {
        var team = await LoadTeamAsync(id, ct);
        VersionCheck.Ensure(team, expectedVersion);
        var wanted = staffIds.ToHashSet();
        await EnsureActiveStaffAsync(wanted.Except(team.CurrentMemberIds), ct);

        var (added, removed) = team.SetMembers(wanted, clock.GetUtcNow());
        audit.Record(actorId, "team.members_changed", "Team", team.Id, after: new { added, removed });
        await SaveAsync(ct);
        return team;
    }

    // ---------- Micro teams ----------

    public Task<List<MicroTeam>> ListMicroTeamsAsync(CancellationToken ct) =>
        db.MicroTeams.AsNoTracking().Include(t => t.Members).OrderBy(t => t.Name).ToListAsync(ct);

    public async Task<MicroTeam> CreateMicroTeamAsync(Guid actorId, string name, Guid advisorStaffId, int advisorPlatformUserId,
        IReadOnlyCollection<Guid> taxAnalystIds, CancellationToken ct)
    {
        await EnsureActiveStaffAsync([advisorStaffId, .. taxAnalystIds], ct);
        if (await db.MicroTeams.AnyAsync(t => t.IsActive && (t.AdvisorStaffUserId == advisorStaffId || t.AdvisorPlatformUserId == advisorPlatformUserId), ct))
            throw HubException.Conflict("Questo commercialista guida già un micro team attivo.");

        var now = clock.GetUtcNow();
        var team = MicroTeam.Create(name, advisorStaffId, advisorPlatformUserId, now);
        team.SetTaxAnalysts(taxAnalystIds.ToHashSet(), now);
        db.MicroTeams.Add(team);
        await QueueCompositionAsync(team, now, ct);
        audit.Record(actorId, "microteam.created", "MicroTeam", team.Id, after: team.AuditView());
        await SaveAsync(ct);
        return team;
    }

    public async Task<MicroTeam> RenameMicroTeamAsync(Guid actorId, Guid id, int? expectedVersion, string name, CancellationToken ct)
    {
        var team = await LoadMicroTeamAsync(id, ct);
        VersionCheck.Ensure(team, expectedVersion);
        var before = team.AuditView();
        team.Rename(name, clock.GetUtcNow());
        audit.Record(actorId, "microteam.updated", "MicroTeam", team.Id, before, team.AuditView());
        await SaveAsync(ct);
        return team;
    }

    public async Task<MicroTeam> SetTaxAnalystsAsync(Guid actorId, Guid id, int? expectedVersion, IReadOnlyCollection<Guid> staffIds, CancellationToken ct)
    {
        var team = await LoadMicroTeamAsync(id, ct);
        VersionCheck.Ensure(team, expectedVersion);
        if (!team.IsActive) throw HubException.Conflict("Il micro team non è attivo.");
        var wanted = staffIds.ToHashSet();
        await EnsureActiveStaffAsync(wanted.Except(team.CurrentTaxAnalystIds), ct);

        var before = team.AuditView();
        var now = clock.GetUtcNow();
        var (added, removed) = team.SetTaxAnalysts(wanted, now);
        if (added.Count == 0 && removed.Count == 0) return team; // nothing changed: no audit line, nothing to send
        await QueueRevocationsAsync(team, removed, now, ct);
        await QueueCompositionAsync(team, now, ct);
        audit.Record(actorId, "microteam.members_changed", "MicroTeam", team.Id, before, team.AuditView());
        await SaveAsync(ct);
        return team;
    }

    public async Task<MicroTeam> DeactivateMicroTeamAsync(Guid actorId, Guid id, int? expectedVersion, CancellationToken ct)
    {
        var team = await LoadMicroTeamAsync(id, ct);
        VersionCheck.Ensure(team, expectedVersion);
        if (!team.IsActive) throw HubException.Conflict("Il micro team è già disattivato.");
        var before = team.AuditView();
        var now = clock.GetUtcNow();
        var analysts = team.CurrentTaxAnalystIds.ToList();
        team.Deactivate(now);
        await QueueRevocationsAsync(team, analysts, now, ct);
        await QueueCompositionAsync(team, now, ct);
        audit.Record(actorId, "microteam.deactivated", "MicroTeam", team.Id, before, team.AuditView());
        await SaveAsync(ct);
        return team;
    }

    // ---------- Rules and helpers ----------

    private async Task EnsureSuperAdminAsync(Guid actorId, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == actorId && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Solo un Super Amministratore può assegnare o togliere il ruolo di Super Amministratore.");
    }

    private async Task EnsureAnotherSuperAdminAsync(Guid staffId, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id != staffId && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Conflict("Deve restare almeno un Super Amministratore attivo.");
    }

    /// <summary>Before deactivation or exit: keep a Super Administrator, and a micro team never stays without its commercialista.</summary>
    private async Task EnsureCanLoseAccessAsync(StaffUser staff, CancellationToken ct)
    {
        if (staff.IsSuperAdmin) await EnsureAnotherSuperAdminAsync(staff.Id, ct);
        if (await db.MicroTeams.AnyAsync(t => t.IsActive && t.AdvisorStaffUserId == staff.Id, ct))
            throw HubException.Conflict("La persona è commercialista di un micro team attivo: prima riassegna i suoi clienti e disattiva il micro team.");
    }

    private async Task EnsureActiveStaffAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return;
        var found = await db.StaffUsers.CountAsync(s => wanted.Contains(s.Id) && s.IsActive, ct);
        if (found != wanted.Count) throw HubException.Validation("Alcune persone indicate non esistono o non sono attive.");
    }

    private async Task RevokeMicroTeamMembershipsAsync(StaffUser staff, DateTimeOffset now, CancellationToken ct)
    {
        var teams = await db.MicroTeams.Include(t => t.Members)
            .Where(t => t.IsActive && t.Members.Any(m => m.StaffUserId == staff.Id && m.ToDate == null && m.Role == MicroTeamRole.TaxAnalyst))
            .ToListAsync(ct);
        foreach (var team in teams)
        {
            team.SetTaxAnalysts(team.CurrentTaxAnalystIds.Where(id => id != staff.Id).ToHashSet(), now);
            await QueueRevocationsAsync(team, [staff.Id], now, ct);
            await QueueCompositionAsync(team, now, ct);
        }
    }

    /// <summary>Priority messages: removed people must lose Platform access within seconds (D-022).</summary>
    private async Task QueueRevocationsAsync(MicroTeam team, IEnumerable<Guid> removedStaffIds, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var staffId in removedStaffIds)
        {
            var email = await EmailOfAsync(staffId, ct);
            db.PlatformSyncOutbox.Add(PlatformSyncMessage.Create("MicroTeamMemberRevoked",
                new { microTeamId = team.Id, email, version = team.Version },
                $"microteam:{team.Id}:revoke:{staffId}:v{team.Version}", priority: true, now));
        }
    }

    /// <summary>
    /// Full composition with version (D-083). Tax analysts are identified by email: today they have no personal
    /// Platform account (D-021); the Platform matches users by email, as its own login does.
    /// </summary>
    private async Task QueueCompositionAsync(MicroTeam team, DateTimeOffset now, CancellationToken ct)
    {
        var analystIds = team.CurrentTaxAnalystIds.ToList();
        var emails = await db.StaffUsers.Where(s => analystIds.Contains(s.Id)).Select(s => s.Email).ToListAsync(ct);
        db.PlatformSyncOutbox.Add(PlatformSyncMessage.Create("MicroTeamChanged",
            new { microTeamId = team.Id, advisorId = team.AdvisorPlatformUserId, memberEmails = emails, isActive = team.IsActive, version = team.Version },
            $"microteam:{team.Id}:v{team.Version}", priority: false, now));
    }

    private async Task<string> EmailOfAsync(Guid staffId, CancellationToken ct) =>
        db.StaffUsers.Local.SingleOrDefault(s => s.Id == staffId)?.Email
        ?? await db.StaffUsers.Where(s => s.Id == staffId).Select(s => s.Email).SingleAsync(ct);

    private async Task<Team> LoadTeamAsync(Guid id, CancellationToken ct) =>
        await db.Teams.Include(t => t.Memberships).SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw HubException.NotFound("Team");

    private async Task<MicroTeam> LoadMicroTeamAsync(Guid id, CancellationToken ct) =>
        await db.MicroTeams.Include(t => t.Members).SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw HubException.NotFound("Micro team");

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw HubException.Stale();
        }
    }
}
