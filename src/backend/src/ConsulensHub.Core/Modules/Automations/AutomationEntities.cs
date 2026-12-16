using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Automations;

public enum AutomationState { Draft, Active, Paused, Archived }
public enum PauseReason { Manual, RateLimit, Errors }

/// <summary>
/// An automation (REQ-AUT-001, 002), shown as "AU-1000". One draft, edited freely; activating publishes it as a new immutable version. Runs
/// already started finish with their own version.
/// </summary>
public sealed class Automation : IVersioned
{
    public const int MaxNameLength = 150;
    public const int DefaultHourlyLimit = 200;

    public long Id { get; private set; }
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    public AutomationState State { get; private set; }
    public PauseReason? PausedReason { get; private set; }
    public string DraftGraph { get; private set; } = "";
    public string DraftHash { get; private set; } = "";
    public int? ActiveVersionNumber { get; private set; }
    /// <summary>Start of the active version, to find the automations an event starts without reading every graph.</summary>
    public string? ActiveTrigger { get; private set; }
    public int HourlyLimit { get; private set; } = DefaultHourlyLimit;
    public int ConsecutiveErrors { get; private set; }
    public Guid CreatedByStaffUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid UpdatedByStaffUserId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; } = 1;

    public string Number => $"AU-{Id}";
    public bool DraftDiffers => ActiveVersionNumber is null || DraftHash != PublishedHash;
    public string? PublishedHash { get; private set; }

    internal static Automation Create(string name, string? description, Guid me, DateTimeOffset now)
    {
        var a = new Automation { State = AutomationState.Draft, CreatedByStaffUserId = me, CreatedAt = now };
        a.Edit(name, description, AutomationGraph.Empty, null, me, now);
        return a;
    }

    internal void Edit(string? name, string? description, AutomationGraph? graph, int? hourlyLimit, Guid me, DateTimeOffset now)
    {
        if (State == AutomationState.Archived) throw HubException.Conflict("L'automazione è archiviata.");
        if (name is not null)
        {
            var n = name.Trim();
            if (n.Length == 0 || n.Length > MaxNameLength) throw HubException.Validation($"Il nome è obbligatorio (al massimo {MaxNameLength} caratteri).");
            Name = n;
        }
        if (description is not null) Description = description.Trim() is { Length: > 0 } d ? (d.Length > 1000 ? d[..1000] : d) : null;
        if (graph is not null) { DraftGraph = graph.ToJson(); DraftHash = graph.Hash(); }
        if (hourlyLimit is { } h)
        {
            if (h is < 1 or > 5000) throw HubException.Validation("La soglia oraria va da 1 a 5.000.");
            HourlyLimit = h;
        }
        UpdatedByStaffUserId = me;
        UpdatedAt = now;
        Version++;
    }

    internal void Publish(int number, string trigger, Guid me, DateTimeOffset now)
    {
        ActiveVersionNumber = number;
        ActiveTrigger = trigger;
        PublishedHash = DraftHash;
        State = AutomationState.Active;
        PausedReason = null;
        ConsecutiveErrors = 0;
        UpdatedByStaffUserId = me;
        UpdatedAt = now;
        Version++;
    }

    internal void Pause(PauseReason reason, Guid? me, DateTimeOffset now)
    {
        if (State != AutomationState.Active) return;
        State = AutomationState.Paused;
        PausedReason = reason;
        if (me is { } m) UpdatedByStaffUserId = m;
        UpdatedAt = now;
        Version++;
    }

    internal void Resume(Guid me, DateTimeOffset now)
    {
        if (State != AutomationState.Paused || ActiveVersionNumber is null) throw HubException.Conflict("Si riprende solo un'automazione sospesa.");
        State = AutomationState.Active;
        PausedReason = null;
        ConsecutiveErrors = 0;
        UpdatedByStaffUserId = me;
        UpdatedAt = now;
        Version++;
    }

    internal void Archive(Guid me, DateTimeOffset now)
    {
        State = AutomationState.Archived;
        UpdatedByStaffUserId = me;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>5 errors in a row pause the automation (SECURITY §14.2). True when it has just been paused.</summary>
    internal bool Failed(DateTimeOffset now)
    {
        ConsecutiveErrors++;
        if (ConsecutiveErrors < 5 || State != AutomationState.Active) return false;
        Pause(PauseReason.Errors, null, now);
        return true;
    }

    internal void Succeeded() => ConsecutiveErrors = 0;

    public object AuditView() => new { Name, Description, State, PausedReason, ActiveVersionNumber, HourlyLimit, DraftHash, Graph = DraftGraph };
}

/// <summary>A published version: frozen drawing, start and filter, who and when (REQ-AUT-002).</summary>
public sealed class AutomationVersion
{
    public long AutomationId { get; private set; }
    public int Number { get; private set; }
    public string Graph { get; private set; } = "";
    public string GraphHash { get; private set; } = "";
    public string Trigger { get; private set; } = "";
    public long SimulationId { get; private set; }
    public Guid PublishedByStaffUserId { get; private set; }
    public DateTimeOffset PublishedAt { get; private set; }

