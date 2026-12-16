using System.Text.Json;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Automations;

/// <summary>What an automation can start from (REQ-AUT-003). The names are stored: never rename one.</summary>
public static class AutomationEventKinds
{
    public const string LeadCreated = "LeadCreated";
    public const string OpportunityStageChanged = "OpportunityStageChanged";
    public const string CaseCreated = "CaseCreated";
    public const string CaseStageChanged = "CaseStageChanged";
    public const string TaskCompleted = "TaskCompleted";
    public const string OrderPaid = "OrderPaid";
    public const string SubscriptionRenewalDue = "SubscriptionRenewalDue";
    public const string SubscriptionRenewalFailed = "SubscriptionRenewalFailed";
    public const string SubscriptionExpired = "SubscriptionExpired";
    public const string SubscriptionCancelled = "SubscriptionCancelled";
    public const string CallBooked = "CallBooked";
    public const string CallCanceled = "CallCanceled";
    public const string CallNoShow = "CallNoShow";
    public const string ManualStart = "ManualStart";
    // Projects (REQ-PRJ-311): only tasks that belong to a project raise them.
    public const string TaskCreated = "TaskCreated";
    public const string TaskStatusChanged = "TaskStatusChanged";
    public const string TaskAssigneeChanged = "TaskAssigneeChanged";
    public const string TaskPriorityChanged = "TaskPriorityChanged";
    public const string TaskCommented = "TaskCommented";
    public const string TaskDueSoon = "TaskDueSoon";
    public const string TaskOverdue = "TaskOverdue";

    public static bool IsProjectTask(string kind) => kind is TaskCreated or TaskStatusChanged or TaskAssigneeChanged or TaskPriorityChanged
        or TaskCommented or TaskDueSoon or TaskOverdue;
}

public enum AutomationSubject { Customer, Contact, Opportunity, Case, Task, Order, Subscription, CalendlyBooking }

/// <summary>
/// Something that happened, written by the module in the same transaction as the change (outbox, DATABASE_SCHEMA B.17): the Worker reads them in
/// order and starts the automations whose start matches. Payload: only identifiers and the values the filters use.
/// </summary>
public sealed class AutomationEvent
{
    public const int MaxDepth = 3;

    public long Id { get; private set; }
    public string Kind { get; private set; } = "";
    public AutomationSubject SubjectType { get; private set; }
    public string SubjectId { get; private set; } = "";
    public int? CustomerId { get; private set; }
    public long? ContactId { get; private set; }
    public string Payload { get; private set; } = "{}";
    public DateTimeOffset OccurredAt { get; private set; }
    public long? CausedByRunId { get; private set; }
    public int Depth { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    /// <summary>Id of a row created in the same save: known after the insert (HubDbContext.SaveChangesAsync).</summary>
    internal Func<object>? PendingSubject { get; private set; }
    private Func<long?>? _pendingContact;

    internal static AutomationEvent Create(string kind, AutomationSubject subject, string subjectId, int? customerId, long? contactId,
        IReadOnlyDictionary<string, object?> payload, DateTimeOffset now, long? causedByRunId = null, int depth = 0) => new()
    {
        Kind = kind, SubjectType = subject, SubjectId = subjectId, CustomerId = customerId, ContactId = contactId,
        Payload = JsonSerializer.Serialize(payload), OccurredAt = now, CausedByRunId = causedByRunId, Depth = depth,
    };

    public IReadOnlyDictionary<string, JsonElement> Values() =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Payload) ?? [];

    internal void Processed(DateTimeOffset now) => ProcessedAt = now;

    internal AutomationEvent Later(Func<object> subject, Func<long?>? contact = null) { PendingSubject = subject; _pendingContact = contact; return this; }

    internal void ResolveSubject()
    {
        if (PendingSubject is null) return;
        SubjectId = Convert.ToString(PendingSubject(), System.Globalization.CultureInfo.InvariantCulture)!;
        if (Payload.Contains("\"$id\"", StringComparison.Ordinal)) Payload = Payload.Replace("\"$id\"", SubjectId, StringComparison.Ordinal);
        if (_pendingContact is not null) ContactId ??= _pendingContact();
        PendingSubject = null;
        _pendingContact = null;
    }
}

/// <summary>Adds events to the current unit of work: they are saved with the change that caused them, or not at all.</summary>
public static class AutomationEvents
{
    public static void Raise(this HubDbContext db, string kind, AutomationSubject subject, object subjectId, int? customerId, long? contactId,
        IReadOnlyDictionary<string, object?> payload, DateTimeOffset now) =>
        db.Set<AutomationEvent>().Add(AutomationEvent.Create(kind, subject, Convert.ToString(subjectId, System.Globalization.CultureInfo.InvariantCulture)!,
            customerId, contactId, payload, now, AutomationContext.CurrentRunId, AutomationContext.CurrentDepth + (AutomationContext.CurrentRunId is null ? 0 : 1)));
}

public static class AutomationEventsLater
{
    /// <summary>For a row created in this same save: its id is taken after the insert.</summary>
    public static void RaiseLater(this HubDbContext db, string kind, AutomationSubject subject, Func<object> subjectId, int? customerId, long? contactId,
        IReadOnlyDictionary<string, object?> payload, DateTimeOffset now, Func<long?>? lateContactId = null) =>
        db.Set<AutomationEvent>().Add(AutomationEvent.Create(kind, subject, "", customerId, contactId, payload, now, AutomationContext.CurrentRunId,
            AutomationContext.CurrentDepth + (AutomationContext.CurrentRunId is null ? 0 : 1)).Later(subjectId, lateContactId));
}

/// <summary>The run whose action is changing data now: events raised meanwhile carry it, to stop loops between automations (SECURITY §14.2).</summary>
public static class AutomationContext
{
    private static readonly AsyncLocal<(long RunId, int Depth)?> Current = new();
    public static long? CurrentRunId => Current.Value?.RunId;
    public static int CurrentDepth => Current.Value?.Depth ?? 0;

    public static IDisposable Enter(long runId, int depth)
    {
        var previous = Current.Value;
        Current.Value = (runId, depth);
        return new Scope(() => Current.Value = previous);
    }

    private sealed class Scope(Action exit) : IDisposable { public void Dispose() => exit(); }
}

internal sealed class AutomationEventConfiguration : IEntityTypeConfiguration<AutomationEvent>
{
    public void Configure(EntityTypeBuilder<AutomationEvent> e)
    {
        e.ToTable("AutomationEvents");
        e.HasKey(x => x.Id);
        e.Property(x => x.Kind).HasMaxLength(60);
        e.Property(x => x.SubjectType).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.SubjectId).HasMaxLength(100);
        e.Property(x => x.Payload).HasMaxLength(4000);
        e.HasIndex(x => x.ProcessedAt).HasFilter("[ProcessedAt] IS NULL");
        e.HasIndex(x => new { x.Kind, x.OccurredAt });
        e.Ignore(x => x.PendingSubject);
    }
}
