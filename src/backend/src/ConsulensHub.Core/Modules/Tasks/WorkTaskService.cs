using ConsulensHub.Core.Modules.Automations;
using System.Globalization;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Tasks;

public sealed record TaskPerson(Guid StaffUserId, string Name);

public sealed record TaskSummary(long Id, string Title, WorkTaskStatus Status, DateOnly? DueDate, TimeOnly? DueTime, TaskPerson? Assignee,
    MicroTeamRefView? AssigneeMicroTeam, CustomerRefView? Customer, long? CaseId, string? CaseNumber, long? ConversationId, int ChecklistDone,
    int ChecklistTotal, bool Overdue, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, int Version, long? OpportunityId = null, long? ProjectId = null,
    Guid? ProjectStatusId = null, TaskPriority Priority = TaskPriority.None, long? ParentTaskId = null, int SubtasksDone = 0, int SubtasksTotal = 0,
    int Participants = 0, DateOnly? StartDate = null, int? EstimateMinutes = null, int TimeMinutes = 0)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

/// <summary>A custom field of the task's project or space with its value (REQ-PRJ-105).</summary>
public sealed record TaskFieldView(Guid FieldId, string Name, Projects.CustomFieldType Type, IReadOnlyList<Projects.FieldOption> Options, object? Value);

public sealed record TaskRef(long Id, string Title);

public sealed record ChecklistItemView(Guid Id, string Text, bool IsDone, int SortOrder, DateTimeOffset? DoneAt);

public sealed record TaskDetail(TaskSummary Task, string? Description, IReadOnlyList<ChecklistItemView> Checklist, TaskPerson? CreatedBy,
    TaskPerson? CompletedBy, IReadOnlyList<TaskSummary>? Subtasks = null, IReadOnlyList<TaskPerson>? ParticipantList = null,
    IReadOnlyList<TaskFieldView>? Fields = null, TaskRef? Parent = null, bool FollowedByMe = false, IReadOnlyList<TaskLinkView>? WaitingOn = null,
    IReadOnlyList<TaskLinkView>? Blocking = null, IReadOnlyList<ShiftedTask>? Rescheduled = null, int MyTimeMinutes = 0);

public sealed record TaskCommentView(Guid Id, string Body, TaskPerson? Author, IReadOnlyList<TaskPerson> Mentions, DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt, int Version, string? ImportedAuthorName = null)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record TaskPage(IReadOnlyList<TaskSummary> Items, string? NextCursor);

public sealed record WorkToday(IReadOnlyList<TaskSummary> Tasks, IReadOnlyList<CaseSummary> LateCases, int? AssignedConversations);

public enum TaskAssigneeFilter { MeAndMyMicroTeams, Me, MyMicroTeams, Person, Anyone }

public sealed record TaskQuery(TaskAssigneeFilter Assignee = TaskAssigneeFilter.MeAndMyMicroTeams, Guid? PersonId = null, Guid? MicroTeamId = null,
    int? CustomerId = null, long? CaseId = null, long? ConversationId = null, IReadOnlySet<WorkTaskStatus>? Statuses = null, DateOnly? DueFrom = null,
    DateOnly? DueTo = null, long? OpportunityId = null, long? ProjectId = null, Guid? FollowedBy = null, bool TopLevelOnly = false,
    TaskPriority? Priority = null);

public sealed record NewTask(string Title, string? Description, DateOnly? DueDate, TimeOnly? DueTime, Guid? AssigneeStaffUserId, Guid? AssigneeMicroTeamId,
    int? CustomerId, long? CaseId, long? ConversationId, IReadOnlyList<string>? Checklist, long? OpportunityId = null, long? ProjectId = null,
    Guid? ProjectStatusId = null, long? ParentTaskId = null, TaskPriority Priority = TaskPriority.None, IReadOnlyList<Guid>? Participants = null,
    DateOnly? StartDate = null, int? EstimateMinutes = null);

public sealed record TaskChange(string? Title, string? Description, bool ClearDescription, DateOnly? DueDate, TimeOnly? DueTime, bool ClearDue,
    Guid? AssigneeStaffUserId, Guid? AssigneeMicroTeamId, bool ChangeAssignee, int? CustomerId, bool ClearCustomer, WorkTaskStatus? Status,
    Guid? ProjectStatusId = null, TaskPriority? Priority = null, bool ConfirmOpenSubtasks = false, DateOnly? StartDate = null, bool ClearStart = false,
    int? EstimateMinutes = null, bool ClearEstimate = false, bool ConfirmOpenDependencies = false);

