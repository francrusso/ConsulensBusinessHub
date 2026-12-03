using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Organization;

public enum MicroTeamRole { Advisor, TaxAnalyst }

/// <summary>
/// Commercialista + tax analysts (D-018, D-020). The Hub is the source; the composition is copied
/// to the Platform (D-022) through the outbox. A customer belongs to the micro team of its commercialista (D-019).
/// </summary>
public sealed class MicroTeam : IVersioned
{
    private readonly List<MicroTeamMember> _members = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public Guid AdvisorStaffUserId { get; private set; }
    /// <summary>The commercialista's user id in the Platform (Utenti.CodiceUtente, CONS_USER).</summary>
    public int AdvisorPlatformUserId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    /// <summary>Also sent to the Platform: an older version arriving late is ignored there (D-083).</summary>
    public int Version { get; private set; } = 1;
    public IReadOnlyCollection<MicroTeamMember> Members => _members;

    private MicroTeam() { }

    internal static MicroTeam Create(string name, Guid advisorStaffId, int advisorPlatformUserId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name)) throw HubException.Validation("Il nome del micro team è obbligatorio.");
        if (advisorPlatformUserId <= 0) throw HubException.Validation("Indica il commercialista come utente della Piattaforma.");
        var team = new MicroTeam
        {
            Name = name.Trim(),
            AdvisorStaffUserId = advisorStaffId,
            AdvisorPlatformUserId = advisorPlatformUserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        team._members.Add(MicroTeamMember.Start(team.Id, advisorStaffId, MicroTeamRole.Advisor, now));
        return team;
    }

    public object AuditView() => new
    {
        Name, AdvisorStaffUserId, AdvisorPlatformUserId, IsActive,
        TaxAnalysts = CurrentTaxAnalystIds.ToArray(),
    };

    public IEnumerable<Guid> CurrentTaxAnalystIds =>
        _members.Where(m => m.ToDate is null && m.Role == MicroTeamRole.TaxAnalyst).Select(m => m.StaffUserId);

    internal void Rename(string name, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name)) throw HubException.Validation("Il nome del micro team è obbligatorio.");
        Name = name.Trim();
        Touch(now);
    }

    internal void Deactivate(DateTimeOffset now)
    {
        IsActive = false;
        foreach (var m in _members.Where(m => m.ToDate is null)) m.End(now);
        Touch(now);
    }

    internal (IReadOnlyList<Guid> Added, IReadOnlyList<Guid> Removed) SetTaxAnalysts(IReadOnlySet<Guid> staffIds, DateTimeOffset now)
    {
        if (staffIds.Contains(AdvisorStaffUserId))
            throw HubException.Validation("Il commercialista fa già parte del micro team: non va indicato tra i tax analyst.");
        var current = CurrentTaxAnalystIds.ToHashSet();
        var removed = current.Except(staffIds).ToList();
        var added = staffIds.Except(current).ToList();
        foreach (var m in _members.Where(m => m.ToDate is null && m.Role == MicroTeamRole.TaxAnalyst && removed.Contains(m.StaffUserId))) m.End(now);
        foreach (var id in added) _members.Add(MicroTeamMember.Start(Id, id, MicroTeamRole.TaxAnalyst, now));
        if (added.Count > 0 || removed.Count > 0) Touch(now);
        return (added, removed);
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Version++;
    }
}

public sealed class MicroTeamMember
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid MicroTeamId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public MicroTeamRole Role { get; private set; }
    public DateTimeOffset FromDate { get; private set; }
    public DateTimeOffset? ToDate { get; private set; }

    private MicroTeamMember() { }

    internal static MicroTeamMember Start(Guid microTeamId, Guid staffId, MicroTeamRole role, DateTimeOffset now) =>
        new() { MicroTeamId = microTeamId, StaffUserId = staffId, Role = role, FromDate = now };

    internal void End(DateTimeOffset now) => ToDate = now;
}

internal sealed class MicroTeamConfiguration : IEntityTypeConfiguration<MicroTeam>
{
    public void Configure(EntityTypeBuilder<MicroTeam> builder)
    {
        builder.ToTable("MicroTeams");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AdvisorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        // One active micro team per commercialista: customer → commercialista → micro team must be unambiguous.
        builder.HasIndex(x => x.AdvisorPlatformUserId).IsUnique().HasFilter("[IsActive] = 1");
        builder.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.MicroTeamId);
        builder.Navigation(x => x.Members).HasField("_members");
    }
}

internal sealed class MicroTeamMemberConfiguration : IEntityTypeConfiguration<MicroTeamMember>
{
    public void Configure(EntityTypeBuilder<MicroTeamMember> builder)
    {
        builder.ToTable("MicroTeamMembers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever(); // ids set in code: new members found via the navigation are inserts
        builder.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.StaffUserId, x.ToDate });
    }
}
