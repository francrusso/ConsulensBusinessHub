using System.Net.Mail;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Crm;

public enum OpportunityStage { ToContact, InContact, Won, Lost }

public enum LostReason { NoAnswer, NotInterested, Price, Competitor, Duplicate, Other }

public enum TaxRegime { Forfettario, Semplificato, Ordinario, Other }

public enum LeadChannel { MetaAds, WebsiteForm, Manual, Partner, ActiveCampaign, Other }

/// <summary>
/// The person behind a lead (DATABASE_SCHEMA B.13): one per email. Linked to the Platform customer with the same email (REQ-CRM-007).
/// Identity documents, Stripe ids, IP addresses are never stored here (D-121).
/// </summary>
public sealed class CrmContact : IVersioned
{
    public long Id { get; private set; }
    public string Email { get; private set; } = "";
    public string? FirstName { get; private set; }
    public string? LastName { get; private set; }
    public string? Phone { get; private set; }
    public int? CustomerId { get; private set; }
    public bool MarketingConsent { get; private set; }
    public DateTimeOffset? MarketingConsentAt { get; private set; }
    public string? MarketingConsentSource { get; private set; }
    public DateTimeOffset? UnsubscribedAt { get; private set; }
    public long? AcContactId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    /// <summary>Last change in the system it comes from: an unchanged item is not written again (B.21).</summary>
    public DateTimeOffset? SourceUpdatedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    internal void MarkSourceUpdated(DateTimeOffset at) => SourceUpdatedAt = at;

    public string DisplayName => string.Join(' ', new[] { FirstName, LastName }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } n ? n : Email;

    private CrmContact() { }

    internal static CrmContact Create(string email, string? firstName, string? lastName, string? phone, DateTimeOffset now) => new()
    {
        Email = NormalizeEmail(email), FirstName = Clean(firstName, 100), LastName = Clean(lastName, 100), Phone = Clean(phone, 40),
        CreatedAt = now, UpdatedAt = now,
    };

    public object AuditView() => new { Email, FirstName, LastName, Phone, CustomerId, MarketingConsent, MarketingConsentSource, UnsubscribedAt };

    /// <summary>Fills what is missing; never overwrites what a person typed with what a form sent.</summary>
    internal void Complete(string? firstName, string? lastName, string? phone, DateTimeOffset now)
    {
        var changed = false;
        if (FirstName is null && Clean(firstName, 100) is { } f) { FirstName = f; changed = true; }
        if (LastName is null && Clean(lastName, 100) is { } l) { LastName = l; changed = true; }
        if (Phone is null && Clean(phone, 40) is { } p) { Phone = p; changed = true; }
        if (changed) Touch(now);
    }

    internal void Update(string? firstName, string? lastName, string? phone, DateTimeOffset now)
    {
        FirstName = Clean(firstName, 100);
        LastName = Clean(lastName, 100);
        Phone = Clean(phone, 40);
        Touch(now);
    }

    /// <summary>Consent with its proof (SECURITY §13.5): when and where. Withdrawing it keeps the date of the withdrawal.</summary>
    internal void SetConsent(bool consent, string? source, DateTimeOffset now)
    {
        if (consent == MarketingConsent) return;
        MarketingConsent = consent;
        if (consent)
        {
            MarketingConsentAt = now;
            MarketingConsentSource = Clean(source, 200) ?? "Hub";
            UnsubscribedAt = null;
        }
        else UnsubscribedAt = now;
        Touch(now);
    }

    /// <summary>A contact read from the ActiveCampaign export (D-124): its AC id, and when it was created there.</summary>
    internal void ImportedFromAc(long acContactId, DateTimeOffset? createdAt)
    {
        AcContactId = acContactId;
        if (createdAt is { } at && at < CreatedAt) CreatedAt = at;
    }

    /// <summary>Unsubscribed from an ActiveCampaign list: no marketing email from the Hub either.</summary>
    internal void UnsubscribedInAc(DateTimeOffset at)
    {
        MarketingConsent = false;
        UnsubscribedAt ??= at;
        Version++;
    }

