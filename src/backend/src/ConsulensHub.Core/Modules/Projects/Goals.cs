using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Projects;

public enum GoalTargetKind { Number, Currency, Boolean, Tasks, Project }

public sealed class GoalFolder : IVersioned
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public int SortOrder { get; private set; }
    public bool IsArchived { get; private set; }
    public int Version { get; private set; } = 1;

    private GoalFolder() { }

    internal static GoalFolder Create(string name, int order) => new() { Name = Goal.CleanName(name), SortOrder = order };
    internal void Set(string? name, bool? archived) { if (name is not null) Name = Goal.CleanName(name); if (archived is { } a) IsArchived = a; Version++; }
}

/// <summary>A goal (B.20, REQ-PRJ-308, D-149): owner, due date and targets; the progress is the average of the targets.</summary>
public sealed class Goal : IVersioned
{
    public const int MaxNameLength = 200;
    public const int MaxTargets = 30;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid? FolderId { get; private set; }
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    public Guid OwnerStaffUserId { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public bool IsArchived { get; private set; }
    public Guid CreatedByStaffUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public int Version { get; private set; } = 1;

    private Goal() { }

    internal static string CleanName(string? name)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) throw HubException.Validation("Il nome è obbligatorio.");
        if (n.Length > MaxNameLength) throw HubException.Validation($"Il nome supera i {MaxNameLength} caratteri.");
        return n;
    }

    internal static Goal Create(Guid createdBy, DateTimeOffset now) => new() { CreatedByStaffUserId = createdBy, CreatedAt = now };

    public object AuditView() => new { Name, FolderId, OwnerStaffUserId, DueDate, IsArchived };

    internal void Set(string name, string? description, Guid owner, DateOnly? due, Guid? folderId)
    {
        Name = CleanName(name);
        var d = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (d?.Length > 4000) throw HubException.Validation("La descrizione supera i 4000 caratteri.");
        (Description, OwnerStaffUserId, DueDate, FolderId) = (d, owner, due, folderId);
        Version++;
    }

    internal void Archive(bool archived) { IsArchived = archived; Version++; }
}

public sealed class GoalTarget : IVersioned
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid GoalId { get; private set; }
    public string Name { get; private set; } = "";
    public GoalTargetKind Kind { get; private set; }
    public decimal? StartValue { get; private set; }
    public decimal? CurrentValue { get; private set; }
    public decimal? TargetValue { get; private set; }
    public bool Done { get; private set; }
    public long? ProjectId { get; private set; }
    public int SortOrder { get; private set; }
    public int Version { get; private set; } = 1;

    private GoalTarget() { }

    internal static GoalTarget Create(Guid goalId, GoalTargetKind kind, int order) => new() { GoalId = goalId, Kind = kind, SortOrder = order };

    public object AuditView() => new { Name, Kind, StartValue, CurrentValue, TargetValue, Done, ProjectId };

    internal void Set(string name, decimal? start, decimal? target, long? projectId)
    {
        Name = Goal.CleanName(name);
        if (Kind is GoalTargetKind.Number or GoalTargetKind.Currency)
        {
            if (target is null) throw HubException.Validation("Indica il valore da raggiungere.");
            if (target == (start ?? 0)) throw HubException.Validation("Il valore da raggiungere è uguale a quello iniziale.");
            StartValue = start ?? 0;
            TargetValue = target;
            CurrentValue ??= StartValue;
        }
        if (Kind == GoalTargetKind.Project)
            ProjectId = projectId ?? throw HubException.Validation("Scegli il progetto.");
        Version++;
    }

    internal void Update(decimal? value, bool? done)
    {
        if (Kind is GoalTargetKind.Number or GoalTargetKind.Currency) CurrentValue = value ?? throw HubException.Validation("Indica il valore.");
        else if (Kind == GoalTargetKind.Boolean) Done = done ?? throw HubException.Validation("Indica se è fatto.");
        else throw HubException.Validation("Questo traguardo si calcola dalle attività.");
        Version++;
    }

    /// <summary>0–100; for Tasks and Project the counts are computed by the caller.</summary>
    internal decimal Progress(int done, int total) => Kind switch
    {
        GoalTargetKind.Boolean => Done ? 100 : 0,
        GoalTargetKind.Tasks or GoalTargetKind.Project => total == 0 ? 0 : Math.Round(100m * done / total, 1),
        _ => Math.Clamp(Math.Round(100m * ((CurrentValue ?? 0) - (StartValue ?? 0)) / ((TargetValue ?? 1) - (StartValue ?? 0)), 1), 0, 100),
    };
}

