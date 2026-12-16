using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.Tasks;

public enum RecurrenceUnit { Day, Week, Month, Year, DayOfMonth }
public enum RecurrenceMode { OnCompletion, OnSchedule }

/// <summary>
/// The recurrence of a task (B.20, REQ-PRJ-310, D-150). It belongs to one task at a time: when the next copy is created, it moves to the copy.
/// </summary>
public sealed class TaskRecurrence : IVersioned
{
    public const int MaxLeadDays = 60;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long TaskId { get; private set; }
    public RecurrenceUnit Unit { get; private set; }
    public int Interval { get; private set; }
    public int? DayOfMonth { get; private set; }
    public RecurrenceMode Mode { get; private set; }
    public int LeadDays { get; private set; }
    public DateOnly? EndsOn { get; private set; }
    /// <summary>The due date of the next copy.</summary>
    public DateOnly NextDueDate { get; private set; }
    public long? LastSpawnedTaskId { get; private set; }
    public int Version { get; private set; } = 1;

    private TaskRecurrence() { }

    internal static TaskRecurrence Create(long taskId) => new() { TaskId = taskId };

    public object AuditView() => new { Unit, Interval, DayOfMonth, Mode, LeadDays, EndsOn, NextDueDate };

    internal void Set(RecurrenceUnit unit, int interval, int? dayOfMonth, RecurrenceMode mode, int leadDays, DateOnly? endsOn, DateOnly due)
    {
        if (interval is < 1 or > 365) throw HubException.Validation("L'intervallo va da 1 a 365.");
        if (unit == RecurrenceUnit.DayOfMonth && dayOfMonth is not (>= 1 and <= 31)) throw HubException.Validation("Indica il giorno del mese (1–31).");
        if (leadDays is < 0 or > MaxLeadDays) throw HubException.Validation($"L'anticipo va da 0 a {MaxLeadDays} giorni.");
        if (endsOn is { } e && e < due) throw HubException.Validation("La fine della ricorrenza è prima della scadenza.");
        (Unit, Interval, DayOfMonth, Mode, LeadDays, EndsOn) = (unit, interval, unit == RecurrenceUnit.DayOfMonth ? dayOfMonth : null, mode,
            mode == RecurrenceMode.OnSchedule ? leadDays : 0, endsOn);
        NextDueDate = Next(due);
        Version++;
    }

    /// <summary>The due date after <paramref name="due"/>; day 31 becomes the last day of shorter months.</summary>
    public DateOnly Next(DateOnly due) => Unit switch
    {
        RecurrenceUnit.Day => due.AddDays(Interval),
        RecurrenceUnit.Week => due.AddDays(7 * Interval),
        RecurrenceUnit.Month => due.AddMonths(Interval),
        RecurrenceUnit.Year => due.AddYears(Interval),
        _ => OnDay(due, DayOfMonth!.Value) > due ? OnDay(due, DayOfMonth.Value) : OnDay(due.AddMonths(Interval), DayOfMonth.Value),
    };

    private static DateOnly OnDay(DateOnly month, int day) => new(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));

    internal bool Ended(DateOnly next) => EndsOn is { } e && next > e;

    internal void MovedTo(long newTaskId, DateOnly copyDue)
    {
        LastSpawnedTaskId = newTaskId;
        TaskId = newTaskId;
        NextDueDate = Next(copyDue);
        Version++;
    }
}

