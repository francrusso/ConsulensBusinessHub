using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Support;

public enum ConversationEventKind { Created, StatusChanged, Assigned, CategoryChanged, TagsChanged, LinkAdded, LinkRemoved }

/// <summary>History of a conversation: shown in the detail and used for SLA times without the customer's waiting time (D-036).</summary>
public sealed class SupportConversationEvent
{
    public long Id { get; private set; }
    public long ConversationId { get; private set; }
    public DateTimeOffset At { get; private set; }
    public ConversationEventKind Kind { get; private set; }
    public string? FromValue { get; private set; }
    public string? ToValue { get; private set; }
    public Guid? StaffUserId { get; private set; }

    private SupportConversationEvent() { }

    internal static SupportConversationEvent Create(long conversationId, ConversationEventKind kind, string? from, string? to, Guid? staffId,
        DateTimeOffset at) => new() { ConversationId = conversationId, Kind = kind, FromValue = from, ToValue = to, StaffUserId = staffId, At = at };
}

public sealed class SupportTag
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public bool IsActive { get; private set; } = true;

    private SupportTag() { }

    internal static SupportTag Create(string name)
    {
        var text = (name ?? "").Trim();
        if (text.Length is 0 or > 50) throw HubException.Validation("Il tag deve avere da 1 a 50 caratteri.");
        return new SupportTag { Name = text };
    }

    internal void Update(string? name, bool? isActive)
    {
        if (name is not null) Name = Create(name).Name;
        if (isActive is { } active) IsActive = active;
    }
}

/// <summary>What a conversation can be linked to (REQ-SUP-008). Only the types with a source can be chosen (D-110).</summary>
public enum LinkTargetType { Subscription, Order, Delegation, Invoice, F24, TaxReturn, Case, Opportunity, Task }

/// <summary>
/// Link from a conversation to a record of the Platform or of the Hub (REQ-SUP-008). The label is a copy taken when linking,
/// so the conversation shows what was linked even if the record later changes or disappears.
/// </summary>
public sealed class SupportConversationLink
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long ConversationId { get; private set; }
    public LinkTargetType TargetType { get; private set; }
    public string TargetId { get; private set; } = "";
    public string Label { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedByStaffUserId { get; private set; }

    private SupportConversationLink() { }

    internal static SupportConversationLink Create(long conversationId, LinkTargetType type, string targetId, string label, Guid staffId,
        DateTimeOffset at) => new()
        {
            ConversationId = conversationId, TargetType = type, TargetId = targetId, Label = label.Length > 200 ? label[..200] : label,
            CreatedByStaffUserId = staffId, CreatedAt = at,
        };
}

public sealed class SupportConversationTag(long conversationId, Guid tagId)
{
    public long ConversationId { get; private set; } = conversationId;
    public Guid TagId { get; private set; } = tagId;
}

/// <summary>Request category (D-037). The default team is a suggestion, never a constraint (D-038).</summary>
public sealed class SupportCategory : IVersioned
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Name { get; private set; } = "";
    public Guid? DefaultTeamId { get; private set; }
    public bool RouteToCustomerMicroTeam { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int Version { get; private set; } = 1;

    private SupportCategory() { }

    internal static SupportCategory Create(string name, bool routeToCustomerMicroTeam, Guid? defaultTeamId, int sortOrder)
    {
        var category = new SupportCategory { SortOrder = sortOrder };
        category.Apply(name, routeToCustomerMicroTeam, defaultTeamId);
        return category;
    }

    internal void Update(string? name, bool? routeToCustomerMicroTeam, Guid? defaultTeamId, bool clearDefaultTeam, int? sortOrder, bool? isActive)
    {
        Apply(name ?? Name, routeToCustomerMicroTeam ?? RouteToCustomerMicroTeam, clearDefaultTeam ? null : defaultTeamId ?? DefaultTeamId);
        if (sortOrder is { } order) SortOrder = order;
        if (isActive is { } active) IsActive = active;
        Version++;
    }

    private void Apply(string name, bool routeToCustomerMicroTeam, Guid? defaultTeamId)
    {
        var text = (name ?? "").Trim();
        if (text.Length is 0 or > 100) throw HubException.Validation("Il nome della categoria deve avere da 1 a 100 caratteri.");
        Name = text;
        RouteToCustomerMicroTeam = routeToCustomerMicroTeam;
        DefaultTeamId = defaultTeamId;
    }

    public object AuditView() => new { Name, RouteToCustomerMicroTeam, DefaultTeamId, SortOrder, IsActive };

    internal static readonly (Guid Id, string Name, bool MicroTeam)[] Defaults =
    [
        (new("0193a7c0-0000-7000-8000-000000000101"), "Abbonamenti e pagamenti", false),
        (new("0193a7c0-0000-7000-8000-000000000102"), "Fatturazione", false),
        (new("0193a7c0-0000-7000-8000-000000000103"), "Piattaforma", false),
        (new("0193a7c0-0000-7000-8000-000000000104"), "Domande fiscali", true),
        (new("0193a7c0-0000-7000-8000-000000000105"), "Consigli sull'attività", true),
    ];
}

public enum ContactSource { Website, Email, Tidio }