/// <summary>
/// Operational tasks (REQ-ATT-001…007, B.11): structured customer inherited from the case or ticket they come from (D-047), checklist,
/// comments with mentions, reminders, and the "my work today" box of the dashboard. Every change is audited in the same transaction.
/// </summary>
public sealed class WorkTaskService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, NotificationService notifications, CaseService cases,
    SupportLinkReader supportLinks, SupportSettingsService calendarSource, IOptions<SupportOptions> supportOptions, TimeProvider clock, TaskPlanner scheduler,
    RecurrenceService recurrences, Sync.SourceGuard guard)
{
    public const string EntityType = "WorkTask";
    public const int MaxSubtasks = 100;
    public const int MaxParticipants = 50;
    /// <summary>Reminder of the tasks due today (B.11): from 8:30 office time.</summary>
    public static readonly TimeOnly ReminderTime = new(8, 30);

    public async Task<TaskPage> ListAsync(Guid me, TaskQuery f, string? cursor, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, 500);
        var q = db.Set<WorkTask>().AsNoTracking().Include(t => t.Checklist).Where(t => t.DeletedAt == null);
        var myTeams = await cases.MyMicroTeamsAsync(me, ct);
        q = f.Assignee switch
        {
            TaskAssigneeFilter.Me => q.Where(t => t.AssigneeStaffUserId == me),
            TaskAssigneeFilter.MyMicroTeams => q.Where(t => t.AssigneeMicroTeamId != null && myTeams.Contains(t.AssigneeMicroTeamId.Value)),
            TaskAssigneeFilter.Person => q.Where(t => t.AssigneeStaffUserId == f.PersonId),
            TaskAssigneeFilter.Anyone => q,
            _ => q.Where(t => t.AssigneeStaffUserId == me || (t.AssigneeStaffUserId == null && t.AssigneeMicroTeamId != null && myTeams.Contains(t.AssigneeMicroTeamId.Value))),
        };
        if (f.FollowedBy is { } follower)
            q = q.Where(t => db.Set<WorkTaskParticipant>().Any(p => p.TaskId == t.Id && p.StaffUserId == follower));
        if (f.TopLevelOnly) q = q.Where(t => t.ParentTaskId == null);
        if (f.Priority is { } priority) q = q.Where(t => t.Priority == priority);
        if (f.MicroTeamId is { } team) q = q.Where(t => t.AssigneeMicroTeamId == team);
        if (f.CustomerId is { } customer) q = q.Where(t => t.CustomerId == customer);
        if (f.CaseId is { } caseId) q = q.Where(t => t.CaseId == caseId);
        if (f.ConversationId is { } conversation) q = q.Where(t => t.ConversationId == conversation);
        if (f.OpportunityId is { } opportunity) q = q.Where(t => t.OpportunityId == opportunity);
        if (f.ProjectId is { } project) q = q.Where(t => t.ProjectId == project);
        var statuses = f.Statuses is { Count: > 0 } s ? s : new HashSet<WorkTaskStatus> { WorkTaskStatus.Todo, WorkTaskStatus.InProgress };
        q = q.Where(t => statuses.Contains(t.Status));
        if (f.DueFrom is { } from) q = q.Where(t => t.DueDate >= from);
        if (f.DueTo is { } to) q = q.Where(t => t.DueDate <= to);
        var offset = int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        // No due date last; then by due date and time, then the newest.
        var rows = await q.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.DueTime).ThenByDescending(t => t.Id)
            .Skip(offset).Take(take + 1).ToListAsync(ct);
        var items = await SummariesAsync(rows.Take(take).ToList(), ct);
        return new TaskPage(items, rows.Count > take ? (offset + take).ToString(CultureInfo.InvariantCulture) : null);
    }

    public async Task<TaskDetail> GetAsync(long id, CancellationToken ct, Guid? me = null)
    {
        var task = await db.Set<WorkTask>().AsNoTracking().Include(t => t.Checklist).SingleOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct)
                   ?? throw HubException.NotFound("Attività");
        return await DetailAsync(task, ct, me);
    }

    public async Task<TaskDetail> CreateAsync(Guid me, NewTask input, CancellationToken ct)
    {
        if (input.OpportunityId is not null && (input.CaseId is not null || input.ConversationId is not null || input.CustomerId is not null))
            throw HubException.Validation("Un'attività di vendita non si collega anche a cliente, pratica o ticket.");
        if (input.OpportunityId is { } oppId && !await db.Set<Crm.Opportunity>().AnyAsync(o => o.Id == oppId, ct))
            throw HubException.Validation("L'opportunità non esiste.");
        if (input.ProjectId is not null && input.OpportunityId is not null) throw HubException.Validation("Un'attività di vendita non sta in un progetto.");
        // A subtask (REQ-PRJ-102): one level, in the parent's project, with the parent's customer when none is given.
        WorkTask? parent = null;
        if (input.ParentTaskId is { } parentId)
        {
            parent = await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == parentId && t.DeletedAt == null, ct)
                     ?? throw HubException.Validation("L'attività principale non esiste.");
            if (parent.ParentTaskId is not null) throw HubException.Validation("Una sotto-attività non può avere a sua volta sotto-attività.");
            if (input.ProjectId is { } other && other != parent.ProjectId) throw HubException.Validation("La sotto-attività sta nel progetto dell'attività principale.");
            if (await db.Set<WorkTask>().CountAsync(t => t.ParentTaskId == parentId && t.DeletedAt == null, ct) >= MaxSubtasks)
                throw HubException.Validation($"Al massimo {MaxSubtasks} sotto-attività.");
        }
        var projectId = parent?.ProjectId ?? input.ProjectId;
        var projectStatus = projectId is { } pid ? await ProjectStatusAsync(pid, input.ProjectStatusId, input.ProjectStatusId is null ? WorkTaskStatus.Todo : null, ct) : null;
        var customerId = parent is not null && input.CustomerId is null && input.CaseId is null && input.ConversationId is null
            ? parent.CustomerId : await ResolveCustomerAsync(input.CustomerId, input.CaseId, input.ConversationId, ct);
        await ValidateAssigneeAsync(input.AssigneeStaffUserId, input.AssigneeMicroTeamId, ct, allowNone: projectId is not null);
        var participants = await ValidParticipantsAsync(input.Participants, input.AssigneeStaffUserId, ct);
        var now = clock.GetUtcNow();
        var task = WorkTask.Create(input.Title, input.Description, input.DueDate, input.DueTime, input.AssigneeStaffUserId, input.AssigneeMicroTeamId,
            customerId, parent?.CaseId ?? input.CaseId, input.ConversationId, me, now, input.OpportunityId, allowUnassigned: projectId is not null);
        foreach (var text in input.Checklist ?? []) task.AddItem(text);
        if (projectStatus is not null) task.SetProject(projectStatus.ProjectId, projectStatus.Id, projectStatus.Category, me, now);
        if (parent is not null) task.SetParent(parent.Id);
        if (input.Priority != TaskPriority.None) task.SetPriority(input.Priority);
        if (input.StartDate is not null) task.SetSchedule(input.StartDate, task.DueDate, task.DueTime);
        if (input.EstimateMinutes is not null) task.SetEstimate(input.EstimateMinutes);
        db.Set<WorkTask>().Add(task);
        audit.Record(me, "task.created", EntityType, $"{me}:{now.UtcTicks}", after: task.AuditView());
        await db.SaveChangesAsync(ct);
        foreach (var p in participants) db.Set<WorkTaskParticipant>().Add(WorkTaskParticipant.Create(task.Id, p, me, now));
        var notified = await NotifyAssignedAsync(me, task, ct);
        foreach (var p in participants) notified |= await NotifyFollowAsync(me, task, p, ct);
        if (task.ProjectId is not null) RaiseProjectEvent(AutomationEventKinds.TaskCreated, task);
        if (participants.Count > 0 || notified || task.ProjectId is not null) await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    public async Task<TaskDetail> UpdateAsync(Guid me, long id, int? expectedVersion, TaskChange change, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        guard.EnsureEditable(false, task.ClickUpId != null);
        VersionCheck.Ensure(task, expectedVersion);
        var before = task.AuditView();
        var wasDone = task.Status == WorkTaskStatus.Done;
        var previousStatus = task.Status;
        var previousAssignee = (task.AssigneeStaffUserId, task.AssigneeMicroTeamId);
        var previousProjectStatus = task.ProjectStatusId;
        var previousPriority = task.Priority;
        if (change.Title is not null || change.Description is not null || change.ClearDescription)
            task.SetFields(change.Title ?? task.Title, change.ClearDescription ? null : change.Description ?? task.Description, task.DueDate, task.DueTime);
        // Start and due date together, so that moving both never trips over the old pair (REQ-PRJ-201).
        var previousSpan = task.Span;
        if (change.DueDate is not null || change.ClearDue || change.StartDate is not null || change.ClearStart)
            task.SetSchedule(change.ClearStart ? null : change.StartDate ?? task.StartDate,
                change.ClearDue ? null : change.DueDate ?? task.DueDate,
                change.ClearDue ? null : change.DueDate is not null ? change.DueTime : task.DueTime);
        if (change.ClearEstimate) task.SetEstimate(null);
        else if (change.EstimateMinutes is { } estimate && estimate != task.EstimateMinutes) task.SetEstimate(estimate);
        if (change.ChangeAssignee)
        {
            await ValidateAssigneeAsync(change.AssigneeStaffUserId, change.AssigneeMicroTeamId, ct, allowNone: task.ProjectId is not null);
            task.SetAssignee(change.AssigneeStaffUserId, change.AssigneeMicroTeamId, allowUnassigned: task.ProjectId is not null);
            // The assignee is not also a participant (D-138).
            if (change.AssigneeStaffUserId is { } newAssignee
                && await db.Set<WorkTaskParticipant>().SingleOrDefaultAsync(p => p.TaskId == task.Id && p.StaffUserId == newAssignee, ct) is { } dup)
                db.Set<WorkTaskParticipant>().Remove(dup);
        }
        if (change.ClearCustomer || change.CustomerId is not null)
        {
            if (task.CaseId is not null || task.ConversationId is not null)
                throw HubException.Validation("Il cliente di un'attività nata da una pratica o da un ticket è quello della pratica o del ticket.");
            if (change.CustomerId is { } c) await RequireCustomerAsync(c, ct);
            task.SetCustomer(change.ClearCustomer ? null : change.CustomerId);
        }
        if (change.ProjectStatusId is { } statusId)
        {
            if (task.ProjectId is not { } projectId) throw HubException.Validation("L'attività non sta in un progetto.");
            var ps = await ProjectStatusAsync(projectId, statusId, null, ct);
            task.SetProject(projectId, ps.Id, ps.Category, me, clock.GetUtcNow());
        }
        else if (change.Status is { } status && task.ProjectId is { } projectOfTask)
        {
            // From the general views (dashboard, task list): the first status of the project in that category.
            var ps = await ProjectStatusAsync(projectOfTask, null, status, ct);
            task.SetProject(projectOfTask, ps.Id, ps.Category, me, clock.GetUtcNow());
        }
        if (change.Status is { } status2 && change.ProjectStatusId is null)
        {
            var status = status2;
            task.SetStatus(status, me, clock.GetUtcNow());
            // A completed sales task is activity on the lead (D-066).
            if (status == WorkTaskStatus.Done && task.OpportunityId is { } oid
                && await db.Set<Crm.Opportunity>().SingleOrDefaultAsync(o => o.Id == oid, ct) is { } opportunity)
                opportunity.Touched(clock.GetUtcNow());
        }
        if (change.Priority is { } priority && priority != task.Priority) task.SetPriority(priority);
        // Completing a task whose subtasks are still open asks for a confirmation (REQ-PRJ-102).
        if (!wasDone && task.Status == WorkTaskStatus.Done && !change.ConfirmOpenSubtasks
            && await db.Set<WorkTask>().CountAsync(t => t.ParentTaskId == task.Id && t.DeletedAt == null && t.Status != WorkTaskStatus.Done, ct) is var open and > 0)
            throw new HubException(HubErrorKind.Conflict, $"L'attività ha ancora {open} sotto-attività da completare.") { Details = new { code = "open-subtasks", open } };
        // Completing a task that waits for others not done asks for a confirmation too (REQ-PRJ-204).
        if (!wasDone && task.Status == WorkTaskStatus.Done && !change.ConfirmOpenDependencies
            && await db.Set<WorkTaskDependency>().CountAsync(d => d.TaskId == task.Id && db.Set<WorkTask>().Any(t => t.Id == d.DependsOnTaskId
                && t.DeletedAt == null && t.Status != WorkTaskStatus.Done), ct) is var waiting and > 0)
            throw new HubException(HubErrorKind.Conflict, $"L'attività attende ancora {waiting} attività non completate.")
                { Details = new { code = "open-dependencies", open = waiting } };
        audit.Record(me, "task.updated", EntityType, task.Id, before, task.AuditView());
        var rescheduled = task.Span != previousSpan ? await RescheduleFromAsync(me, task, ct) : [];
        if ((task.AssigneeStaffUserId, task.AssigneeMicroTeamId) != previousAssignee) await NotifyAssignedAsync(me, task, ct);
        if (task.Status != previousStatus) await NotifyFollowersAsync(me, task, $"Stato: {StatusLabel(task)}", ct);
        if (!wasDone && task.Status == WorkTaskStatus.Done) await RaiseCompletedAsync(task, ct);
        if (task.ProjectId is not null)
        {
            if (task.ProjectStatusId != previousProjectStatus || task.Status != previousStatus) RaiseProjectEvent(AutomationEventKinds.TaskStatusChanged, task);
            if ((task.AssigneeStaffUserId, task.AssigneeMicroTeamId) != previousAssignee) RaiseProjectEvent(AutomationEventKinds.TaskAssigneeChanged, task);
            if (task.Priority != previousPriority) RaiseProjectEvent(AutomationEventKinds.TaskPriorityChanged, task);
        }
        await db.SaveChangesAsync(ct);
        // A recurring task completed: the next copy (REQ-PRJ-310).
        if (!wasDone && task.Status == WorkTaskStatus.Done) await recurrences.OnCompletedAsync(me, task, this, ct);
        return await DetailAsync(task, ct, me, rescheduled);
    }

    // ---------------------------------------------------------------- dependencies and rescheduling (REQ-PRJ-204, 205)

    /// <summary>What would move if the task had those dates, without saving (REQ-PRJ-205).</summary>
    public async Task<IReadOnlyList<ShiftedTask>> PreviewRescheduleAsync(long id, DateOnly? start, DateOnly? due, CancellationToken ct)
    {
        var task = await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct) ?? throw HubException.NotFound("Attività");
        if (start is { } s && due is { } d && s > d) throw HubException.Validation("La data di inizio non può essere dopo la scadenza.");
        (DateOnly First, DateOnly Last)? span = (start, due) switch
        {
            ({ } a, { } b) => (a, b), ({ } a, null) => (a, a), (null, { } b) => (b, b), _ => null,
        };
        return await scheduler.DescribeAsync(await scheduler.PlanAsync(new Dictionary<long, (DateOnly First, DateOnly Last)?> { [task.Id] = span }, ct), ct);
    }

    /// <summary>"This task waits for that one" (REQ-PRJ-204): no loops; adding it may move this task and those after it.</summary>
    public async Task<TaskDetail> AddDependencyAsync(Guid me, long id, long dependsOnId, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        guard.EnsureEditable(false, task.ClickUpId != null);
        var predecessor = await db.Set<WorkTask>().SingleOrDefaultAsync(t => t.Id == dependsOnId && t.DeletedAt == null, ct)
                          ?? throw HubException.Validation("L'attività da attendere non esiste.");
        if (predecessor.Id == task.Id) throw HubException.Validation("Un'attività non dipende da sé stessa.");
        if (await db.Set<WorkTaskDependency>().AnyAsync(d => d.TaskId == id && d.DependsOnTaskId == dependsOnId, ct)) return await DetailAsync(task, ct, me);
        if (await scheduler.WouldCycleAsync(id, dependsOnId, ct))
            throw new HubException(HubErrorKind.Conflict, $"\"{predecessor.Title}\" attende già, direttamente o tramite altre, questa attività: si creerebbe un ciclo.")
                { Details = new { code = "dependency-cycle" } };
        db.Set<WorkTaskDependency>().Add(WorkTaskDependency.Create(id, dependsOnId, clock.GetUtcNow(), me));
        task.Touch();
        audit.Record(me, "task.dependency_added", EntityType, task.Id, after: new { DependsOnTaskId = dependsOnId, predecessor.Title });
        await db.SaveChangesAsync(ct);
        var rescheduled = await RescheduleFromAsync(me, predecessor, ct);
        if (rescheduled.Count > 0) await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me, rescheduled);
    }

    public async Task<TaskDetail> RemoveDependencyAsync(Guid me, long id, long dependsOnId, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        guard.EnsureEditable(false, task.ClickUpId != null);
        var row = await db.Set<WorkTaskDependency>().SingleOrDefaultAsync(d => d.TaskId == id && d.DependsOnTaskId == dependsOnId, ct);
        if (row is null) return await DetailAsync(task, ct, me);
        db.Set<WorkTaskDependency>().Remove(row);
        task.Touch();
        audit.Record(me, "task.dependency_removed", EntityType, task.Id, new { DependsOnTaskId = dependsOnId });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    /// <summary>
    /// Moves forward what waits for <paramref name="root"/> (D-141): each move is audited with its cause, and the assignee and participants of the
    /// moved task hear of it. The caller saves.
    /// </summary>
    private async Task<IReadOnlyList<ShiftedTask>> RescheduleFromAsync(Guid me, WorkTask root, CancellationToken ct)
    {
        var plan = await scheduler.PlanAsync(new Dictionary<long, (DateOnly First, DateOnly Last)?> { [root.Id] = root.Span }, ct);
        if (plan.Count == 0) return [];
        var described = await scheduler.DescribeAsync(plan, ct);
        var ids = plan.Select(p => p.Task.Id).ToList();
        var participants = (await db.Set<WorkTaskParticipant>().AsNoTracking().Where(p => ids.Contains(p.TaskId)).ToListAsync(ct))
            .ToLookup(p => p.TaskId, p => p.StaffUserId);
        foreach (var (moved, days) in plan)
        {
            var before = new { moved.StartDate, moved.DueDate };
            moved.Shift(days);
            audit.Record(me, "task.rescheduled", EntityType, moved.Id, before, new { moved.StartDate, moved.DueDate, CausedByTaskId = root.Id, Days = days });
            var recipients = participants[moved.Id].Concat(moved.AssigneeStaffUserId is { } a ? [a] : []).Where(p => p != me).Distinct();
            foreach (var person in recipients)
                await notifications.NotifyAsync(person, NotificationKind.TaskRescheduled, $"Date spostate: {moved.Title}",
                    $"Spostata avanti di {days} {(days == 1 ? "giorno" : "giorni")} perché \"{root.Title}\" finisce più tardi.", $"/attivita/{moved.Id}",
                    moved.CustomerId, me, $"task-rescheduled:{moved.Id}:{moved.Version}:{person}", ct);
        }
        return described;
    }

    /// <summary>Logical deletion (REQ-ATT-001): the author, the assignee or a Super Administrator.</summary>
    public async Task DeleteAsync(Guid me, long id, int? expectedVersion, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        guard.EnsureEditable(false, task.ClickUpId != null);
        VersionCheck.Ensure(task, expectedVersion);
        if (task.CreatedByStaffUserId != me && task.AssigneeStaffUserId != me && !await IsSuperAdminAsync(me, ct))
            throw HubException.Forbidden("Solo chi ha creato l'attività, chi la deve fare o un Super Amministratore può cancellarla.");
        var before = task.AuditView();
        var now = clock.GetUtcNow();
        task.Delete(now);
        // Subtasks go with their task.
        foreach (var sub in await db.Set<WorkTask>().Where(t => t.ParentTaskId == task.Id && t.DeletedAt == null).ToListAsync(ct)) sub.Delete(now);
        audit.Record(me, "task.deleted", EntityType, task.Id, before, task.AuditView());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Automations can start from a completed task (REQ-AUT-003).</summary>
    private async Task RaiseCompletedAsync(WorkTask task, CancellationToken ct)
    {
        // The person of a sales task is the contact of its opportunity: an automation waiting for this task finds it.
        var contactId = task.OpportunityId is { } oid
            ? await db.Set<Crm.Opportunity>().Where(o => o.Id == oid).Select(o => (long?)o.ContactId).SingleOrDefaultAsync(ct) : null;
        db.Raise(AutomationEventKinds.TaskCompleted, AutomationSubject.Task, task.Id, task.CustomerId, contactId, new Dictionary<string, object?>
        {
            ["caseId"] = task.CaseId, ["opportunityId"] = task.OpportunityId, ["projectId"] = task.ProjectId, ["title"] = task.Title,
        }, clock.GetUtcNow());
    }

    public static string PriorityLabel(TaskPriority p) => p switch
    {
        TaskPriority.Urgent => "Urgente", TaskPriority.High => "Alta", TaskPriority.Normal => "Normale", TaskPriority.Low => "Bassa", _ => "Nessuna",
    };

    /// <summary>Events of a project task for the automations (REQ-PRJ-311): the status name, the assignee and the priority the filters use.</summary>
    private void RaiseProjectEvent(string kind, WorkTask task, Dictionary<string, object?>? extra = null)
    {
        var status = task.ProjectStatusId is { } sid ? db.Set<Projects.ProjectStatus>().Local.FirstOrDefault(s => s.Id == sid)?.Name
            ?? db.Set<Projects.ProjectStatus>().AsNoTracking().Where(s => s.Id == sid).Select(s => s.Name).FirstOrDefault() : null;
        var payload = new Dictionary<string, object?>
        {
            ["projectId"] = task.ProjectId, ["title"] = task.Title, ["status"] = status, ["statusCategory"] = task.Status.ToString(),
            ["assignee"] = task.AssigneeStaffUserId, ["priority"] = task.Priority.ToString(), ["dueDate"] = task.DueDate,
        };
        foreach (var (k, v) in extra ?? []) payload[k] = v;
        db.Raise(kind, AutomationSubject.Task, task.Id, task.CustomerId, null, payload, clock.GetUtcNow());
    }

    /// <summary>
    /// "Due tomorrow" and "due date passed" for the open tasks of the projects (REQ-PRJ-311): once per task and due date, whatever how often it runs.
    /// </summary>
    public async Task<int> RaiseDeadlineEventsAsync(CancellationToken ct)
    {
        var today = Today();
        var tomorrow = today.AddDays(1);
        var candidates = await db.Set<WorkTask>().Where(t => t.ProjectId != null && t.DeletedAt == null && t.Status != WorkTaskStatus.Done
            && t.DueDate != null && t.DueDate <= tomorrow && t.DueDate >= today.AddDays(-30)).ToListAsync(ct);
        var raised = 0;
        foreach (var task in candidates)
        {
            var kind = task.DueDate == tomorrow ? AutomationEventKinds.TaskDueSoon : task.DueDate < today ? AutomationEventKinds.TaskOverdue : null;
            if (kind is null) continue;
            var subject = task.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var marker = $"\"dueDate\":\"{task.DueDate:yyyy-MM-dd}\"";
            if (await db.Set<AutomationEvent>().AnyAsync(e => e.Kind == kind && e.SubjectType == AutomationSubject.Task && e.SubjectId == subject
                    && e.Payload.Contains(marker), ct)) continue;
            RaiseProjectEvent(kind, task);
            raised++;
        }
        if (raised > 0) await db.SaveChangesAsync(ct);
        return raised;
    }

    // ---------------------------------------------------------------- participants (D-138, REQ-PRJ-103)

    public async Task<TaskDetail> SetParticipantsAsync(Guid me, long id, int? expectedVersion, IReadOnlyList<Guid> staffIds, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        guard.EnsureEditable(false, task.ClickUpId != null);
        VersionCheck.Ensure(task, expectedVersion);
        var wanted = await ValidParticipantsAsync(staffIds, task.AssigneeStaffUserId, ct);
        var current = await db.Set<WorkTaskParticipant>().Where(p => p.TaskId == id).ToListAsync(ct);
        var before = current.Select(p => p.StaffUserId).Order().ToList();
        db.Set<WorkTaskParticipant>().RemoveRange(current.Where(p => !wanted.Contains(p.StaffUserId)));
        var now = clock.GetUtcNow();
        var added = wanted.Except(current.Select(p => p.StaffUserId)).ToList();
        foreach (var p in added) db.Set<WorkTaskParticipant>().Add(WorkTaskParticipant.Create(id, p, me, now));
        task.Touch();
        audit.Record(me, "task.participants_changed", EntityType, task.Id, before, wanted.Order().ToList());
        foreach (var p in added) await NotifyFollowAsync(me, task, p, ct);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    /// <summary>Follow or stop following a task oneself (SECURITY §15.2: anyone can take themselves off).</summary>
    public async Task<TaskDetail> FollowAsync(Guid me, long id, bool follow, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        var row = await db.Set<WorkTaskParticipant>().SingleOrDefaultAsync(p => p.TaskId == id && p.StaffUserId == me, ct);
        if (follow && row is null)
        {
            if (task.AssigneeStaffUserId == me) throw HubException.Validation("Sei già il responsabile dell'attività.");
            if (await db.Set<WorkTaskParticipant>().CountAsync(p => p.TaskId == id, ct) >= MaxParticipants)
                throw HubException.Validation($"Al massimo {MaxParticipants} partecipanti.");
            db.Set<WorkTaskParticipant>().Add(WorkTaskParticipant.Create(id, me, me, clock.GetUtcNow()));
        }
        else if (!follow && row is not null) db.Set<WorkTaskParticipant>().Remove(row);
        else return await DetailAsync(task, ct, me);
        task.Touch();
        audit.Record(me, follow ? "task.followed" : "task.unfollowed", EntityType, task.Id);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    // ---------------------------------------------------------------- custom field values (REQ-PRJ-105)

    public async Task<TaskDetail> SetFieldAsync(Guid me, long id, int? expectedVersion, Guid fieldId, System.Text.Json.JsonElement value, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        VersionCheck.Ensure(task, expectedVersion);
        if (task.ProjectId is not { } projectId) throw HubException.Validation("I campi personalizzati sono delle attività di progetto.");
        var spaceId = await db.Set<Projects.Project>().Where(p => p.Id == projectId).Select(p => p.SpaceId).SingleAsync(ct);
        var field = await db.Set<Projects.CustomField>().SingleOrDefaultAsync(f => f.Id == fieldId && (f.ProjectId == projectId || f.SpaceId == spaceId), ct)
                    ?? throw HubException.Validation("Il campo non appartiene al progetto dell'attività.");
        if (field.IsArchived) throw HubException.Validation("Il campo è archiviato.");
        var stored = Projects.FieldValues.Normalize(field, value);
        if (stored is not null && field.Type == Projects.CustomFieldType.Person && !await db.StaffUsers.AnyAsync(x => x.Id == Guid.Parse(stored) && x.IsActive, ct))
            throw HubException.Validation("La persona indicata non è attiva.");
        var row = await db.Set<Projects.WorkTaskFieldValue>().SingleOrDefaultAsync(v => v.TaskId == id && v.FieldId == fieldId, ct);
        var previous = row?.Value;
        var now = clock.GetUtcNow();
        if (stored is null) { if (row is not null) db.Set<Projects.WorkTaskFieldValue>().Remove(row); }
        else if (row is null) db.Set<Projects.WorkTaskFieldValue>().Add(Projects.WorkTaskFieldValue.Create(id, fieldId, stored, me, now));
        else row.Set(stored, me, now);
        if (previous == stored) return await DetailAsync(task, ct, me);
        task.Touch();
        audit.Record(me, "task.field_changed", EntityType, task.Id, new { Field = field.Name, Value = previous }, new { Field = field.Name, Value = stored });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    // ---------------------------------------------------------------- checklist

    public async Task<TaskDetail> AddChecklistItemAsync(Guid me, long id, string text, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        var item = task.AddItem(text);
        audit.Record(me, "task.checklist_added", EntityType, task.Id, after: new { item.Text });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    public async Task<TaskDetail> UpdateChecklistItemAsync(Guid me, long id, Guid itemId, string? text, bool? isDone, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        var item = task.Checklist.SingleOrDefault(i => i.Id == itemId) ?? throw HubException.NotFound("Voce della checklist");
        var before = new { item.Text, item.IsDone };
        item.Update(text, isDone, me, clock.GetUtcNow());
        task.Touch();
        audit.Record(me, "task.checklist_updated", EntityType, task.Id, before, new { item.Text, item.IsDone });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    public async Task<TaskDetail> RemoveChecklistItemAsync(Guid me, long id, Guid itemId, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        var item = task.Checklist.SingleOrDefault(i => i.Id == itemId) ?? throw HubException.NotFound("Voce della checklist");
        task.RemoveItem(item);
        db.Set<WorkTaskChecklistItem>().Remove(item);
        audit.Record(me, "task.checklist_removed", EntityType, task.Id, new { item.Text });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(task, ct, me);
    }

    // ---------------------------------------------------------------- comments

    public async Task<IReadOnlyList<TaskCommentView>> CommentsAsync(long id, CancellationToken ct)
    {
        await LoadAsync(id, ct);
        var comments = await db.Set<WorkTaskComment>().AsNoTracking().Include(c => c.Mentions).Where(c => c.TaskId == id && c.DeletedAt == null)
            .OrderBy(c => c.CreatedAt).Take(500).ToListAsync(ct);
        var people = await PeopleAsync(comments.Where(c => c.AuthorStaffUserId != null).Select(c => c.AuthorStaffUserId!.Value).Concat(comments.SelectMany(c => c.Mentions.Select(m => m.StaffUserId))), ct);
        return comments.Select(c => CommentView(c, people)).ToList();
    }

    public async Task<TaskCommentView> AddCommentAsync(Guid me, long id, string body, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        var comment = WorkTaskComment.Create(task.Id, me, body, clock.GetUtcNow());
        db.Set<WorkTaskComment>().Add(comment);
        var added = comment.SetMentions(await ValidMentionsAsync(me, mentions, ct));
        audit.Record(me, "task.comment_added", "WorkTaskComment", comment.Id, after: comment.AuditView());
        await NotifyMentionedAsync(me, task, comment, added, ct);
        await NotifyFollowersAsync(me, task, "Nuovo commento", ct, skip: added);
        if (task.ProjectId is not null) RaiseProjectEvent(AutomationEventKinds.TaskCommented, task, new() { ["commentBy"] = me });
        await db.SaveChangesAsync(ct);
        return CommentView(comment, await PeopleAsync(comment.Mentions.Select(m => m.StaffUserId).Append(me), ct));
    }

    public async Task<TaskCommentView> EditCommentAsync(Guid me, long id, Guid commentId, int? expectedVersion, string body, IReadOnlyCollection<Guid>? mentions,
        CancellationToken ct)
    {
        var task = await LoadAsync(id, ct);
        var comment = await LoadCommentAsync(id, commentId, ct);
        guard.EnsureEditable(false, comment.ClickUpId != null);
        VersionCheck.Ensure(comment, expectedVersion);
        if (comment.AuthorStaffUserId != me && !await IsSuperAdminAsync(me, ct))
            throw HubException.Forbidden("Solo l'autore o un Super Amministratore può modificare il commento.");
        var before = comment.AuditView();
        comment.Edit(body, clock.GetUtcNow());
        var added = mentions is null ? [] : comment.SetMentions(await ValidMentionsAsync(me, mentions, ct));
        audit.Record(me, "task.comment_edited", "WorkTaskComment", comment.Id, before, comment.AuditView());
        await NotifyMentionedAsync(me, task, comment, added, ct);
        await db.SaveChangesAsync(ct);
        return CommentView(comment, await PeopleAsync(comment.Mentions.Select(m => m.StaffUserId).Concat(comment.AuthorStaffUserId is { } a ? [a] : []), ct));
    }

    public async Task DeleteCommentAsync(Guid me, long id, Guid commentId, int? expectedVersion, CancellationToken ct)
    {
        var comment = await LoadCommentAsync(id, commentId, ct);
        guard.EnsureEditable(false, comment.ClickUpId != null);
        VersionCheck.Ensure(comment, expectedVersion);
        if (comment.AuthorStaffUserId != me && !await IsSuperAdminAsync(me, ct))
            throw HubException.Forbidden("Solo l'autore o un Super Amministratore può cancellare il commento.");
        var before = comment.AuditView();
        comment.Delete(clock.GetUtcNow());
        audit.Record(me, "task.comment_deleted", "WorkTaskComment", comment.Id, before, comment.AuditView());
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- dashboard and reminders

    /// <summary>REQ-ATT-007: my tasks due today or late, the late cases of my micro teams, the conversations assigned to me (support on).</summary>
    public async Task<WorkToday> WorkTodayAsync(Guid me, CancellationToken ct)
    {
        var today = Today();
        var tasks = await ListAsync(me, new TaskQuery(DueTo: today), null, 100, ct);
        var late = await cases.ListAsync(me, new CaseQuery(Mine: true, LateOnly: true), null, 50, ct);
        int? conversations = null;
        if (supportOptions.Value.Enabled)
            conversations = await db.Set<SupportConversation>().CountAsync(c => c.AssigneeStaffUserId == me
                && (c.Status == ConversationStatus.New || c.Status == ConversationStatus.Assigned), ct);
        return new WorkToday(tasks.Items, late.Items, conversations);
    }

    /// <summary>
    /// From 8:30 office time: "due today" to the assignees of the tasks due today, "overdue" for those due before today. One each (DedupKey).
    /// Returns how many notifications were sent.
    /// </summary>
    public async Task<int> SendRemindersAsync(CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(supportOptions.Value.TimeZone);
        var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone);
        if (TimeOnly.FromDateTime(local.DateTime) < ReminderTime) return 0;
        var today = DateOnly.FromDateTime(local.DateTime);
        var calendar = (await calendarSource.ConfigAsync(ct)).Calendar;
        if (!calendar.IsWorkingDay(today)) return 0;
        var due = await db.Set<WorkTask>().AsNoTracking()
            .Where(t => t.DeletedAt == null && t.Status != WorkTaskStatus.Done && t.DueDate != null && t.DueDate <= today).ToListAsync(ct);
        var teams = await db.MicroTeams.AsNoTracking().Include(t => t.Members).ToDictionaryAsync(t => t.Id, ct);
        var sent = 0;
        foreach (var task in due)
        {
            var overdue = task.DueDate < today;
            IEnumerable<Guid> recipients = task.AssigneeStaffUserId is { } s ? [s]
                : task.AssigneeMicroTeamId is { } m && teams.TryGetValue(m, out var team) ? team.CurrentTaxAnalystIds.Append(team.AdvisorStaffUserId) : [];
            foreach (var person in recipients.Distinct())
            {
                var (kind, key, title) = overdue
                    ? (NotificationKind.TaskOverdue, $"task-overdue:{task.Id}:{task.DueDate:yyyyMMdd}:{person}", $"Attività in ritardo: {task.Title}")
                    : (NotificationKind.TaskDueToday, $"task-due:{task.Id}:{task.DueDate:yyyyMMdd}:{person}", $"Attività in scadenza oggi: {task.Title}");
                if (await notifications.NotifyAsync(person, kind, title, null, $"/attivita/{task.Id}", task.CustomerId, null, key, ct)) sent++;
            }
        }
        if (sent > 0) await db.SaveChangesAsync(ct);
        return sent;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// From a case or a ticket the customer is theirs (D-047, REQ-SUP-006); a different customer is refused. Otherwise the customer given, if any.
    /// </summary>
    private async Task<int?> ResolveCustomerAsync(int? customerId, long? caseId, long? conversationId, CancellationToken ct)
    {
        int? inherited = null;
        if (caseId is { } c)
            inherited = await cases.CustomerOfAsync(c, ct) ?? throw HubException.Validation("La pratica non esiste.");
        if (conversationId is { } conv)
        {
            var (exists, convCustomer) = await supportLinks.CustomerOfConversationAsync(conv, ct);
            if (!exists) throw HubException.Validation("Il ticket non esiste.");
            if (inherited is not null && convCustomer is not null && convCustomer != inherited)
                throw HubException.Validation("La pratica e il ticket sono di clienti diversi.");
            inherited ??= convCustomer;
        }
        if (inherited is not null)
        {
            if (customerId is not null && customerId != inherited)
                throw HubException.Validation("Il cliente è diverso da quello della pratica o del ticket da cui nasce l'attività.");
            return inherited;
        }
        if (customerId is { } given) await RequireCustomerAsync(given, ct);
        return customerId;
    }

    private async Task ValidateAssigneeAsync(Guid? staffId, Guid? teamId, CancellationToken ct, bool allowNone = false)
    {
        if (staffId is null && teamId is null && !allowNone) throw HubException.Validation("Assegna l'attività a una persona o a un micro team.");
        if (staffId is { } s && !await db.StaffUsers.AnyAsync(x => x.Id == s && x.IsActive, ct))
            throw HubException.Validation("L'assegnatario deve essere una persona attiva del personale.");
        if (teamId is { } t && !await db.MicroTeams.AnyAsync(x => x.Id == t && x.IsActive, ct))
            throw HubException.Validation("Il micro team non esiste o non è attivo.");
    }

    private async Task RequireCustomerAsync(int customerId, CancellationToken ct)
    {
        if (!await platform.Customers.AnyAsync(c => c.CustomerId == customerId, ct)) throw HubException.Validation("Cliente non trovato.");
    }

    private async Task<bool> NotifyAssignedAsync(Guid me, WorkTask task, CancellationToken ct)
    {
        if (task.AssigneeStaffUserId is not { } person || person == me) return false;
        var author = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) ?? "Una persona del personale";
        return await notifications.NotifyAsync(person, NotificationKind.TaskAssigned, $"{author} ti ha assegnato un'attività", task.Title,
            $"/attivita/{task.Id}", task.CustomerId, me, $"task-assigned:{task.Id}:{person}:{task.Version}", ct);
    }

    private async Task NotifyMentionedAsync(Guid me, WorkTask task, WorkTaskComment comment, IReadOnlyList<Guid> mentioned, CancellationToken ct)
    {
        if (mentioned.Count == 0) return;
        var author = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) ?? "Una persona del personale";
        foreach (var person in mentioned)
            await notifications.NotifyAsync(person, NotificationKind.Mention, $"{author} ti ha menzionato nell'attività \"{task.Title}\"", comment.Body,
                $"/attivita/{task.Id}", task.CustomerId, me, $"task-mention:{comment.Id}:{person}", ct);
    }

    private async Task<IReadOnlySet<Guid>> ValidMentionsAsync(Guid me, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var ids = (mentions ?? []).Where(id => id != me).ToHashSet();
        if (ids.Count == 0) return ids;
        if (ids.Count > 20) throw HubException.Validation("Si possono menzionare al massimo 20 persone in un commento.");
        var active = await db.StaffUsers.Where(s => ids.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        if (active.Count != ids.Count) throw HubException.Validation("Si possono menzionare solo persone attive del personale.");
        return ids;
    }

    private DateOnly Today()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(supportOptions.Value.TimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
    }

    private async Task<IReadOnlySet<Guid>> ValidParticipantsAsync(IReadOnlyCollection<Guid>? ids, Guid? assignee, CancellationToken ct)
    {
        var set = (ids ?? []).Where(i => i != assignee).ToHashSet();
        if (set.Count > MaxParticipants) throw HubException.Validation($"Al massimo {MaxParticipants} partecipanti.");
        if (set.Count > 0 && await db.StaffUsers.CountAsync(s => set.Contains(s.Id) && s.IsActive, ct) != set.Count)
            throw HubException.Validation("I partecipanti devono essere persone attive del personale.");
        return set;
    }

    private async Task<bool> NotifyFollowAsync(Guid me, WorkTask task, Guid person, CancellationToken ct)
    {
        if (person == me) return false;
        var author = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) ?? "Una persona del personale";
        return await notifications.NotifyAsync(person, NotificationKind.TaskFollowed, $"{author} ti ha aggiunto a un'attività", task.Title,
            $"/attivita/{task.Id}", task.CustomerId, me, $"task-followed:{task.Id}:{person}", ct);
    }

    /// <summary>Participants hear of comments and status changes (D-138); the author and who was just mentioned are skipped.</summary>
    private async Task NotifyFollowersAsync(Guid me, WorkTask task, string what, CancellationToken ct, IReadOnlyCollection<Guid>? skip = null)
    {
        var followers = await db.Set<WorkTaskParticipant>().Where(p => p.TaskId == task.Id).Select(p => p.StaffUserId).ToListAsync(ct);
        var targets = followers.Where(f => f != me && (skip is null || !skip.Contains(f))).ToList();
        if (targets.Count == 0) return;
        var author = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) ?? "Una persona del personale";
        foreach (var f in targets)
            await notifications.NotifyAsync(f, NotificationKind.TaskFollowedActivity, $"{author} · {task.Title}", what, $"/attivita/{task.Id}", task.CustomerId,
                me, null, ct);
    }

    private static string StatusLabel(WorkTask task) => task.Status switch
    {
        WorkTaskStatus.Done => "fatta",
        WorkTaskStatus.InProgress => "in corso",
        _ => "da fare",
    };

    private async Task<TaskDetail> DetailAsync(WorkTask task, CancellationToken ct, Guid? me = null, IReadOnlyList<ShiftedTask>? rescheduled = null)
    {
        var (waitingOn, blocking) = await scheduler.LinksAsync(task.Id, ct);
        var myTime = me is { } who ? await db.Set<TimeEntry>().Where(e => e.TaskId == task.Id && e.StaffUserId == who).SumAsync(e => (int?)e.Minutes, ct) ?? 0 : 0;
        var summary = (await SummariesAsync([task], ct))[0];
        var participantIds = await db.Set<WorkTaskParticipant>().AsNoTracking().Where(p => p.TaskId == task.Id).Select(p => p.StaffUserId).ToListAsync(ct);
        var people = await PeopleAsync(new[] { (Guid?)task.CreatedByStaffUserId, task.CompletedByStaffUserId }.Where(x => x is not null).Select(x => x!.Value)
            .Concat(participantIds), ct);
        var subtasks = await db.Set<WorkTask>().AsNoTracking().Include(t => t.Checklist).Where(t => t.ParentTaskId == task.Id && t.DeletedAt == null)
            .OrderBy(t => t.Id).ToListAsync(ct);
        var parent = task.ParentTaskId is { } pid
            ? await db.Set<WorkTask>().AsNoTracking().Where(t => t.Id == pid).Select(t => new TaskRef(t.Id, t.Title)).SingleOrDefaultAsync(ct) : null;
        List<TaskFieldView>? fields = null;
        if (task.ProjectId is { } projectId)
        {
            var spaceId = await db.Set<Projects.Project>().AsNoTracking().Where(p => p.Id == projectId).Select(p => p.SpaceId).SingleAsync(ct);
            var defs = await db.Set<Projects.CustomField>().AsNoTracking()
                .Where(f => !f.IsArchived && (f.ProjectId == projectId || f.SpaceId == spaceId)).ToListAsync(ct);
            var values = await db.Set<Projects.WorkTaskFieldValue>().AsNoTracking().Where(v => v.TaskId == task.Id).ToDictionaryAsync(v => v.FieldId, v => v.Value, ct);
            fields = defs.OrderBy(f => f.ProjectId is null ? 0 : 1).ThenBy(f => f.SortOrder).ThenBy(f => f.Name)
                .Select(f => new TaskFieldView(f.Id, f.Name, f.Type, f.OptionList, Projects.FieldValues.Display(f.Type, values.GetValueOrDefault(f.Id)))).ToList();
        }
        return new TaskDetail(summary, task.Description,
            task.Checklist.OrderBy(i => i.SortOrder).Select(i => new ChecklistItemView(i.Id, i.Text, i.IsDone, i.SortOrder, i.DoneAt)).ToList(),
            people.GetValueOrDefault(task.CreatedByStaffUserId), task.CompletedByStaffUserId is { } d ? people.GetValueOrDefault(d) : null,
            await SummariesAsync(subtasks, ct), participantIds.Select(p => people.GetValueOrDefault(p)).OfType<TaskPerson>().OrderBy(p => p.Name).ToList(),
            fields, parent, me is { } m && participantIds.Contains(m), waitingOn, blocking, rescheduled, myTime);
    }

    /// <summary>The list form of tasks already read (table view of the projects).</summary>
    public Task<List<TaskSummary>> SummarizeAsync(IReadOnlyList<WorkTask> tasks, CancellationToken ct) => SummariesAsync(tasks, ct);

    private async Task<List<TaskSummary>> SummariesAsync(IReadOnlyList<WorkTask> tasks, CancellationToken ct)
    {
        if (tasks.Count == 0) return [];
        var people = await PeopleAsync(tasks.Where(t => t.AssigneeStaffUserId is not null).Select(t => t.AssigneeStaffUserId!.Value), ct);
        var teamIds = tasks.Where(t => t.AssigneeMicroTeamId is not null).Select(t => t.AssigneeMicroTeamId!.Value).Distinct().ToList();
        var teams = await db.MicroTeams.AsNoTracking().Where(t => teamIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var customerIds = tasks.Where(t => t.CustomerId is not null).Select(t => t.CustomerId!.Value).Distinct().ToList();
        var customers = customerIds.Count == 0 ? [] : await platform.Customers.Where(c => customerIds.Contains(c.CustomerId)).ToDictionaryAsync(c => c.CustomerId, ct);
        var ids = tasks.Select(t => t.Id).ToList();
        var subs = await db.Set<WorkTask>().AsNoTracking().Where(t => t.ParentTaskId != null && ids.Contains(t.ParentTaskId.Value) && t.DeletedAt == null)
            .GroupBy(t => t.ParentTaskId!.Value).Select(g => new { g.Key, Done = g.Count(t => t.Status == WorkTaskStatus.Done), Total = g.Count() })
            .ToDictionaryAsync(x => x.Key, ct);
        var followers = await db.Set<WorkTaskParticipant>().AsNoTracking().Where(p => ids.Contains(p.TaskId)).GroupBy(p => p.TaskId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        // Total time of the task, never by person (D-143).
        var time = await db.Set<TimeEntry>().AsNoTracking().Where(e => ids.Contains(e.TaskId)).GroupBy(e => e.TaskId)
            .Select(g => new { g.Key, Minutes = g.Sum(e => e.Minutes) }).ToDictionaryAsync(x => x.Key, x => x.Minutes, ct);
        var today = Today();
        return tasks.Select(t =>
        {
            CustomerRefView? customer = null;
            if (t.CustomerId is { } cid)
            {
                var c = customers.GetValueOrDefault(cid);
                customer = new CustomerRefView(cid, c is null ? $"Cliente {cid}"
                    : !string.IsNullOrWhiteSpace(c.BusinessName) ? c.BusinessName! : $"{c.FirstName} {c.LastName}".Trim(), c?.Email);
            }
            return new TaskSummary(t.Id, t.Title, t.Status, t.DueDate, t.DueTime, t.AssigneeStaffUserId is { } a ? people.GetValueOrDefault(a) : null,
                t.AssigneeMicroTeamId is { } m ? new MicroTeamRefView(m, teams.GetValueOrDefault(m, "—")) : null, customer, t.CaseId,
                t.CaseId is { } caseId ? $"{Case.NumberPrefix}{caseId}" : null, t.ConversationId, t.Checklist.Count(i => i.IsDone), t.Checklist.Count,
                t.Status != WorkTaskStatus.Done && t.DueDate is { } due && due < today, t.CreatedAt, t.CompletedAt, t.Version, t.OpportunityId, t.ProjectId,
                t.ProjectStatusId, t.Priority, t.ParentTaskId, subs.GetValueOrDefault(t.Id)?.Done ?? 0, subs.GetValueOrDefault(t.Id)?.Total ?? 0,
                followers.GetValueOrDefault(t.Id), t.StartDate, t.EstimateMinutes, time.GetValueOrDefault(t.Id)) { ManagedBy = guard.ManagedBy(false, t.ClickUpId != null) };
        }).ToList();
    }

    /// <summary>A status of an active project: the one asked for, else the first one of the category (Todo when none is given).</summary>
    private async Task<Projects.ProjectStatus> ProjectStatusAsync(long projectId, Guid? statusId, WorkTaskStatus? category, CancellationToken ct)
    {
        var project = await db.Set<Projects.Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, ct)
                      ?? throw HubException.Validation("Il progetto non esiste.");
        if (project.Status == Projects.ProjectState.Archived) throw HubException.Validation("Il progetto è archiviato.");
        var statuses = await db.Set<Projects.ProjectStatus>().AsNoTracking().Where(s => s.ProjectId == projectId).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var found = statusId is { } id ? statuses.SingleOrDefault(s => s.Id == id)
            : statuses.FirstOrDefault(s => s.Category == (category ?? WorkTaskStatus.Todo)) ?? statuses.FirstOrDefault();
        return found ?? throw HubException.Validation("Lo stato non appartiene al progetto.");
    }

    private async Task<Dictionary<Guid, TaskPerson>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.StaffUsers.AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new TaskPerson(s.Id, s.DisplayName), ct);
    }

    private TaskCommentView CommentView(WorkTaskComment c, IReadOnlyDictionary<Guid, TaskPerson> people) =>
        new(c.Id, c.Body, c.AuthorStaffUserId is { } author ? people.GetValueOrDefault(author) : null,
            c.Mentions.Select(m => people.GetValueOrDefault(m.StaffUserId)).Where(p => p is not null).Select(p => p!).OrderBy(p => p.Name).ToList(),
            c.CreatedAt, c.EditedAt, c.Version, c.ImportedAuthorName) { ManagedBy = guard.ManagedBy(false, c.ClickUpId != null) };

    private async Task<WorkTask> LoadAsync(long id, CancellationToken ct) =>
        await db.Set<WorkTask>().Include(t => t.Checklist).SingleOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct) ?? throw HubException.NotFound("Attività");

    private async Task<WorkTaskComment> LoadCommentAsync(long taskId, Guid commentId, CancellationToken ct) =>
        await db.Set<WorkTaskComment>().Include(c => c.Mentions).SingleOrDefaultAsync(c => c.Id == commentId && c.TaskId == taskId && c.DeletedAt == null, ct)
        ?? throw HubException.NotFound("Commento");

    private Task<bool> IsSuperAdminAsync(Guid me, CancellationToken ct) => db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct);
}