    internal void LinkCustomer(int? customerId, DateTimeOffset now)
    {
        if (CustomerId == customerId) return;
        CustomerId = customerId;
        Touch(now);
    }

    internal void SetAcContact(long id) => AcContactId = id;

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Lower case, trimmed, and a valid address: otherwise a validation error.</summary>
    public static string NormalizeEmail(string? email)
    {
        var text = (email ?? "").Trim().ToLowerInvariant();
        if (text.Length is 0 or > 254 || !MailAddress.TryCreate(text, out var parsed) || parsed.Address != text || !text.Contains('.'))
            throw HubException.Validation("Indirizzo email non valido.");
        return text;
    }

    internal static string? Clean(string? value, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length <= max ? text : text[..max];
    }
}

/// <summary>A sale in progress (REQ-CRM-001): from the lead to the purchase. Shown as "OP-1000". Won or lost closes it (D-053).</summary>
public sealed class Opportunity : IVersioned
{
    public const string NumberPrefix = "OP-";
    public const int MaxNoteLength = 2000;

    public long Id { get; private set; }
    public long ContactId { get; private set; }
    public OpportunityStage Stage { get; private set; }
    public LostReason? LostReason { get; private set; }
    public string? LostNote { get; private set; }
    public TaxRegime? TaxRegime { get; private set; }
    public LeadChannel SourceChannel { get; private set; }
    public string? SourceCampaign { get; private set; }
    public string? SourceAdSet { get; private set; }
    public string? SourceAd { get; private set; }
    public string? SourceForm { get; private set; }
    public Guid? OwnerStaffUserId { get; private set; }
    public decimal? Value { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public DateTimeOffset StageEnteredAt { get; private set; }
    /// <summary>Last note, email, stage change or completed task (D-066): the inactivity clock.</summary>
    public DateTimeOffset LastActivityAt { get; private set; }
    public DateTimeOffset? InactivityWarnedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public int? WonCustomerId { get; private set; }
    public int? WonOrderId { get; private set; }
    public long? ActivationCaseId { get; private set; }
    public long? AcDealId { get; private set; }
    public Guid? CreatedByStaffUserId { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    /// <summary>Last change in the system it comes from: an unchanged item is not written again (B.21).</summary>
    public DateTimeOffset? SourceUpdatedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    internal void MarkSourceUpdated(DateTimeOffset at) => SourceUpdatedAt = at;

    public string Number => $"{NumberPrefix}{Id}";
    public bool IsOpen => Stage is OpportunityStage.ToContact or OpportunityStage.InContact;

    private Opportunity() { }

    internal static Opportunity Open(CrmContact contact, TaxRegime? regime, LeadSource source, decimal? value, Guid? createdBy, DateTimeOffset now)
    {
        var o = new Opportunity
        {
            ContactId = contact.Id, Stage = OpportunityStage.ToContact, TaxRegime = regime, SourceChannel = source.Channel,
            SourceCampaign = CrmContact.Clean(source.Campaign, 200), SourceAdSet = CrmContact.Clean(source.AdSet, 200),
            SourceAd = CrmContact.Clean(source.Ad, 200), SourceForm = CrmContact.Clean(source.Form, 200), Value = ValidateValue(value),
            OpenedAt = now, StageEnteredAt = now, LastActivityAt = now, CreatedByStaffUserId = createdBy,
        };
        o.Contact = contact;
        return o;
    }

    internal CrmContact? Contact { get; private set; }

    public object AuditView() => new { ContactId, Stage, LostReason, LostNote, TaxRegime, SourceChannel, SourceCampaign, OwnerStaffUserId, Value, WonCustomerId, ClosedAt };

    internal void Assign(Guid? staffId)
    {
        OwnerStaffUserId = staffId;
        Version++;
    }

    internal void SetDetails(TaxRegime? regime, decimal? value, LeadSource? source)
    {
        TaxRegime = regime;
        Value = ValidateValue(value);
        if (source is not null)
        {
            SourceChannel = source.Channel;
            SourceCampaign = CrmContact.Clean(source.Campaign, 200);
            SourceAdSet = CrmContact.Clean(source.AdSet, 200);
            SourceAd = CrmContact.Clean(source.Ad, 200);
            SourceForm = CrmContact.Clean(source.Form, 200);
        }
        Version++;
    }

    /// <summary>To any stage. Lost needs a reason; won or lost closes, going back to an open stage reopens.</summary>
    internal void MoveTo(OpportunityStage stage, LostReason? reason, string? lostNote, int? wonCustomerId, int? wonOrderId, DateTimeOffset now)
    {
        if (stage == OpportunityStage.Lost && reason is null) throw HubException.Validation("Indica il motivo della perdita.");
        if (stage == Stage && stage != OpportunityStage.Lost) return;
        Stage = stage;
        StageEnteredAt = now;
        LastActivityAt = now;
        InactivityWarnedAt = null;
        LostReason = stage == OpportunityStage.Lost ? reason : null;
        LostNote = stage == OpportunityStage.Lost ? CrmContact.Clean(lostNote, MaxNoteLength) : null;
        ClosedAt = stage is OpportunityStage.Won or OpportunityStage.Lost ? now : null;
        if (stage == OpportunityStage.Won)
        {
            WonCustomerId = wonCustomerId ?? WonCustomerId;
            WonOrderId = wonOrderId ?? WonOrderId;
        }
        Version++;
    }

    internal void Touched(DateTimeOffset now)
    {
        LastActivityAt = now;
        InactivityWarnedAt = null;
    }

    internal void Warned(DateTimeOffset now) => InactivityWarnedAt = now;

    /// <summary>The won sale whose contact became a customer later (REQ-CRM-007): the customer is recorded on it.</summary>
    internal void SetWonCustomer(int customerId)
    {
        WonCustomerId = customerId;
        Version++;
    }

    internal void LinkActivation(long caseId)
    {
        ActivationCaseId = caseId;
        Version++;
    }

    /// <summary>A deal of ActiveCampaign (D-124) with its own dates: stage entered and last activity as in AC.</summary>
    internal void Imported(long acDealId, OpportunityStage stage, DateTimeOffset openedAt, DateTimeOffset stageEnteredAt, DateTimeOffset lastActivityAt,
        DateTimeOffset? closedAt, LostReason? reason, string? lostNote)
    {
        AcDealId = acDealId;
        Stage = stage;
        OpenedAt = openedAt;
        StageEnteredAt = stageEnteredAt;
        LastActivityAt = lastActivityAt;
        ClosedAt = closedAt;
        LostReason = reason;
        LostNote = CrmContact.Clean(lostNote, MaxNoteLength);
    }

    private static decimal? ValidateValue(decimal? value) => value switch
    {
        null => null,
        < 0 or > 1_000_000 => throw HubException.Validation("Il valore deve essere tra 0 e 1.000.000 €."),
        _ => decimal.Round(value.Value, 2),
    };
}

/// <summary>Where a lead came from, as structured fields (D-050, D-051: never in the title again).</summary>
public sealed record LeadSource(LeadChannel Channel, string? Campaign = null, string? AdSet = null, string? Ad = null, string? Form = null);

public enum OpportunityEventKind { Created, StageChanged, Assigned, Won, Lost, Reopened, InactivityWarning, AutoClosed, EmailSent, Merged }

public sealed class OpportunityEvent
{
    public long Id { get; private set; }
    public long OpportunityId { get; private set; }
    public DateTimeOffset At { get; private set; }
    public OpportunityEventKind Kind { get; private set; }
    public string? FromValue { get; private set; }
    public string? ToValue { get; private set; }
    public Guid? StaffUserId { get; private set; }
    public string? Detail { get; private set; }

    private OpportunityEvent() { }

    internal static OpportunityEvent For(Opportunity o, OpportunityEventKind kind, string? from, string? to, Guid? staffId, string? detail, DateTimeOffset now)
    {
        var e = new OpportunityEvent
        {
            OpportunityId = o.Id, Kind = kind, FromValue = CrmContact.Clean(from, 200), ToValue = CrmContact.Clean(to, 200), StaffUserId = staffId,
            Detail = CrmContact.Clean(detail, 2000), At = now,
        };
        e.Opportunity = o;
        return e;
    }

    internal Opportunity? Opportunity { get; private set; }
}

public enum CrmNoteSource { Hub, ActiveCampaign, WebsiteForm }

/// <summary>Note on a contact (shown in all their opportunities) or on one opportunity. Customers' AC notes go to the customer instead (B.3).</summary>
public sealed class CrmNote : IVersioned
{
    public const int MaxBodyLength = 10_000;
    private readonly List<CrmNoteMention> _mentions = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long ContactId { get; private set; }
    public long? OpportunityId { get; private set; }
    public Guid? AuthorStaffUserId { get; private set; }
    public string Body { get; private set; } = "";
    public CrmNoteSource Source { get; private set; }
    public long? AcNoteId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    public IReadOnlyCollection<CrmNoteMention> Mentions => _mentions;

    private CrmNote() { }

    internal static CrmNote Create(long contactId, long? opportunityId, Guid? authorId, string body, CrmNoteSource source, DateTimeOffset now) => new()
    {
        ContactId = contactId, OpportunityId = opportunityId, AuthorStaffUserId = authorId, Body = Validate(body), Source = source, CreatedAt = now,
    };

    internal static CrmNote Imported(long contactId, long? opportunityId, long acNoteId, Guid? authorId, string body, DateTimeOffset createdAt)
    {
        var n = Create(contactId, opportunityId, authorId, body.Length > MaxBodyLength ? body[..MaxBodyLength] : body, CrmNoteSource.ActiveCampaign, createdAt);
        n.AcNoteId = acNoteId;
        return n;
    }

    public object AuditView() => new { ContactId, OpportunityId, Body, Mentions = _mentions.Select(m => m.StaffUserId).Order().ToList(), DeletedAt };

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
        foreach (var id in added) _mentions.Add(new CrmNoteMention(Id, id));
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

public sealed class CrmNoteMention(Guid noteId, Guid staffUserId)
{
    public Guid NoteId { get; private set; } = noteId;
    public Guid StaffUserId { get; private set; } = staffUserId;
}

/// <summary>A salesperson in the round robin (D-064): available when active, not gone (D-077) and not away today.</summary>
public sealed class CrmSalesRep
{
    public Guid StaffUserId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateOnly? AwayFrom { get; private set; }
    public DateOnly? AwayTo { get; private set; }
    public int SortOrder { get; private set; }

    private CrmSalesRep() { }

    internal static CrmSalesRep Create(Guid staffId, bool isActive, DateOnly? awayFrom, DateOnly? awayTo, int order)
    {
        if (awayFrom is not null && awayTo is not null && awayTo < awayFrom) throw HubException.Validation("La fine dell'assenza è prima dell'inizio.");
        return new() { StaffUserId = staffId, IsActive = isActive, AwayFrom = awayFrom, AwayTo = awayTo, SortOrder = order };
    }

    public bool IsAwayOn(DateOnly day) => (AwayFrom ?? DateOnly.MinValue) <= day && day <= (AwayTo ?? DateOnly.MaxValue) && (AwayFrom ?? AwayTo) is not null;
}

public enum FormOutcome { Created, Merged, Spam, Rejected }

/// <summary>A website form submission (API: public leads): kept 90 days, the IP only as a salted hash (SECURITY §13.3).</summary>
public sealed class CrmFormSubmission
{
    public const int MaxPayloadBytes = 16 * 1024;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public DateTimeOffset ReceivedAt { get; private set; }
    public string FormKey { get; private set; } = "";
    public string IpHash { get; private set; } = "";
    public string PayloadJson { get; private set; } = "";
    public FormOutcome Outcome { get; private set; }
    public long? OpportunityId { get; private set; }

    private CrmFormSubmission() { }

    internal static CrmFormSubmission Create(string formKey, string ipHash, string payload, FormOutcome outcome, long? opportunityId, DateTimeOffset now) => new()
    {
        FormKey = CrmContact.Clean(formKey, 60) ?? "", IpHash = ipHash, PayloadJson = payload.Length <= MaxPayloadBytes ? payload : payload[..MaxPayloadBytes],
        Outcome = outcome, OpportunityId = opportunityId, ReceivedAt = now,
    };
}

internal sealed class CrmModel :
    IEntityTypeConfiguration<CrmContact>, IEntityTypeConfiguration<Opportunity>, IEntityTypeConfiguration<OpportunityEvent>,
    IEntityTypeConfiguration<CrmNote>, IEntityTypeConfiguration<CrmNoteMention>, IEntityTypeConfiguration<CrmSalesRep>,
    IEntityTypeConfiguration<CrmFormSubmission>
{
    public void Configure(EntityTypeBuilder<CrmContact> builder)
    {
        builder.ToTable("CrmContacts");
        builder.HasKey(x => x.Id);
        builder.Ignore(x => x.DisplayName);
        builder.Property(x => x.Email).HasMaxLength(254).IsRequired();
        builder.Property(x => x.FirstName).HasMaxLength(100);
        builder.Property(x => x.LastName).HasMaxLength(100);
        builder.Property(x => x.Phone).HasMaxLength(40);
        builder.Property(x => x.MarketingConsentSource).HasMaxLength(200);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => x.Email).IsUnique();
        builder.HasIndex(x => x.AcContactId).IsUnique().HasFilter("[AcContactId] IS NOT NULL");
        builder.HasIndex(x => x.CustomerId);
    }

    public void Configure(EntityTypeBuilder<Opportunity> builder)
    {
        builder.ToTable("Opportunities");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn(1000, 1);
        builder.Ignore(x => x.Number);
        builder.Ignore(x => x.IsOpen);
        builder.Property(x => x.Stage).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.LostReason).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.TaxRegime).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.SourceChannel).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.LostNote).HasMaxLength(Opportunity.MaxNoteLength);
        builder.Property(x => x.SourceCampaign).HasMaxLength(200);
        builder.Property(x => x.SourceAdSet).HasMaxLength(200);
        builder.Property(x => x.SourceAd).HasMaxLength(200);
        builder.Property(x => x.SourceForm).HasMaxLength(200);
        builder.Property(x => x.Value).HasPrecision(12, 2);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => x.AcDealId).IsUnique().HasFilter("[AcDealId] IS NOT NULL");
        builder.HasIndex(x => new { x.Stage, x.OwnerStaffUserId });
        builder.HasIndex(x => new { x.ContactId, x.OpenedAt });
        builder.HasIndex(x => new { x.Stage, x.LastActivityAt });
        builder.HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.OwnerStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<OpportunityEvent> builder)
    {
        builder.ToTable("OpportunityEvents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.FromValue).HasMaxLength(200);
        builder.Property(x => x.ToValue).HasMaxLength(200);
        builder.Property(x => x.Detail).HasMaxLength(2000);
        builder.HasIndex(x => new { x.OpportunityId, x.Id });
        builder.HasOne(x => x.Opportunity).WithMany().HasForeignKey(x => x.OpportunityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CrmNote> builder)
    {
        builder.ToTable("CrmNotes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Body).HasMaxLength(CrmNote.MaxBodyLength).IsRequired();
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.ContactId, x.CreatedAt });
        builder.HasIndex(x => x.AcNoteId).IsUnique().HasFilter("[AcNoteId] IS NOT NULL");
        builder.HasOne<CrmContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Opportunity>().WithMany().HasForeignKey(x => x.OpportunityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Mentions).WithOne().HasForeignKey(m => m.NoteId);
        builder.Navigation(x => x.Mentions).HasField("_mentions");
    }

    public void Configure(EntityTypeBuilder<CrmNoteMention> builder)
    {
        builder.ToTable("CrmNoteMentions");
        builder.HasKey(x => new { x.NoteId, x.StaffUserId });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CrmSalesRep> builder)
    {
        builder.ToTable("CrmSalesReps");
        builder.HasKey(x => x.StaffUserId);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CrmFormSubmission> builder)
    {
        builder.ToTable("CrmFormSubmissions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FormKey).HasMaxLength(60).IsRequired();
        builder.Property(x => x.IpHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PayloadJson).HasMaxLength(CrmFormSubmission.MaxPayloadBytes).IsRequired();
        builder.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => new { x.IpHash, x.ReceivedAt });
        builder.HasIndex(x => x.ReceivedAt);
    }
}
