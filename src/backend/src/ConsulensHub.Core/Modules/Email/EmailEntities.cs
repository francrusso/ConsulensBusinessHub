using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Email;

/// <summary>
/// Consent of one person to send from their Gmail account (B.16, D-071, SECURITY §13.4): gmail.send and gmail.readonly, the refresh token
/// encrypted with Data Protection. At the exit of the person the revocation is requested: the Worker revokes it at Google and deletes it.
/// </summary>
public sealed class StaffGmailGrant
{
    public Guid StaffUserId { get; private set; }
    public string GoogleEmail { get; private set; } = "";
    public string? RefreshTokenProtected { get; private set; }
    public string Scopes { get; private set; } = "";
    public DateTimeOffset GrantedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    /// <summary>Set by the exit of the person: from then on the token is never used, only revoked.</summary>
    public DateTimeOffset? RevokeRequestedAt { get; private set; }
    public string? LastError { get; private set; }

    public bool IsUsable => RefreshTokenProtected is not null && RevokedAt is null && RevokeRequestedAt is null;

    private StaffGmailGrant() { }

    internal static StaffGmailGrant Create(Guid staffId) => new() { StaffUserId = staffId };

    internal void Granted(string googleEmail, string protectedToken, string scopes, DateTimeOffset now)
    {
        GoogleEmail = googleEmail;
        RefreshTokenProtected = protectedToken;
        Scopes = scopes;
        GrantedAt = now;
        RevokedAt = null;
        RevokeRequestedAt = null;
        LastError = null;
    }

    internal void Revoked(DateTimeOffset now)
    {
        RefreshTokenProtected = null;
        RevokedAt = now;
    }

    /// <summary>Exit or deactivation of the person (D-077): the Worker completes the revocation.</summary>
    public void RequestRevoke(DateTimeOffset now)
    {
        if (RefreshTokenProtected is not null) RevokeRequestedAt ??= now;
    }

    internal void Failed(string error) => LastError = error.Length > 500 ? error[..500] : error;
}

public enum DirectEmailDirection { Out, In }
public enum DirectEmailStatus { Sent, Failed, Received }

/// <summary>An email 1:1 sent from the Hub with the account of the person, or a reply in a thread the Hub started (REQ-EML-001).</summary>
public sealed class DirectEmail
{
    public const int MaxBodyLength = 50_000;
    public const int MaxSubjectLength = 300;

    public long Id { get; private set; }
    public Guid StaffUserId { get; private set; }
    public int? CustomerId { get; private set; }
    public long? ContactId { get; private set; }
    public long? OpportunityId { get; private set; }
    public DirectEmailDirection Direction { get; private set; }
    public string FromEmail { get; private set; } = "";
    public string ToEmail { get; private set; } = "";
    public string Subject { get; private set; } = "";
    public string BodyText { get; private set; } = "";
    public string? GmailMessageId { get; private set; }
    public string? GmailThreadId { get; private set; }
    public DateTimeOffset At { get; private set; }
    public DirectEmailStatus Status { get; private set; }
    public string? Error { get; private set; }

    private DirectEmail() { }

    internal static DirectEmail Outgoing(Guid staffId, int? customerId, long? contactId, long? opportunityId, string from, string to, string subject,
        string body, DateTimeOffset now) => new()
    {
        StaffUserId = staffId, CustomerId = customerId, ContactId = contactId, OpportunityId = opportunityId, Direction = DirectEmailDirection.Out,
        FromEmail = from, ToEmail = to, Subject = Cut(subject, MaxSubjectLength), BodyText = Cut(body, MaxBodyLength), At = now, Status = DirectEmailStatus.Failed,
    };

    /// <summary>A message found in a thread started by the Hub: a reply, or a message the person wrote from Gmail itself.</summary>
    internal static DirectEmail FromThread(DirectEmail started, DirectEmailDirection direction, string from, string to, string subject, string body,
        string gmailId, DateTimeOffset at) => new()
    {
        StaffUserId = started.StaffUserId, CustomerId = started.CustomerId, ContactId = started.ContactId, OpportunityId = started.OpportunityId,
        Direction = direction, FromEmail = Cut(from, 320), ToEmail = Cut(to, 320), Subject = Cut(subject, MaxSubjectLength), BodyText = Cut(body, MaxBodyLength),
        GmailMessageId = gmailId, GmailThreadId = started.GmailThreadId, At = at,
        Status = direction == DirectEmailDirection.In ? DirectEmailStatus.Received : DirectEmailStatus.Sent,
    };

