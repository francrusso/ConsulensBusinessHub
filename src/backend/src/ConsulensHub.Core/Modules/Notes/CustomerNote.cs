using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Notes;

public enum NoteSource { Hub, ActiveCampaign }

/// <summary>
/// Internal note on a customer (DATABASE_SCHEMA B.3, D-034): never shown to the customer. Plain text only.
/// Deletion is logical and recoverable (D-078).
/// </summary>
public sealed class CustomerNote : IVersioned
{
    public const int MaxBodyLength = 10_000;
    private readonly List<NoteMention> _mentions = [];

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public int CustomerId { get; private set; }
    public Guid? AuthorStaffUserId { get; private set; }
    public string Body { get; private set; } = "";
    public NoteSource Source { get; private set; }
    public string? ExternalId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public Guid? DeletedByStaffUserId { get; private set; }
    /// <summary>Deleted in the system it comes from (ActiveCampaign, ClickUp): kept in the Hub, out of the lists (B.21).</summary>
    public DateTimeOffset? SourceRemovedAt { get; private set; }
    public int Version { get; private set; } = 1;
    internal void MarkSourceRemoved(DateTimeOffset now) => SourceRemovedAt ??= now;
    internal void MarkSourcePresent() => SourceRemovedAt = null;
    public IReadOnlyCollection<NoteMention> Mentions => _mentions;

    private CustomerNote() { }

    internal static CustomerNote Create(int customerId, Guid authorId, string body, DateTimeOffset now) =>
        new() { CustomerId = customerId, AuthorStaffUserId = authorId, Body = Validate(body), Source = NoteSource.Hub, CreatedAt = now };

    /// <summary>A note imported from ActiveCampaign (D-124): ExternalId "ac-note:{id}" makes the import idempotent.</summary>
    internal static CustomerNote Imported(int customerId, Guid? authorId, string externalId, string body, DateTimeOffset createdAt) => new()
    {
        CustomerId = customerId, AuthorStaffUserId = authorId, Body = Validate(body.Length > MaxBodyLength ? body[..MaxBodyLength] : body),
        Source = NoteSource.ActiveCampaign, ExternalId = externalId, CreatedAt = createdAt,
    };

    public object AuditView() => new { CustomerId, Body, Mentions = _mentions.Select(m => m.StaffUserId).Order().ToList(), DeletedAt };

    internal void Edit(string body, DateTimeOffset now)
    {
        Body = Validate(body);
        EditedAt = now;
        Version++;
    }

    /// <summary>Sets who is mentioned; returns the people mentioned now for the first time (they get a notification).</summary>
    internal IReadOnlyList<Guid> SetMentions(IReadOnlySet<Guid> staffIds)
    {
        var current = _mentions.Select(m => m.StaffUserId).ToHashSet();
        _mentions.RemoveAll(m => !staffIds.Contains(m.StaffUserId));
        var added = staffIds.Except(current).ToList();
        foreach (var id in added) _mentions.Add(new NoteMention(Id, id));
        return added;
    }

    internal void Delete(Guid actorId, DateTimeOffset now)
    {
        DeletedAt = now;
        DeletedByStaffUserId = actorId;
        Version++;
    }

    internal void Restore()
    {
        DeletedAt = null;
        DeletedByStaffUserId = null;
        Version++;
    }

    private static string Validate(string body)
    {
        var text = (body ?? "").Trim();
        if (text.Length == 0) throw HubException.Validation("Il testo della nota è obbligatorio.");
        if (text.Length > MaxBodyLength) throw HubException.Validation($"La nota supera i {MaxBodyLength} caratteri.");
        return text;
    }
}

public sealed class NoteMention(Guid noteId, Guid staffUserId)
{
    public Guid NoteId { get; private set; } = noteId;
    public Guid StaffUserId { get; private set; } = staffUserId;
}

public enum ContactReason { FailedRenewal, Other }
public enum ContactChannel { Phone, Email, WhatsApp, Other }
public enum ContactOutcome { Reached, NoAnswer, LeftMessage, Other }

/// <summary>"Registra contatto" (REQ-CLI-008): an outreach to the customer, shown in the timeline. Not editable.</summary>
public sealed class CustomerContactLog
{
    public const int MaxNotesLength = 2_000;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public int CustomerId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public ContactReason Reason { get; private set; }
    public ContactChannel Channel { get; private set; }
    public ContactOutcome Outcome { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CustomerContactLog() { }

    internal static CustomerContactLog Create(int customerId, Guid staffId, ContactReason reason, ContactChannel channel,
        ContactOutcome outcome, string? notes, DateTimeOffset now)
    {
        var text = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (text?.Length > MaxNotesLength) throw HubException.Validation($"Le note del contatto superano i {MaxNotesLength} caratteri.");
        return new() { CustomerId = customerId, StaffUserId = staffId, Reason = reason, Channel = channel, Outcome = outcome, Notes = text, CreatedAt = now };
    }
}

internal sealed class CustomerNoteConfiguration : IEntityTypeConfiguration<CustomerNote>
{
    public void Configure(EntityTypeBuilder<CustomerNote> builder)
    {
        builder.ToTable("CustomerNotes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Body).HasMaxLength(CustomerNote.MaxBodyLength).IsRequired();
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.ExternalId).HasMaxLength(100);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.CustomerId, x.CreatedAt });
        builder.HasIndex(x => new { x.Source, x.ExternalId }).IsUnique().HasFilter("[ExternalId] IS NOT NULL");
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Mentions).WithOne().HasForeignKey(m => m.NoteId);
        builder.Navigation(x => x.Mentions).HasField("_mentions");
    }
}

internal sealed class NoteMentionConfiguration : IEntityTypeConfiguration<NoteMention>
{
    public void Configure(EntityTypeBuilder<NoteMention> builder)
    {
        builder.ToTable("NoteMentions");
        builder.HasKey(x => new { x.NoteId, x.StaffUserId });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomerContactLogConfiguration : IEntityTypeConfiguration<CustomerContactLog>
{
    public void Configure(EntityTypeBuilder<CustomerContactLog> builder)
    {
        builder.ToTable("CustomerContactLogs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Reason).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Notes).HasMaxLength(CustomerContactLog.MaxNotesLength);
        builder.HasIndex(x => new { x.CustomerId, x.CreatedAt });
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