public sealed class GoalTargetTask(Guid targetId, long taskId)
{
    public Guid TargetId { get; private set; } = targetId;
    public long TaskId { get; private set; } = taskId;
}

public sealed class GoalTargetUpdate
{
    public long Id { get; private set; }
    public Guid TargetId { get; private set; }
    public decimal? OldValue { get; private set; }
    public decimal? NewValue { get; private set; }
    public string? Note { get; private set; }
    public Guid StaffUserId { get; private set; }
    public DateTimeOffset At { get; private set; }

    private GoalTargetUpdate() { }

    internal static GoalTargetUpdate Create(Guid targetId, decimal? oldValue, decimal? newValue, string? note, Guid by, DateTimeOffset at) =>
        new() { TargetId = targetId, OldValue = oldValue, NewValue = newValue, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 500)], StaffUserId = by, At = at };
}

internal sealed class GoalModel : IEntityTypeConfiguration<GoalFolder>, IEntityTypeConfiguration<Goal>, IEntityTypeConfiguration<GoalTarget>,
    IEntityTypeConfiguration<GoalTargetTask>, IEntityTypeConfiguration<GoalTargetUpdate>
{
    public void Configure(EntityTypeBuilder<GoalFolder> builder)
    {
        builder.ToTable("GoalFolders");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Goal.MaxNameLength);
        builder.Property(x => x.Version).IsConcurrencyToken();
    }

    public void Configure(EntityTypeBuilder<Goal> builder)
    {
        builder.ToTable("Goals");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Goal.MaxNameLength);
        builder.Property(x => x.Description).HasMaxLength(4000);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasOne<GoalFolder>().WithMany().HasForeignKey(x => x.FolderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.OwnerStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<GoalTarget> builder)
    {
        builder.ToTable("GoalTargets");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Goal.MaxNameLength);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.StartValue).HasPrecision(18, 2);
        builder.Property(x => x.CurrentValue).HasPrecision(18, 2);
        builder.Property(x => x.TargetValue).HasPrecision(18, 2);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => x.GoalId);
        builder.HasIndex(x => x.ProjectId);
        builder.HasOne<Goal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<GoalTargetTask> builder)
    {
        builder.ToTable("GoalTargetTasks");
        builder.HasKey(x => new { x.TargetId, x.TaskId });
        builder.HasIndex(x => x.TaskId);
        builder.HasOne<GoalTarget>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<GoalTargetUpdate> builder)
    {
        builder.ToTable("GoalTargetUpdates");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.OldValue).HasPrecision(18, 2);
        builder.Property(x => x.NewValue).HasPrecision(18, 2);
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.HasIndex(x => new { x.TargetId, x.At });
        builder.HasOne<GoalTarget>().WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed record GoalFolderView(Guid Id, string Name, int SortOrder, bool IsArchived, int Goals, int Version);
public sealed record GoalTargetView(Guid Id, string Name, GoalTargetKind Kind, decimal? StartValue, decimal? CurrentValue, decimal? TargetValue, bool Done,
    long? ProjectId, string? ProjectName, IReadOnlyList<long> TaskIds, int TasksDone, int TasksTotal, decimal Progress, int Version);
public sealed record GoalView(Guid Id, Guid? FolderId, string? FolderName, string Name, string? Description, TaskPerson Owner, DateOnly? DueDate,
    bool IsArchived, bool Overdue, decimal Progress, IReadOnlyList<GoalTargetView> Targets, int Version);