    internal void Sent(string gmailId, string threadId)
    {
        GmailMessageId = gmailId;
        GmailThreadId = threadId;
        Status = DirectEmailStatus.Sent;
        Error = null;
    }

    internal void SendFailed(string error)
    {
        Status = DirectEmailStatus.Failed;
        Error = Cut(error, 500);
    }

    internal static string Cut(string value, int max) => value.Length > max ? value[..max] : value;
}

public enum CampaignKind { Service, Marketing }
public enum CampaignAudience { Customers, Leads }
public enum CampaignStatus { Draft, Tested, Sending, Sent, Failed, Cancelled }

/// <summary>
/// A bulk email sent with Brevo (REQ-EML-002…004). Sent only after a test and with the confirmation of the exact number of recipients;
/// any change after the test needs a new test. The text is written by the operator and turned into HTML by the server (nothing to clean).
/// </summary>
public sealed class EmailCampaign : IVersioned
{
    public const int MaxBodyLength = 100_000;

    public long Id { get; private set; }
    public string Name { get; private set; } = "";
    public CampaignKind Kind { get; private set; }
    public CampaignAudience Audience { get; private set; }
    public string FilterJson { get; private set; } = "{}";
    public string Subject { get; private set; } = "";
    public string BodyText { get; private set; } = "";
    public string FromName { get; private set; } = "";
    public string FromEmail { get; private set; } = "";
    public CampaignStatus Status { get; private set; }
    public DateTimeOffset? TestSentAt { get; private set; }
    public string? TestSentTo { get; private set; }
    public int RecipientCount { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedByStaffUserId { get; private set; }
    public Guid? SentByStaffUserId { get; private set; }
    public string? LastError { get; private set; }
    public int Version { get; private set; } = 1;

    private EmailCampaign() { }

    internal static EmailCampaign Create(Guid me, DateTimeOffset now) => new() { CreatedByStaffUserId = me, CreatedAt = now, Status = CampaignStatus.Draft };

    public object AuditView() => new { Name, Kind, Audience, FilterJson, Subject, FromName, FromEmail, Status, RecipientCount };

    public bool IsEditable => Status is CampaignStatus.Draft or CampaignStatus.Tested;

    internal void Edit(string name, CampaignKind kind, CampaignAudience audience, string filterJson, string subject, string body, string fromName, string fromEmail)
    {
        if (!IsEditable) throw HubException.Conflict("Un invio partito o concluso non si modifica più.");
        var changed = (Name, Kind, Audience, FilterJson, Subject, BodyText, FromName, FromEmail) != (name, kind, audience, filterJson, subject, body, fromName, fromEmail);
        Name = name;
        Kind = kind;
        Audience = audience;
        FilterJson = filterJson;
        Subject = subject;
        BodyText = body;
        FromName = fromName;
        FromEmail = fromEmail;
        if (changed && Status == CampaignStatus.Tested) Status = CampaignStatus.Draft; // what was tested is no longer what would be sent
        Version++;
    }

    internal void Tested(string to, DateTimeOffset now)
    {
        TestSentAt = now;
        TestSentTo = to;
        Status = CampaignStatus.Tested;
        Version++;
    }

    internal void StartSending(Guid me, int recipients, DateTimeOffset now)
    {
        if (Status != CampaignStatus.Tested) throw HubException.Conflict("Prima dell'invio serve l'invio di prova.");
        Status = CampaignStatus.Sending;
        SentByStaffUserId = me;
        RecipientCount = recipients;
        StartedAt = now;
        Version++;
    }

    internal void Finished(DateTimeOffset now, string? error = null)
    {
        Status = error is null ? CampaignStatus.Sent : CampaignStatus.Failed;
        LastError = error;
        SentAt = now;
        Version++;
    }

    internal void Cancel()
    {
        if (Status is CampaignStatus.Sent or CampaignStatus.Failed or CampaignStatus.Cancelled) throw HubException.Conflict("L'invio è già concluso.");
        Status = CampaignStatus.Cancelled;
        Version++;
    }

    internal void Problem(string error) => LastError = DirectEmail.Cut(error, 500);
}

public enum RecipientStatus { Pending, Sent, Delivered, Opened, Clicked, SoftBounce, HardBounce, Complaint, Unsubscribed, Failed, Skipped }

public sealed class EmailCampaignRecipient
{
    public long CampaignId { get; private set; }
    public string Email { get; private set; } = "";
    public string? FirstName { get; private set; }
    public int? CustomerId { get; private set; }
    public long? ContactId { get; private set; }
    public RecipientStatus Status { get; private set; }
    public string? SkipReason { get; private set; }
    public string? BrevoMessageId { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset? LastEventAt { get; private set; }

    private EmailCampaignRecipient() { }

    internal static EmailCampaignRecipient Create(long campaignId, string email, string? firstName, int? customerId, long? contactId, string? skipReason) => new()
    {
        CampaignId = campaignId, Email = email, FirstName = firstName, CustomerId = customerId, ContactId = contactId,
        Status = skipReason is null ? RecipientStatus.Pending : RecipientStatus.Skipped, SkipReason = skipReason,
    };

    internal void Sent(string messageId, DateTimeOffset now)
    {
        Status = RecipientStatus.Sent;
        BrevoMessageId = DirectEmail.Cut(messageId, 200);
        SentAt = now;
        Attempts++;
    }

    internal void Retry() => Attempts++;

    internal void Fail(string reason)
    {
        Status = RecipientStatus.Failed;
        SkipReason = DirectEmail.Cut(reason, 200);
        Attempts++;
    }

    internal void Skip(string reason)
    {
        Status = RecipientStatus.Skipped;
        SkipReason = reason;
    }

    /// <summary>Outcome from Brevo: problems always win, otherwise only a step forward (delivered, opened, clicked) counts.</summary>
    internal void Event(RecipientStatus outcome, DateTimeOffset at)
    {
        LastEventAt = at;
        if (Status is RecipientStatus.HardBounce or RecipientStatus.Complaint or RecipientStatus.Unsubscribed) return;
        var problem = outcome is RecipientStatus.SoftBounce or RecipientStatus.HardBounce or RecipientStatus.Complaint or RecipientStatus.Unsubscribed or RecipientStatus.Failed;
        if (problem || Rank(outcome) > Rank(Status)) Status = outcome;
    }

    private static int Rank(RecipientStatus s) => s switch
    {
        RecipientStatus.Sent => 1, RecipientStatus.Delivered => 2, RecipientStatus.Opened => 3, RecipientStatus.Clicked => 4, RecipientStatus.SoftBounce => 1, _ => 0,
    };
}

public enum SuppressionReason { Unsubscribed, HardBounce, Complaint, Manual }
public enum SuppressionScope { Marketing, All }

/// <summary>An address excluded from later bulk emails: unsubscribing blocks marketing only, bounce and complaint block everything.</summary>
public sealed class EmailSuppression
{
    public string Email { get; private set; } = "";
    public SuppressionReason Reason { get; private set; }
    public SuppressionScope Scope { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string Source { get; private set; } = "";

    private EmailSuppression() { }

    internal static EmailSuppression Create(string email, SuppressionReason reason, SuppressionScope scope, string source, DateTimeOffset now) =>
        new() { Email = email, Reason = reason, Scope = scope, Source = DirectEmail.Cut(source, 100), At = now };

    /// <summary>A stronger exclusion replaces a weaker one (marketing → all), never the opposite.</summary>
    internal void Widen(SuppressionReason reason, SuppressionScope scope, string source, DateTimeOffset now)
    {
        if (scope <= Scope) return;
        Scope = scope;
        Reason = reason;
        Source = DirectEmail.Cut(source, 100);
        At = now;
    }
}

/// <summary>Each Brevo event applied once (idempotency on its key).</summary>
public sealed class BrevoWebhookEvent
{
    public const int MaxPayloadLength = 16_384;

