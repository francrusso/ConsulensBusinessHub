using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Projects;

public sealed record TemplateSummary(Guid Id, TemplateKind Kind, Guid? SpaceId, string Name, string CreatedBy, DateTimeOffset UpdatedAt, bool IsArchived,
    int Version);

public sealed record TemplateDetail(TemplateSummary Template, JsonElement Content);

/// <summary>Where a task made from a template goes: a project (optionally a status), a case, a customer, or under a task as subtask.</summary>
public sealed record TemplateTarget(long? ProjectId = null, Guid? ProjectStatusId = null, long? CaseId = null, int? CustomerId = null,
    DateOnly? StartDate = null);

/// <summary>
/// Task and project templates (REQ-PRJ-107, B.18). One thing at a time is created from a template; mass creation stays excluded (D-049).
/// Templates of a space need projects.write, templates valid in every space projects.manage (SECURITY §15.1).
/// </summary>
public sealed class TemplateService(HubDbContext db, AuditTrail audit, TimeProvider clock, WorkTaskService tasks, ProjectService projects)
{
    public const string EntityType = "WorkTemplate";

    public async Task<IReadOnlyList<TemplateSummary>> ListAsync(TemplateKind kind, Guid? spaceId, bool includeArchived, CancellationToken ct)
    {
        var q = db.Set<WorkTemplate>().AsNoTracking().Where(t => t.Kind == kind);
        if (spaceId is { } s) q = q.Where(t => t.SpaceId == null || t.SpaceId == s);
        if (!includeArchived) q = q.Where(t => !t.IsArchived);
        return await SummariesAsync(await q.OrderBy(t => t.Name).Take(500).ToListAsync(ct), ct);
    }