public sealed record GoalInput(string? Name, string? Description, Guid? OwnerStaffUserId, DateOnly? DueDate, Guid? FolderId);
public sealed record GoalTargetInput(string? Name, GoalTargetKind? Kind, decimal? StartValue, decimal? TargetValue, long? ProjectId, IReadOnlyList<long>? TaskIds);
public sealed record GoalTargetHistoryRow(DateTimeOffset At, decimal? OldValue, decimal? NewValue, string? Note, string StaffName);

/// <summary>
/// Goals (REQ-PRJ-308, 309): everyone reads them; projects.write creates and changes them (checked by the endpoint); the value of a numeric or
/// yes/no target is updated by the goal's owner or a Super Administrator; each update is kept in the history.
/// </summary>
public sealed class GoalService(HubDbContext db, AuditTrail audit, TimeProvider clock)
{
    public async Task<IReadOnlyList<GoalFolderView>> FoldersAsync(CancellationToken ct)
    {
        var counts = await db.Set<Goal>().Where(g => !g.IsArchived && g.FolderId != null).GroupBy(g => g.FolderId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key!.Value, x => x.N, ct);
        return (await db.Set<GoalFolder>().AsNoTracking().OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToListAsync(ct))
            .Select(f => new GoalFolderView(f.Id, f.Name, f.SortOrder, f.IsArchived, counts.GetValueOrDefault(f.Id), f.Version)).ToList();
    }

    public async Task<GoalFolderView> CreateFolderAsync(Guid me, string? name, CancellationToken ct)
    {
        var order = (await db.Set<GoalFolder>().MaxAsync(f => (int?)f.SortOrder, ct) ?? 0) + 1;
        var folder = GoalFolder.Create(name ?? "", order);
        db.Set<GoalFolder>().Add(folder);
        audit.Record(me, "goal_folder.created", "GoalFolder", folder.Id, null, new { folder.Name });
        await db.SaveChangesAsync(ct);
        return new GoalFolderView(folder.Id, folder.Name, folder.SortOrder, false, 0, folder.Version);
    }

    public async Task<GoalFolderView> UpdateFolderAsync(Guid me, Guid id, int? version, string? name, bool? archived, CancellationToken ct)
    {
        var folder = await db.Set<GoalFolder>().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw HubException.NotFound("Cartella");
        VersionCheck.Ensure(folder, version);
        var before = new { folder.Name, folder.IsArchived };
        folder.Set(name, archived);
        audit.Record(me, "goal_folder.updated", "GoalFolder", id, before, new { folder.Name, folder.IsArchived });
        await db.SaveChangesAsync(ct);
        return (await FoldersAsync(ct)).Single(f => f.Id == id);
    }

    public async Task<IReadOnlyList<GoalView>> ListAsync(Guid? folderId, Guid? owner, bool includeArchived, CancellationToken ct)
    {
        var q = db.Set<Goal>().AsNoTracking();
        if (!includeArchived) q = q.Where(g => !g.IsArchived);
        if (folderId is { } f) q = q.Where(g => g.FolderId == f);
        if (owner is { } o) q = q.Where(g => g.OwnerStaffUserId == o);
        return await ViewsAsync(await q.OrderBy(g => g.DueDate == null).ThenBy(g => g.DueDate).ThenBy(g => g.Name).ToListAsync(ct), ct);
    }