/// <summary>Website visitor or email sender (D-095): the lead later taken over by the CRM. The customer link is never verified identity.</summary>
public sealed class SupportContact
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Email { get; private set; } = "";
    public string Name { get; private set; } = "";
    public int? CustomerId { get; private set; }
    public DateTimeOffset? ConsentAt { get; private set; }
    public string? ConsentTextVersion { get; private set; }
    public ContactSource Source { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private SupportContact() { }

    internal static SupportContact Create(string email, string name, ContactSource source, DateTimeOffset now) =>
        new() { Email = email, Name = name, Source = source, CreatedAt = now };

    internal void Update(string name, int? customerId)
    {
        Name = name;
        CustomerId = customerId;
    }

    internal void Consent(string textVersion, DateTimeOffset now)
    {
        ConsentAt = now;
        ConsentTextVersion = textVersion;
    }
}

public enum WidgetSessionKind { Customer, Visitor }

/// <summary>A widget session: only the SHA-256 of the token is stored (SECURITY §11.3).</summary>
public sealed class SupportWidgetSession
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string TokenHash { get; private set; } = "";
    public WidgetSessionKind Kind { get; private set; }
    public int? CustomerId { get; private set; }
    public Guid? ContactId { get; private set; }
    public string DisplayName { get; private set; } = "";
    public string? Email { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    private SupportWidgetSession() { }

    internal static SupportWidgetSession Create(string tokenHash, WidgetSessionKind kind, int? customerId, Guid? contactId, string displayName,
        string? email, DateTimeOffset now, TimeSpan lifetime) => new()
    {
        TokenHash = tokenHash, Kind = kind, CustomerId = customerId, ContactId = contactId, DisplayName = displayName, Email = email,
        CreatedAt = now, LastSeenAt = now, ExpiresAt = now + lifetime,
    };

    public bool IsValid(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    internal void Seen(DateTimeOffset now) => LastSeenAt = now;
}

public sealed class BusinessHours
{
    public DayOfWeek DayOfWeek { get; private set; }
    public TimeOnly OpensAt { get; private set; }
    public TimeOnly ClosesAt { get; private set; }

    private BusinessHours() { }

    internal static BusinessHours Create(DayOfWeek day, TimeOnly opens, TimeOnly closes) => new() { DayOfWeek = day, OpensAt = opens, ClosesAt = closes };

    internal void Set(TimeOnly opens, TimeOnly closes)
    {
        OpensAt = opens;
        ClosesAt = closes;
    }
}

public sealed class Holiday
{
    public DateOnly Date { get; private set; }
    public string Name { get; private set; } = "";

    private Holiday() { }

    internal static Holiday Create(DateOnly date, string name) => new() { Date = date, Name = name.Trim() };

    internal void Rename(string name) => Name = name.Trim();
}

internal sealed class SupportEntitiesConfiguration :
    IEntityTypeConfiguration<SupportConversationEvent>, IEntityTypeConfiguration<SupportTag>, IEntityTypeConfiguration<SupportConversationTag>,
    IEntityTypeConfiguration<SupportCategory>, IEntityTypeConfiguration<SupportContact>, IEntityTypeConfiguration<SupportWidgetSession>,
    IEntityTypeConfiguration<BusinessHours>, IEntityTypeConfiguration<Holiday>, IEntityTypeConfiguration<SupportConversationLink>
{
    public void Configure(EntityTypeBuilder<SupportConversationLink> builder)
    {
        builder.ToTable("SupportConversationLinks");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TargetType).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.TargetId).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Label).HasMaxLength(200).IsRequired();
        builder.HasIndex(x => new { x.ConversationId, x.TargetType, x.TargetId }).IsUnique();
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SupportConversationEvent> builder)
    {
        builder.ToTable("SupportConversationEvents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.FromValue).HasMaxLength(200);
        builder.Property(x => x.ToValue).HasMaxLength(200);
        builder.HasIndex(x => new { x.ConversationId, x.Id });
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SupportTag> builder)
    {
        builder.ToTable("SupportTags");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
    }

    public void Configure(EntityTypeBuilder<SupportConversationTag> builder)
    {
        builder.ToTable("SupportConversationTags");
        builder.HasKey(x => new { x.ConversationId, x.TagId });
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportTag>().WithMany().HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SupportCategory> builder)
    {
        builder.ToTable("SupportCategories");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasOne<Organization.Team>().WithMany().HasForeignKey(x => x.DefaultTeamId).OnDelete(DeleteBehavior.Restrict);
        builder.HasData(SupportCategory.Defaults.Select((c, i) => new
        {
            c.Id, c.Name, DefaultTeamId = (Guid?)null, RouteToCustomerMicroTeam = c.MicroTeam, SortOrder = i + 1, IsActive = true, Version = 1,
        }).ToArray());
    }

    public void Configure(EntityTypeBuilder<SupportContact> builder)
    {
        builder.ToTable("SupportContacts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Email).HasMaxLength(320).IsRequired();
        builder.HasIndex(x => x.Email).IsUnique();
        builder.Property(x => x.Name).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ConsentTextVersion).HasMaxLength(20);
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(10);
        builder.HasIndex(x => x.CustomerId);
    }

    public void Configure(EntityTypeBuilder<SupportWidgetSession> builder)
    {
        builder.ToTable("SupportWidgetSessions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.TokenHash).IsUnique();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(320);
        builder.HasOne<SupportContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<BusinessHours> builder)
    {
        builder.ToTable("BusinessHours");
        builder.HasKey(x => x.DayOfWeek);
        builder.Property(x => x.DayOfWeek).HasConversion<int>().ValueGeneratedNever();
        builder.HasData(Enumerable.Range(1, 5).Select(d => new
        {
            DayOfWeek = (DayOfWeek)d, OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(17, 30),
        }).ToArray());
    }

    public void Configure(EntityTypeBuilder<Holiday> builder)
    {
        builder.ToTable("Holidays");
        builder.HasKey(x => x.Date);
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
    }
}
