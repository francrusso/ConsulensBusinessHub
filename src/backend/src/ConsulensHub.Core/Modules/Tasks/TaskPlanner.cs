using ConsulensHub.Core.Common;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Tasks;

/// <summary>A task moved by the automatic rescheduling (REQ-PRJ-205), with its dates before and after.</summary>
public sealed record ShiftedTask(long Id, string Title, long? ProjectId, string? ProjectName, DateOnly? OldStart, DateOnly? OldDue, DateOnly? NewStart,
    DateOnly? NewDue, int Days);

/// <summary>A task at the other end of a dependency (REQ-PRJ-204).</summary>
public sealed record TaskLinkView(long Id, string Title, WorkTaskStatus Status, long? ProjectId, string? ProjectName, DateOnly? StartDate, DateOnly? DueDate);

public sealed record GanttTask(long Id, string Title, long? ParentTaskId, DateOnly? StartDate, DateOnly? DueDate, WorkTaskStatus Status,
    Guid? ProjectStatusId, string? StatusName, string? StatusColor, TaskPerson? Assignee, TaskPriority Priority, int Version);

public sealed record GanttLink(long TaskId, long DependsOnTaskId);

public sealed record GanttView(IReadOnlyList<GanttTask> Tasks, IReadOnlyList<GanttLink> Links, IReadOnlyList<TaskLinkView> External, int Undated);

/// <summary>
/// Dependencies and their effect on dates (B.19, D-141): "B starts when A is finished". When A ends later than a B waiting for it starts,
/// B moves forward by the gap keeping its length, and so on down the chain; never backwards, never a completed task, never a task without dates
/// (which stops the chain on that branch). A task may start the day its predecessor ends.
/// </summary>
public sealed class TaskPlanner(HubDbContext db)
{
    public const int MaxShifted = 500;
    private const int MaxReach = 5000;

