using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Projects;

/// <summary>
/// A folder of a space (B.18, REQ-PRJ-101): projects sit in a folder or directly in the space. The folders of the micro teams (D-046) are
/// kept by the Worker from the organization and cannot be changed by hand.
/// </summary>
public sealed class ProjectFolder : IVersioned
{
    public const int MaxNameLength = 100;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid SpaceId { get; private set; }
    public string Name { get; private set; } = "";
    public Guid? MicroTeamId { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsArchived { get; private set; }
    public string? ClickUpId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;

    private ProjectFolder() { }

    internal static ProjectFolder Create(Guid spaceId, string name, Guid? microTeamId, int order, DateTimeOffset now) => new()
    {
        SpaceId = spaceId, Name = Project.Text(name, MaxNameLength, "Il nome della cartella"), MicroTeamId = microTeamId, SortOrder = order, CreatedAt = now,
    };

    public object AuditView() => new { SpaceId, Name, MicroTeamId, SortOrder, IsArchived };

    internal void Rename(string name)
    {
        Name = Project.Text(name, MaxNameLength, "Il nome della cartella");
        Version++;
    }

    internal void Order(int order)
    {
        SortOrder = order;
        Version++;
    }

    internal void Archive(bool archived)
    {
        IsArchived = archived;
        Version++;
    }

    internal void LinkMicroTeam(Guid microTeamId)
    {
        MicroTeamId = microTeamId;
        Version++;
    }

    internal void MarkImported(string clickUpId) => ClickUpId = clickUpId;
}

internal sealed class ProjectFolderModel : IEntityTypeConfiguration<ProjectFolder>
{
    public void Configure(EntityTypeBuilder<ProjectFolder> builder)
    {
        builder.ToTable("ProjectFolders");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(ProjectFolder.MaxNameLength).IsRequired();
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.SpaceId, x.SortOrder });
        builder.HasIndex(x => x.MicroTeamId).IsUnique().HasFilter("[MicroTeamId] IS NOT NULL");
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        builder.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MicroTeam>().WithMany().HasForeignKey(x => x.MicroTeamId).OnDelete(DeleteBehavior.Restrict);
    }
}
