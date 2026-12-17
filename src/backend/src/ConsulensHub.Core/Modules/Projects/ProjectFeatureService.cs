using System.Globalization;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Projects;

public sealed record FolderView(Guid Id, Guid SpaceId, string Name, Guid? MicroTeamId, int SortOrder, bool IsArchived, int Projects, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record CustomFieldView(Guid Id, Guid? SpaceId, long? ProjectId, string Name, CustomFieldType Type, IReadOnlyList<FieldOption> Options,
    int SortOrder, bool IsArchived, int Values, int Version);

public sealed record NewCustomField(Guid? SpaceId, long? ProjectId, string Name, CustomFieldType Type, IReadOnlyList<FieldOption>? Options);

public sealed record CustomFieldChange(string? Name, IReadOnlyList<FieldOption>? Options, int? SortOrder, bool? IsArchived, bool ConfirmRemovedOptions);

/// <summary>One row of the table view (REQ-PRJ-106): the task with the values of the fields, keyed by field id.</summary>
public sealed record TableRow(TaskSummary Task, IReadOnlyDictionary<Guid, object?> Fields);

public sealed record TablePage(IReadOnlyList<CustomFieldView> Fields, IReadOnlyList<TableRow> Rows, int Total, string? NextCursor);

/// <summary>A filter of the table: a standard column (status, assignee, priority, due) or a field id, with an operator.</summary>
public sealed record TableFilter(string Column, string Op, string? Value);

public sealed record TableQuery(string? Sort = null, bool Descending = false, IReadOnlyList<TableFilter>? Filters = null, bool IncludeDone = true);

/// <summary>
/// Folders, custom fields and the table view of the projects (first release of phase 5, REQ-PRJ-101, 105, 106; B.18). The folders of the micro
/// teams are kept here too (D-046): the Worker calls <see cref="SyncMicroTeamFoldersAsync"/>.
/// </summary>
public sealed class ProjectFeatureService(HubDbContext db, AuditTrail audit, TimeProvider clock, Sync.SourceGuard guard)
{
    public const int MaxFoldersPerSpace = 100;
    public const int MaxFieldsPerOwner = 50;
    public const int MaxTableRows = 2000;
    /// <summary>AppSettings key of the space that holds the micro team folders; without it, the space named "Operativo".</summary>
    public const string MicroTeamSpaceKey = "Projects:MicroTeamSpaceId";
    public const string MicroTeamSpaceDefaultName = "Operativo";

    // ---------------------------------------------------------------- folders

    public async Task<IReadOnlyList<FolderView>> FoldersAsync(Guid spaceId, CancellationToken ct)
    {
        var folders = await db.Set<ProjectFolder>().AsNoTracking().Where(f => f.SpaceId == spaceId).OrderBy(f => f.IsArchived).ThenBy(f => f.SortOrder)
            .ThenBy(f => f.Name).ToListAsync(ct);
        return await FolderViewsAsync(folders, ct);
    }

    public async Task<FolderView> CreateFolderAsync(Guid me, Guid spaceId, string name, CancellationToken ct)
    {
        var space = await db.Set<Space>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == spaceId, ct) ?? throw HubException.NotFound("Spazio");
        if (space.IsArchived) throw HubException.Validation("Lo spazio è archiviato.");
        var count = await db.Set<ProjectFolder>().CountAsync(f => f.SpaceId == spaceId, ct);
        if (count >= MaxFoldersPerSpace) throw HubException.Validation($"Al massimo {MaxFoldersPerSpace} cartelle per spazio.");
        var folder = ProjectFolder.Create(spaceId, name, null, count + 1, clock.GetUtcNow());
        db.Set<ProjectFolder>().Add(folder);
        audit.Record(me, "folder.created", "ProjectFolder", folder.Id, after: folder.AuditView());
        await db.SaveChangesAsync(ct);
        return (await FolderViewsAsync([folder], ct))[0];
    }

    public async Task<FolderView> UpdateFolderAsync(Guid me, Guid id, int? expectedVersion, string? name, int? sortOrder, bool? isArchived, CancellationToken ct)
    {
        var folder = await db.Set<ProjectFolder>().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw HubException.NotFound("Cartella");
        VersionCheck.Ensure(folder, expectedVersion);
        guard.EnsureEditable(false, folder.ClickUpId != null);
        if (folder.MicroTeamId is not null && (name is not null || isArchived is not null))
            throw HubException.Validation("La cartella di un micro team segue il micro team: si rinomina e si archivia da sola.");
        var before = folder.AuditView();
        if (name is not null) folder.Rename(name);
        if (sortOrder is { } order) folder.Order(Math.Clamp(order, 0, 10_000));
        if (isArchived is { } archived && archived != folder.IsArchived)
        {
            if (archived && await db.Set<Project>().AnyAsync(p => p.FolderId == id && p.Status != ProjectState.Archived, ct))
                throw HubException.Validation("La cartella contiene progetti non archiviati: spostali o archiviali prima.");
            folder.Archive(archived);
        }
        audit.Record(me, "folder.updated", "ProjectFolder", folder.Id, before, folder.AuditView());
        await db.SaveChangesAsync(ct);
        return (await FolderViewsAsync([folder], ct))[0];
    }

    /// <summary>Puts a project in a folder of its space, or directly in the space with null (REQ-PRJ-101).</summary>
    public async Task MoveProjectAsync(Guid me, long projectId, int? expectedVersion, Guid? folderId, CancellationToken ct)
    {
        var project = await db.Set<Project>().SingleOrDefaultAsync(p => p.Id == projectId, ct) ?? throw HubException.NotFound("Progetto");
        VersionCheck.Ensure(project, expectedVersion);
        guard.EnsureEditable(false, project.ClickUpId != null);
        if (folderId is { } fid)
        {
            var folder = await db.Set<ProjectFolder>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == fid, ct) ?? throw HubException.Validation("La cartella non esiste.");
            if (folder.SpaceId != project.SpaceId) throw HubException.Validation("La cartella è di un altro spazio.");
            if (folder.IsArchived) throw HubException.Validation("La cartella è archiviata.");
        }
        if (project.FolderId == folderId) return;
        var before = project.AuditView();
        project.SetFolder(folderId);
        audit.Record(me, "project.updated", ProjectService.EntityType, project.Id, before, project.AuditView());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Keeps one folder per active micro team in the micro team space (D-046): created with the micro team's name, renamed when it changes,
    /// archived when the micro team is deactivated. Nothing happens when that space does not exist. Returns the number of changes.
    /// </summary>
    public async Task<int> SyncMicroTeamFoldersAsync(CancellationToken ct)
    {
        var spaceId = await MicroTeamSpaceAsync(ct);
        if (spaceId is null) return 0;
        var teams = await db.MicroTeams.AsNoTracking().ToListAsync(ct);
        var folders = await db.Set<ProjectFolder>().Where(f => f.MicroTeamId != null).ToListAsync(ct);
        var byTeam = folders.ToDictionary(f => f.MicroTeamId!.Value);
        var unlinked = await db.Set<ProjectFolder>().Where(f => f.SpaceId == spaceId && f.MicroTeamId == null).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var changes = 0;
        var order = await db.Set<ProjectFolder>().Where(f => f.SpaceId == spaceId).Select(f => (int?)f.SortOrder).MaxAsync(ct) ?? 0;
        foreach (var team in teams)
        {
            if (byTeam.TryGetValue(team.Id, out var folder))
            {
                if (folder.Name != team.Name && team.Name.Length <= ProjectFolder.MaxNameLength) { folder.Rename(team.Name); changes++; }
                if (folder.IsArchived == team.IsActive) { folder.Archive(!team.IsActive); changes++; }
                continue;
            }
            if (!team.IsActive) continue;
            // A folder with the micro team's name (made by hand or imported from ClickUp, D-046) is linked instead of doubled.
            var same = unlinked.FirstOrDefault(f => string.Equals(f.Name.Trim(), team.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (same is not null)
            {
                same.LinkMicroTeam(team.Id);
                unlinked.Remove(same);
            }
            else db.Set<ProjectFolder>().Add(ProjectFolder.Create(spaceId.Value, team.Name.Length > ProjectFolder.MaxNameLength ? team.Name[..ProjectFolder.MaxNameLength] : team.Name,
                team.Id, ++order, now));
            changes++;
        }
        if (changes > 0)
        {
            audit.Record(null, "folder.microteams_synced", "ProjectFolder", spaceId.Value, after: new { Changes = changes });
            await db.SaveChangesAsync(ct);
        }
        return changes;
    }

    public async Task<Guid?> MicroTeamSpaceAsync(CancellationToken ct)
    {
        var setting = await db.Set<AppSetting>().AsNoTracking().Where(s => s.Key == MicroTeamSpaceKey).Select(s => s.Value).SingleOrDefaultAsync(ct);
        if (Guid.TryParse(setting, out var id) && await db.Set<Space>().AnyAsync(s => s.Id == id && !s.IsArchived, ct)) return id;
        return await db.Set<Space>().Where(s => !s.IsArchived && s.Name == MicroTeamSpaceDefaultName).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
    }

    // ---------------------------------------------------------------- custom fields

    /// <summary>Fields of a project (its own and its space's), or of a space only.</summary>
    public async Task<IReadOnlyList<CustomFieldView>> FieldsAsync(long? projectId, Guid? spaceId, bool includeArchived, CancellationToken ct)
    {
        if (projectId is { } pid)
            spaceId = await db.Set<Project>().Where(p => p.Id == pid).Select(p => (Guid?)p.SpaceId).SingleOrDefaultAsync(ct) ?? throw HubException.NotFound("Progetto");
        if (spaceId is null) throw HubException.Validation("Indica il progetto o lo spazio.");
        var q = db.Set<CustomField>().AsNoTracking().Where(f => f.SpaceId == spaceId || (projectId != null && f.ProjectId == projectId));
        if (!includeArchived) q = q.Where(f => !f.IsArchived);
        var fields = await q.ToListAsync(ct);
        return await FieldViewsAsync(fields.OrderBy(f => f.ProjectId is null ? 0 : 1).ThenBy(f => f.SortOrder).ThenBy(f => f.Name).ToList(), ct);
    }

    /// <summary>A space field is valid in all its projects, so it needs projects.manage (SECURITY §15.1).</summary>
    public async Task<CustomFieldView> CreateFieldAsync(Guid me, NewCustomField input, bool canManage, CancellationToken ct)
    {
        if (input.SpaceId is { } sid)
        {
            if (!canManage) throw HubException.Forbidden("I campi di uno spazio li crea un Super Amministratore.");
            if (!await db.Set<Space>().AnyAsync(s => s.Id == sid && !s.IsArchived, ct)) throw HubException.Validation("Lo spazio non esiste o è archiviato.");
        }
        if (input.ProjectId is { } pid && !await db.Set<Project>().AnyAsync(p => p.Id == pid && p.Status != ProjectState.Archived, ct))
            throw HubException.Validation("Il progetto non esiste o è archiviato.");
        var count = await db.Set<CustomField>().CountAsync(f => (input.SpaceId != null && f.SpaceId == input.SpaceId) || (input.ProjectId != null && f.ProjectId == input.ProjectId), ct);
        if (count >= MaxFieldsPerOwner) throw HubException.Validation($"Al massimo {MaxFieldsPerOwner} campi.");
        var field = CustomField.Create(input.SpaceId, input.ProjectId, input.Name, input.Type, input.Options, count + 1, clock.GetUtcNow());
        db.Set<CustomField>().Add(field);
        audit.Record(me, "custom_field.created", "CustomField", field.Id, after: field.AuditView());
        await db.SaveChangesAsync(ct);
        return (await FieldViewsAsync([field], ct))[0];
    }

    /// <summary>The type never changes; removing an option still in use asks for a confirmation and empties those values (API §Progetti completi).</summary>
    public async Task<CustomFieldView> UpdateFieldAsync(Guid me, Guid id, int? expectedVersion, CustomFieldChange change, bool canManage, CancellationToken ct)
    {
        var field = await db.Set<CustomField>().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw HubException.NotFound("Campo");
        VersionCheck.Ensure(field, expectedVersion);
        if (field.SpaceId is not null && !canManage) throw HubException.Forbidden("I campi di uno spazio li modifica un Super Amministratore.");
        var before = field.AuditView();
        if (change.Name is not null) field.Rename(change.Name);
        if (change.Options is not null)
        {
            var removed = field.OptionList.Select(o => o.Id).Except(change.Options.Where(o => !string.IsNullOrWhiteSpace(o.Id)).Select(o => o.Id.Trim())).ToHashSet();
            if (removed.Count > 0)
            {
                var values = await db.Set<WorkTaskFieldValue>().Where(v => v.FieldId == id).ToListAsync(ct);
                var touched = values.Where(v => Uses(field.Type, v.Value, removed)).ToList();
                if (touched.Count > 0 && !change.ConfirmRemovedOptions)
                    throw new HubException(HubErrorKind.Conflict, $"Le opzioni tolte sono usate in {touched.Count} attività: conferma per svuotare quei valori.")
                    { Details = new { code = "options-in-use", tasks = touched.Count } };
                var now = clock.GetUtcNow();
                foreach (var v in touched)
                {
                    if (field.Type == CustomFieldType.MultiSelect)
                    {
                        var left = (JsonSerializer.Deserialize<List<string>>(v.Value) ?? []).Where(x => !removed.Contains(x)).ToList();
                        if (left.Count > 0) { v.Set(JsonSerializer.Serialize(left), me, now); continue; }
                    }
                    db.Set<WorkTaskFieldValue>().Remove(v);
                }
            }
            field.SetOptions(change.Options);
        }
        if (change.SortOrder is { } order) field.Order(Math.Clamp(order, 0, 10_000));
        if (change.IsArchived is { } archived && archived != field.IsArchived) field.Archive(archived);
        audit.Record(me, "custom_field.updated", "CustomField", field.Id, before, field.AuditView());
        await db.SaveChangesAsync(ct);
        return (await FieldViewsAsync([field], ct))[0];
    }

    private static bool Uses(CustomFieldType type, string stored, IReadOnlySet<string> options) => type == CustomFieldType.MultiSelect
        ? (JsonSerializer.Deserialize<List<string>>(stored) ?? []).Any(options.Contains)
        : options.Contains(stored);

    // ---------------------------------------------------------------- table view

    /// <summary>
    /// The table of a project (REQ-PRJ-106): top-level tasks and subtasks, with the field values, filtered and sorted on the server. A project
    /// holds at most a few thousand tasks, so filtering happens in memory after one read of the project.
    /// </summary>
    public async Task<TablePage> TableAsync(long projectId, TableQuery query, string? cursor, int limit, Func<IReadOnlyList<WorkTask>, CancellationToken, Task<List<TaskSummary>>> summaries,
        CancellationToken ct)
    {
        var fields = await FieldsAsync(projectId, null, includeArchived: false, ct);
        var q = db.Set<WorkTask>().AsNoTracking().Include(t => t.Checklist).Where(t => t.ProjectId == projectId && t.DeletedAt == null);
        if (!query.IncludeDone) q = q.Where(t => t.Status != WorkTaskStatus.Done);
        var tasks = await q.OrderBy(t => t.Id).Take(MaxTableRows).ToListAsync(ct);
        var ids = tasks.Select(t => t.Id).ToList();
        var values = await db.Set<WorkTaskFieldValue>().AsNoTracking().Where(v => ids.Contains(v.TaskId)).ToListAsync(ct);
        var byTask = values.GroupBy(v => v.TaskId).ToDictionary(g => g.Key, g => g.ToDictionary(v => v.FieldId, v => v.Value));
        var fieldById = fields.ToDictionary(f => f.Id);
        var statusOrder = await db.Set<ProjectStatus>().AsNoTracking().Where(s => s.ProjectId == projectId).ToDictionaryAsync(s => s.Id, s => s.SortOrder, ct);
        // Total time per task, never by person (REQ-PRJ-208).
        var time = await db.Set<TimeEntry>().AsNoTracking().Where(e => ids.Contains(e.TaskId)).GroupBy(e => e.TaskId)
            .Select(g => new { g.Key, Minutes = g.Sum(e => e.Minutes) }).ToDictionaryAsync(x => x.Key, x => x.Minutes, ct);

        string? Raw(WorkTask t, string column) => column switch
        {
            "title" => t.Title,
            "status" => t.ProjectStatusId?.ToString(),
            "assignee" => t.AssigneeStaffUserId?.ToString() ?? t.AssigneeMicroTeamId?.ToString(),
            "priority" => t.Priority.ToString(),
            "due" => t.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "start" => t.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "estimate" => t.EstimateMinutes?.ToString("D9", CultureInfo.InvariantCulture),
            "time" => time.TryGetValue(t.Id, out var m) ? m.ToString("D9", CultureInfo.InvariantCulture) : null,
            "created" => t.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            _ when Guid.TryParse(column, out var fid) => byTask.GetValueOrDefault(t.Id)?.GetValueOrDefault(fid),
            _ => throw HubException.Validation($"Colonna sconosciuta: {column}."),
        };

        IEnumerable<WorkTask> rows = tasks;
        foreach (var f in query.Filters ?? [])
        {
            var column = f.Column;
            if (Guid.TryParse(column, out var fid) && !fieldById.ContainsKey(fid)) throw HubException.Validation("Il campo del filtro non appartiene al progetto.");
            var type = Guid.TryParse(column, out var g) ? fieldById[g].Type : (CustomFieldType?)null;
            rows = f.Op switch
            {
                "empty" => rows.Where(t => string.IsNullOrEmpty(Raw(t, column))),
                "notempty" => rows.Where(t => !string.IsNullOrEmpty(Raw(t, column))),
                "eq" => rows.Where(t => Matches(type, Raw(t, column), f.Value)),
                "neq" => rows.Where(t => !Matches(type, Raw(t, column), f.Value)),
                "contains" => rows.Where(t => Raw(t, column)?.Contains(f.Value ?? "", StringComparison.OrdinalIgnoreCase) == true),
                "gte" => rows.Where(t => Compare(type, Raw(t, column), f.Value) >= 0),
                "lte" => rows.Where(t => Raw(t, column) is not null && Compare(type, Raw(t, column), f.Value) <= 0),
                _ => throw HubException.Validation($"Operatore sconosciuto: {f.Op}."),
            };
        }

        var sort = query.Sort ?? "status";
        var ordered = sort switch
        {
            "status" => rows.OrderBy(t => t.ProjectStatusId is { } sid ? statusOrder.GetValueOrDefault(sid) : 0).ThenBy(t => t.Id),
            "priority" => rows.OrderByDescending(t => t.Priority).ThenBy(t => t.Id),
            "due" => rows.OrderBy(t => t.DueDate is null).ThenBy(t => t.DueDate).ThenBy(t => t.Id),
            _ => rows.OrderBy(t => Raw(t, sort) is null).ThenBy(t => Raw(t, sort), Comparer<string?>.Create((a, b) => Compare(SortType(sort, fieldById), a, b))),
        };
        var list = (query.Descending ? ordered.Reverse() : ordered).ToList();
        // Subtasks right below their task when the task is in the result.
        var inResult = list.Select(t => t.Id).ToHashSet();
        var grouped = list.Where(t => t.ParentTaskId is null || !inResult.Contains(t.ParentTaskId.Value))
            .SelectMany(t => new[] { t }.Concat(list.Where(s => s.ParentTaskId == t.Id))).ToList();

        var offset = int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var take = Math.Clamp(limit, 1, 500);
        var page = grouped.Skip(offset).Take(take).ToList();
        var views = await summaries(page, ct);
        var result = views.Select(v => new TableRow(v, fields.ToDictionary(f => f.Id,
            f => FieldValues.Display(f.Type, byTask.GetValueOrDefault(v.Id)?.GetValueOrDefault(f.Id))))).ToList();
        return new TablePage(fields, result, grouped.Count, offset + take < grouped.Count ? (offset + take).ToString(CultureInfo.InvariantCulture) : null);
    }

    public async Task<string> TableViewAsync(Guid me, long projectId, CancellationToken ct) =>
        await db.Set<TableViewPreference>().AsNoTracking().Where(p => p.StaffUserId == me && p.ProjectId == projectId).Select(p => p.Settings).SingleOrDefaultAsync(ct)
        ?? "{}";

    public async Task<string> SaveTableViewAsync(Guid me, long projectId, JsonElement settings, CancellationToken ct)
    {
        if (settings.ValueKind != JsonValueKind.Object) throw HubException.Validation("Impostazioni della vista non valide.");
        var text = settings.GetRawText();
        if (text.Length > TableViewPreference.MaxSettingsLength) throw HubException.Validation("Impostazioni della vista troppo grandi.");
        if (!await db.Set<Project>().AnyAsync(p => p.Id == projectId, ct)) throw HubException.NotFound("Progetto");
        var row = await db.Set<TableViewPreference>().SingleOrDefaultAsync(p => p.StaffUserId == me && p.ProjectId == projectId, ct);
        if (row is null) db.Set<TableViewPreference>().Add(row = TableViewPreference.Create(me, projectId));
        row.Set(text, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return row.Settings;
    }

    private static CustomFieldType? SortType(string column, IReadOnlyDictionary<Guid, CustomFieldView> fields) =>
        Guid.TryParse(column, out var id) && fields.TryGetValue(id, out var f) ? f.Type : null;

    private static bool Matches(CustomFieldType? type, string? stored, string? value)
    {
        if (stored is null) return value is null;
        return type == CustomFieldType.MultiSelect
            ? (JsonSerializer.Deserialize<List<string>>(stored) ?? []).Contains(value ?? "")
            : string.Equals(stored, value, StringComparison.OrdinalIgnoreCase);
    }

    private static int Compare(CustomFieldType? type, string? a, string? b)
    {
        if (a is null || b is null) return a is null ? (b is null ? 0 : -1) : 1;
        if (type is CustomFieldType.Number or CustomFieldType.Currency
            && decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) && decimal.TryParse(b, NumberStyles.Number, CultureInfo.InvariantCulture, out var y))
            return x.CompareTo(y);
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<List<FolderView>> FolderViewsAsync(IReadOnlyList<ProjectFolder> folders, CancellationToken ct)
    {
        var ids = folders.Select(f => f.Id).ToList();
        var counts = await db.Set<Project>().AsNoTracking().Where(p => p.FolderId != null && ids.Contains(p.FolderId.Value) && p.Status != ProjectState.Archived)
            .GroupBy(p => p.FolderId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return folders.Select(f => new FolderView(f.Id, f.SpaceId, f.Name, f.MicroTeamId, f.SortOrder, f.IsArchived, counts.GetValueOrDefault(f.Id), f.Version) { ManagedBy = guard.ManagedBy(false, f.ClickUpId != null) }).ToList();
    }

    private async Task<List<CustomFieldView>> FieldViewsAsync(IReadOnlyList<CustomField> fields, CancellationToken ct)
    {
        var ids = fields.Select(f => f.Id).ToList();
        var counts = await db.Set<WorkTaskFieldValue>().AsNoTracking().Where(v => ids.Contains(v.FieldId)).GroupBy(v => v.FieldId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return fields.Select(f => new CustomFieldView(f.Id, f.SpaceId, f.ProjectId, f.Name, f.Type, f.OptionList, f.SortOrder, f.IsArchived,
            counts.GetValueOrDefault(f.Id), f.Version)).ToList();
    }
}
