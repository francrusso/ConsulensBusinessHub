using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Support.Email;

/// <summary>
/// A Workspace mailbox read and used for tickets (D-097, D-100). Authorized once with the mailbox's own Google account:
/// the refresh token is encrypted with ASP.NET Data Protection and never leaves the server in clear (SECURITY §11.6).
/// </summary>
public sealed class SupportMailbox : IVersioned
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Address { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    /// <summary>Used for the emails of chats (customer not connected, D-093) and proposed for new tickets.</summary>
    public bool IsDefault { get; private set; }
    public string? RefreshTokenProtected { get; private set; }
    public DateTimeOffset? AuthorizedAt { get; private set; }
    public Guid? AuthorizedByStaffUserId { get; private set; }
    /// <summary>Gmail history position already read: reading starts here (API_SPECIFICATION §6).</summary>
    public string? LastHistoryId { get; private set; }
    public DateTimeOffset? LastSyncAt { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public int Version { get; private set; } = 1;

    public bool IsAuthorized => RefreshTokenProtected is not null;

    private SupportMailbox() { }

    internal static SupportMailbox Create(string address, string displayName, bool isDefault, DateTimeOffset now) => new()
    {
        Address = address, DisplayName = CleanName(displayName, address), IsDefault = isDefault, CreatedAt = now,
    };

    internal void Update(string? displayName, bool? isActive)
    {
        if (displayName is not null) DisplayName = CleanName(displayName, Address);
        if (isActive is { } active) IsActive = active;
        Version++;
    }

    internal void SetDefault(bool value)
    {
        if (IsDefault == value) return;
        IsDefault = value;
        Version++;
    }

    /// <summary>New authorization: reading starts from now, older emails are not imported.</summary>
    internal void Authorized(string protectedToken, string historyId, Guid by, DateTimeOffset now)
    {
        RefreshTokenProtected = protectedToken;
        AuthorizedAt = now;
        AuthorizedByStaffUserId = by;
        LastHistoryId = historyId;
        LastError = null;
        Version++;
    }

    internal void Disconnected()
    {
        RefreshTokenProtected = null;
        AuthorizedAt = null;
        AuthorizedByStaffUserId = null;
        LastHistoryId = null;
        LastError = null;
        Version++;
    }

    internal void Synced(string historyId, DateTimeOffset now)
    {
        LastHistoryId = historyId;
        LastSyncAt = now;
        LastError = null;
    }

    internal void SyncFailed(string error, DateTimeOffset now)
    {
        LastSyncAt = now;
        LastError = error.Length > 500 ? error[..500] : error;
    }

    private static string CleanName(string? name, string address)
    {
        var text = (name ?? "").Trim();
        if (text.Length > 100) throw HubException.Validation("Il nome della casella supera i 100 caratteri.");
        return text.Length == 0 ? address : text;
    }
}

public enum InboundEmailOutcome { Attached, NewConversation, IgnoredAutoReply, IgnoredLoop, Failed }

/// <summary>Every email read, once (API_SPECIFICATION §6): a second reading of the same email does nothing.</summary>
public sealed class SupportInboundEmail
{
    public Guid MailboxId { get; private set; }
    public string GmailMessageId { get; private set; } = "";
    /// <summary>The Message-ID header: later replies point to it (In-Reply-To, References).</summary>
    public string? RfcMessageId { get; private set; }
    public long? ConversationId { get; private set; }
    public long? MessageId { get; private set; }
    public string FromAddress { get; private set; } = "";
    public DateTimeOffset ReceivedAt { get; private set; }
    public InboundEmailOutcome Outcome { get; private set; }
    public string? Error { get; private set; }

    private SupportInboundEmail() { }

    internal static SupportInboundEmail Create(Guid mailboxId, string gmailId, string? rfcMessageId, string from, DateTimeOffset at,
        InboundEmailOutcome outcome, long? conversationId = null, long? messageId = null, string? error = null) => new()
    {
        MailboxId = mailboxId, GmailMessageId = gmailId, RfcMessageId = Trim(rfcMessageId, 300), FromAddress = Trim(from, 320) ?? "",
        ReceivedAt = at, Outcome = outcome, ConversationId = conversationId, MessageId = messageId, Error = Trim(error, 500),
    };

    private static string? Trim(string? text, int max) => text is null ? null : text.Length > max ? text[..max] : text;
}

public enum OutboundEmailStatus { Pending, Sent, Failed, Cancelled }

/// <summary>Why an email goes out: the reply to a ticket, or a chat reply the customer did not read within 2 minutes (D-093).</summary>
public enum OutboundEmailReason { Reply, UnreadChat }

/// <summary>
/// Queue of emails to send (API_SPECIFICATION §6): written in the same save as the reply, sent by the Worker with growing waits.
/// At most one email per message (unique MessageId): a repeated dispatch never sends a second one for the same reply.
/// </summary>
public sealed class SupportOutboundEmail
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public long ConversationId { get; private set; }
    public long MessageId { get; private set; }
    public Guid MailboxId { get; private set; }
    public string ToAddress { get; private set; } = "";
    public OutboundEmailReason Reason { get; private set; }
    public OutboundEmailStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public string? GmailMessageId { get; private set; }
    public string? RfcMessageId { get; private set; }
    public string? LastError { get; private set; }
    /// <summary>Set with the message not yet saved: its id comes with the same save (one email per message, unique index).</summary>
    internal SupportMessage? Message { get; private set; }

    private SupportOutboundEmail() { }

    internal static SupportOutboundEmail Create(long conversationId, SupportMessage message, Guid mailboxId, string to, OutboundEmailReason reason,
        DateTimeOffset now, DateTimeOffset sendAt) => new()
    {
        ConversationId = conversationId, Message = message, MessageId = message.Id, MailboxId = mailboxId, ToAddress = to, Reason = reason,
        Status = OutboundEmailStatus.Pending, CreatedAt = now, NextAttemptAt = sendAt,
    };

    internal void Sent(string gmailId, string rfcMessageId, DateTimeOffset now)
    {
        Status = OutboundEmailStatus.Sent;
        Attempts++;
        GmailMessageId = gmailId;
        RfcMessageId = rfcMessageId;
        SentAt = now;
        LastError = null;
    }

    internal void Cancelled(string why)
    {
        Status = OutboundEmailStatus.Cancelled;
        LastError = why;
    }

    internal void Retry(string error, DateTimeOffset next)
    {
        Attempts++;
        LastError = Trim(error);
        NextAttemptAt = next;
    }

    /// <summary>Sending limit for the recipient reached: wait without counting an attempt (SECURITY §11.5).</summary>
    internal void Postpone(DateTimeOffset next) => NextAttemptAt = next;

    internal void Failed(string error)
    {
        Attempts++;
        Status = OutboundEmailStatus.Failed;
        LastError = Trim(error);
    }

    private static string Trim(string text) => text.Length > 500 ? text[..500] : text;
}