    internal static AutomationVersion Create(Automation a, int number, string trigger, long simulationId, Guid me, DateTimeOffset now) => new()
    {
        AutomationId = a.Id, Number = number, Graph = a.DraftGraph, GraphHash = a.DraftHash, Trigger = trigger, SimulationId = simulationId,
        PublishedByStaffUserId = me, PublishedAt = now,
    };
}

/// <summary>A dry run of the draft on the events of a period (REQ-AUT-010): nothing executed, nothing sent.</summary>
public sealed class AutomationSimulation
{
    public long Id { get; private set; }
    public long AutomationId { get; private set; }
    public string GraphHash { get; private set; } = "";
    public Guid RunByStaffUserId { get; private set; }
    public DateTimeOffset RunAt { get; private set; }
    public DateTimeOffset PeriodFrom { get; private set; }
    public DateTimeOffset PeriodTo { get; private set; }
    public int Matches { get; private set; }
    public string ActionCounts { get; private set; } = "{}";
    public string Sample { get; private set; } = "[]";
    public string Warnings { get; private set; } = "[]";

    internal static AutomationSimulation Create(long automationId, string hash, Guid me, DateTimeOffset now, DateTimeOffset from, int matches,
        string actionCounts, string sample, string warnings) => new()
    {
        AutomationId = automationId, GraphHash = hash, RunByStaffUserId = me, RunAt = now, PeriodFrom = from, PeriodTo = now, Matches = matches,
        ActionCounts = actionCounts, Sample = sample, Warnings = warnings,
    };
}

public enum RunState { Running, Waiting, Completed, Failed, Cancelled }
public enum StepOutcome { Done, Skipped, Failed, Retrying, Waiting }

/// <summary>One person going through one version of an automation (REQ-AUT-011). Unique per automation and event: once per event.</summary>
public sealed class AutomationRun
{
    public long Id { get; private set; }
    public long AutomationId { get; private set; }
    public int VersionNumber { get; private set; }
    public long EventId { get; private set; }
    public AutomationSubject SubjectType { get; private set; }
    public string SubjectId { get; private set; } = "";
    public int? CustomerId { get; private set; }
    public long? ContactId { get; private set; }
    public RunState State { get; private set; }
    public string? CurrentStepKey { get; private set; }
    public DateTimeOffset? WaitingUntil { get; private set; }
    public string? WaitingForEvent { get; private set; }
    public string? ElsaInstanceId { get; private set; }
    public int Depth { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public string? Error { get; private set; }

    internal static AutomationRun Start(Automation a, AutomationEvent e, int? customerId, long? contactId, DateTimeOffset now) => new()
    {
        AutomationId = a.Id, VersionNumber = a.ActiveVersionNumber!.Value, EventId = e.Id, SubjectType = e.SubjectType, SubjectId = e.SubjectId,
        CustomerId = customerId, ContactId = contactId, State = RunState.Running, Depth = e.Depth, StartedAt = now,
    };

    internal void At(string? step) => CurrentStepKey = step;
    internal void Wait(string step, DateTimeOffset? until, string? forEvent)
    {
        State = RunState.Waiting;
        CurrentStepKey = step;
        WaitingUntil = until;
        WaitingForEvent = forEvent;
    }
    /// <summary>The awaited event happened: the run is woken once, even if more events of that kind arrive.</summary>
    internal void EventArrived() => WaitingForEvent = null;
    internal void Resumed() { State = RunState.Running; WaitingUntil = null; WaitingForEvent = null; Attempts = 0; }
    internal void Retry(string step, DateTimeOffset until, string error)
    {
        State = RunState.Waiting;
        CurrentStepKey = step;
        WaitingUntil = until;
        Attempts++;
        Error = error.Length > 1000 ? error[..1000] : error;
    }
    internal void Complete(DateTimeOffset now) { State = RunState.Completed; FinishedAt = now; CurrentStepKey = null; WaitingUntil = null; WaitingForEvent = null; Error = null; }
    internal void Fail(string error, DateTimeOffset now) { State = RunState.Failed; FinishedAt = now; Error = error.Length > 1000 ? error[..1000] : error; WaitingUntil = null; }
    internal void Cancel(DateTimeOffset now) { State = RunState.Cancelled; FinishedAt = now; WaitingUntil = null; WaitingForEvent = null; }
    internal void LinkElsa(string instanceId) => ElsaInstanceId = instanceId;
}

public sealed class AutomationRunStep
{
    public const int MaxDetailLength = 1000;

    public long Id { get; private set; }
    public long RunId { get; private set; }
    public string StepKey { get; private set; } = "";
    public BlockType BlockKind { get; private set; }
    public DateTimeOffset At { get; private set; }
    public StepOutcome Outcome { get; private set; }
    public string? Detail { get; private set; }

