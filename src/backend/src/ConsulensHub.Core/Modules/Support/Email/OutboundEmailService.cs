using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace ConsulensHub.Core.Modules.Support.Email;

/// <summary>Email state of a message, shown to the staff under the reply.</summary>
public sealed record EmailDeliveryView(OutboundEmailStatus Status, OutboundEmailReason Reason, string ToAddress, DateTimeOffset? SentAt, string? Error);

/// <summary>
/// Emails to customers (API_SPECIFICATION §6, D-093, D-100). Only replies of the staff, never internal notes:
/// - ticket by email: the reply goes out at once from the mailbox of the ticket;
/// - chat: the reply goes by email only if the customer has not seen it in the widget within 2 minutes.
/// The queue is written with the message; the Worker sends it with growing waits and tells the staff if it fails.
/// </summary>
public sealed class OutboundEmailService(HubDbContext db, MailboxService mailboxes, IGmailClient gmail, AttachmentService attachments,
    NotificationService notifications, IOptions<SupportEmailOptions> options, TimeProvider clock, ILogger<OutboundEmailService> logger)
{
    /// <summary>Files sent with the email up to this total; beyond it the email says where to find them.</summary>
    private const long MaxAttachedBytes = 20L * 1024 * 1024;

    /// <summary>Adds the email of a staff reply to the queue, in the same save as the message (nothing if there is no address or mailbox).</summary>
    internal async Task QueueAsync(SupportConversation conversation, SupportMessage message, CancellationToken ct)
    {
        if (message.Kind != SupportMessageKind.Agent || conversation.RequesterEmail is null) return;
        var now = clock.GetUtcNow();
        if (conversation.Channel == ConversationChannel.Email)
        {
            var mailboxId = conversation.MailboxId ?? await DefaultMailboxIdAsync(ct);
            if (mailboxId is { } id) db.Set<SupportOutboundEmail>().Add(SupportOutboundEmail.Create(conversation.Id, message, id, conversation.RequesterEmail,
                OutboundEmailReason.Reply, now, now));
            return;
        }
        if (await DefaultMailboxIdAsync(ct) is { } chatMailbox)
            db.Set<SupportOutboundEmail>().Add(SupportOutboundEmail.Create(conversation.Id, message, chatMailbox, conversation.RequesterEmail,
                OutboundEmailReason.UnreadChat, now, now.AddMinutes(Math.Max(1, options.Value.UnreadChatMinutes))));
    }

    /// <summary>Email state of the given messages, for the staff.</summary>
    internal async Task<Dictionary<long, EmailDeliveryView>> StatesAsync(IReadOnlyCollection<long> messageIds, CancellationToken ct) =>
        messageIds.Count == 0 ? []
            : await db.Set<SupportOutboundEmail>().AsNoTracking().Where(e => messageIds.Contains(e.MessageId))
                .ToDictionaryAsync(e => e.MessageId, e => new EmailDeliveryView(e.Status, e.Reason, e.ToAddress, e.SentAt, e.LastError), ct);

    /// <summary>Sends the emails that are due. Returns how many were handled.</summary>
    public async Task<int> DispatchDueAsync(int batchSize, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Set<SupportOutboundEmail>().Where(e => e.Status == OutboundEmailStatus.Pending && e.NextAttemptAt <= now)
            .OrderBy(e => e.NextAttemptAt).Take(batchSize).Select(e => e.Id).ToListAsync(ct);
        foreach (var id in due)
        {
            db.ChangeTracker.Clear();
            var email = await db.Set<SupportOutboundEmail>().SingleAsync(e => e.Id == id, ct);
            await SendAsync(email, ct);
            await db.SaveChangesAsync(ct); // one at a time: the outcome of the ones already sent is never lost
        }
        return due.Count;
    }

    private async Task SendAsync(SupportOutboundEmail email, CancellationToken ct)
    {
        var conversation = await db.Set<SupportConversation>().SingleAsync(c => c.Id == email.ConversationId, ct);
        var message = await db.Set<SupportMessage>().SingleAsync(m => m.Id == email.MessageId, ct);
        if (message.DeletedAt is not null)
        {
            email.Cancelled("Messaggio cancellato");
            return;
        }
        if (email.Reason == OutboundEmailReason.UnreadChat && conversation.CustomerReadMessageId >= message.Id)
        {
            email.Cancelled("Letto nella chat");
            return;
        }
        var now = clock.GetUtcNow();
        var sentLastHour = await db.Set<SupportOutboundEmail>()
            .CountAsync(e => e.ToAddress == email.ToAddress && e.Status == OutboundEmailStatus.Sent && e.SentAt > now.AddHours(-1), ct);
        if (sentLastHour >= options.Value.MaxPerRecipientPerHour)
        {
            logger.LogWarning("Email {Id}: limit of emails per hour to the recipient reached, postponed", email.Id);
            email.Postpone(now.AddMinutes(15));
            return;
        }

        var mailbox = await db.Set<SupportMailbox>().SingleAsync(m => m.Id == email.MailboxId, ct);
        var token = mailbox.IsActive ? mailboxes.TokenOf(mailbox) : null;
        if (token is null)
        {
            await RetryOrFailAsync(email, conversation, $"La casella {mailbox.Address} non è attiva o non è autorizzata", ct);
            return;
        }

        try
        {
            var (raw, rfcId) = await BuildAsync(email, conversation, message, mailbox, ct);
            var gmailId = await gmail.SendAsync(token, raw, ct);
            email.Sent(gmailId, rfcId, clock.GetUtcNow());
        }
        catch (GmailException ex) when (ex.Kind == GmailErrorKind.Permanent)
        {
            await FailAsync(email, conversation, ex.Message, ct);
        }
        catch (GmailException ex)
        {
            if (ex.Kind == GmailErrorKind.Unauthorized) await mailboxes.ReportAsync(mailbox, ex.Message, ct);
            await RetryOrFailAsync(email, conversation, ex.Message, ct);
        }
    }

    internal async Task<(byte[] Raw, string RfcMessageId)> BuildAsync(SupportOutboundEmail email, SupportConversation conversation, SupportMessage message,
        SupportMailbox mailbox, CancellationToken ct)
    {
        var domain = mailbox.Address.Split('@')[1];
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(mailbox.DisplayName, mailbox.Address));
        mime.To.Add(new MailboxAddress(conversation.RequesterName, email.ToAddress));
        mime.MessageId = MimeUtils.GenerateMessageId(domain);
        mime.Headers.Add(InboundEmailService.HubHeader, conversation.Id.ToString());

        // Thread with the earlier emails of the ticket, so the customer's mail program keeps them together.
        var earlier = await db.Set<SupportInboundEmail>().Where(e => e.ConversationId == conversation.Id && e.RfcMessageId != null)
            .Select(e => new { e.ReceivedAt, Id = e.RfcMessageId! })
            .Concat(db.Set<SupportOutboundEmail>().Where(e => e.ConversationId == conversation.Id && e.RfcMessageId != null && e.SentAt != null)
                .Select(e => new { ReceivedAt = e.SentAt!.Value, Id = e.RfcMessageId! }))
            .ToListAsync(ct);
        var thread = earlier.OrderBy(e => e.ReceivedAt).Select(e => e.Id).TakeLast(10).ToList();
        if (thread.Count > 0)
        {
            mime.InReplyTo = thread[^1];
            foreach (var id in thread) mime.References.Add(id);
        }
        mime.Subject = EmailText.Subject(conversation.Subject, conversation.Id, thread.Count > 0);

        var author = message.AuthorStaffUserId is { } a
            ? (await db.StaffUsers.Where(s => s.Id == a).Select(s => s.DisplayName).SingleOrDefaultAsync(ct))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            : null;
        var files = await db.Set<SupportAttachment>().AsNoTracking()
            .Where(f => f.MessageId == message.Id && f.ScanStatus == AttachmentScanStatus.Clean).OrderBy(f => f.UploadedAt).ToListAsync(ct);
        var attachTotal = files.Sum(f => f.SizeBytes);
        var text = new System.Text.StringBuilder();
        if (email.Reason == OutboundEmailReason.UnreadChat)
        {
            text.Append("Hai ricevuto una risposta nella chat di assistenza Consulens:\n\n");
            text.Append(message.Body).Append("\n\n");
            var link = conversation.Channel == ConversationChannel.PlatformChat ? options.Value.PlatformChatUrl : options.Value.WebsiteChatUrl;
            if (!string.IsNullOrWhiteSpace(link))
                text.Append(conversation.Channel == ConversationChannel.PlatformChat
                    ? $"Per continuare la conversazione accedi alla Piattaforma: {link}\n"
                    : $"Per continuare la conversazione riapri la chat sul sito: {link}\n");
            text.Append("Puoi anche rispondere a questa email.\n");
        }
        else
        {
            text.Append(message.Body).Append('\n');
        }
        if (files.Count > 0 && attachTotal > MaxAttachedBytes)
            text.Append($"\nGli allegati ({files.Count}) sono troppo grandi per l'email: li trovi nella chat di assistenza.\n");
        text.Append($"\n--\n{(author is null ? "" : author + "\n")}{mailbox.DisplayName}\n");
        text.Append($"Per rispondere, rispondi a questa email lasciando [#{conversation.Id}] nell'oggetto.\n");

        var builder = new BodyBuilder { TextBody = text.ToString() };
        var opened = new List<Stream>();
        try
        {
            if (attachTotal <= MaxAttachedBytes)
                foreach (var file in files)
                {
                    var content = attachments.Open(file);
                    opened.Add(content.Content);
                    var part = new MimePart(ContentType.Parse(file.ImageType ?? "application/octet-stream"))
                    {
                        Content = new MimeContent(content.Content),
                        ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                        ContentTransferEncoding = ContentEncoding.Base64,
                        FileName = file.FileName,
                    };
                    builder.Attachments.Add(part);
                }
            mime.Body = builder.ToMessageBody();
            using var output = new MemoryStream();
            await mime.WriteToAsync(output, ct);
            return (output.ToArray(), mime.MessageId);
        }
        catch (HubException ex)
        {
            throw new GmailException(GmailErrorKind.Permanent, $"Allegato non disponibile: {ex.Message}");
        }
        finally
        {
            foreach (var s in opened) await s.DisposeAsync();
        }
    }

    /// <summary>30 s, 1, 2, 4 … minutes, at most 1 hour (as API_SPECIFICATION §2).</summary>
    internal static TimeSpan Backoff(int attemptsSoFar) => TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Max(0, attemptsSoFar))));

    private async Task RetryOrFailAsync(SupportOutboundEmail email, SupportConversation conversation, string error, CancellationToken ct)
    {
        if (email.Attempts + 1 >= options.Value.MaxAttempts)
        {
            await FailAsync(email, conversation, $"{error} (dopo {email.Attempts + 1} tentativi)", ct);
            return;
        }
        logger.LogWarning("Support email {Id} not sent ({Error}); retrying", email.Id, error);
        email.Retry(error, clock.GetUtcNow() + Backoff(email.Attempts));
    }

    /// <summary>Not sent: who has the conversation (or else the Super Administrators) is told, to reach the customer another way.</summary>
    private async Task FailAsync(SupportOutboundEmail email, SupportConversation conversation, string error, CancellationToken ct)
    {
        logger.LogError("Support email {Id} for conversation {ConversationId} failed: {Error}", email.Id, conversation.Id, error);
        email.Failed(error);
        var recipients = conversation.AssigneeStaffUserId is { } assignee
            ? [assignee]
            : await db.StaffUsers.Where(s => s.IsActive && s.IsSuperAdmin).Select(s => s.Id).ToListAsync(ct);
        foreach (var recipient in recipients)
            await notifications.NotifyAsync(recipient, NotificationKind.SupportEmailError, $"Email non inviata al cliente (#{conversation.Id})", error,
                $"/assistenza/{conversation.Id}", conversation.CustomerId, null, $"email-failed:{email.Id}:{recipient}", ct);
    }

    private async Task<Guid?> DefaultMailboxIdAsync(CancellationToken ct) =>
        await db.Set<SupportMailbox>().Where(m => m.IsDefault && m.IsActive && m.RefreshTokenProtected != null).Select(m => (Guid?)m.Id).FirstOrDefaultAsync(ct);
}
