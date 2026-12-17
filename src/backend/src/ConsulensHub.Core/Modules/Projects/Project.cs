using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Projects;

/// <summary>A space (B.15, D-046): one per team plus shared ones. Visible to everybody (D-024); members are for "my spaces".</summary>
public sealed class Space : IVersioned
{
    public const int MaxNameLength = 100;
    private readonly List<SpaceMember> _members = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public Guid? TeamId { get; private set; }
    public string? Color { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? ClickUpId { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    public IReadOnlyCollection<SpaceMember> Members => _members;

    private Space() { }

    internal static Space Create(string name, Guid? teamId, string? color, DateTimeOffset now)
    {
        var s = new Space { TeamId = teamId, CreatedAt = now };
        s.Set(name, color);
        s.Version = 1;
        return s;
    }

    public object AuditView() => new { Name, TeamId, Color, IsArchived, Members = _members.Select(m => m.StaffUserId).Order().ToList() };

    internal void Set(string name, string? color)
    {
        Name = Project.Text(name, MaxNameLength, "Il nome dello spazio");
        Color = Project.ColorOf(color);
        Version++;
    }

    internal void Archive(bool archived)
    {
        IsArchived = archived;
        Version++;
    }

    internal void MarkImported(string clickUpId) => ClickUpId = clickUpId;

    internal void SetMembers(IReadOnlySet<Guid> staffIds)
    {
        _members.RemoveAll(m => !staffIds.Contains(m.StaffUserId));
        foreach (var id in staffIds.Except(_members.Select(m => m.StaffUserId)).ToList()) _members.Add(new SpaceMember(Id, id));
        Version++;
    }
}

public sealed class SpaceMember(Guid spaceId, Guid staffUserId)
{
    public Guid SpaceId { get; private set; } = spaceId;
    public Guid StaffUserId { get; private set; } = staffUserId;
}

public enum ProjectState { Active, OnHold, Completed, Archived }

/// <summary>A project of a space (B.15, REQ-PRJ-001…004): its tasks are the operational tasks, with the project's own statuses.</summary>
public sealed class Project : IVersioned
{
    public const string NumberPrefix = "PJ-";
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 10_000;

    public long Id { get; private set; }
    public Guid SpaceId { get; private set; }
    /// <summary>Folder of the space the project sits in (REQ-PRJ-101), or directly in the space.</summary>
    public Guid? FolderId { get; private set; }
    public string? ClickUpId { get; private set; }
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    public Guid? OwnerStaffUserId { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public ProjectState Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;

    public string Number => $"{NumberPrefix}{Id}";

    private Project() { }

    internal static Project Create(Guid spaceId, string name, string? description, Guid? ownerId, DateOnly? start, DateOnly? due, DateTimeOffset now)
    {
        var p = new Project { SpaceId = spaceId, Status = ProjectState.Active, CreatedAt = now };
        p.Set(name, description, ownerId, start, due);
        p.Version = 1;
        return p;
    }

    public object AuditView() => new { SpaceId, FolderId, Name, Description, OwnerStaffUserId, StartDate, DueDate, Status };

    internal void Set(string name, string? description, Guid? ownerId, DateOnly? start, DateOnly? due)
    {
        if (start is not null && due is not null && due < start) throw HubException.Validation("La scadenza è precedente all'inizio.");
        Name = Text(name, MaxNameLength, "Il nome del progetto");
        var d = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (d?.Length > MaxDescriptionLength) throw HubException.Validation($"La descrizione supera i {MaxDescriptionLength} caratteri.");
        Description = d;
        OwnerStaffUserId = ownerId;
        StartDate = start;
        DueDate = due;
        Version++;
    }

    internal void SetStatus(ProjectState status)
    {
        Status = status;
        Version++;
    }

    internal void MoveTo(Guid spaceId)
    {
        if (spaceId != SpaceId) FolderId = null;
        SpaceId = spaceId;
        Version++;
    }

    internal void SetFolder(Guid? folderId)
    {
        FolderId = folderId;
        Version++;
    }

    internal void MarkImported(string clickUpId, DateTimeOffset createdAt)
    {
        ClickUpId = clickUpId;
        CreatedAt = createdAt;
    }

    internal void Touch() => Version++;

    internal static string Text(string? value, int max, string what)
    {
        var t = (value ?? "").Trim();
        if (t.Length == 0) throw HubException.Validation($"{what} è obbligatorio.");
        if (t.Length > max) throw HubException.Validation($"{what} supera i {max} caratteri.");
        return t;
    }

    /// <summary>A CSS colour as "#rrggbb", or nothing.</summary>
    internal static string? ColorOf(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        var c = color.Trim().ToLowerInvariant();
        if (c.Length != 7 || c[0] != '#' || !c[1..].All(Uri.IsHexDigit)) throw HubException.Validation("Il colore va indicato come #rrggbb.");
        return c;
    }
}

/// <summary>
/// A status of a project (REQ-PRJ-003): custom name and colour, in order. Its category keeps WorkTasks.Status in line, so the dashboard,
/// due dates and completion keep working whatever the project calls its statuses.
/// </summary>
public sealed class ProjectStatus
{
    public const int MaxNameLength = 50;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long ProjectId { get; private set; }
    public string Name { get; private set; } = "";
    public string? Color { get; private set; }
    public int SortOrder { get; private set; }
    public WorkTaskStatus Category { get; private set; }
    public string? ClickUpId { get; private set; }

    private ProjectStatus() { }

    internal void MarkImported(string clickUpId) => ClickUpId = clickUpId;

    internal static ProjectStatus Create(long projectId, string name, string? color, int order, WorkTaskStatus category) =>
        new() { ProjectId = projectId, Name = Project.Text(name, MaxNameLength, "Il nome dello stato"), Color = Project.ColorOf(color), SortOrder = order, Category = category };

    internal void Update(string name, string? color, int order, WorkTaskStatus category)
    {
        Name = Project.Text(name, MaxNameLength, "Il nome dello stato");
        Color = Project.ColorOf(color);
        SortOrder = order;
        Category = category;
    }

    /// <summary>Every project starts with these (B.15).</summary>
    internal static IEnumerable<ProjectStatus> Defaults(long projectId) =>
    [
        Create(projectId, "Da fare", "#8496ab", 1, WorkTaskStatus.Todo),
        Create(projectId, "In corso", "#2f6fdf", 2, WorkTaskStatus.InProgress),
        Create(projectId, "Fatto", "#1f9d55", 3, WorkTaskStatus.Done),
    ];
}

internal sealed class ProjectModel : IEntityTypeConfiguration<Space>, IEntityTypeConfiguration<SpaceMember>, IEntityTypeConfiguration<Project>,
    IEntityTypeConfiguration<ProjectStatus>
{
    public void Configure(EntityTypeBuilder<Space> builder)
    {
        builder.ToTable("Spaces");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Space.MaxNameLength).IsRequired();
        builder.Property(x => x.Color).HasMaxLength(7);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        builder.HasOne<Team>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.SpaceId);
        builder.Navigation(x => x.Members).HasField("_members");
    }

    public void Configure(EntityTypeBuilder<SpaceMember> builder)
    {
        builder.ToTable("SpaceMembers");
        builder.HasKey(x => new { x.SpaceId, x.StaffUserId });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.ToTable("Projects");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn(1000, 1);
        builder.Property(x => x.Name).HasMaxLength(Project.MaxNameLength).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(Project.MaxDescriptionLength);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.Ignore(x => x.Number);
        builder.HasIndex(x => new { x.SpaceId, x.Status });
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        builder.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProjectFolder>().WithMany().HasForeignKey(x => x.FolderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.OwnerStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ProjectStatus> builder)
    {
        builder.ToTable("ProjectStatuses");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(ProjectStatus.MaxNameLength).IsRequired();
        builder.Property(x => x.Color).HasMaxLength(7);
        builder.Property(x => x.Category).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => new { x.ProjectId, x.SortOrder });
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }
}
