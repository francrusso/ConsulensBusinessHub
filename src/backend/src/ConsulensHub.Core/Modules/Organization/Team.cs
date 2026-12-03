using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Organization;

/// <summary>Team kinds (D-018); teams themselves are configurable (D-038).</summary>
public enum TeamKind { Operational, MarketingSupport, Administrative, Sales, Custom }

public sealed class Team : IVersioned
{
    private readonly List<TeamMembership> _memberships = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public TeamKind Kind { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; } = 1;
    public IReadOnlyCollection<TeamMembership> Memberships => _memberships;

    private Team() { }

    internal static Team Create(string name, TeamKind kind, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name)) throw HubException.Validation("Il nome del team è obbligatorio.");
        return new Team { Name = name.Trim(), Kind = kind, CreatedAt = now, UpdatedAt = now };
    }

    public object AuditView() => new { Name, Kind, IsActive };

    public IEnumerable<Guid> CurrentMemberIds => _memberships.Where(m => m.ToDate is null).Select(m => m.StaffUserId);

    internal void Update(string name, bool isActive, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name)) throw HubException.Validation("Il nome del team è obbligatorio.");
        Name = name.Trim();
        IsActive = isActive;
        Touch(now);
    }

    /// <summary>Sets the current members; history is kept (who was in the team and when, D-078).</summary>
    internal (IReadOnlyList<Guid> Added, IReadOnlyList<Guid> Removed) SetMembers(IReadOnlySet<Guid> staffIds, DateTimeOffset now)
    {
        var current = CurrentMemberIds.ToHashSet();
        var removed = current.Except(staffIds).ToList();
        var added = staffIds.Except(current).ToList();
        foreach (var m in _memberships.Where(m => m.ToDate is null && removed.Contains(m.StaffUserId))) m.End(now);
        foreach (var id in added) _memberships.Add(TeamMembership.Start(Id, id, now));
        if (added.Count > 0 || removed.Count > 0) Touch(now);
        return (added, removed);
    }

    internal void EndMembership(Guid staffId, DateTimeOffset now)
    {
        foreach (var m in _memberships.Where(m => m.ToDate is null && m.StaffUserId == staffId)) m.End(now);
        Touch(now);
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Version++;
    }
}

public sealed class TeamMembership
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid TeamId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public DateTimeOffset FromDate { get; private set; }
    public DateTimeOffset? ToDate { get; private set; }

    private TeamMembership() { }

    internal static TeamMembership Start(Guid teamId, Guid staffId, DateTimeOffset now) =>
        new() { TeamId = teamId, StaffUserId = staffId, FromDate = now };

    internal void End(DateTimeOffset now) => ToDate = now;
}

internal sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.ToTable("Teams");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(150).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasMany(x => x.Memberships).WithOne().HasForeignKey(m => m.TeamId);
        builder.Navigation(x => x.Memberships).HasField("_memberships");
    }
}

internal sealed class TeamMembershipConfiguration : IEntityTypeConfiguration<TeamMembership>
{
    public void Configure(EntityTypeBuilder<TeamMembership> builder)
    {
        builder.ToTable("TeamMemberships");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever(); // ids set in code: new members found via the navigation are inserts
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.StaffUserId, x.ToDate });
    }
}
