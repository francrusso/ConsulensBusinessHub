using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Support;

public enum ConversationChannel { PlatformChat, WebsiteChat, Email }
public enum ConversationStatus { New, Assigned, WaitingOnCustomer, Resolved, Closed }
public enum SupportSource { Hub, Tidio }

/// <summary>
/// A chat or ticket (DATABASE_SCHEMA B.9, D-092, D-096). Chat and ticket are the same thing on one backend (REQ-SUP-002):
/// the channel says where it came from. Status moves New → Assigned → WaitingOnCustomer → Resolved → Closed.
/// </summary>
public sealed class SupportConversation : IVersioned
{
    public const int MaxSubjectLength = 200;

    /// <summary>Also the number shown to people as "#1234".</summary>
    public long Id { get; private set; }
    public ConversationChannel Channel { get; private set; }
    public ConversationStatus Status { get; private set; }
    public int? CustomerId { get; private set; }
    public Guid? ContactId { get; private set; }
    /// <summary>True only for the Platform chat (customer signed in): email matches are never verified identity (D-095).</summary>
    public bool IdentityVerified { get; private set; }
    /// <summary>Website chat: only the widget session that started it sees it (SECURITY §11.3).</summary>
    public Guid? OwnerSessionId { get; private set; }
    /// <summary>Name and email of who wrote, kept with the conversation so the queue does not depend on the Platform.</summary>
    public string RequesterName { get; private set; } = "";
    public string? RequesterEmail { get; private set; }
    public string? Subject { get; private set; }
    public Guid? CategoryId { get; private set; }
    public Guid? AssigneeStaffUserId { get; private set; }
    public Guid? AssigneeMicroTeamId { get; private set; }
    public long? PreviousConversationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? FirstResponseAt { get; private set; }
    public DateTimeOffset? LastCustomerMessageAt { get; private set; }
    public DateTimeOffset? LastAgentMessageAt { get; private set; }
    /// <summary>Oldest customer message still without a reply: the SLA clock (D-036). Null while waiting for the customer.</summary>
    public DateTimeOffset? AwaitingReplySince { get; private set; }
    /// <summary>A chat started outside office hours becomes a ticket (D-035), with the ticket SLA.</summary>
    public bool OpenedOutOfHours { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public DateTimeOffset? AutoCloseAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public int? Rating { get; private set; }
    public string? RatingComment { get; private set; }
    public DateTimeOffset? RatedAt { get; private set; }
    public SupportSource Source { get; private set; }
    public string? ExternalId { get; private set; }
    /// <summary>The mailbox the ticket came from: replies go out from it (D-100).</summary>
    public Guid? MailboxId { get; private set; }
    /// <summary>Last message the customer saw in the widget: a chat reply not read within 2 minutes goes by email (D-093).</summary>
    public long? CustomerReadMessageId { get; private set; }
    public int Version { get; private set; } = 1;

    private SupportConversation() { }

    internal static SupportConversation Open(ConversationChannel channel, string requesterName, string? requesterEmail, int? customerId,
        Guid? contactId, bool identityVerified, Guid? ownerSessionId, long? previousId, DateTimeOffset now) => new()
    {
        Channel = channel,
        Status = ConversationStatus.New,
        RequesterName = requesterName.Trim(),
        RequesterEmail = requesterEmail,
        CustomerId = customerId,
        ContactId = contactId,
        IdentityVerified = identityVerified,
        OwnerSessionId = ownerSessionId,
        PreviousConversationId = previousId,
        CreatedAt = now,
        Source = SupportSource.Hub,
    };

    /// <summary>
    /// A conversation of the Tidio history (D-112): already closed with its original dates, so it never enters the queue, the SLA
    /// or the automatic closing; the statistics leave it out by <see cref="Source"/>.
    /// </summary>
    internal static SupportConversation Imported(string externalId, ConversationChannel channel, string requesterName, string? requesterEmail,
        int? customerId, Guid? contactId, Guid? mailboxId, string? subject, DateTimeOffset createdAt, DateTimeOffset? firstResponseAt,
        DateTimeOffset? lastCustomerMessageAt, DateTimeOffset? lastAgentMessageAt, DateTimeOffset closedAt)
    {
        var name = requesterName.Trim();
        var text = subject?.Trim();
        return new SupportConversation
        {
            Channel = channel,
            Status = ConversationStatus.Closed,
            RequesterName = name.Length > 200 ? name[..200] : name,
            RequesterEmail = requesterEmail,
            CustomerId = customerId,
            ContactId = contactId,
            MailboxId = mailboxId,
            Subject = string.IsNullOrEmpty(text) ? null : text.Length > MaxSubjectLength ? text[..MaxSubjectLength] : text,
            CreatedAt = createdAt,
            FirstResponseAt = firstResponseAt,
            LastCustomerMessageAt = lastCustomerMessageAt,
            LastAgentMessageAt = lastAgentMessageAt,
            ResolvedAt = closedAt,
            ClosedAt = closedAt,
            Source = SupportSource.Tidio,
            ExternalId = externalId,
        };
    }

    public bool IsClosed => Status == ConversationStatus.Closed;

    /// <summary>A customer wrote: before the closing it reopens (D-096); a closed one cannot take messages.</summary>
    internal void CustomerWrote(DateTimeOffset now)
    {
        if (IsClosed) throw HubException.Conflict("La conversazione è chiusa.");
        LastCustomerMessageAt = now;
        AwaitingReplySince ??= now;
        if (Status is ConversationStatus.WaitingOnCustomer or ConversationStatus.Resolved)
        {
            Status = AssigneeStaffUserId is null ? ConversationStatus.New : ConversationStatus.Assigned;
            ResolvedAt = null;
            AutoCloseAt = null;
        }
        Version++;
    }

    /// <summary>Taking the conversation: refused if someone else has it, unless forced (D-092).</summary>
    internal void Take(Guid staffId, bool force)
    {
        EnsureOpen();
        if (AssigneeStaffUserId is { } other && other != staffId && !force)
            throw HubException.Conflict("La conversazione è già stata presa in carico da un collega.");
        AssigneeStaffUserId = staffId;
        if (Status == ConversationStatus.New) Status = ConversationStatus.Assigned;
        Version++;
    }

    /// <summary>A reply to the customer: who replies first takes it; the conversation now waits for the customer.</summary>
    internal void AgentReplied(Guid staffId, DateTimeOffset now)
    {
        EnsureOpen();
        FirstResponseAt ??= now;
        LastAgentMessageAt = now;
        AwaitingReplySince = null;
        AssigneeStaffUserId ??= staffId;
        Status = ConversationStatus.WaitingOnCustomer;
        ResolvedAt = null;
        AutoCloseAt = null;
        Version++;
    }

    internal void Resolve(DateTimeOffset now, int autoCloseDays)
    {
        EnsureOpen();
        if (Status == ConversationStatus.Resolved) return;
        Status = ConversationStatus.Resolved;
        ResolvedAt = now;
        AwaitingReplySince = null;
        AutoCloseAt = now.AddDays(autoCloseDays);
        Version++;
    }

    internal void Reopen()
    {
        if (Status != ConversationStatus.Resolved) throw HubException.Conflict("Si può riaprire solo una conversazione risolta.");
        Status = AssigneeStaffUserId is null ? ConversationStatus.New : ConversationStatus.Assigned;
        ResolvedAt = null;
        AutoCloseAt = null;
        Version++;
    }

    /// <summary>Automatic closing after the configured days without customer messages (D-096).</summary>
    internal void Close(DateTimeOffset now)
    {
        Status = ConversationStatus.Closed;
        ClosedAt = now;
        AwaitingReplySince = null;
        AutoCloseAt = null;
        Version++;
    }

    internal void MarkOpenedOutOfHours() => OpenedOutOfHours = true;

    internal void UseMailbox(Guid mailboxId) => MailboxId = mailboxId;

    /// <summary>The widget showed the messages up to this one. Not a business change: the version does not move.</summary>
    internal void CustomerRead(long messageId)
    {
        if (CustomerReadMessageId is null || messageId > CustomerReadMessageId) CustomerReadMessageId = messageId;
    }

    internal void Assign(Guid? staffId, Guid? microTeamId)
    {
        EnsureOpen();
        AssigneeStaffUserId = staffId;
        AssigneeMicroTeamId = microTeamId;
        if (Status == ConversationStatus.New && staffId is not null) Status = ConversationStatus.Assigned;
        if (Status == ConversationStatus.Assigned && staffId is null) Status = ConversationStatus.New;
        Version++;
    }

    internal void Classify(Guid? categoryId, string? subject)
    {
        CategoryId = categoryId;
        var text = subject?.Trim();
        if (text?.Length > MaxSubjectLength) throw HubException.Validation($"L'oggetto supera i {MaxSubjectLength} caratteri.");
        Subject = string.IsNullOrEmpty(text) ? null : text;
        Version++;
    }

    internal void Rate(int score, string? comment, DateTimeOffset now)
    {
        if (Status != ConversationStatus.Resolved) throw HubException.Conflict("La valutazione si può dare quando la conversazione è risolta.");
        if (Rating is not null) throw HubException.Conflict("La conversazione è già stata valutata.");
        if (score is < 1 or > 5) throw HubException.Validation("Il voto va da 1 a 5.");
        var text = comment?.Trim();
        if (text?.Length > 1000) throw HubException.Validation("Il commento supera i 1000 caratteri.");
        Rating = score;
        RatingComment = string.IsNullOrEmpty(text) ? null : text;
        RatedAt = now;
        Version++;
    }

    private void EnsureOpen()
    {
        if (IsClosed) throw HubException.Conflict("La conversazione è chiusa.");
    }

    public object AuditView() => new { Status, AssigneeStaffUserId, AssigneeMicroTeamId, CategoryId, Subject };
}

internal sealed class SupportConversationConfiguration : IEntityTypeConfiguration<SupportConversation>
{
    public void Configure(EntityTypeBuilder<SupportConversation> builder)
    {
        builder.ToTable("SupportConversations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn(1000, 1);
        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.RequesterName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.RequesterEmail).HasMaxLength(320);
        builder.Property(x => x.Subject).HasMaxLength(SupportConversation.MaxSubjectLength);
        builder.Property(x => x.RatingComment).HasMaxLength(1000);
        builder.Property(x => x.ExternalId).HasMaxLength(100);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.Status, x.LastCustomerMessageAt });
        builder.HasIndex(x => x.CustomerId);
        builder.HasIndex(x => x.ContactId);
        builder.HasIndex(x => x.AutoCloseAt);
        builder.HasIndex(x => x.AwaitingReplySince);
        builder.HasOne<Email.SupportMailbox>().WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.Source, x.ExternalId }).IsUnique().HasFilter("[ExternalId] IS NOT NULL");
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.PreviousConversationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.AssigneeStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization.MicroTeam>().WithMany().HasForeignKey(x => x.AssigneeMicroTeamId).OnDelete(DeleteBehavior.Restrict);
    }
}
