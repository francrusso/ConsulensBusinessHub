using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Tasks;

public enum TimeEntrySource { Timer, Manual }

/// <summary>
/// Time a person spent on a task on one day (B.19, REQ-PRJ-206). The customer is not stored: it is read from the task when totals are
/// computed. Only the person sees their own entries (D-143).
/// </summary>
public sealed class TimeEntry : IVersioned
{
    public const int MaxMinutes = 1440;
    public const int MaxNoteLength = 500;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long TaskId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public DateOnly Day { get; private set; }
    public int Minutes { get; private set; }
    public string? Note { get; private set; }
    public TimeEntrySource Source { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public int Version { get; private set; } = 1;

    private TimeEntry() { }

    internal static TimeEntry Create(long taskId, Guid staffId, DateOnly day, int minutes, string? note, TimeEntrySource source, DateTimeOffset now)
    {
        var entry = new TimeEntry { TaskId = taskId, StaffUserId = staffId, Source = source, CreatedAt = now };
        entry.Set(day, minutes, note);
        entry.Version = 1;
        return entry;
    }

    public object AuditView() => new { TaskId, Day, Minutes, Note, Source };

    internal void Set(DateOnly day, int minutes, string? note)
    {
        if (minutes is < 1 or > MaxMinutes) throw HubException.Validation("La durata va da 1 minuto a 24 ore.");
        var n = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (n?.Length > MaxNoteLength) throw HubException.Validation($"La nota supera i {MaxNoteLength} caratteri.");
        Day = day;
        Minutes = minutes;
        Note = n;
        Version++;
    }
}

/// <summary>The one timer running for a person (B.19): stopping it turns it into time entries.</summary>
public sealed class RunningTimer
{
    public Guid StaffUserId { get; private set; }
    public long TaskId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }

    private RunningTimer() { }

    internal static RunningTimer Start(Guid staffId, long taskId, DateTimeOffset now) => new() { StaffUserId = staffId, TaskId = taskId, StartedAt = now };
}

internal sealed class TimeTrackingModel : IEntityTypeConfiguration<TimeEntry>, IEntityTypeConfiguration<RunningTimer>
{
    public void Configure(EntityTypeBuilder<TimeEntry> builder)
    {
        builder.ToTable("TimeEntries", t => t.HasCheckConstraint("CK_TimeEntries_Minutes", "[Minutes] BETWEEN 1 AND 1440"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Note).HasMaxLength(TimeEntry.MaxNoteLength);
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => x.TaskId);
        builder.HasIndex(x => new { x.StaffUserId, x.Day });
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RunningTimer> builder)
    {
        builder.ToTable("RunningTimers");
        builder.HasKey(x => x.StaffUserId);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