    /// <summary>
    /// What would move if the tasks in <paramref name="roots"/> had those spans. Loads tracked tasks: the caller applies the result with
    /// <see cref="WorkTask.Shift"/> and saves, or only shows it (preview).
    /// </summary>
    public async Task<IReadOnlyList<(WorkTask Task, int Days)>> PlanAsync(IReadOnlyDictionary<long, (DateOnly First, DateOnly Last)?> roots, CancellationToken ct)
    {
        // Every task downstream of the roots, with the edges among them.
        var edges = new List<(long Pred, long Succ)>();
        var seen = roots.Keys.ToHashSet();
        var frontier = roots.Keys.ToList();
        while (frontier.Count > 0)
        {
            var batch = frontier;
            var next = await db.Set<WorkTaskDependency>().AsNoTracking().Where(d => batch.Contains(d.DependsOnTaskId))
                .Select(d => new { d.DependsOnTaskId, d.TaskId }).ToListAsync(ct);
            frontier = [];
            foreach (var e in next)
            {
                edges.Add((e.DependsOnTaskId, e.TaskId));
                if (seen.Add(e.TaskId)) frontier.Add(e.TaskId);
            }
            if (seen.Count > MaxReach) throw HubException.Validation("Troppe attività collegate da dipendenze: lo spostamento non si può calcolare.");
        }
        var downstream = seen.Except(roots.Keys).ToList();
        if (downstream.Count == 0) return [];
        var tasks = await db.Set<WorkTask>().Where(t => downstream.Contains(t.Id) && t.DeletedAt == null).ToDictionaryAsync(t => t.Id, ct);

        // Kahn's order over the subgraph; a leftover (a cycle imported from elsewhere) is left alone.
        var preds = edges.GroupBy(e => e.Succ).ToDictionary(g => g.Key, g => g.Select(e => e.Pred).Distinct().ToList());
        var succs = edges.GroupBy(e => e.Pred).ToDictionary(g => g.Key, g => g.Select(e => e.Succ).Distinct().ToList());
        var indegree = seen.ToDictionary(id => id, id => preds.GetValueOrDefault(id)?.Count ?? 0);
        var queue = new Queue<long>(seen.Where(id => indegree[id] == 0));
        var span = new Dictionary<long, (DateOnly First, DateOnly Last)?>(roots);
        var result = new List<(WorkTask, int)>();
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!roots.ContainsKey(id))
            {
                var task = tasks.GetValueOrDefault(id);
                var current = task?.Span;
                span[id] = current;
                if (task is not null && current is { } own && task.Status != WorkTaskStatus.Done)
                {
                    var required = (preds.GetValueOrDefault(id) ?? []).Select(p => span.GetValueOrDefault(p)).Where(s => s is not null)
                        .Select(s => s!.Value.Last).DefaultIfEmpty(DateOnly.MinValue).Max();
                    if (own.First < required)
                    {
                        var days = required.DayNumber - own.First.DayNumber;
                        span[id] = (own.First.AddDays(days), own.Last.AddDays(days));
                        result.Add((task, days));
                        if (result.Count > MaxShifted)
                            throw HubException.Validation($"Lo spostamento coinvolgerebbe più di {MaxShifted} attività: rivedi le dipendenze prima di cambiare le date.");
                    }
                }
            }
            foreach (var s in succs.GetValueOrDefault(id) ?? [])
                if (--indegree[s] == 0) queue.Enqueue(s);
        }
        return result;
    }

    /// <summary>True when <paramref name="taskId"/> waiting for <paramref name="dependsOn"/> would close a loop.</summary>
    public async Task<bool> WouldCycleAsync(long taskId, long dependsOn, CancellationToken ct)
    {
        // Walk up from dependsOn through what it waits for: reaching taskId means a loop.
        var seen = new HashSet<long> { dependsOn };
        var frontier = new List<long> { dependsOn };
        while (frontier.Count > 0)
        {
            if (frontier.Contains(taskId)) return true;
            var batch = frontier;
            var up = await db.Set<WorkTaskDependency>().AsNoTracking().Where(d => batch.Contains(d.TaskId)).Select(d => d.DependsOnTaskId).ToListAsync(ct);
            frontier = up.Where(seen.Add).ToList();
            if (seen.Count > MaxReach) return true;
        }
        return false;
    }

    public async Task<List<ShiftedTask>> DescribeAsync(IReadOnlyList<(WorkTask Task, int Days)> plan, CancellationToken ct)
    {
        var projectIds = plan.Where(p => p.Task.ProjectId is not null).Select(p => p.Task.ProjectId!.Value).Distinct().ToList();
        var names = await db.Set<Projects.Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return plan.Select(p => new ShiftedTask(p.Task.Id, p.Task.Title, p.Task.ProjectId, p.Task.ProjectId is { } pid ? names.GetValueOrDefault(pid) : null,
            p.Task.StartDate, p.Task.DueDate, p.Task.StartDate?.AddDays(p.Days), p.Task.DueDate?.AddDays(p.Days), p.Days)).ToList();
    }

    public async Task<(List<TaskLinkView> WaitingOn, List<TaskLinkView> Blocking)> LinksAsync(long taskId, CancellationToken ct)
    {
        var deps = await db.Set<WorkTaskDependency>().AsNoTracking().Where(d => d.TaskId == taskId || d.DependsOnTaskId == taskId).ToListAsync(ct);
        var ids = deps.Select(d => d.TaskId == taskId ? d.DependsOnTaskId : d.TaskId).Distinct().ToList();
        var views = await ViewsAsync(ids, ct);
        return (deps.Where(d => d.TaskId == taskId).Select(d => views.GetValueOrDefault(d.DependsOnTaskId)).OfType<TaskLinkView>().ToList(),
            deps.Where(d => d.DependsOnTaskId == taskId).Select(d => views.GetValueOrDefault(d.TaskId)).OfType<TaskLinkView>().ToList());
    }

    /// <summary>The Gantt of a project (REQ-PRJ-202): tasks with dates, the dependencies touching them, tasks of other projects at their ends.</summary>
    public async Task<GanttView> GanttAsync(long projectId, CancellationToken ct)
    {
        if (!await db.Set<Projects.Project>().AnyAsync(p => p.Id == projectId, ct)) throw HubException.NotFound("Progetto");
        var all = await db.Set<WorkTask>().AsNoTracking().Where(t => t.ProjectId == projectId && t.DeletedAt == null).ToListAsync(ct);
        var dated = all.Where(t => t.StartDate != null || t.DueDate != null).ToList();
        var ids = all.Select(t => t.Id).ToList();
        var links = await db.Set<WorkTaskDependency>().AsNoTracking().Where(d => ids.Contains(d.TaskId) || ids.Contains(d.DependsOnTaskId))
            .Select(d => new GanttLink(d.TaskId, d.DependsOnTaskId)).ToListAsync(ct);
        var idSet = ids.ToHashSet();
        var external = await ViewsAsync(links.SelectMany(l => new[] { l.TaskId, l.DependsOnTaskId }).Where(i => !idSet.Contains(i)).Distinct().ToList(), ct);
        var statuses = await db.Set<Projects.ProjectStatus>().AsNoTracking().Where(s => s.ProjectId == projectId).ToDictionaryAsync(s => s.Id, ct);
        var assignees = dated.Where(t => t.AssigneeStaffUserId is not null).Select(t => t.AssigneeStaffUserId!.Value).Distinct().ToList();
        var people = await db.StaffUsers.AsNoTracking().Where(s => assignees.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new TaskPerson(s.Id, s.DisplayName), ct);
        var tasks = dated.OrderBy(t => t.Span!.Value.First).ThenBy(t => t.Id).Select(t =>
        {
            var st = t.ProjectStatusId is { } sid ? statuses.GetValueOrDefault(sid) : null;
            return new GanttTask(t.Id, t.Title, t.ParentTaskId, t.StartDate, t.DueDate, t.Status, t.ProjectStatusId, st?.Name, st?.Color,
                t.AssigneeStaffUserId is { } a ? people.GetValueOrDefault(a) : null, t.Priority, t.Version);
        }).ToList();
        // Only links whose ends are both drawn (a dated task here or a task of another project).
        var drawn = tasks.Select(t => t.Id).Concat(external.Keys).ToHashSet();
        return new GanttView(tasks, links.Where(l => drawn.Contains(l.TaskId) && drawn.Contains(l.DependsOnTaskId)).ToList(), external.Values.ToList(),
            all.Count - dated.Count);
    }

    private async Task<Dictionary<long, TaskLinkView>> ViewsAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var rows = await db.Set<WorkTask>().AsNoTracking().Where(t => ids.Contains(t.Id) && t.DeletedAt == null)
            .Select(t => new { t.Id, t.Title, t.Status, t.ProjectId, t.StartDate, t.DueDate }).ToListAsync(ct);
        var projectIds = rows.Where(r => r.ProjectId is not null).Select(r => r.ProjectId!.Value).Distinct().ToList();
        var names = await db.Set<Projects.Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return rows.ToDictionary(r => r.Id, r => new TaskLinkView(r.Id, r.Title, r.Status, r.ProjectId,
            r.ProjectId is { } pid ? names.GetValueOrDefault(pid) : null, r.StartDate, r.DueDate));
    }
}
