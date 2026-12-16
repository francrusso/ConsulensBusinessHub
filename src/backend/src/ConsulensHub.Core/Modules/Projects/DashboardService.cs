using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Projects;

public sealed record DashboardCount(string Key, string Name, string? Color, int Count);
public sealed record DashboardTask(long Id, string Title, DateOnly? DueDate, string? Assignee, string? ProjectName);
public sealed record DashboardView(int Open, int Done, int Overdue, int DueThisWeek, IReadOnlyList<DashboardCount> ByStatus, IReadOnlyList<DashboardCount> Workload,
    int TimeMinutes, int EstimateMinutes, IReadOnlyList<DashboardTask> OverdueTasks, IReadOnlyList<DashboardTask> DueSoonTasks, IReadOnlyList<GoalView> Goals);

/// <summary>
/// Ready-made dashboards of a space or a project (REQ-PRJ-307, D-148): computed when read, no table. Workload counts open tasks, never time;
/// time appears only as totals, never per person (D-143).
/// </summary>
public sealed class DashboardService(HubDbContext db, GoalService goals, TimeProvider clock)
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    public async Task<DashboardView> SpaceAsync(Guid spaceId, DateOnly? from, DateOnly? to, Guid? assignee, CancellationToken ct)
    {
        if (!await db.Set<Space>().AnyAsync(s => s.Id == spaceId, ct)) throw HubException.NotFound("Spazio");
        var projectIds = await db.Set<Project>().Where(p => p.SpaceId == spaceId && p.Status != ProjectState.Archived).Select(p => p.Id).ToListAsync(ct);
        return await BuildAsync(projectIds, from, to, assignee, perProject: true, ct);
    }

    public async Task<DashboardView> ProjectAsync(long projectId, DateOnly? from, DateOnly? to, Guid? assignee, CancellationToken ct)
    {
        if (!await db.Set<Project>().AnyAsync(p => p.Id == projectId, ct)) throw HubException.NotFound("Progetto");
        return await BuildAsync([projectId], from, to, assignee, perProject: false, ct);
    }

    private async Task<DashboardView> BuildAsync(IReadOnlyList<long> projectIds, DateOnly? from, DateOnly? to, Guid? assignee, bool perProject, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Rome).DateTime);
        var weekEnd = today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7 - 1);
        var q = db.Set<WorkTask>().AsNoTracking().Where(t => t.ProjectId != null && projectIds.Contains(t.ProjectId.Value) && t.DeletedAt == null);
        if (assignee is { } a) q = q.Where(t => t.AssigneeStaffUserId == a);
        // The period filters on the due date (tasks without one stay in).
        if (from is { } f) q = q.Where(t => t.DueDate == null || t.DueDate >= f);
        if (to is { } u) q = q.Where(t => t.DueDate == null || t.DueDate <= u);
        var tasks = await q.Select(t => new Row(t.Id, t.Title, t.Status, t.DueDate, t.ProjectId, t.ProjectStatusId, t.AssigneeStaffUserId, t.EstimateMinutes)).ToListAsync(ct);
        var ids = tasks.Select(t => t.Id).ToList();

        var statuses = await db.Set<ProjectStatus>().AsNoTracking().Where(s => projectIds.Contains(s.ProjectId)).ToListAsync(ct);
        var projects = await db.Set<Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var staffIds = tasks.Where(t => t.AssigneeStaffUserId != null).Select(t => t.AssigneeStaffUserId!.Value).Distinct().ToList();
        var staff = await db.Set<StaffUser>().AsNoTracking().Where(s => staffIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);

        // A space mixes projects with their own statuses: group by status name there, by status in a project.
        var byStatus = tasks.GroupBy(t => statuses.FirstOrDefault(s => s.Id == t.ProjectStatusId) is { } s ? (perProject ? s.Name : s.Id.ToString()) : t.Status.ToString())
            .Select(g =>
            {
                var s = statuses.FirstOrDefault(x => x.Id.ToString() == g.Key || x.Name == g.Key);
                return new DashboardCount(g.Key, s?.Name ?? g.Key, s?.Color, g.Count());
            }).OrderBy(c => statuses.FirstOrDefault(s => s.Name == c.Name)?.SortOrder ?? 99).ToList();
        var open = tasks.Where(t => t.Status != WorkTaskStatus.Done).ToList();
        var workload = open.GroupBy(t => t.AssigneeStaffUserId)
            .Select(g => new DashboardCount(g.Key?.ToString() ?? "", g.Key is { } k ? staff.GetValueOrDefault(k) ?? "—" : "Senza responsabile", null, g.Count()))
            .OrderByDescending(c => c.Count).ToList();
        var minutes = ids.Count == 0 ? 0 : await db.Set<TimeEntry>().Where(e => ids.Contains(e.TaskId)).SumAsync(e => (int?)e.Minutes, ct) ?? 0;

        DashboardTask View(Row t) => new(t.Id, t.Title, t.DueDate,
            t.AssigneeStaffUserId is { } g ? staff.GetValueOrDefault(g) : null, t.ProjectId is { } p ? projects.GetValueOrDefault(p) : null);
        var overdue = open.Where(t => t.DueDate is { } d && d < today).OrderBy(t => t.DueDate).ToList();
        var dueSoon = open.Where(t => t.DueDate is { } d && d >= today && d <= weekEnd).OrderBy(t => t.DueDate).ToList();

        return new DashboardView(open.Count, tasks.Count - open.Count, overdue.Count, dueSoon.Count, byStatus, workload, minutes,
            tasks.Sum(t => t.EstimateMinutes ?? 0), overdue.Take(10).Select(View).ToList(), dueSoon.Take(10).Select(View).ToList(),
            await goals.OfProjectsAsync(projectIds, ct));
    }

    private sealed record Row(long Id, string Title, WorkTaskStatus Status, DateOnly? DueDate, long? ProjectId, Guid? ProjectStatusId,
        Guid? AssigneeStaffUserId, int? EstimateMinutes);
}
