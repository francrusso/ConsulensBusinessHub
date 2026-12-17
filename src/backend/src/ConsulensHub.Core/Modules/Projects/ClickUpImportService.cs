using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Projects;

/// <summary>What is read from ClickUp, from the export files or from the API, in the shape of tools/clickup_export.py.</summary>
internal sealed record ClickUpData(List<JsonElement> Spaces, List<JsonElement> Folders, List<JsonElement> Lists, List<JsonElement> Tasks,
    List<JsonElement> Comments, List<JsonElement> Fields, int Attachments, bool Complete);

public sealed class ClickUpImportReport
{
    public bool DryRun { get; init; }
    public Dictionary<string, int> Counts { get; } = [];
    public SortedDictionary<string, int> Skipped { get; } = [];
    public SortedDictionary<string, int> UnknownPeople { get; } = [];
    public List<string> Problems { get; } = [];

    internal void Add(string key, int n = 1) => Counts[key] = Counts.GetValueOrDefault(key) + n;
    internal void Skip(string reason, int n = 1) => Skipped[reason] = Skipped.GetValueOrDefault(reason) + n;
    internal void Unknown(string who) => UnknownPeople[who] = UnknownPeople.GetValueOrDefault(who) + 1;
    internal void Problem(string text)
    {
        if (Problems.Count < 200) Problems.Add(text);
    }
}

