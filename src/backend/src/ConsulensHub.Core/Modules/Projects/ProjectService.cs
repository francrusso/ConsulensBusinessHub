using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Projects;

public sealed record SpaceView(Guid Id, string Name, Guid? TeamId, string? TeamName, string? Color, bool IsArchived, IReadOnlyList<TaskPerson> Members,
    int ActiveProjects, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record ProjectSummary(long Id, string Number, string Name, Guid SpaceId, string SpaceName, TaskPerson? Owner, DateOnly? StartDate,
    DateOnly? DueDate, ProjectState Status, int TasksDone, int TasksTotal, bool Overdue, int Version, Guid? FolderId = null, string? FolderName = null)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record ProjectStatusView(Guid Id, string Name, string? Color, int SortOrder, WorkTaskStatus Category, int Tasks);

public sealed record ProjectDetail(ProjectSummary Project, string? Description, IReadOnlyList<ProjectStatusView> Statuses);

public sealed record NewProject(Guid SpaceId, string Name, string? Description, Guid? OwnerStaffUserId, DateOnly? StartDate, DateOnly? DueDate);

public sealed record ProjectChange(string? Name, string? Description, bool ClearDescription, Guid? OwnerStaffUserId, bool ChangeOwner, DateOnly? StartDate,
    DateOnly? DueDate, bool ChangeDates, ProjectState? Status, Guid? SpaceId);

/// <summary>A status as sent by the editor: Id null for a new one; the order of the list is the order of the board.</summary>
public sealed record ProjectStatusInput(Guid? Id, string Name, string? Color, WorkTaskStatus Category);

/// <summary>
/// Spaces and projects (base of phase 5, REQ-PRJ-001…004, B.15). The tasks of a project are the operational tasks (WorkTaskService);
/// here live the containers, the custom statuses and the progress. Spaces are configured by a Super Administrator.
/// </summary>
public sealed class ProjectService(HubDbContext db, AuditTrail audit, TimeProvider clock, Sync.SourceGuard guard)
{
    public const string EntityType = "Project";
    public const int MaxStatuses = 20;

    // ---------------------------------------------------------------- spaces

    public async Task<IReadOnlyList<SpaceView>> SpacesAsync(CancellationToken ct)
    {
        var spaces = await db.Set<Space>().AsNoTracking().Include(s => s.Members).OrderBy(s => s.IsArchived).ThenBy(s => s.Name).ToListAsync(ct);
        return await SpaceViewsAsync(spaces, ct);
    }

    public async Task<SpaceView> CreateSpaceAsync(Guid me, string name, Guid? teamId, string? color, IReadOnlyCollection<Guid>? members, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        if (teamId is { } t && !await db.Set<Team>().AnyAsync(x => x.Id == t, ct)) throw HubException.Validation("Il team non esiste.");
        var space = Space.Create(name, teamId, color, clock.GetUtcNow());
        space.SetMembers(await ValidStaffAsync(members, ct));
        db.Set<Space>().Add(space);
        audit.Record(me, "space.created", "Space", space.Id, after: space.AuditView());
        await db.SaveChangesAsync(ct);
        return (await SpaceViewsAsync([space], ct))[0];
    }

    public async Task<SpaceView> UpdateSpaceAsync(Guid me, Guid id, int? expectedVersion, string? name, string? color, bool? isArchived,
        IReadOnlyCollection<Guid>? members, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var space = await db.Set<Space>().Include(s => s.Members).SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw HubException.NotFound("Spazio");
        guard.EnsureEditable(false, space.ClickUpId != null);
        VersionCheck.Ensure(space, expectedVersion);
        var before = space.AuditView();
        if (name is not null || color is not null) space.Set(name ?? space.Name, color ?? space.Color);
        if (isArchived is { } archived && archived != space.IsArchived) space.Archive(archived);
        if (members is not null) space.SetMembers(await ValidStaffAsync(members, ct));
        audit.Record(me, "space.updated", "Space", space.Id, before, space.AuditView());
        await db.SaveChangesAsync(ct);
        return (await SpaceViewsAsync([space], ct))[0];
    }

    // ---------------------------------------------------------------- projects

    public async Task<IReadOnlyList<ProjectSummary>> ListAsync(Guid? spaceId, ProjectState? status, CancellationToken ct)
    {
        var q = db.Set<Project>().AsNoTracking();
        if (spaceId is { } s) q = q.Where(p => p.SpaceId == s);
        q = status is { } st ? q.Where(p => p.Status == st) : q.Where(p => p.Status != ProjectState.Archived);
        var projects = await q.OrderBy(p => p.DueDate == null).ThenBy(p => p.DueDate).ThenBy(p => p.Name).Take(500).ToListAsync(ct);
        return await SummariesAsync(projects, ct);
    }

    public async Task<ProjectDetail> GetAsync(long id, CancellationToken ct)
    {
        var project = await db.Set<Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw HubException.NotFound("Progetto");
        return await DetailAsync(project, ct);
    }

    public async Task<ProjectDetail> CreateAsync(Guid me, NewProject input, CancellationToken ct)
    {
        await RequireOpenSpaceAsync(input.SpaceId, ct);
        if (input.OwnerStaffUserId is { } owner) await RequireStaffAsync(owner, ct);
        var project = Project.Create(input.SpaceId, input.Name, input.Description, input.OwnerStaffUserId, input.StartDate, input.DueDate, clock.GetUtcNow());
        db.Set<Project>().Add(project);
        await db.SaveChangesAsync(ct);
        db.Set<ProjectStatus>().AddRange(ProjectStatus.Defaults(project.Id));
        audit.Record(me, "project.created", EntityType, project.Id, after: project.AuditView());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(project, ct);
    }

    public async Task<ProjectDetail> UpdateAsync(Guid me, long id, int? expectedVersion, ProjectChange change, CancellationToken ct)
    {
        var project = await db.Set<Project>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw HubException.NotFound("Progetto");
        VersionCheck.Ensure(project, expectedVersion);
        guard.EnsureEditable(false, project.ClickUpId != null);
        var before = project.AuditView();
        if (change.ChangeOwner && change.OwnerStaffUserId is { } owner) await RequireStaffAsync(owner, ct);
        if (change.Name is not null || change.Description is not null || change.ClearDescription || change.ChangeOwner || change.ChangeDates)
        {
            project.Set(change.Name ?? project.Name,
                change.ClearDescription ? null : change.Description ?? project.Description,
                change.ChangeOwner ? change.OwnerStaffUserId : project.OwnerStaffUserId,
                change.ChangeDates ? change.StartDate : project.StartDate,
                change.ChangeDates ? change.DueDate : project.DueDate);
        }
        if (change.SpaceId is { } spaceId && spaceId != project.SpaceId)
        {
            await RequireOpenSpaceAsync(spaceId, ct);
            project.MoveTo(spaceId);
        }
        if (change.Status is { } status && status != project.Status) project.SetStatus(status);
        audit.Record(me, "project.updated", EntityType, project.Id, before, project.AuditView());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(project, ct);
    }

    /// <summary>
    /// Replaces the statuses of a project (REQ-PRJ-003). A status still used by tasks is removed only by saying where they go: moves maps
    /// the removed status to the index of the new list. Tasks follow the category of their status (Status, completion).
    /// </summary>
    public async Task<ProjectDetail> SetStatusesAsync(Guid me, long id, int? expectedVersion, IReadOnlyList<ProjectStatusInput> input,
        IReadOnlyDictionary<Guid, int>? moves, CancellationToken ct)
    {
        var project = await db.Set<Project>().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw HubException.NotFound("Progetto");
        VersionCheck.Ensure(project, expectedVersion);
        guard.EnsureEditable(false, project.ClickUpId != null);
        if (input.Count is 0 or > MaxStatuses) throw HubException.Validation($"Da 1 a {MaxStatuses} stati.");
        if (!input.Any(s => s.Category == WorkTaskStatus.Todo) || !input.Any(s => s.Category == WorkTaskStatus.Done))
            throw HubException.Validation("Serve almeno uno stato «da fare» e uno «fatto».");
        if (input.Select(s => (s.Name ?? "").Trim().ToLowerInvariant()).Distinct().Count() != input.Count)
            throw HubException.Validation("Due stati hanno lo stesso nome.");

        var current = await db.Set<ProjectStatus>().Where(s => s.ProjectId == id).ToListAsync(ct);
        var before = current.OrderBy(s => s.SortOrder).Select(s => new { s.Name, s.Category }).ToList();
        var byId = current.ToDictionary(s => s.Id);
        if (input.Any(s => s.Id is { } sid && !byId.ContainsKey(sid))) throw HubException.Validation("Uno degli stati non appartiene al progetto.");
        if (input.Where(s => s.Id is not null).Select(s => s.Id).Distinct().Count() != input.Count(s => s.Id is not null))
            throw HubException.Validation("Uno stato compare due volte.");

        var final = new List<ProjectStatus>();
        for (var i = 0; i < input.Count; i++)
        {
            var s = input[i];
            if (s.Id is { } sid)
            {
                byId[sid].Update(s.Name, s.Color, i + 1, s.Category);
                final.Add(byId[sid]);
            }
            else
            {
                var created = ProjectStatus.Create(id, s.Name, s.Color, i + 1, s.Category);
                db.Set<ProjectStatus>().Add(created);
                final.Add(created);
            }
        }

        var kept = final.Select(s => s.Id).ToHashSet();
        var removed = current.Where(s => !kept.Contains(s.Id)).ToList();
        var tasks = await db.Set<WorkTask>().Where(t => t.ProjectId == id && t.ProjectStatusId != null).ToListAsync(ct);
        var now = clock.GetUtcNow();
        foreach (var gone in removed)
        {
            var using_ = tasks.Where(t => t.ProjectStatusId == gone.Id && t.DeletedAt == null).ToList();
            var all = tasks.Where(t => t.ProjectStatusId == gone.Id).ToList();
            if (using_.Count > 0 && (moves is null || !moves.TryGetValue(gone.Id, out var index) || index < 0 || index >= final.Count))
                throw HubException.Validation($"Indica dove spostare le {using_.Count} attività dello stato «{gone.Name}».");
            var target = final[moves is not null && moves.TryGetValue(gone.Id, out var ix) && ix >= 0 && ix < final.Count ? ix
                : final.FindIndex(f => f.Category == gone.Category) is var same and >= 0 ? same : 0];
            foreach (var t in all) t.SetProject(id, target.Id, target.Category, me, now);
            db.Set<ProjectStatus>().Remove(gone);
        }
        // A status whose category changed takes its tasks along (e.g. "Revisione" from in progress to done).
        foreach (var t in tasks.Where(t => t.ProjectStatusId is { } sid && byId.TryGetValue(sid, out var s) && kept.Contains(sid) && t.Status != s.Category))
            t.SetProject(id, t.ProjectStatusId, byId[t.ProjectStatusId!.Value].Category, me, now);

        project.Touch();
        audit.Record(me, "project.statuses_changed", EntityType, project.Id, before, final.Select(s => new { s.Name, s.Category }).ToList());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(project, ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<ProjectDetail> DetailAsync(Project project, CancellationToken ct)
    {
        var counts = await db.Set<WorkTask>().AsNoTracking().Where(t => t.ProjectId == project.Id && t.DeletedAt == null && t.ProjectStatusId != null)
            .GroupBy(t => t.ProjectStatusId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var statuses = await db.Set<ProjectStatus>().AsNoTracking().Where(s => s.ProjectId == project.Id).OrderBy(s => s.SortOrder).ToListAsync(ct);
        return new ProjectDetail((await SummariesAsync([project], ct))[0], project.Description,
            statuses.Select(s => new ProjectStatusView(s.Id, s.Name, s.Color, s.SortOrder, s.Category, counts.GetValueOrDefault(s.Id))).ToList());
    }

    private async Task<List<ProjectSummary>> SummariesAsync(IReadOnlyList<Project> projects, CancellationToken ct)
    {
        var ids = projects.Select(p => p.Id).ToList();
        var progress = await db.Set<WorkTask>().AsNoTracking().Where(t => t.ProjectId != null && ids.Contains(t.ProjectId.Value) && t.DeletedAt == null)
            .GroupBy(t => t.ProjectId!.Value)
            .Select(g => new { g.Key, Done = g.Count(t => t.Status == WorkTaskStatus.Done), Total = g.Count() })
            .ToDictionaryAsync(x => x.Key, ct);
        var spaceIds = projects.Select(p => p.SpaceId).Distinct().ToList();
        var spaces = await db.Set<Space>().AsNoTracking().Where(s => spaceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var folderIds = projects.Where(p => p.FolderId != null).Select(p => p.FolderId!.Value).Distinct().ToList();
        var folders = await db.Set<ProjectFolder>().AsNoTracking().Where(f => folderIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
        var people = await PeopleAsync(projects.Where(p => p.OwnerStaffUserId != null).Select(p => p.OwnerStaffUserId!.Value), ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return projects.Select(p =>
        {
            var pr = progress.GetValueOrDefault(p.Id);
            return new ProjectSummary(p.Id, p.Number, p.Name, p.SpaceId, spaces.GetValueOrDefault(p.SpaceId, "—"),
                p.OwnerStaffUserId is { } o ? people.GetValueOrDefault(o) : null, p.StartDate, p.DueDate, p.Status, pr?.Done ?? 0, pr?.Total ?? 0,
                p.Status is ProjectState.Active or ProjectState.OnHold && p.DueDate is { } due && due < today, p.Version, p.FolderId,
                p.FolderId is { } f ? folders.GetValueOrDefault(f) : null) { ManagedBy = guard.ManagedBy(false, p.ClickUpId != null) };
        }).ToList();
    }

    private async Task<List<SpaceView>> SpaceViewsAsync(IReadOnlyList<Space> spaces, CancellationToken ct)
    {
        var ids = spaces.Select(s => s.Id).ToList();
        var active = await db.Set<Project>().AsNoTracking().Where(p => ids.Contains(p.SpaceId) && p.Status != ProjectState.Archived)
            .GroupBy(p => p.SpaceId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var teamIds = spaces.Where(s => s.TeamId != null).Select(s => s.TeamId!.Value).Distinct().ToList();
        var teams = await db.Set<Team>().AsNoTracking().Where(t => teamIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var people = await PeopleAsync(spaces.SelectMany(s => s.Members.Select(m => m.StaffUserId)), ct);
        return spaces.Select(s => new SpaceView(s.Id, s.Name, s.TeamId, s.TeamId is { } t ? teams.GetValueOrDefault(t) : null, s.Color, s.IsArchived,
            s.Members.Select(m => people.GetValueOrDefault(m.StaffUserId)).OfType<TaskPerson>().OrderBy(p => p.Name).ToList(),
            active.GetValueOrDefault(s.Id), s.Version) { ManagedBy = guard.ManagedBy(false, s.ClickUpId != null) }).ToList();
    }

    private async Task<Dictionary<Guid, TaskPerson>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.StaffUsers.AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new TaskPerson(s.Id, s.DisplayName), ct);
    }

    private async Task<IReadOnlySet<Guid>> ValidStaffAsync(IReadOnlyCollection<Guid>? ids, CancellationToken ct)
    {
        var set = (ids ?? []).ToHashSet();
        if (set.Count > 200) throw HubException.Validation("Al massimo 200 membri.");
        if (await db.StaffUsers.CountAsync(s => set.Contains(s.Id), ct) != set.Count) throw HubException.Validation("Una delle persone non esiste.");
        return set;
    }

    private async Task RequireStaffAsync(Guid id, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == id && s.IsActive, ct)) throw HubException.Validation("Il responsabile non è una persona attiva.");
    }

    private async Task RequireOpenSpaceAsync(Guid spaceId, CancellationToken ct)
    {
        var space = await db.Set<Space>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == spaceId, ct) ?? throw HubException.Validation("Lo spazio non esiste.");
        if (space.IsArchived) throw HubException.Validation("Lo spazio è archiviato.");
    }

    private async Task RequireSuperAdminAsync(Guid me, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Solo un Super Amministratore configura gli spazi.");
    }
}