internal sealed class TaskRecurrenceModel : IEntityTypeConfiguration<TaskRecurrence>
{
    public void Configure(EntityTypeBuilder<TaskRecurrence> builder)
    {
        builder.ToTable("TaskRecurrences", t => t.HasCheckConstraint("CK_TaskRecurrences_Interval", "[Interval] BETWEEN 1 AND 365"));
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.TaskId).IsUnique();
        builder.HasIndex(x => new { x.Mode, x.NextDueDate });
        builder.Property(x => x.Unit).HasConversion<string>().HasMaxLength(12);
        builder.Property(x => x.Mode).HasConversion<string>().HasMaxLength(14);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed record RecurrenceView(RecurrenceUnit Unit, int Interval, int? DayOfMonth, RecurrenceMode Mode, int LeadDays, DateOnly? EndsOn,
    DateOnly NextDueDate, int Version)
{
    internal static RecurrenceView Of(TaskRecurrence r) => new(r.Unit, r.Interval, r.DayOfMonth, r.Mode, r.LeadDays, r.EndsOn, r.NextDueDate, r.Version);
}

public sealed record RecurrenceInput(RecurrenceUnit Unit, int Interval, int? DayOfMonth, RecurrenceMode Mode, int? LeadDays, DateOnly? EndsOn);

/// <summary>
/// Recurring tasks (REQ-PRJ-310): set or removed on a task with a due date; the next copy is created when the task is completed (OnCompletion)
/// or by the Worker some days before the next due date (OnSchedule). At most one copy per task and due date (SECURITY §17.7).
/// </summary>
public sealed class RecurrenceService(HubDbContext db, AuditTrail audit, TimeProvider clock, ILogger<RecurrenceService> logger)
{
    public async Task<RecurrenceView?> GetAsync(long taskId, CancellationToken ct) =>
        await db.Set<TaskRecurrence>().AsNoTracking().Where(r => r.TaskId == taskId).Select(r => RecurrenceView.Of(r)).SingleOrDefaultAsync(ct);

    public async Task<RecurrenceView> SetAsync(Guid me, long taskId, int? expectedVersion, RecurrenceInput input, CancellationToken ct)
    {
        var task = await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId && t.DeletedAt == null, ct) ?? throw HubException.NotFound("Attività");
        if (task.DueDate is not { } due) throw HubException.Validation("Per ripetere un'attività serve una scadenza.");
        if (task.ParentTaskId is not null) throw HubException.Validation("Si ripete l'attività principale, con le sue sotto-attività.");
        var row = await db.Set<TaskRecurrence>().SingleOrDefaultAsync(r => r.TaskId == taskId, ct);
        object? before = null;
        if (row is null)
        {
            row = TaskRecurrence.Create(taskId);
            db.Set<TaskRecurrence>().Add(row);
        }
        else
        {
            VersionCheck.Ensure(row, expectedVersion);
            before = row.AuditView();
        }
        row.Set(input.Unit, input.Interval, input.DayOfMonth, input.Mode, input.LeadDays ?? 3, input.EndsOn, due);
        audit.Record(me, "task.recurrence_set", "WorkTask", taskId, before, row.AuditView());
        await db.SaveChangesAsync(ct);
        return RecurrenceView.Of(row);
    }