internal sealed class SupportMailboxConfiguration : IEntityTypeConfiguration<SupportMailbox>
{
    public void Configure(EntityTypeBuilder<SupportMailbox> builder)
    {
        builder.ToTable("SupportMailboxes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Address).HasMaxLength(320).IsRequired();
        builder.HasIndex(x => x.Address).IsUnique();
        builder.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.RefreshTokenProtected).HasMaxLength(4000);
        builder.Property(x => x.LastHistoryId).HasMaxLength(30);
        builder.Property(x => x.LastError).HasMaxLength(500);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.AuthorizedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SupportInboundEmailConfiguration : IEntityTypeConfiguration<SupportInboundEmail>
{
    public void Configure(EntityTypeBuilder<SupportInboundEmail> builder)
    {
        builder.ToTable("SupportInboundEmails");
        builder.HasKey(x => new { x.MailboxId, x.GmailMessageId });
        builder.Property(x => x.GmailMessageId).HasMaxLength(64);
        builder.Property(x => x.RfcMessageId).HasMaxLength(300);
        builder.Property(x => x.FromAddress).HasMaxLength(320);
        builder.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Error).HasMaxLength(500);
        builder.HasIndex(x => x.RfcMessageId);
        builder.HasIndex(x => x.ConversationId);
        builder.HasOne<SupportMailbox>().WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SupportOutboundEmailConfiguration : IEntityTypeConfiguration<SupportOutboundEmail>
{
    public void Configure(EntityTypeBuilder<SupportOutboundEmail> builder)
    {
        builder.ToTable("SupportOutboundEmails");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ToAddress).HasMaxLength(320).IsRequired();
        builder.Property(x => x.Reason).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.GmailMessageId).HasMaxLength(64);
        builder.Property(x => x.RfcMessageId).HasMaxLength(300);
        builder.Property(x => x.LastError).HasMaxLength(500);
        builder.HasIndex(x => new { x.Status, x.NextAttemptAt });
        builder.HasIndex(x => x.RfcMessageId);
        builder.HasIndex(x => x.MessageId).IsUnique();
        builder.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.ToAddress, x.SentAt });
        builder.HasOne<SupportMailbox>().WithMany().HasForeignKey(x => x.MailboxId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
    }
}