    public async Task<GoalView> GetAsync(Guid id, CancellationToken ct) =>
        (await ViewsAsync([await db.Set<Goal>().AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, ct) ?? throw HubException.NotFound("Obiettivo")], ct))[0];

    /// <summary>Goals with a target on this project or its tasks (for the dashboards).</summary>
    public async Task<IReadOnlyList<GoalView>> OfProjectsAsync(IReadOnlyCollection<long> projectIds, CancellationToken ct)
    {
        var goalIds = await db.Set<GoalTarget>().Where(t => (t.ProjectId != null && projectIds.Contains(t.ProjectId.Value))
                || db.Set<GoalTargetTask>().Any(x => x.TargetId == t.Id && db.Set<WorkTask>().Any(w => w.Id == x.TaskId && w.ProjectId != null && projectIds.Contains(w.ProjectId.Value))))
            .Select(t => t.GoalId).Distinct().ToListAsync(ct);
        return await ViewsAsync(await db.Set<Goal>().AsNoTracking().Where(g => goalIds.Contains(g.Id) && !g.IsArchived).ToListAsync(ct), ct);
    }

    public async Task<GoalView> CreateAsync(Guid me, GoalInput input, CancellationToken ct)
    {
        var goal = Goal.Create(me, clock.GetUtcNow());
        await SetAsync(goal, input, me, ct);
        db.Set<Goal>().Add(goal);
        audit.Record(me, "goal.created", "Goal", goal.Id, null, goal.AuditView());
        await db.SaveChangesAsync(ct);
        return await GetAsync(goal.Id, ct);
    }

    public async Task<GoalView> UpdateAsync(Guid me, Guid id, int? version, GoalInput input, bool? archived, CancellationToken ct)
    {
        var goal = await db.Set<Goal>().SingleOrDefaultAsync(g => g.Id == id, ct) ?? throw HubException.NotFound("Obiettivo");
        VersionCheck.Ensure(goal, version);
        var before = goal.AuditView();
        if (input.Name is not null || input.OwnerStaffUserId is not null || input.DueDate is not null || input.Description is not null || input.FolderId is not null)
            await SetAsync(goal, input with { Name = input.Name ?? goal.Name, OwnerStaffUserId = input.OwnerStaffUserId ?? goal.OwnerStaffUserId,
                Description = input.Description ?? goal.Description, DueDate = input.DueDate ?? goal.DueDate, FolderId = input.FolderId ?? goal.FolderId }, me, ct);
        if (archived is { } a) goal.Archive(a);
        audit.Record(me, "goal.updated", "Goal", id, before, goal.AuditView());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task SetAsync(Goal goal, GoalInput input, Guid me, CancellationToken ct)
    {
        var owner = input.OwnerStaffUserId ?? me;
        if (!await db.Set<StaffUser>().AnyAsync(s => s.Id == owner && s.IsActive, ct)) throw HubException.NotFound("Responsabile");
        if (input.FolderId is { } f && !await db.Set<GoalFolder>().AnyAsync(x => x.Id == f, ct)) throw HubException.NotFound("Cartella");
        goal.Set(input.Name ?? "", input.Description, owner, input.DueDate, input.FolderId);
    }

    public async Task<GoalView> AddTargetAsync(Guid me, Guid goalId, GoalTargetInput input, CancellationToken ct)
    {
        if (!await db.Set<Goal>().AnyAsync(g => g.Id == goalId, ct)) throw HubException.NotFound("Obiettivo");
        var count = await db.Set<GoalTarget>().CountAsync(t => t.GoalId == goalId, ct);
        if (count >= Goal.MaxTargets) throw HubException.Validation($"Al massimo {Goal.MaxTargets} traguardi per obiettivo.");
        var target = GoalTarget.Create(goalId, input.Kind ?? throw HubException.Validation("Scegli il tipo di traguardo."), count + 1);
        await SetTargetAsync(target, input, ct);
        db.Set<GoalTarget>().Add(target);
        audit.Record(me, "goal.target_added", "Goal", goalId, null, target.AuditView());
        await db.SaveChangesAsync(ct);
        return await GetAsync(goalId, ct);
    }

    public async Task<GoalView> UpdateTargetAsync(Guid me, Guid goalId, Guid targetId, int? version, GoalTargetInput input, CancellationToken ct)
    {
        var target = await db.Set<GoalTarget>().SingleOrDefaultAsync(t => t.Id == targetId && t.GoalId == goalId, ct) ?? throw HubException.NotFound("Traguardo");
        VersionCheck.Ensure(target, version);
        var before = target.AuditView();
        await SetTargetAsync(target, input with { Name = input.Name ?? target.Name, StartValue = input.StartValue ?? target.StartValue,
            TargetValue = input.TargetValue ?? target.TargetValue, ProjectId = input.ProjectId ?? target.ProjectId }, ct);
        audit.Record(me, "goal.target_updated", "Goal", goalId, before, target.AuditView());
        await db.SaveChangesAsync(ct);
        return await GetAsync(goalId, ct);
    }

    public async Task<GoalView> RemoveTargetAsync(Guid me, Guid goalId, Guid targetId, CancellationToken ct)
    {
        var target = await db.Set<GoalTarget>().SingleOrDefaultAsync(t => t.Id == targetId && t.GoalId == goalId, ct) ?? throw HubException.NotFound("Traguardo");
        db.Set<GoalTarget>().Remove(target);
        audit.Record(me, "goal.target_removed", "Goal", goalId, target.AuditView(), null);
        await db.SaveChangesAsync(ct);
        return await GetAsync(goalId, ct);
    }

    private async Task SetTargetAsync(GoalTarget target, GoalTargetInput input, CancellationToken ct)
    {
        if (input.ProjectId is { } pid && !await db.Set<Project>().AnyAsync(p => p.Id == pid, ct)) throw HubException.NotFound("Progetto");
        target.Set(input.Name ?? "", input.StartValue, input.TargetValue, input.ProjectId);
        if (target.Kind != GoalTargetKind.Tasks || input.TaskIds is null) return;
        var ids = input.TaskIds.Distinct().ToList();
        if (ids.Count > 500) throw HubException.Validation("Al massimo 500 attività per traguardo.");
        var existing = await db.Set<WorkTask>().Where(t => ids.Contains(t.Id) && t.DeletedAt == null).Select(t => t.Id).ToListAsync(ct);
        if (existing.Count != ids.Count) throw HubException.NotFound("Attività");
        db.Set<GoalTargetTask>().RemoveRange(await db.Set<GoalTargetTask>().Where(x => x.TargetId == target.Id).ToListAsync(ct));
        foreach (var id in ids) db.Set<GoalTargetTask>().Add(new GoalTargetTask(target.Id, id));
    }

    /// <summary>The value of a numeric or yes/no target: the goal's owner or a Super Administrator (REQ-PRJ-309).</summary>
    public async Task<GoalView> SetValueAsync(Guid me, Guid goalId, Guid targetId, decimal? value, bool? done, string? note, CancellationToken ct)
    {
        var goal = await db.Set<Goal>().AsNoTracking().SingleOrDefaultAsync(g => g.Id == goalId, ct) ?? throw HubException.NotFound("Obiettivo");
        if (goal.OwnerStaffUserId != me && !await db.Set<StaffUser>().AnyAsync(s => s.Id == me && s.IsSuperAdmin, ct)) throw HubException.Forbidden("Il valore lo aggiorna il responsabile dell'obiettivo.");
        var target = await db.Set<GoalTarget>().SingleOrDefaultAsync(t => t.Id == targetId && t.GoalId == goalId, ct) ?? throw HubException.NotFound("Traguardo");
        var old = target.Kind == GoalTargetKind.Boolean ? (target.Done ? 1 : 0) : target.CurrentValue;
        target.Update(value, done);
        var now = target.Kind == GoalTargetKind.Boolean ? (target.Done ? 1 : 0) : target.CurrentValue;
        db.Set<GoalTargetUpdate>().Add(GoalTargetUpdate.Create(targetId, old, now, note, me, clock.GetUtcNow()));
        audit.Record(me, "goal.target_value", "Goal", goalId, new { target = targetId, value = old }, new { target = targetId, value = now });
        await db.SaveChangesAsync(ct);
        return await GetAsync(goalId, ct);
    }

    public async Task<IReadOnlyList<GoalTargetHistoryRow>> HistoryAsync(Guid goalId, Guid targetId, CancellationToken ct)
    {
        if (!await db.Set<GoalTarget>().AnyAsync(t => t.Id == targetId && t.GoalId == goalId, ct)) throw HubException.NotFound("Traguardo");
        return await db.Set<GoalTargetUpdate>().AsNoTracking().Where(u => u.TargetId == targetId).OrderByDescending(u => u.At).Take(200)
            .Join(db.Set<StaffUser>(), u => u.StaffUserId, s => s.Id, (u, s) => new GoalTargetHistoryRow(u.At, u.OldValue, u.NewValue, u.Note, s.DisplayName))
            .ToListAsync(ct);
    }

    private async Task<IReadOnlyList<GoalView>> ViewsAsync(IReadOnlyList<Goal> goals, CancellationToken ct)
    {
        if (goals.Count == 0) return [];
        var ids = goals.Select(g => g.Id).ToList();
        var targets = await db.Set<GoalTarget>().AsNoTracking().Where(t => ids.Contains(t.GoalId)).OrderBy(t => t.SortOrder).ToListAsync(ct);
        var targetIds = targets.Select(t => t.Id).ToList();
        var links = await db.Set<GoalTargetTask>().AsNoTracking().Where(x => targetIds.Contains(x.TargetId)).ToListAsync(ct);
        var taskIds = links.Select(l => l.TaskId).Distinct().ToList();
        var taskDone = await db.Set<WorkTask>().AsNoTracking().Where(t => taskIds.Contains(t.Id) && t.DeletedAt == null)
            .ToDictionaryAsync(t => t.Id, t => t.Status == WorkTaskStatus.Done, ct);
        var projectIds = targets.Where(t => t.ProjectId != null).Select(t => t.ProjectId!.Value).Distinct().ToList();
        var projectCounts = await db.Set<WorkTask>().AsNoTracking().Where(t => t.ProjectId != null && projectIds.Contains(t.ProjectId.Value) && t.DeletedAt == null && t.ParentTaskId == null)
            .GroupBy(t => t.ProjectId).Select(g => new { g.Key, Done = g.Count(t => t.Status == WorkTaskStatus.Done), Total = g.Count() })
            .ToDictionaryAsync(x => x.Key!.Value, x => (x.Done, x.Total), ct);
        var projectNames = await db.Set<Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var ownerIds = goals.Select(g => g.OwnerStaffUserId).Distinct().ToList();
        var owners = await db.Set<StaffUser>().AsNoTracking().Where(s => ownerIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        var folderIds = goals.Where(g => g.FolderId != null).Select(g => g.FolderId!.Value).Distinct().ToList();
        var folders = await db.Set<GoalFolder>().AsNoTracking().Where(f => folderIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return goals.Select(g =>
        {
            var views = targets.Where(t => t.GoalId == g.Id).Select(t =>
            {
                var mine = links.Where(l => l.TargetId == t.Id && taskDone.ContainsKey(l.TaskId)).Select(l => l.TaskId).ToList();
                var (done, total) = t.Kind switch
                {
                    GoalTargetKind.Tasks => (mine.Count(id => taskDone[id]), mine.Count),
                    GoalTargetKind.Project => projectCounts.GetValueOrDefault(t.ProjectId ?? 0),
                    _ => (0, 0),
                };
                return new GoalTargetView(t.Id, t.Name, t.Kind, t.StartValue, t.CurrentValue, t.TargetValue, t.Done, t.ProjectId,
                    t.ProjectId is { } p ? projectNames.GetValueOrDefault(p) : null, mine, done, total, t.Progress(done, total), t.Version);
            }).ToList();
            var progress = views.Count == 0 ? 0 : Math.Round(views.Average(v => v.Progress), 1);
            return new GoalView(g.Id, g.FolderId, g.FolderId is { } f ? folders.GetValueOrDefault(f) : null, g.Name, g.Description,
                new TaskPerson(g.OwnerStaffUserId, owners.GetValueOrDefault(g.OwnerStaffUserId) ?? "—"), g.DueDate, g.IsArchived,
                !g.IsArchived && progress < 100 && g.DueDate is { } d && d < today, progress, views, g.Version);
        }).ToList();
    }
}