/// <summary>
/// One-off migration from ClickUp (D-134…D-138, REQ-PRJ-109…112), run by hand with the Worker on the files of tools/clickup_export.py.
/// Spaces, folders and lists become spaces, folders and projects with their statuses; tasks keep subtasks, comments, dates, responsible and
/// participants; the Disdette list becomes cancellation cases (D-135). Idempotent by ClickUpId: running it again adds only what is new, so
/// ClickUp can stay in use until the third release (REQ-PRJ-112). A dry run reads and counts only.
/// </summary>
public sealed partial class ClickUpImportService(HubDbContext db, PlatformDbContext platform, CaseService cases, ProjectFeatureService features,
    AuditTrail audit, TimeProvider clock)
{
    /// <summary>The ClickUp list whose tasks are cancellations (D-135).</summary>
    public const string CancellationListName = "disdette";

    private sealed record CuStatus(string Name, string Type, string? Color, int Order);

    public async Task<ClickUpImportReport> ImportAsync(string folder, bool dryRun, CancellationToken ct)
    {
        if (!Directory.Exists(folder)) throw HubException.Validation($"La cartella {folder} non esiste.");
        var data = new ClickUpData(Read(folder, "spaces").ToList(), Read(folder, "folders").ToList(), Read(folder, "lists").ToList(),
            Read(folder, "tasks").ToList(), Read(folder, "comments").ToList(), Read(folder, "fields").ToList(),
            File.Exists(Path.Combine(folder, "attachments.jsonl")) ? Read(folder, "attachments").Count() : 0, Complete: false);
        return await ApplyAsync(data, dryRun, follow: false, ct);
    }

    /// <summary>
    /// Brings ClickUp's data into the Hub. The first import (<paramref name="follow"/> false) only adds; the alignment (D-159) also brings the
    /// changes of what is already here, and when <see cref="ClickUpData.Complete"/> puts what ClickUp no longer has in the trash. Comments are
    /// complete for every task in the data: a comment missing there was deleted in ClickUp.
    /// </summary>
    internal async Task<ClickUpImportReport> ApplyAsync(ClickUpData data, bool dryRun, bool follow, CancellationToken ct)
    {
        var report = new ClickUpImportReport { DryRun = dryRun };
        var spaces = data.Spaces.Where(s => !Bool(s, "archived")).ToList();
        var folders = data.Folders;
        var lists = data.Lists;
        var tasks = data.Tasks;
        var comments = data.Comments;
        var fields = data.Fields;
        var attachments = data.Attachments;

        // People: ClickUp members to Hub staff by email; the creator of a task nobody knows becomes the oldest active Super Admin.
        var staff = await db.StaffUsers.AsNoTracking().Where(s => s.IsActive).Select(s => new { s.Id, s.Email, s.IsSuperAdmin }).ToListAsync(ct);
        var staffByEmail = staff.GroupBy(s => s.Email.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        var fallback = staff.Where(s => s.IsSuperAdmin).Select(s => (Guid?)s.Id).FirstOrDefault()
                       ?? (dryRun ? Guid.Empty : throw HubException.Validation("Serve almeno un Super Amministratore attivo nel Hub."));
        Guid? Person(JsonElement? user)
        {
            if (user is not { ValueKind: JsonValueKind.Object } u) return null;
            var email = Str(u, "email")?.Trim().ToLowerInvariant();
            if (email is not null && staffByEmail.TryGetValue(email, out var id)) return id;
            report.Unknown(Str(u, "username") ?? email ?? "?");
            return null;
        }

        var customers = await CustomersByEmailAsync(ct);
        var now = clock.GetUtcNow();

        // ---------------------------------------------------------------- spaces
        var spaceMap = new Dictionary<string, Guid>();
        var spaceStatuses = new Dictionary<string, List<CuStatus>>();
        foreach (var s in spaces)
        {
            var id = Str(s, "id")!;
            spaceStatuses[id] = Statuses(s);
            var existing = await db.Set<Space>().SingleOrDefaultAsync(x => x.ClickUpId == id, ct)
                           ?? await db.Set<Space>().SingleOrDefaultAsync(x => x.ClickUpId == null && x.Name == Name(s, Space.MaxNameLength), ct);
            if (existing is not null)
            {
                if (existing.ClickUpId is null && !dryRun) existing.MarkImported(id);
                spaceMap[id] = existing.Id;
                continue;
            }
            report.Add("Spazi creati");
            if (dryRun) { spaceMap[id] = Guid.NewGuid(); continue; }
            var space = Space.Create(Name(s, Space.MaxNameLength), null, Str(s, "color"), now);
            space.MarkImported(id);
            db.Set<Space>().Add(space);
            spaceMap[id] = space.Id;
        }
        if (!dryRun) await db.SaveChangesAsync(ct);

        // ---------------------------------------------------------------- folders (T-1, T-2, T-3 to the micro teams, D-046)
        var teams = await db.MicroTeams.AsNoTracking().Where(t => t.IsActive).Select(t => new { t.Id, t.Name }).ToListAsync(ct);
        var folderMap = new Dictionary<string, Guid>();
        var folderStatuses = new Dictionary<string, List<CuStatus>>();
        foreach (var f in folders)
        {
            var id = Str(f, "id")!;
            var spaceId = Str(f, "_space") ?? Str(Obj(f, "space"), "id");
            if (spaceId is null || !spaceMap.TryGetValue(spaceId, out var hubSpace)) { report.Skip("Cartelle di spazi archiviati"); continue; }
            if (Bool(f, "override_statuses")) folderStatuses[id] = Statuses(f);
            var name = Name(f, ProjectFolder.MaxNameLength);
            var team = teams.FirstOrDefault(t => SameTeam(t.Name, name));
            var existing = await db.Set<ProjectFolder>().SingleOrDefaultAsync(x => x.ClickUpId == id, ct)
                           ?? (team is not null ? await db.Set<ProjectFolder>().SingleOrDefaultAsync(x => x.MicroTeamId == team.Id, ct) : null);
            if (existing is not null)
            {
                if (existing.ClickUpId is null && !dryRun) existing.MarkImported(id);
                folderMap[id] = existing.Id;
                continue;
            }
            report.Add(team is not null ? "Cartelle create (collegate a un micro team)" : "Cartelle create");
            if (team is null && TeamCode().IsMatch(name)) report.Problem($"La cartella \"{name}\" sembra di un micro team, ma nel Hub non c'è un micro team con quel nome.");
            if (dryRun) { folderMap[id] = Guid.NewGuid(); continue; }
            var order = await db.Set<ProjectFolder>().CountAsync(x => x.SpaceId == hubSpace, ct) + 1;
            var folderRow = ProjectFolder.Create(hubSpace, name, team?.Id, order, now);
            folderRow.MarkImported(id);
            if (Bool(f, "archived")) folderRow.Archive(true);
            db.Set<ProjectFolder>().Add(folderRow);
            folderMap[id] = folderRow.Id;
            await db.SaveChangesAsync(ct);
        }

        // ---------------------------------------------------------------- lists → projects with statuses (except the cancellations)
        var tasksByList = tasks.GroupBy(t => Str(Obj(t, "list"), "id") ?? "").ToDictionary(g => g.Key, g => g.ToList());
        var projectMap = new Dictionary<string, (long ProjectId, Dictionary<string, (Guid Id, WorkTaskStatus Category)> Statuses)>();
        var cancellationLists = new HashSet<string>();
        foreach (var l in lists)
        {
            var id = Str(l, "id")!;
            var name = Str(l, "name")?.Trim() ?? "";
            if (string.Equals(name, CancellationListName, StringComparison.OrdinalIgnoreCase)) { cancellationLists.Add(id); continue; }
            var spaceId = Str(l, "_space") ?? Str(Obj(l, "space"), "id");
            if (spaceId is null || !spaceMap.TryGetValue(spaceId, out var hubSpace)) { report.Skip("Liste di spazi archiviati"); continue; }
            var folderId = Str(l, "_folder") ?? (Obj(l, "folder") is { } fo && !Bool(fo, "hidden") ? Str(fo, "id") : null);
            Guid? hubFolder = folderId is not null && folderMap.TryGetValue(folderId, out var hf) ? hf : null;

            // Statuses: the list's own (seen on its tasks, the export has no list statuses), else the folder's, else the space's.
            var inherited = folderId is not null && folderStatuses.TryGetValue(folderId, out var fs) ? fs : spaceStatuses.GetValueOrDefault(spaceId) ?? [];
            var seen = tasksByList.GetValueOrDefault(id, []).Select(t => Obj(t, "status")).OfType<JsonElement>()
                .Select(st => new CuStatus(Str(st, "status") ?? "", Str(st, "type") ?? "open", Str(st, "color"), (int)(Long(st, "orderindex") ?? 0))).ToList();
            var wanted = Bool(l, "override_statuses") && seen.Count > 0 ? seen : inherited.Concat(seen).ToList();
            var statuses = NormalizeStatuses(wanted);

            var existing = await db.Set<Project>().SingleOrDefaultAsync(x => x.ClickUpId == id, ct);
            if (existing is null) report.Add("Progetti creati");
            if (dryRun)
            {
                projectMap[id] = (0, statuses.ToDictionary(s => s.Name.ToLowerInvariant(), s => (Guid.NewGuid(), Category(s.Type))));
                continue;
            }
            if (existing is null)
            {
                var created = DateFromMs(tasksByList.GetValueOrDefault(id, []).Select(t => Str(t, "date_created")).Min()) ?? now;
                existing = Project.Create(hubSpace, Name(l, Project.MaxNameLength), Trim(Str(l, "content"), Project.MaxDescriptionLength), null, null, null, now);
                existing.MarkImported(id, created);
                existing.SetFolder(hubFolder);
                if (Bool(l, "archived")) existing.SetStatus(ProjectState.Archived);
                db.Set<Project>().Add(existing);
                await db.SaveChangesAsync(ct);
            }
            var hubStatuses = await db.Set<ProjectStatus>().Where(s => s.ProjectId == existing.Id).ToListAsync(ct);
            var map = new Dictionary<string, (Guid, WorkTaskStatus)>();
            var next = hubStatuses.Count == 0 ? 0 : hubStatuses.Max(s => s.SortOrder);
            foreach (var st in statuses)
            {
                var row = hubStatuses.FirstOrDefault(h => h.ClickUpId == st.Name.ToLowerInvariant())
                          ?? hubStatuses.FirstOrDefault(h => string.Equals(h.Name, Trim(st.Name, ProjectStatus.MaxNameLength), StringComparison.OrdinalIgnoreCase));
                if (row is null)
                {
                    if (hubStatuses.Count >= ProjectService.MaxStatuses) { report.Problem($"Progetto \"{existing.Name}\": troppi stati, \"{st.Name}\" non creato."); continue; }
                    row = ProjectStatus.Create(existing.Id, Trim(st.Name, ProjectStatus.MaxNameLength)!, st.Color, ++next, Category(st.Type));
                    row.MarkImported(st.Name.ToLowerInvariant());
                    db.Set<ProjectStatus>().Add(row);
                    hubStatuses.Add(row);
                }
                map[st.Name.ToLowerInvariant()] = (row.Id, row.Category);
            }
            projectMap[id] = (existing.Id, map);
            await db.SaveChangesAsync(ct);
        }

        // ---------------------------------------------------------------- custom fields (on the project of their first list)
        foreach (var f in fields)
        {
            var id = Str(f, "id")!;
            var listId = Str(f, "_firstList");
            if (listId is null || !projectMap.TryGetValue(listId, out var project)) { report.Skip("Campi di liste non importate"); continue; }
            var type = FieldType(Str(f, "type"));
            if (type is null) { report.Skip($"Campi di tipo non gestito ({Str(f, "type")})"); continue; }
            if (await db.Set<CustomField>().AnyAsync(x => x.ClickUpId == id, ct)) continue;
            report.Add("Campi personalizzati creati");
            if (dryRun) continue;
            var options = Obj(f, "type_config") is { } cfg && cfg.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array
                ? opts.EnumerateArray().Select(o => new FieldOption(Str(o, "id") ?? Guid.NewGuid().ToString("N"), Str(o, "name") ?? "?", Str(o, "color"))).ToList()
                : null;
            var order = await db.Set<CustomField>().CountAsync(x => x.ProjectId == project.ProjectId, ct) + 1;
            var field = CustomField.Create(null, project.ProjectId, Name(f, CustomField.MaxNameLength), type.Value, options, order, now);
            field.MarkImported(id);
            db.Set<CustomField>().Add(field);
        }
        if (!dryRun) await db.SaveChangesAsync(ct);

        // ---------------------------------------------------------------- tasks (parents first, then subtasks)
        var commentsByTask = comments.GroupBy(c => Str(c, "_task") ?? "").ToDictionary(g => g.Key, g => g.OrderBy(c => Str(c, "date")).ToList());
        var taskMap = await db.Set<WorkTask>().Where(t => t.ClickUpId != null).ToDictionaryAsync(t => t.ClickUpId!, t => t.Id, ct);
        var ordered = tasks.OrderBy(t => Str(t, "parent") is null ? 0 : 1).ThenBy(t => Str(t, "date_created")).ToList();
        foreach (var t in ordered)
        {
            ct.ThrowIfCancellationRequested();
            var id = Str(t, "id")!;
            var listId = Str(Obj(t, "list"), "id") ?? "";
            var title = (Str(t, "name") ?? "").Trim();
            var description = Str(t, "markdown_description") is { Length: > 0 } md ? md : Str(t, "text_content");
            var customerId = CustomerOf(customers, title, description);
            if (customerId is not null) report.Add("Collegate a un cliente (email trovata)");
            var created = DateFromMs(Str(t, "date_created")) ?? now;

            if (cancellationLists.Contains(listId))
            {
                await ImportCancellationAsync(t, id, customerId, created, commentsByTask.GetValueOrDefault(id, []), Person, report, dryRun, follow, ct);
                continue;
            }
            if (taskMap.TryGetValue(id, out var existingId) && follow)
            {
                if (!dryRun && existingId != 0) await FollowTaskAsync(existingId, t, projectMap, taskMap, customerId, commentsByTask.GetValueOrDefault(id, []), Person, report, ct);
                continue;
            }
            if (taskMap.TryGetValue(id, out existingId))
            {
                report.Add("Attività già importate");
                // A new run brings the start date (second release) only where the Hub has none (B.19).
                if (!dryRun && DateFromMs(Str(t, "start_date")) is { } startAgain
                    && await db.Set<WorkTask>().SingleOrDefaultAsync(x => x.Id == existingId && x.StartDate == null, ct) is { } known)
                {
                    known.ImportStart(DateOnly.FromDateTime(startAgain.UtcDateTime));
                    if (known.StartDate is not null) report.Add("Date di inizio aggiunte ad attività già importate");
                }
                continue;
            }
            if (!projectMap.TryGetValue(listId, out var project)) { report.Skip("Attività di liste non importate"); continue; }
            long? parentId = null;
            if (Str(t, "parent") is { } parentCu)
            {
                if (!taskMap.TryGetValue(parentCu, out var p) && !dryRun) { report.Skip("Sotto-attività senza attività principale"); continue; }
                parentId = p;
            }

            var assignees = Arr(t, "assignees").Select(a => (JsonElement?)a).Select(Person).OfType<Guid>().Distinct().ToList();
            var responsible = assignees.FirstOrDefault();
            var status = Obj(t, "status");
            var statusName = (Str(status, "status") ?? "").ToLowerInvariant();
            if (!project.Statuses.TryGetValue(statusName, out var hubStatus)) hubStatus = project.Statuses.Values.First();
            // An archived task is out of sight in ClickUp: it arrives done so as not to fill the lists of open work (reported).
            var archived = Bool(t, "archived");
            var category = hubStatus.Category;
            if (archived && category != WorkTaskStatus.Done)
            {
                report.Add("Attività archiviate in ClickUp e non completate, importate come fatte");
                var done = project.Statuses.Values.FirstOrDefault(s => s.Category == WorkTaskStatus.Done);
                if (done != default) hubStatus = done;
                category = WorkTaskStatus.Done;
            }
            report.Add(parentId is null && Str(t, "parent") is null ? "Attività create" : "Sotto-attività create");
            var taskComments = commentsByTask.GetValueOrDefault(id, []);
            report.Add("Commenti importati", taskComments.Count);
            if (assignees.Count > 1) report.Add("Partecipanti aggiunti", assignees.Count - 1);
            if (dryRun) { taskMap[id] = 0; continue; }

            var creator = Person(Obj(t, "creator")) ?? fallback;
            var due = DateFromMs(Str(t, "due_date"));
            var task = WorkTask.Create(Trim(title.Length == 0 ? "(senza titolo)" : title, WorkTask.MaxTitleLength)!, Trim(description, WorkTask.MaxDescriptionLength),
                due is { } d ? DateOnly.FromDateTime(d.UtcDateTime) : null, null, responsible == Guid.Empty ? null : responsible, null, customerId, null, null,
                creator, created, allowUnassigned: true);
            task.SetProject(project.ProjectId, hubStatus.Id, category, creator, created);
            if (parentId is { } pid) task.SetParent(pid);
            if (DateFromMs(Str(t, "start_date")) is { } start)
            {
                task.ImportStart(DateOnly.FromDateTime(start.UtcDateTime));
                if (task.StartDate is not null) report.Add("Date di inizio");
            }
            if (PriorityOf(Str(Obj(t, "priority"), "priority")) is { } prio) task.SetPriority(prio);
            var completed = DateFromMs(Str(t, "date_done")) ?? DateFromMs(Str(t, "date_closed")) ?? (archived ? DateFromMs(Str(t, "date_updated")) : null);
            task.MarkImported(id, created, completed);
            db.Set<WorkTask>().Add(task);
            await db.SaveChangesAsync(ct);
            taskMap[id] = task.Id;
            foreach (var p in assignees.Skip(1)) db.Set<WorkTaskParticipant>().Add(WorkTaskParticipant.Create(task.Id, p, null, created));
            foreach (var c in taskComments)
            {
                var body = (Str(c, "comment_text") ?? "").Trim();
                if (body.Length == 0) continue;
                var user = Obj(c, "user");
                var author = Person(user);
                db.Set<WorkTaskComment>().Add(WorkTaskComment.Imported(task.Id, author, author is null ? Str(user, "username") : null, body,
                    DateFromMs(Str(c, "date")) ?? created, Str(c, "id")!));
            }
        }
        if (!dryRun) await db.SaveChangesAsync(ct);

        // ---------------------------------------------------------------- dependencies (used from the second release, D-133)
        var existingDeps = dryRun ? [] : (await db.Set<WorkTaskDependency>().Select(x => new { x.TaskId, x.DependsOnTaskId }).ToListAsync(ct))
            .Select(x => (x.TaskId, x.DependsOnTaskId)).ToHashSet();
        var seenDeps = new HashSet<(string, string)>(); // ClickUp lists a dependency on both of its tasks
        foreach (var t in tasks)
            foreach (var dep in Arr(t, "dependencies"))
            {
                if (Str(dep, "task_id") is not { } a || Str(dep, "depends_on") is not { } b) continue;
                if (!taskMap.TryGetValue(a, out var ta) || !taskMap.TryGetValue(b, out var tb) || a == b || !seenDeps.Add((a, b))) continue;
                if (dryRun) { report.Add("Dipendenze"); continue; }
                if (!existingDeps.Add((ta, tb))) continue;
                db.Set<WorkTaskDependency>().Add(WorkTaskDependency.Create(ta, tb, now));
                report.Add("Dipendenze");
            }
        if (attachments > 0) report.Skip($"Allegati (restano in ClickUp e nell'esportazione: si decide a parte se portarli)", attachments);
        if (follow && data.Complete && !dryRun) await RemoveMissingAsync(data, now, report, ct);

        if (!dryRun && (!follow || report.Counts.Count > 0))
        {
            audit.Record(null, follow ? "clickup.synced" : "clickup.imported", "ClickUpImport", now.ToString("O", CultureInfo.InvariantCulture), after: report.Counts);
            await db.SaveChangesAsync(ct);
            await features.SyncMicroTeamFoldersAsync(ct);
        }
        return report;
    }

    /// <summary>A task of the Disdette list becomes a cancellation case (D-135), with its comments as notes; without a customer it is reported.</summary>
    private async Task ImportCancellationAsync(JsonElement t, string id, int? customerId, DateTimeOffset created, List<JsonElement> comments,
        Func<JsonElement?, Guid?> person, ClickUpImportReport report, bool dryRun, bool follow, CancellationToken ct)
    {
        if (await db.Set<Case>().Where(c => c.ClickUpId == id).Select(c => new { c.Id, c.SourceRemovedAt }).SingleOrDefaultAsync(ct) is { } known)
        {
            if (!follow) { report.Add("Disdette già importate"); return; }
            if (dryRun) return;
            // The cancellation follows the status of its task (REQ-SYN-004).
            if (known.SourceRemovedAt is not null)
            {
                (await db.Set<Case>().SingleAsync(c => c.Id == known.Id, ct)).MarkSourcePresent();
                await db.SaveChangesAsync(ct);
            }
            var at = DateFromMs(Str(t, "date_closed")) ?? DateFromMs(Str(t, "date_updated")) ?? clock.GetUtcNow();
            if (await cases.FollowSourceStageAsync(known.Id, CancellationStage(t), "ClickUp", at, ct))
            {
                report.Add("Disdette aggiornate");
                await db.SaveChangesAsync(ct);
            }
            return;
        }
        if (customerId is not { } cid)
        {
            report.Skip("Disdette senza un'email di un cliente della Piattaforma");
            report.Problem($"Disdetta non importata (nessun cliente trovato): \"{Str(t, "name")}\" (ClickUp {id}).");
            return;
        }
        var stageId = CancellationStage(t);
        report.Add("Pratiche Disdetta create");
        report.Add("Note delle disdette", comments.Count);
        if (dryRun) return;
        var stageAt = DateFromMs(Str(t, "date_closed")) ?? DateFromMs(Str(t, "date_updated")) ?? created;
        var (caseId, createdNow) = await cases.ImportAsync(CaseType.CancellationId, stageId, "Disdetta", cid, null, CaseSource.ClickUp, $"clickup:{id}",
            created, stageAt, ct);
        var c = await db.Set<Case>().SingleAsync(x => x.Id == caseId, ct);
        c.MarkImported(id);
        if (await cases.LatestSubscriptionAsync(cid, ct) is { } sub) c.SetSubscription(sub.Id);
        if (createdNow)
        {
            var description = Str(t, "text_content");
            if (!string.IsNullOrWhiteSpace(description)) db.Set<CaseNote>().Add(CaseNote.ImportedFromClickUp(caseId, person(Obj(t, "creator")), description.Trim(), created));
            foreach (var cm in comments)
            {
                var body = (Str(cm, "comment_text") ?? "").Trim();
                if (body.Length == 0) continue;
                var user = Obj(cm, "user");
                var author = person(user);
                db.Set<CaseNote>().Add(CaseNote.ImportedFromClickUp(caseId, author, author is null ? $"[{Str(user, "username")}] {body}" : body,
                    DateFromMs(Str(cm, "date")) ?? created));
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static Guid CancellationStage(JsonElement t) => (Str(Obj(t, "status"), "status") ?? "").Trim().ToLowerInvariant() switch
    {
        "da elaborare" => CaseType.CancellationStageToProcess,
        "in elaborazione" => CaseType.CancellationStageInProgress,
        "abbonamento concluso" => CaseType.CancellationStageEnded,
        "disdetta rifiutata" => CaseType.CancellationStageRefused,
        _ => Str(Obj(t, "status"), "type") is "closed" or "done" ? CaseType.CancellationStageEnded : CaseType.CancellationStageToProcess,
    };

    // ---------------------------------------------------------------- alignment (D-159)

    /// <summary>A task already in the Hub takes what it has now in ClickUp, with its new participants and comments.</summary>
    private async Task FollowTaskAsync(long taskId, JsonElement t,
        Dictionary<string, (long ProjectId, Dictionary<string, (Guid Id, WorkTaskStatus Category)> Statuses)> projectMap, Dictionary<string, long> taskMap,
        int? customerId, List<JsonElement> taskComments, Func<JsonElement?, Guid?> person, ClickUpImportReport report, CancellationToken ct)
    {
        var listId = Str(Obj(t, "list"), "id") ?? "";
        if (!projectMap.TryGetValue(listId, out var project)) { report.Skip("Attività di liste non importate"); return; }
        var task = await db.Set<WorkTask>().SingleAsync(x => x.Id == taskId, ct);
        var statusName = (Str(Obj(t, "status"), "status") ?? "").ToLowerInvariant();
        if (!project.Statuses.TryGetValue(statusName, out var hubStatus)) hubStatus = project.Statuses.Values.First();
        var archived = Bool(t, "archived");
        var category = hubStatus.Category;
        if (archived && category != WorkTaskStatus.Done)
        {
            var done = project.Statuses.Values.FirstOrDefault(s => s.Category == WorkTaskStatus.Done);
            if (done != default) hubStatus = done;
            category = WorkTaskStatus.Done;
        }
        var assignees = Arr(t, "assignees").Select(a => (JsonElement?)a).Select(person).OfType<Guid>().Distinct().ToList();
        Guid? responsible = assignees.Count > 0 ? assignees[0] : null;
        var description = Str(t, "markdown_description") is { Length: > 0 } md ? md : Str(t, "text_content");
        var due = DateFromMs(Str(t, "due_date"));
        var start = DateFromMs(Str(t, "start_date"));
        // Used only when the task is done: without a closing date, the last change in ClickUp.
        var completed = DateFromMs(Str(t, "date_done")) ?? DateFromMs(Str(t, "date_closed")) ?? DateFromMs(Str(t, "date_updated"));
        var changed = task.FollowClickUp(Str(t, "name") ?? "", description, project.ProjectId, hubStatus.Id, category,
            PriorityOf(Str(Obj(t, "priority"), "priority")) ?? TaskPriority.None, start is { } s ? DateOnly.FromDateTime(s.UtcDateTime) : null,
            due is { } d ? DateOnly.FromDateTime(d.UtcDateTime) : null, responsible ?? task.AssigneeStaffUserId, completed);
        long? parentId = Str(t, "parent") is { } parentCu && taskMap.TryGetValue(parentCu, out var p) && p != 0 ? p : null;
        if (parentId != task.ParentTaskId && (parentId is not null || Str(t, "parent") is null)) { task.SetParent(parentId); changed = true; }
        if (customerId is not null && task.CustomerId is null) { task.SetCustomer(customerId); changed = true; }
        if (DateFromMs(Str(t, "date_updated")) is { } updated) task.MarkSourceUpdated(updated);

        var participants = await db.Set<WorkTaskParticipant>().Where(x => x.TaskId == taskId).Select(x => x.StaffUserId).ToListAsync(ct);
        foreach (var extra in assignees.Skip(1).Where(a => !participants.Contains(a)))
        {
            db.Set<WorkTaskParticipant>().Add(WorkTaskParticipant.Create(taskId, extra, null, clock.GetUtcNow()));
            changed = true;
        }
        if (changed) report.Add("Attività aggiornate");

        var known = await db.Set<WorkTaskComment>().Where(c => c.TaskId == taskId && c.ClickUpId != null).ToDictionaryAsync(c => c.ClickUpId!, ct);
        foreach (var c in taskComments)
        {
            var body = (Str(c, "comment_text") ?? "").Trim();
            var cid = Str(c, "id");
            if (cid is null || body.Length == 0) continue;
            if (known.TryGetValue(cid, out var existing))
            {
                var text = body.Length > WorkTaskComment.MaxBodyLength ? body[..WorkTaskComment.MaxBodyLength] : body;
                if (existing.SourceRemovedAt is not null) existing.MarkSourcePresent();
                if (existing.Body != text) { existing.Edit(text, clock.GetUtcNow()); report.Add("Commenti aggiornati"); }
                continue;
            }
            var user = Obj(c, "user");
            var author = person(user);
            db.Set<WorkTaskComment>().Add(WorkTaskComment.Imported(taskId, author, author is null ? Str(user, "username") : null, body,
                DateFromMs(Str(c, "date")) ?? clock.GetUtcNow(), cid));
            report.Add("Commenti importati");
        }
        // The comments read are all those of the task: one missing was deleted in ClickUp.
        var read = taskComments.Select(c => Str(c, "id")).OfType<string>().ToHashSet();
        foreach (var gone in known.Values.Where(c => !read.Contains(c.ClickUpId!) && c.SourceRemovedAt is null))
        {
            gone.MarkSourceRemoved(clock.GetUtcNow());
            report.Add("Commenti rimossi in ClickUp");
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A complete read (the nightly run): tasks no longer in ClickUp go to the trash, cancellations and projects are marked removed.</summary>
    private async Task RemoveMissingAsync(ClickUpData data, DateTimeOffset now, ClickUpImportReport report, CancellationToken ct)
    {
        var taskIds = data.Tasks.Select(t => Str(t, "id")).OfType<string>().ToHashSet();
        foreach (var task in await db.Set<WorkTask>().Where(t => t.ClickUpId != null && t.DeletedAt == null).ToListAsync(ct))
            if (!taskIds.Contains(task.ClickUpId!)) { task.Delete(now); report.Add("Attività nel cestino (cancellate in ClickUp)"); }
        foreach (var c in await db.Set<Case>().Where(c => c.ClickUpId != null && c.SourceRemovedAt == null).ToListAsync(ct))
            if (!taskIds.Contains(c.ClickUpId!)) { c.MarkSourceRemoved(now); report.Add("Disdette rimosse in ClickUp"); }
        var listIds = data.Lists.Select(l => Str(l, "id")).OfType<string>().ToHashSet();
        foreach (var p in await db.Set<Project>().Where(p => p.ClickUpId != null && p.SourceRemovedAt == null).ToListAsync(ct))
            if (!listIds.Contains(p.ClickUpId!)) { p.MarkSourceRemoved(now); report.Add("Progetti rimossi in ClickUp"); }
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- mapping

    private static List<CuStatus> Statuses(JsonElement owner) => Arr(owner, "statuses")
        .Select(s => new CuStatus(Str(s, "status") ?? "", Str(s, "type") ?? "open", Str(s, "color"), (int)(Long(s, "orderindex") ?? 0))).ToList();

    /// <summary>Distinct by name, in ClickUp order, at least one to-do and one done status (the Hub's rule).</summary>
    private static List<CuStatus> NormalizeStatuses(IEnumerable<CuStatus> statuses)
    {
        var list = statuses.Where(s => s.Name.Trim().Length > 0).GroupBy(s => s.Name.Trim().ToLowerInvariant()).Select(g => g.First())
            .OrderBy(s => Category(s.Type)).ThenBy(s => s.Order).ToList();
        if (!list.Any(s => Category(s.Type) == WorkTaskStatus.Todo)) list.Insert(0, new CuStatus("da fare", "open", null, -1));
        if (!list.Any(s => Category(s.Type) == WorkTaskStatus.Done)) list.Add(new CuStatus("completato", "closed", null, int.MaxValue));
        return list.Take(ProjectService.MaxStatuses).ToList();
    }

    private static WorkTaskStatus Category(string type) => type switch
    {
        "open" or "unstarted" => WorkTaskStatus.Todo,
        "done" or "closed" => WorkTaskStatus.Done,
        _ => WorkTaskStatus.InProgress,
    };

    private static TaskPriority? PriorityOf(string? value) => value switch
    {
        "urgent" => TaskPriority.Urgent,
        "high" => TaskPriority.High,
        "normal" => TaskPriority.Normal,
        "low" => TaskPriority.Low,
        _ => null,
    };

    private static CustomFieldType? FieldType(string? type) => type switch
    {
        "short_text" or "text" => CustomFieldType.Text,
        "number" => CustomFieldType.Number,
        "currency" => CustomFieldType.Currency,
        "date" => CustomFieldType.Date,
        "checkbox" => CustomFieldType.Checkbox,
        "drop_down" => CustomFieldType.Dropdown,
        "labels" => CustomFieldType.MultiSelect,
        "users" => CustomFieldType.Person,
        "email" => CustomFieldType.Email,
        "phone" => CustomFieldType.Phone,
        "url" => CustomFieldType.Url,
        _ => null,
    };

    /// <summary>"T-1 Alfonso-Stefania" goes with the micro team of the same name, or with the one whose name starts with the same "T-1" code.</summary>
    internal static bool SameTeam(string team, string folder)
    {
        if (string.Equals(team.Trim(), folder.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        var a = TeamCode().Match(team);
        var b = TeamCode().Match(folder);
        return a.Success && b.Success && string.Equals(a.Value, b.Value, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^\s*T-\d+\b", RegexOptions.IgnoreCase)]
    private static partial Regex TeamCode();

    [GeneratedRegex(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase)]
    private static partial Regex EmailPattern();

    private static int? CustomerOf(Dictionary<string, int> customers, string title, string? description)
    {
        foreach (var text in new[] { title, description })
            foreach (Match m in EmailPattern().Matches(text ?? ""))
                if (customers.TryGetValue(m.Value.ToLowerInvariant(), out var id)) return id;
        return null;
    }

    private async Task<Dictionary<string, int>> CustomersByEmailAsync(CancellationToken ct) =>
        (await platform.Customers.Select(c => new { c.CustomerId, c.Email }).ToListAsync(ct))
            .Where(c => !string.IsNullOrWhiteSpace(c.Email))
            .GroupBy(c => c.Email.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Min(c => c.CustomerId));

    // ---------------------------------------------------------------- JSON helpers

    private static IEnumerable<JsonElement> Read(string folder, string name)
    {
        var path = Path.Combine(folder, name + ".jsonl");
        if (!File.Exists(path)) throw HubException.Validation($"Manca {name}.jsonl in {folder}: rilancia tools/clickup_export.py.");
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            yield return doc.RootElement.Clone();
        }
    }

    private static JsonElement? Obj(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string? Str(JsonElement? e, string name) => e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) ? v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        _ => null,
    } : null;

    private static long? Long(JsonElement? e, string name) => long.TryParse(Str(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static DateTimeOffset? DateFromMs(string? ms) =>
        long.TryParse(ms, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(v) : null;

    private static string Name(JsonElement e, int max) => Trim((Str(e, "name") ?? "").Trim() is { Length: > 0 } n ? n : "(senza nome)", max)!;

    private static string? Trim(string? text, int max) => text is null ? null : text.Length > max ? text[..max] : text;
}