    public async Task<TemplateDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var t = await db.Set<WorkTemplate>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw HubException.NotFound("Modello");
        return await DetailAsync(t, ct);
    }

    public async Task<TemplateDetail> CreateAsync(Guid me, TemplateKind kind, Guid? spaceId, string name, JsonElement content, bool canManage, CancellationToken ct)
    {
        await CheckScopeAsync(spaceId, canManage, ct);
        var template = WorkTemplate.Create(kind, spaceId, name, Validate(kind, content), me, clock.GetUtcNow());
        db.Set<WorkTemplate>().Add(template);
        audit.Record(me, "template.created", EntityType, template.Id, after: template.AuditView());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(template, ct);
    }

    public async Task<TemplateDetail> UpdateAsync(Guid me, Guid id, int? expectedVersion, string? name, JsonElement? content, bool? isArchived, bool canManage,
        CancellationToken ct)
    {
        var template = await db.Set<WorkTemplate>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw HubException.NotFound("Modello");
        VersionCheck.Ensure(template, expectedVersion);
        await CheckScopeAsync(template.SpaceId, canManage, ct);
        var before = template.AuditView();
        if (name is not null || content is not null)
            template.Set(name ?? template.Name, content is { } c ? Validate(template.Kind, c) : template.Content, clock.GetUtcNow());
        if (isArchived is { } archived && archived != template.IsArchived) template.Archive(archived);
        audit.Record(me, "template.updated", EntityType, template.Id, before, template.AuditView());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(template, ct);
    }

    /// <summary>Creates one task (with its subtasks, checklist, fields and participants) from a task template.</summary>
    public async Task<TaskDetail> InstantiateTaskAsync(Guid me, Guid id, TemplateTarget target, CancellationToken ct)
    {
        var template = await db.Set<WorkTemplate>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Kind == TemplateKind.Task, ct)
                       ?? throw HubException.NotFound("Modello di attività");
        if (template.IsArchived) throw HubException.Validation("Il modello è archiviato.");
        var c = template.TaskContent();
        var start = target.StartDate ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        DateOnly? Due(int? days) => days is { } d ? start.AddDays(d) : null;
        var created = await tasks.CreateAsync(me, new NewTask(c.Title, c.Description, Due(c.DueInDays), null, c.AssigneeStaffUserId ?? (target.ProjectId is null ? me : null),
            c.AssigneeMicroTeamId, target.CustomerId, target.CaseId, null, c.Checklist, null, target.ProjectId, target.ProjectStatusId, null, c.Priority, c.Participants), ct);
        foreach (var s in c.Subtasks ?? [])
            await tasks.CreateAsync(me, new NewTask(s.Title, null, Due(s.DueInDays), null, s.AssigneeStaffUserId ?? (target.ProjectId is null ? me : null), null,
                null, null, null, null, null, null, null, created.Task.Id), ct);
        var detail = created;
        foreach (var (fieldId, value) in c.Fields ?? new Dictionary<Guid, JsonElement>())
        {
            if (detail.Fields?.Any(f => f.FieldId == fieldId) != true) continue; // a field of another project or archived: skipped
            detail = await tasks.SetFieldAsync(me, created.Task.Id, null, fieldId, value, ct);
        }
        audit.Record(me, "template.used", EntityType, template.Id, after: new { TaskId = created.Task.Id });
        await db.SaveChangesAsync(ct);
        return await tasks.GetAsync(created.Task.Id, ct, me);
    }

    /// <summary>Creates one project from a project template: its statuses, its own fields and its tasks with due dates from the start date.</summary>
    public async Task<ProjectDetail> InstantiateProjectAsync(Guid me, Guid id, NewProject input, CancellationToken ct)
    {
        var template = await db.Set<WorkTemplate>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Kind == TemplateKind.Project, ct)
                       ?? throw HubException.NotFound("Modello di progetto");
        if (template.IsArchived) throw HubException.Validation("Il modello è archiviato.");
        if (template.SpaceId is { } only && only != input.SpaceId) throw HubException.Validation("Il modello è di un altro spazio.");
        var c = template.ProjectContent();
        var project = await projects.CreateAsync(me, input, ct);
        var detail = await projects.SetStatusesAsync(me, project.Project.Id, project.Project.Version,
            c.Statuses.Select((s, i) => new ProjectStatusInput(i < project.Statuses.Count ? project.Statuses[i].Id : null, s.Name, s.Color, s.Category)).ToList(),
            null, ct);
        var now = clock.GetUtcNow();
        var order = 0;
        foreach (var f in c.Fields ?? [])
            db.Set<CustomField>().Add(CustomField.Create(null, project.Project.Id, f.Name, f.Type, f.Options, ++order, now));
        await db.SaveChangesAsync(ct);
        var start = input.StartDate ?? DateOnly.FromDateTime(now.UtcDateTime);
        DateOnly? Due(int? days) => days is { } d ? start.AddDays(d) : null;
        foreach (var t in c.Tasks ?? [])
        {
            var status = detail.Statuses[Math.Clamp(t.StatusIndex, 0, detail.Statuses.Count - 1)];
            var task = await tasks.CreateAsync(me, new NewTask(t.Title, t.Description, Due(t.DueInDays), null, null, null, null, null, null, t.Checklist, null,
                project.Project.Id, status.Id, null, t.Priority), ct);
            foreach (var s in t.Subtasks ?? [])
                await tasks.CreateAsync(me, new NewTask(s.Title, null, Due(s.DueInDays), null, s.AssigneeStaffUserId, null, null, null, null, null, null,
                    null, null, task.Task.Id), ct);
        }
        audit.Record(me, "template.used", EntityType, template.Id, after: new { ProjectId = project.Project.Id });
        await db.SaveChangesAsync(ct);
        return await projects.GetAsync(project.Project.Id, ct);
    }

    /// <summary>"Save as template" (API §Progetti completi): statuses, the project's own fields and the open and done tasks with relative dates.</summary>
    public async Task<TemplateDetail> SaveProjectAsTemplateAsync(Guid me, long projectId, string name, CancellationToken ct)
    {
        var project = await db.Set<Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, ct) ?? throw HubException.NotFound("Progetto");
        var statuses = await db.Set<ProjectStatus>().AsNoTracking().Where(s => s.ProjectId == projectId).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var fields = await db.Set<CustomField>().AsNoTracking().Where(f => f.ProjectId == projectId && !f.IsArchived).OrderBy(f => f.SortOrder).ToListAsync(ct);
        var all = await db.Set<WorkTask>().AsNoTracking().Include(t => t.Checklist).Where(t => t.ProjectId == projectId && t.DeletedAt == null)
            .OrderBy(t => t.Id).Take(WorkTemplate.MaxTasks * 5).ToListAsync(ct);
        var start = project.StartDate ?? DateOnly.FromDateTime(project.CreatedAt.UtcDateTime);
        int? Rel(DateOnly? due) => due is { } d ? Math.Clamp(d.DayNumber - start.DayNumber, 0, WorkTemplate.MaxDueInDays) : null;
        var index = statuses.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var content = new ProjectTemplateContent(
            statuses.Select(s => new TemplateStatus(s.Name, s.Color, s.Category)).ToList(),
            fields.Select(f => new TemplateField(f.Name, f.Type, f.HasOptions ? f.OptionList : null)).ToList(),
            all.Where(t => t.ParentTaskId is null).Take(WorkTemplate.MaxTasks).Select(t => new TemplateTask(t.Title, t.Description,
                t.Checklist.OrderBy(i => i.SortOrder).Select(i => i.Text).ToList(),
                all.Where(s => s.ParentTaskId == t.Id).Take(WorkTemplate.MaxSubtasks).Select(s => new TemplateSubtask(s.Title, Rel(s.DueDate))).ToList(),
                t.Priority, Rel(t.DueDate), t.ProjectStatusId is { } sid ? index.GetValueOrDefault(sid) : 0)).ToList());
        var template = WorkTemplate.Create(TemplateKind.Project, project.SpaceId, name, WorkTemplate.Validate(content), me, clock.GetUtcNow());
        db.Set<WorkTemplate>().Add(template);
        audit.Record(me, "template.created", EntityType, template.Id, after: new { template.Name, FromProject = projectId });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(template, ct);
    }

    // ---------------------------------------------------------------- helpers

    private static string Validate(TemplateKind kind, JsonElement content)
    {
        try
        {
            return kind == TemplateKind.Task
                ? WorkTemplate.Validate(content.Deserialize<TaskTemplateContent>(WorkTemplate.Json) ?? throw new JsonException())
                : WorkTemplate.Validate(content.Deserialize<ProjectTemplateContent>(WorkTemplate.Json) ?? throw new JsonException());
        }
        catch (JsonException)
        {
            throw HubException.Validation("Il contenuto del modello non è valido.");
        }
    }

    private async Task CheckScopeAsync(Guid? spaceId, bool canManage, CancellationToken ct)
    {
        if (spaceId is null && !canManage) throw HubException.Forbidden("I modelli validi per tutti gli spazi li gestisce un Super Amministratore.");
        if (spaceId is { } s && !await db.Set<Space>().AnyAsync(x => x.Id == s, ct)) throw HubException.Validation("Lo spazio non esiste.");
    }

    private async Task<TemplateDetail> DetailAsync(WorkTemplate t, CancellationToken ct) =>
        new((await SummariesAsync([t], ct))[0], JsonDocument.Parse(t.Content).RootElement.Clone());

    private async Task<List<TemplateSummary>> SummariesAsync(IReadOnlyList<WorkTemplate> list, CancellationToken ct)
    {
        var ids = list.Select(t => t.CreatedByStaffUserId).Distinct().ToList();
        var names = await db.StaffUsers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return list.Select(t => new TemplateSummary(t.Id, t.Kind, t.SpaceId, t.Name, names.GetValueOrDefault(t.CreatedByStaffUserId, "—"), t.UpdatedAt, t.IsArchived,
            t.Version)).ToList();
    }
}