    public async Task RemoveAsync(Guid me, long taskId, CancellationToken ct)
    {
        var row = await db.Set<TaskRecurrence>().SingleOrDefaultAsync(r => r.TaskId == taskId, ct);
        if (row is null) return;
        db.Set<TaskRecurrence>().Remove(row);
        audit.Record(me, "task.recurrence_removed", "WorkTask", taskId, row.AuditView(), null);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Called when a task is completed: an OnCompletion recurrence creates the next copy.</summary>
    internal async Task<long?> OnCompletedAsync(Guid me, WorkTask task, WorkTaskService tasks, CancellationToken ct)
    {
        var row = await db.Set<TaskRecurrence>().SingleOrDefaultAsync(r => r.TaskId == task.Id && r.Mode == RecurrenceMode.OnCompletion, ct);
        if (row is null || task.DueDate is not { } due) return null;
        return await SpawnAsync(me, row, task, row.Next(due), tasks, ct);
    }

    /// <summary>The Worker: OnSchedule recurrences whose next copy is due within their lead days.</summary>
    public async Task<int> SpawnScheduledAsync(WorkTaskService tasks, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Rome).DateTime);
        var rows = await db.Set<TaskRecurrence>().Where(r => r.Mode == RecurrenceMode.OnSchedule).ToListAsync(ct);
        var created = 0;
        foreach (var row in rows.Where(r => r.NextDueDate.AddDays(-r.LeadDays) <= today))
        {
            var task = await db.Set<WorkTask>().SingleOrDefaultAsync(t => t.Id == row.TaskId, ct);
            if (task is null || task.DeletedAt is not null) { db.Set<TaskRecurrence>().Remove(row); await db.SaveChangesAsync(ct); continue; }
            try
            {
                if (await SpawnAsync(task.CreatedByStaffUserId, row, task, row.NextDueDate, tasks, ct) is not null) created++;
            }
            catch (Exception e) when (e is HubException or DbUpdateException)
            {
                logger.LogWarning(e, "Copia ricorrente dell'attività {TaskId} non creata.", task.Id);
                db.ChangeTracker.Clear();
            }
        }
        return created;
    }

    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    private async Task<long?> SpawnAsync(Guid me, TaskRecurrence row, WorkTask source, DateOnly nextDue, WorkTaskService tasks, CancellationToken ct)
    {
        if (row.Ended(nextDue))
        {
            db.Set<TaskRecurrence>().Remove(row);
            audit.Record(me, "task.recurrence_ended", "WorkTask", source.Id, row.AuditView(), null);
            await db.SaveChangesAsync(ct);
            return null;
        }
        // Never twice for the same task and due date.
        if (await db.Set<WorkTask>().AnyAsync(t => t.RecurrenceSourceTaskId == source.Id && t.DueDate == nextDue && t.DeletedAt == null, ct)) return null;

        var shift = nextDue.DayNumber - source.DueDate!.Value.DayNumber;
        var checklist = await db.Set<WorkTaskChecklistItem>().AsNoTracking().Where(c => c.TaskId == source.Id).OrderBy(c => c.SortOrder).Select(c => c.Text).ToListAsync(ct);
        var participants = await db.Set<WorkTaskParticipant>().AsNoTracking().Where(p => p.TaskId == source.Id).Select(p => p.StaffUserId).ToListAsync(ct);
        var copy = await tasks.CreateAsync(me, new NewTask(source.Title, source.Description, nextDue, source.DueTime, source.AssigneeStaffUserId,
            source.AssigneeMicroTeamId, source.CustomerId, source.CaseId, null, checklist, null, source.ProjectId, null, null, source.Priority, participants,
            source.StartDate?.AddDays(shift), source.EstimateMinutes), ct);
        var copyId = copy.Task.Id;

        var subtasks = await db.Set<WorkTask>().AsNoTracking().Where(t => t.ParentTaskId == source.Id && t.DeletedAt == null).OrderBy(t => t.Id).ToListAsync(ct);
        foreach (var s in subtasks)
            await tasks.CreateAsync(me, new NewTask(s.Title, s.Description, s.DueDate?.AddDays(shift), s.DueTime, s.AssigneeStaffUserId, s.AssigneeMicroTeamId,
                null, null, null, null, null, s.ProjectId, null, copyId, s.Priority, null, s.StartDate?.AddDays(shift), s.EstimateMinutes), ct);

        var now = clock.GetUtcNow();
        foreach (var v in await db.Set<WorkTaskFieldValue>().AsNoTracking().Where(v => v.TaskId == source.Id).ToListAsync(ct))
            db.Set<WorkTaskFieldValue>().Add(WorkTaskFieldValue.Create(copyId, v.FieldId, v.Value, me, now));
        var tracked = await db.Set<WorkTask>().SingleAsync(t => t.Id == copyId, ct);
        tracked.MarkRecurrenceOf(source.Id);
        var tracking = await db.Set<TaskRecurrence>().SingleAsync(r => r.Id == row.Id, ct);
        tracking.MovedTo(copyId, nextDue);
        audit.Record(me, "task.recurrence_spawned", "WorkTask", copyId, null, new { from = source.Id, due = nextDue });
        await db.SaveChangesAsync(ct);
        return copyId;
    }
}