    internal static AutomationRunStep Create(long runId, AutomationNode node, StepOutcome outcome, string? detail, DateTimeOffset now) => new()
    {
        RunId = runId, StepKey = node.Id, BlockKind = node.Type, At = now, Outcome = outcome,
        Detail = detail is null ? null : detail.Length > MaxDetailLength ? detail[..MaxDetailLength] : detail,
    };
}

public enum ExternalCatalogKind { AcTag, AcList, AcField, AcAutomation, CalendlyEventType }

/// <summary>Names of what lives in ActiveCampaign and Calendly, for the editor (B.17 "AcCatalog"; Calendly event types added here).</summary>
public sealed class ExternalCatalogItem
{
    public ExternalCatalogKind Kind { get; private set; }
    public string ExternalId { get; private set; } = "";
    public string Name { get; private set; } = "";
    public DateTimeOffset RefreshedAt { get; private set; }

    internal static ExternalCatalogItem Create(ExternalCatalogKind kind, string id, string name, DateTimeOffset now) =>
        new() { Kind = kind, ExternalId = id, Name = name.Length > 300 ? name[..300] : name, RefreshedAt = now };
    internal void Set(string name, DateTimeOffset now) { Name = name.Length > 300 ? name[..300] : name; RefreshedAt = now; }
}

internal sealed class AutomationConfiguration : IEntityTypeConfiguration<Automation>, IEntityTypeConfiguration<AutomationVersion>,
    IEntityTypeConfiguration<AutomationSimulation>, IEntityTypeConfiguration<AutomationRun>, IEntityTypeConfiguration<AutomationRunStep>,
    IEntityTypeConfiguration<ExternalCatalogItem>
{
    public void Configure(EntityTypeBuilder<Automation> e)
    {
        e.ToTable("Automations");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).UseIdentityColumn(1000, 1);
        e.Property(x => x.Name).HasMaxLength(Automation.MaxNameLength);
        e.Property(x => x.Description).HasMaxLength(1000);
        e.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.PausedReason).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.DraftHash).HasMaxLength(64);
        e.Property(x => x.PublishedHash).HasMaxLength(64);
        e.Property(x => x.ActiveTrigger).HasMaxLength(60);
        e.Property(x => x.Version).IsConcurrencyToken();
        e.Ignore(x => x.Number);
        e.Ignore(x => x.DraftDiffers);
        e.HasIndex(x => new { x.State, x.ActiveTrigger });
    }

    public void Configure(EntityTypeBuilder<AutomationVersion> e)
    {
        e.ToTable("AutomationVersions");
        e.HasKey(x => new { x.AutomationId, x.Number });
        e.Property(x => x.GraphHash).HasMaxLength(64);
        e.Property(x => x.Trigger).HasMaxLength(60);
        e.HasOne<Automation>().WithMany().HasForeignKey(x => x.AutomationId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<AutomationSimulation> e)
    {
        e.ToTable("AutomationSimulations");
        e.HasKey(x => x.Id);
        e.Property(x => x.GraphHash).HasMaxLength(64);
        e.HasOne<Automation>().WithMany().HasForeignKey(x => x.AutomationId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => new { x.AutomationId, x.RunAt });
    }

    public void Configure(EntityTypeBuilder<AutomationRun> e)
    {
        e.ToTable("AutomationRuns");
        e.HasKey(x => x.Id);
        e.Property(x => x.SubjectType).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.SubjectId).HasMaxLength(100);
        e.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.CurrentStepKey).HasMaxLength(60);
        e.Property(x => x.WaitingForEvent).HasMaxLength(60);
        e.Property(x => x.ElsaInstanceId).HasMaxLength(100);
        e.Property(x => x.Error).HasMaxLength(1000);
        e.HasOne<Automation>().WithMany().HasForeignKey(x => x.AutomationId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => new { x.AutomationId, x.EventId }).IsUnique();
        e.HasIndex(x => new { x.State, x.WaitingUntil });
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.ContactId);
        e.HasIndex(x => new { x.AutomationId, x.StartedAt });
    }

    public void Configure(EntityTypeBuilder<AutomationRunStep> e)
    {
        e.ToTable("AutomationRunSteps");
        e.HasKey(x => x.Id);
        e.Property(x => x.StepKey).HasMaxLength(60);
        e.Property(x => x.BlockKind).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        e.Property(x => x.Detail).HasMaxLength(AutomationRunStep.MaxDetailLength);
        e.HasOne<AutomationRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => x.RunId);
    }

    public void Configure(EntityTypeBuilder<ExternalCatalogItem> e)
    {
        e.ToTable("ExternalCatalog");
        e.HasKey(x => new { x.Kind, x.ExternalId });
        e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.ExternalId).HasMaxLength(200);
        e.Property(x => x.Name).HasMaxLength(300);
    }
}
