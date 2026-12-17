using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Cases;

public enum CaseSource { Order, Platform, Manual, ActiveCampaign, Opportunity, ClickUp }

/// <summary>
/// A case: the delivery of a service to a customer (DATABASE_SCHEMA B.10, REQ-PRA-001…011). Separate from the sale (D-053).
/// Shown to people as "PR-1000". The final stage closes it; leaving the final stage reopens it.
/// </summary>
public sealed class Case : IVersioned
{
    public const int MaxServiceLength = 200;
    public const string NumberPrefix = "PR-";

    public long Id { get; private set; }
    public Guid CaseTypeId { get; private set; }
    public Guid StageId { get; private set; }
    public string ServiceName { get; private set; } = "";
    public int CustomerId { get; private set; }
    public Guid? MicroTeamId { get; private set; }
    public Guid? ResponsibleStaffUserId { get; private set; }
    public int? TaxYear { get; private set; }
    public CaseSource Source { get; private set; }
    public string? SourceKey { get; private set; }
    public int? OrderId { get; private set; }
    public int? OrderLineId { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public DateTimeOffset StageEnteredAt { get; private set; }
    /// <summary>First move out of the first stage: the "taken in charge" SLA (D-036) stops here.</summary>
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public Guid? CreatedByStaffUserId { get; private set; }
    /// <summary>WooCommerce subscription the case is about (Disdetta, REQ-PRJ-108).</summary>
    public long? CommerceSubscriptionId { get; private set; }
    /// <summary>Task of ClickUp it was imported from (REQ-PRJ-110): a new import run skips it.</summary>
    public string? ClickUpId { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;

    public string Number => $"{NumberPrefix}{Id}";
    public bool IsOpen => ClosedAt is null;

    private Case() { }

    internal static Case Open(CaseType type, CaseStage firstStage, string serviceName, int customerId, Guid? microTeamId, int? taxYear,
        CaseSource source, string? sourceKey, int? orderId, int? orderLineId, Guid? createdBy, DateTimeOffset now)
    {
        if (type.RequiresTaxYear && taxYear is not (>= 2000 and <= 2100)) throw HubException.Validation("Indica l'anno della dichiarazione.");
        if (!type.RequiresTaxYear && taxYear is not null) throw HubException.Validation("L'anno si indica solo per la dichiarazione dei redditi.");
        return new()
        {
            CaseTypeId = type.Id, StageId = firstStage.Id, ServiceName = ValidateService(serviceName), CustomerId = customerId,
            MicroTeamId = microTeamId, TaxYear = taxYear, Source = source, SourceKey = sourceKey, OrderId = orderId, OrderLineId = orderLineId,
            OpenedAt = now, StageEnteredAt = now, ClosedAt = firstStage.IsFinal ? now : null, CreatedByStaffUserId = createdBy,
        };
    }

    public object AuditView() => new { CaseTypeId, StageId, ServiceName, CustomerId, MicroTeamId, ResponsibleStaffUserId, TaxYear, ClosedAt };

    /// <summary>Moves to a stage of the same type. Leaving the first stage starts the case; the final stage closes it.</summary>
    internal void MoveTo(CaseStage stage, bool leavingFirstStage, DateTimeOffset now)
    {
        if (stage.CaseTypeId != CaseTypeId) throw HubException.Validation("La fase non appartiene al tipo di questa pratica.");
        if (stage.Id == StageId) return;
        StageId = stage.Id;
        StageEnteredAt = now;
        if (leavingFirstStage) StartedAt ??= now;
        ClosedAt = stage.IsFinal ? now : null;
        Version++;
    }

    /// <summary>A case imported from ActiveCampaign keeps the dates it had there (D-124).</summary>
    internal void Backdate(DateTimeOffset openedAt, DateTimeOffset stageEnteredAt)
    {
        OpenedAt = openedAt;
        StageEnteredAt = stageEnteredAt < openedAt ? openedAt : stageEnteredAt;
        if (StartedAt is not null) StartedAt = StageEnteredAt;
        if (ClosedAt is not null) ClosedAt = StageEnteredAt;
    }

    internal void SetSubscription(long? subscriptionId)
    {
        CommerceSubscriptionId = subscriptionId;
        Version++;
    }

    internal void MarkImported(string clickUpId) => ClickUpId = clickUpId;

    internal void SetService(string serviceName)
    {
        ServiceName = ValidateService(serviceName);
        Version++;
    }

    internal void SetResponsible(Guid? staffId)
    {
        ResponsibleStaffUserId = staffId;
        Version++;
    }

    /// <summary>To another micro team (manual, or the customer changed advisor: D-017). The responsible person belongs to the old team.</summary>
    internal void Reassign(Guid? microTeamId)
    {
        if (MicroTeamId == microTeamId) return;
        MicroTeamId = microTeamId;
        ResponsibleStaffUserId = null;
        Version++;
    }

    internal static string ValidateService(string serviceName)
    {
        var text = (serviceName ?? "").Trim();
        if (text.Length == 0) throw HubException.Validation("Il servizio è obbligatorio.");
        if (text.Length > MaxServiceLength) throw HubException.Validation($"Il servizio supera i {MaxServiceLength} caratteri.");
        return text;
    }
}

public enum CaseEventKind { Created, StageChanged, Reassigned, ResponsibleChanged, ServiceChanged, PlatformEvent, Linked, Unlinked, AttachmentAdded, AttachmentRemoved }

/// <summary>History of a case (REQ-PRA-008). StaffUserId null = the system or the Platform.</summary>
public sealed class CaseEvent
{
    public long Id { get; private set; }
    public long CaseId { get; private set; }
    public DateTimeOffset At { get; private set; }
    public CaseEventKind Kind { get; private set; }
    public string? FromValue { get; private set; }
    public string? ToValue { get; private set; }
    public Guid? StaffUserId { get; private set; }
    public string? Detail { get; private set; }

    private CaseEvent() { }

    internal static CaseEvent Create(long caseId, CaseEventKind kind, string? from, string? to, Guid? staffId, string? detail, DateTimeOffset now) => new()
    {
        CaseId = caseId, Kind = kind, FromValue = Cut(from, 200), ToValue = Cut(to, 200), StaffUserId = staffId, Detail = Cut(detail, 2000), At = now,
    };

    /// <summary>Same, for a case not saved yet: the id is set by EF through the navigation key.</summary>
    internal static CaseEvent For(Case c, CaseEventKind kind, string? from, string? to, Guid? staffId, string? detail, DateTimeOffset now)
    {
        var e = Create(c.Id, kind, from, to, staffId, detail, now);
        e.Case = c;
        return e;
    }

    internal Case? Case { get; private set; }

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}

public enum CaseNoteSource { Hub, ActiveCampaign, ClickUp }

/// <summary>Internal note on a case, with mentions (as customer notes, B.3). Deletion is logical.</summary>
public sealed class CaseNote : IVersioned
{
    public const int MaxBodyLength = 10_000;
    private readonly List<CaseNoteMention> _mentions = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long CaseId { get; private set; }
    public Guid? AuthorStaffUserId { get; private set; }
    public string Body { get; private set; } = "";
    public CaseNoteSource Source { get; private set; }
    public long? AcNoteId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    public IReadOnlyCollection<CaseNoteMention> Mentions => _mentions;

    private CaseNote() { }

    internal static CaseNote Create(long caseId, Guid authorId, string body, DateTimeOffset now) =>
        new() { CaseId = caseId, AuthorStaffUserId = authorId, Body = Validate(body), Source = CaseNoteSource.Hub, CreatedAt = now };

    /// <summary>A note of an ActiveCampaign deal imported as a case (D-124); AcNoteId makes the import idempotent.</summary>
    internal static CaseNote Imported(long caseId, Guid? authorId, long acNoteId, string body, DateTimeOffset createdAt) => new()
    {
        CaseId = caseId, AuthorStaffUserId = authorId, Body = Validate(body.Length > MaxBodyLength ? body[..MaxBodyLength] : body),
        Source = CaseNoteSource.ActiveCampaign, AcNoteId = acNoteId, CreatedAt = createdAt,
    };

    /// <summary>A comment of a ClickUp cancellation task (D-135), written with its case: idempotent through the case's ClickUpId.</summary>
    internal static CaseNote ImportedFromClickUp(long caseId, Guid? authorId, string body, DateTimeOffset createdAt) => new()
    {
        CaseId = caseId, AuthorStaffUserId = authorId, Body = Validate(body.Length > MaxBodyLength ? body[..MaxBodyLength] : body),
        Source = CaseNoteSource.ClickUp, CreatedAt = createdAt,
    };

    public object AuditView() => new { CaseId, Body, Mentions = _mentions.Select(m => m.StaffUserId).Order().ToList(), DeletedAt };

    internal void Edit(string body, DateTimeOffset now)
    {
        Body = Validate(body);
        EditedAt = now;
        Version++;
    }

    internal IReadOnlyList<Guid> SetMentions(IReadOnlySet<Guid> staffIds)
    {
        var current = _mentions.Select(m => m.StaffUserId).ToHashSet();
        _mentions.RemoveAll(m => !staffIds.Contains(m.StaffUserId));
        var added = staffIds.Except(current).ToList();
        foreach (var id in added) _mentions.Add(new CaseNoteMention(Id, id));
        return added;
    }

    internal void Delete(DateTimeOffset now)
    {
        DeletedAt = now;
        Version++;
    }

    internal static string Validate(string body)
    {
        var text = (body ?? "").Trim();
        if (text.Length == 0) throw HubException.Validation("Il testo della nota è obbligatorio.");
        if (text.Length > MaxBodyLength) throw HubException.Validation($"La nota supera i {MaxBodyLength} caratteri.");
        return text;
    }
}

public sealed class CaseNoteMention(Guid noteId, Guid staffUserId)
{
    public Guid NoteId { get; private set; } = noteId;
    public Guid StaffUserId { get; private set; } = staffUserId;
}

public enum InboundOutcome { Applied, Ignored, Rejected }

/// <summary>An event received from the Platform (API §7): applied once; the same EventId gets the same outcome back.</summary>
public sealed class PlatformInboundEvent
{
    public const int MaxPayloadBytes = 16 * 1024;

    public Guid EventId { get; private set; }
    public string Kind { get; private set; } = "";
    public int CustomerId { get; private set; }
    public int? TaxYear { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string PayloadJson { get; private set; } = "";
    public DateTimeOffset ReceivedAt { get; private set; }
    public InboundOutcome Outcome { get; private set; }
    public long? CaseId { get; private set; }
    public string? Detail { get; private set; }

    private PlatformInboundEvent() { }

    internal static PlatformInboundEvent Create(Guid eventId, string kind, int customerId, int? taxYear, DateTimeOffset occurredAt, string payload,
        DateTimeOffset now) => new()
    {
        EventId = eventId, Kind = kind.Length <= 60 ? kind : kind[..60], CustomerId = customerId, TaxYear = taxYear, OccurredAt = occurredAt,
        PayloadJson = payload, ReceivedAt = now,
    };

    internal void Resolve(InboundOutcome outcome, Case? c, string? detail)
    {
        Outcome = outcome;
        Case = c;
        CaseId = c?.Id;
        Detail = detail is { Length: > 500 } ? detail[..500] : detail;
    }

    internal Case? Case { get; private set; }
}

internal sealed class CaseModel :
    IEntityTypeConfiguration<Case>, IEntityTypeConfiguration<CaseEvent>, IEntityTypeConfiguration<CaseNote>,
    IEntityTypeConfiguration<CaseNoteMention>, IEntityTypeConfiguration<PlatformInboundEvent>
{
    public void Configure(EntityTypeBuilder<Case> builder)
    {
        builder.ToTable("Cases");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn(1000, 1);
        builder.Ignore(x => x.Number);
        builder.Ignore(x => x.IsOpen);
        builder.Property(x => x.ServiceName).HasMaxLength(Case.MaxServiceLength).IsRequired();
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.SourceKey).HasMaxLength(100);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => x.SourceKey).IsUnique().HasFilter("[SourceKey] IS NOT NULL");
        builder.Property(x => x.ClickUpId).HasMaxLength(30);
        builder.HasIndex(x => x.ClickUpId).IsUnique().HasFilter("[ClickUpId] IS NOT NULL");
        // No foreign key: the subscriptions are a copy of WooCommerce, read again when needed.
        builder.HasIndex(x => x.CommerceSubscriptionId);
        builder.HasIndex(x => new { x.CustomerId, x.CaseTypeId, x.TaxYear }).IsUnique().HasFilter("[TaxYear] IS NOT NULL");
        builder.HasIndex(x => new { x.CaseTypeId, x.ClosedAt, x.StageId });
        builder.HasIndex(x => new { x.MicroTeamId, x.ClosedAt });
        builder.HasIndex(x => new { x.CustomerId, x.OpenedAt });
        builder.HasOne<CaseType>().WithMany().HasForeignKey(x => x.CaseTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CaseStage>().WithMany().HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MicroTeam>().WithMany().HasForeignKey(x => x.MicroTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.ResponsibleStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CaseEvent> builder)
    {
        builder.ToTable("CaseEvents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.FromValue).HasMaxLength(200);
        builder.Property(x => x.ToValue).HasMaxLength(200);
        builder.Property(x => x.Detail).HasMaxLength(2000);
        builder.HasIndex(x => new { x.CaseId, x.Id });
        builder.HasOne(x => x.Case).WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CaseNote> builder)
    {
        builder.ToTable("CaseNotes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Body).HasMaxLength(CaseNote.MaxBodyLength).IsRequired();
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.CaseId, x.CreatedAt });
        builder.HasIndex(x => x.AcNoteId).IsUnique().HasFilter("[AcNoteId] IS NOT NULL");
        builder.HasOne<Case>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Mentions).WithOne().HasForeignKey(m => m.NoteId);
        builder.Navigation(x => x.Mentions).HasField("_mentions");
    }

    public void Configure(EntityTypeBuilder<CaseNoteMention> builder)
    {
        builder.ToTable("CaseNoteMentions");
        builder.HasKey(x => new { x.NoteId, x.StaffUserId });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<PlatformInboundEvent> builder)
    {
        builder.ToTable("PlatformInboundEvents");
        builder.HasKey(x => x.EventId);
        builder.Property(x => x.EventId).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasMaxLength(60).IsRequired();
        builder.Property(x => x.PayloadJson).HasMaxLength(PlatformInboundEvent.MaxPayloadBytes).IsRequired();
        builder.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Detail).HasMaxLength(500);
        builder.HasIndex(x => new { x.CustomerId, x.ReceivedAt });
        builder.HasOne(x => x.Case).WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
    }
}
