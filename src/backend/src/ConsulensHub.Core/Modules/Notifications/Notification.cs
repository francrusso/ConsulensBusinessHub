using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Notifications;

/// <summary>Kinds of notification (DATABASE_SCHEMA B.5, B.9, B.11).</summary>
public enum NotificationKind
{
    Mention, FailedRenewal, MicroTeamSyncError, AdvisorChanged, SupportSlaBreached, SupportEmailError,
    // Phase 3 (B.11): cases and operational tasks.
    CaseStartLate, CaseStuck, CasesReassigned, CaseOrderUnmatched, TaskAssigned, TaskDueToday, TaskOverdue,
    // Base version of phases 4–6 (B.13): sales.
    LeadAssigned, LeadInactive,
    // Automations (B.17).
    AutomationNotice, AutomationPaused,
    // Projects, first release of phase 5 (B.18): followed tasks.
    TaskFollowed, TaskFollowedActivity,
    // Projects, second release (B.19): automatic rescheduling and the timer stopped after 12 hours.
    TaskRescheduled, TimerAutoStopped,
    // Projects, third release (B.20): chat, recurring tasks, goals.
    ChatMessage, RecurringTaskCreated, GoalDue,
    // Alignment with ActiveCampaign and ClickUp (B.21): not updated for a while.
    SyncStale,
}

/// <summary>A notification to one staff member (D-072). Email delivery comes later (EmailSentAt).</summary>
public sealed class Notification
{
    public long Id { get; private set; }
    public Guid RecipientStaffUserId { get; private set; }
    public NotificationKind Kind { get; private set; }
    public string Title { get; private set; } = "";
    public string? Body { get; private set; }
    public string? LinkUrl { get; private set; }
    public int? CustomerId { get; private set; }
    public Guid? ActorStaffUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }
    public DateTimeOffset? EmailSentAt { get; private set; }
    /// <summary>Same key = same event: never notified twice.</summary>
    public string? DedupKey { get; private set; }

    private Notification() { }

    internal static Notification Create(Guid recipient, NotificationKind kind, string title, string? body, string? linkUrl,
        int? customerId, Guid? actorId, string? dedupKey, DateTimeOffset now) =>
        new()
        {
            RecipientStaffUserId = recipient, Kind = kind, Title = title, Body = body, LinkUrl = linkUrl, CustomerId = customerId,
            ActorStaffUserId = actorId, DedupKey = dedupKey, CreatedAt = now,
        };

    internal void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Body).HasMaxLength(500);
        builder.Property(x => x.LinkUrl).HasMaxLength(300);
        builder.Property(x => x.DedupKey).HasMaxLength(150);
        builder.HasIndex(x => x.DedupKey).IsUnique().HasFilter("[DedupKey] IS NOT NULL");
        builder.HasIndex(x => new { x.RecipientStaffUserId, x.ReadAt, x.Id });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.RecipientStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