    public string Id { get; private set; } = "";
    public DateTimeOffset ReceivedAt { get; private set; }
    public string Kind { get; private set; } = "";
    public string? Email { get; private set; }
    public string? BrevoMessageId { get; private set; }
    public string PayloadJson { get; private set; } = "";
    public bool Processed { get; private set; }

    private BrevoWebhookEvent() { }

    internal static BrevoWebhookEvent Create(string id, string kind, string? email, string? messageId, string payload, DateTimeOffset now) => new()
    {
        Id = id, Kind = DirectEmail.Cut(kind, 40), Email = email is null ? null : DirectEmail.Cut(email, 320),
        BrevoMessageId = messageId is null ? null : DirectEmail.Cut(messageId, 200), PayloadJson = DirectEmail.Cut(payload, MaxPayloadLength), ReceivedAt = now,
    };

    internal void Done() => Processed = true;
}

internal sealed class EmailModel : IEntityTypeConfiguration<StaffGmailGrant>, IEntityTypeConfiguration<DirectEmail>, IEntityTypeConfiguration<EmailCampaign>,
    IEntityTypeConfiguration<EmailCampaignRecipient>, IEntityTypeConfiguration<EmailSuppression>, IEntityTypeConfiguration<BrevoWebhookEvent>
{
    public void Configure(EntityTypeBuilder<StaffGmailGrant> b)
    {
        b.ToTable("StaffGmailGrants");
        b.HasKey(x => x.StaffUserId);
        b.Property(x => x.GoogleEmail).HasMaxLength(320);
        b.Property(x => x.Scopes).HasMaxLength(500);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Ignore(x => x.IsUsable);
        b.HasOne<StaffUser>().WithOne().HasForeignKey<StaffGmailGrant>(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<DirectEmail> b)
    {
        b.ToTable("DirectEmails");
        b.HasKey(x => x.Id);
        b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.FromEmail).HasMaxLength(320);
        b.Property(x => x.ToEmail).HasMaxLength(320);
        b.Property(x => x.Subject).HasMaxLength(DirectEmail.MaxSubjectLength);
        b.Property(x => x.BodyText).HasMaxLength(DirectEmail.MaxBodyLength);
        b.Property(x => x.GmailMessageId).HasMaxLength(100);
        b.Property(x => x.GmailThreadId).HasMaxLength(100);
        b.Property(x => x.Error).HasMaxLength(500);
        b.HasIndex(x => x.GmailMessageId).IsUnique().HasFilter("[GmailMessageId] IS NOT NULL");
        b.HasIndex(x => new { x.CustomerId, x.At });
        b.HasIndex(x => new { x.ContactId, x.At });
        b.HasIndex(x => new { x.GmailThreadId, x.At });
        b.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Crm.CrmContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Crm.Opportunity>().WithMany().HasForeignKey(x => x.OpportunityId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<EmailCampaign> b)
    {
        b.ToTable("EmailCampaigns");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Audience).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.FilterJson).HasMaxLength(4000);
        b.Property(x => x.Subject).HasMaxLength(300);
        b.Property(x => x.BodyText).HasMaxLength(EmailCampaign.MaxBodyLength);
        b.Property(x => x.FromName).HasMaxLength(100);
        b.Property(x => x.FromEmail).HasMaxLength(320);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.TestSentTo).HasMaxLength(1000);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Property(x => x.Version).IsConcurrencyToken();
        b.Ignore(x => x.IsEditable);
        b.HasIndex(x => x.Status);
        b.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.CreatedByStaffUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.SentByStaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<EmailCampaignRecipient> b)
    {
        b.ToTable("EmailCampaignRecipients");
        b.HasKey(x => new { x.CampaignId, x.Email });
        b.Property(x => x.Email).HasMaxLength(320);
        b.Property(x => x.FirstName).HasMaxLength(100);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.SkipReason).HasMaxLength(200);
        b.Property(x => x.BrevoMessageId).HasMaxLength(200);
        b.HasIndex(x => new { x.CampaignId, x.Status });
        b.HasIndex(x => x.BrevoMessageId);
        b.HasOne<EmailCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<EmailSuppression> b)
    {
        b.ToTable("EmailSuppressions");
        b.HasKey(x => x.Email);
        b.Property(x => x.Email).HasMaxLength(320);
        b.Property(x => x.Reason).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Scope).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Source).HasMaxLength(100);
    }

    public void Configure(EntityTypeBuilder<BrevoWebhookEvent> b)
    {
        b.ToTable("BrevoWebhookEvents");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasMaxLength(64);
        b.Property(x => x.Kind).HasMaxLength(40);
        b.Property(x => x.Email).HasMaxLength(320);
        b.Property(x => x.BrevoMessageId).HasMaxLength(200);
        b.Property(x => x.PayloadJson).HasMaxLength(BrevoWebhookEvent.MaxPayloadLength);
        b.HasIndex(x => x.ReceivedAt);
    }
}
