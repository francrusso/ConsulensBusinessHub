using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace ConsulensHub.Core.Modules.Support.Email;

/// <summary>
/// Reads the connected mailboxes (API_SPECIFICATION §6, D-097, D-100). Each email is read once: it becomes a new ticket or a
/// message of the ticket it answers. Out-of-office answers, bounces and emails from the Hub's own mailboxes are recorded and ignored.
/// The sender is matched to a customer by email, never as verified identity (D-095).
/// </summary>
public sealed class InboundEmailService(HubDbContext db, MailboxService mailboxes, IGmailClient gmail, AttachmentService attachments,
    SupportService support, ISupportRealtime realtime, TimeProvider clock, ILogger<InboundEmailService> logger, PlatformDbContext? platform = null)
{
    public const string OriginalFileName = "email-originale.eml";
    /// <summary>Header put on the emails the Hub sends: if one comes back to a mailbox it is ignored.</summary>
    public const string HubHeader = "X-Consulens-Hub";

    /// <summary>Reads every active, authorized mailbox. Returns how many emails were handled.</summary>
    public async Task<int> PollAllAsync(CancellationToken ct)
    {
        var ids = await db.Set<SupportMailbox>().Where(m => m.IsActive && m.RefreshTokenProtected != null).Select(m => m.Id).ToListAsync(ct);
        var handled = 0;
        foreach (var id in ids)
        {
            db.ChangeTracker.Clear();
            handled += await PollAsync(id, ct);
        }
        return handled;
    }

    internal async Task<int> PollAsync(Guid mailboxId, CancellationToken ct)
    {
        var mailbox = await db.Set<SupportMailbox>().SingleAsync(m => m.Id == mailboxId, ct);
        var token = mailboxes.TokenOf(mailbox);
        if (token is null)
        {
            await mailboxes.ReportAsync(mailbox, "Autorizzazione non leggibile su questo server: autorizza di nuovo la casella.", ct);
            await db.SaveChangesAsync(ct);
            return 0;
        }
        if (mailbox.LastHistoryId is null)
        {
            mailbox.Synced((await gmail.GetProfileAsync(token, ct)).HistoryId, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return 0;
        }

        GmailHistory history;
        try
        {
            history = await gmail.ListNewInboxMessagesAsync(token, mailbox.LastHistoryId, ct);
        }
        catch (GmailException ex) when (ex.Kind == GmailErrorKind.HistoryExpired)
        {
            // Too long without reading (about a week): start again from now and tell the administrators to check the mailbox.
            var profile = await gmail.GetProfileAsync(token, ct);
            await mailboxes.ReportAsync(mailbox, "La casella non è stata letta per troppo tempo: controlla in Gmail le email arrivate nel frattempo.", ct);
            mailbox.Synced(profile.HistoryId, clock.GetUtcNow());
            mailbox.SyncFailed(mailbox.LastError ?? "", clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return 0;
        }
        catch (GmailException ex)
        {
            await FailedAsync(mailbox, ex, ct);
            return 0;
        }

        var handled = 0;
        foreach (var gmailId in history.MessageIds)
        {
            if (await db.Set<SupportInboundEmail>().AnyAsync(e => e.MailboxId == mailbox.Id && e.GmailMessageId == gmailId, ct)) continue;
            byte[] raw;
            try
            {
                raw = await gmail.GetRawAsync(token, gmailId, ct);
            }
            catch (GmailException ex) when (ex.Kind == GmailErrorKind.Permanent)
            {
                db.Set<SupportInboundEmail>().Add(SupportInboundEmail.Create(mailbox.Id, gmailId, null, "", clock.GetUtcNow(), InboundEmailOutcome.Failed,
                    error: ex.Message)); // deleted in the meantime: nothing to read
                await db.SaveChangesAsync(ct);
                continue;
            }
            catch (GmailException ex)
            {
                await FailedAsync(mailbox, ex, ct); // the position does not move: the rest is read next time
                return handled;
            }
            await ProcessAsync(mailbox, gmailId, raw, ct);
            handled++;
            db.ChangeTracker.Clear();
            mailbox = await db.Set<SupportMailbox>().SingleAsync(m => m.Id == mailboxId, ct);
        }
        mailbox.Synced(history.HistoryId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return handled;
    }

    /// <summary>One email: ignored, added to its ticket or a new ticket. Never throws for a malformed email: it is recorded as failed.</summary>
    internal async Task ProcessAsync(SupportMailbox mailbox, string gmailId, byte[] raw, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        MimeMessage message;
        try
        {
            using var stream = new MemoryStream(raw, writable: false);
            message = await MimeMessage.LoadAsync(stream, ct);
        }
        catch (FormatException ex)
        {
            await RecordAsync(SupportInboundEmail.Create(mailbox.Id, gmailId, null, "", now, InboundEmailOutcome.Failed, error: $"Email non leggibile: {ex.Message}"), ct);
            return;
        }

        var sender = message.From.Mailboxes.FirstOrDefault();
        var from = WidgetService.NormalizeEmail(sender?.Address);
        if (from is null)
        {
            await RecordAsync(SupportInboundEmail.Create(mailbox.Id, gmailId, message.MessageId, sender?.Address ?? "", now, InboundEmailOutcome.Failed,
                error: "Mittente mancante o non valido"), ct);
            return;
        }
        var ownAddresses = await db.Set<SupportMailbox>().Select(m => m.Address).ToListAsync(ct);
        if (ownAddresses.Contains(from) || message.Headers.Contains(HubHeader))
        {
            await RecordAsync(SupportInboundEmail.Create(mailbox.Id, gmailId, message.MessageId, from, now, InboundEmailOutcome.IgnoredLoop), ct);
            return;
        }
        if (EmailText.IsAutomatic(message, from))
        {
            await RecordAsync(SupportInboundEmail.Create(mailbox.Id, gmailId, message.MessageId, from, now, InboundEmailOutcome.IgnoredAutoReply), ct);
            return;
        }

        // Files first (they are on disk, outside the transaction): the original email and its attachments, checked by the antivirus.
        var uploader = $"email:{mailbox.Id:N}:{gmailId}";
        var notes = new List<string>();
        var fileIds = new List<Guid>();
        if (raw.Length <= SupportAttachment.MaxBytes)
            fileIds.Add((await attachments.UploadAsync(AttachmentUploaderKind.Email, uploader, OriginalFileName, "message/rfc822", new MemoryStream(raw), ct)).Id);
        else
            notes.Add("L'email originale supera i 25 MB e non è stata conservata nel Hub: è ancora nella casella Gmail.");
        var skipped = 0;
        foreach (var part in message.Attachments.OfType<MimePart>())
        {
            if (fileIds.Count >= SupportAttachment.MaxPerMessage) { skipped++; continue; }
            using var content = new MemoryStream();
            await part.Content.DecodeToAsync(content, ct);
            content.Position = 0;
            try
            {
                fileIds.Add((await attachments.UploadAsync(AttachmentUploaderKind.Email, uploader, part.FileName ?? "allegato", part.ContentType.MimeType, content, ct)).Id);
            }
            catch (Common.HubException ex) when (ex.Kind == Common.HubErrorKind.Validation)
            {
                skipped++; // too big or empty
            }
        }
        if (skipped > 0) notes.Add($"{skipped} allegati non importati (oltre 25 MB, vuoti o oltre il limite di {SupportAttachment.MaxPerMessage} file): sono nell'email originale in Gmail.");

        var body = EmailText.Body(message);
        if (body.Length == 0) body = "(email senza testo)";
        var suffix = notes.Count == 0 ? "" : "\n\n[" + string.Join(" ", notes) + "]";
        if (body.Length + suffix.Length > SupportMessage.MaxBodyLength)
        {
            suffix = "\n\n[Testo troncato: il testo completo è nell'email originale allegata.]" + suffix;
            body = body[..(SupportMessage.MaxBodyLength - suffix.Length)];
        }
        body += suffix;

        db.ChangeTracker.Clear();
        var strategy = db.Database.CreateExecutionStrategy();
        var (conversation, added, started) = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            var result = await AddAsync(mailbox.Id, gmailId, message, from, sender!.Name, body, fileIds, uploader, now, ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return result;
        });

        var summary = (await support.SummariesAsync([conversation], ct))[0];
        var files = (await attachments.ForMessagesAsync([added.Id], ct))[added.Id].ToList();
        await realtime.MessageAddedAsync(summary, new SupportMessageView(added.Id, added.ConversationId, added.Kind, null, null, added.Body, added.CreatedAt, [], files), ct);
        logger.LogInformation("Email {GmailId} of mailbox {MailboxId}: {Outcome} #{ConversationId}", gmailId, mailbox.Id,
            started ? "new ticket" : "reply", conversation.Id);
    }

    private async Task<(SupportConversation, SupportMessage, bool)> AddAsync(Guid mailboxId, string gmailId, MimeMessage message, string from,
        string? senderName, string body, IReadOnlyList<Guid> fileIds, string uploader, DateTimeOffset now, CancellationToken ct)
    {
        var conversation = await AnsweredConversationAsync(message, from, ct);
        var started = conversation is null || conversation.IsClosed;
        if (started)
        {
            var name = string.IsNullOrWhiteSpace(senderName) ? from.Split('@')[0] : senderName.Trim();
            if (name.Length > 200) name = name[..200];
            var customerId = await CustomerByEmailAsync(from, ct);
            var contact = await db.Set<SupportContact>().SingleOrDefaultAsync(c => c.Email == from, ct);
            if (contact is null)
            {
                contact = SupportContact.Create(from, name, ContactSource.Email, now);
                db.Set<SupportContact>().Add(contact);
            }
            contact.Update(contact.Name.Length > 0 ? contact.Name : name, customerId ?? contact.CustomerId);
            var opened = SupportConversation.Open(ConversationChannel.Email, name, from, customerId ?? contact.CustomerId, contact.Id, false, null,
                conversation?.Id, now);
            opened.UseMailbox(mailboxId);
            var subject = (message.Subject ?? "").Trim();
            opened.Classify(null, subject.Length > SupportConversation.MaxSubjectLength ? subject[..SupportConversation.MaxSubjectLength] : subject);
            db.Set<SupportConversation>().Add(opened);
            await db.SaveChangesAsync(ct); // the id is needed by messages and events
            db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(opened.Id, ConversationEventKind.Created, null,
                ConversationChannel.Email.ToString(), null, now));
            conversation = opened;
        }

        var added = SupportMessage.Create(conversation!.Id, SupportMessageKind.Customer, null, body, null, now, fileIds.Count > 0);
        db.Set<SupportMessage>().Add(added);
        await db.SaveChangesAsync(ct);
        var files = await db.Set<SupportAttachment>().Where(a => fileIds.Contains(a.Id) && a.UploadedBy == uploader && a.MessageId == null).ToListAsync(ct);
        AttachmentService.Attach(files, added);

        var statusBefore = conversation.Status;
        conversation.CustomerWrote(now);
        if (statusBefore != conversation.Status)
            db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(conversation.Id, ConversationEventKind.StatusChanged,
                statusBefore.ToString(), conversation.Status.ToString(), null, now));
        db.Set<SupportInboundEmail>().Add(SupportInboundEmail.Create(mailboxId, gmailId, message.MessageId, from, now,
            started ? InboundEmailOutcome.NewConversation : InboundEmailOutcome.Attached, conversation.Id, added.Id));
        await db.SaveChangesAsync(ct);
        return (conversation, added, started);
    }

    /// <summary>
    /// The ticket this email answers: by its In-Reply-To / References headers (ids of emails of the ticket), otherwise by "[#1234]"
    /// in the subject, but then only if the sender is the one of the ticket (anyone can write a number in a subject).
    /// </summary>
    private async Task<SupportConversation?> AnsweredConversationAsync(MimeMessage message, string from, CancellationToken ct)
    {
        var refs = message.References.ToList();
        if (message.InReplyTo is { } inReplyTo) refs.Add(inReplyTo);
        if (refs.Count > 0)
        {
            var ids = await db.Set<SupportOutboundEmail>().Where(e => e.RfcMessageId != null && refs.Contains(e.RfcMessageId)).Select(e => (long?)e.ConversationId)
                .Concat(db.Set<SupportInboundEmail>().Where(e => e.RfcMessageId != null && e.ConversationId != null && refs.Contains(e.RfcMessageId)).Select(e => e.ConversationId))
                .ToListAsync(ct);
            if (ids.OfType<long>().DefaultIfEmpty().Max() is var id and > 0)
                return await db.Set<SupportConversation>().SingleAsync(c => c.Id == id, ct);
        }
        if (EmailText.TicketNumber(message.Subject) is { } number)
            return await db.Set<SupportConversation>().SingleOrDefaultAsync(c => c.Id == number && c.RequesterEmail == from, ct);
        return null;
    }

    private async Task<int?> CustomerByEmailAsync(string email, CancellationToken ct)
    {
        if (platform is null) return null;
        var matches = await platform.Customers.Where(c => c.Email == email).Select(c => c.CustomerId).Take(2).ToListAsync(ct);
        return matches.Count == 1 ? matches[0] : null;
    }

    private async Task RecordAsync(SupportInboundEmail email, CancellationToken ct)
    {
        db.Set<SupportInboundEmail>().Add(email);
        await db.SaveChangesAsync(ct);
        if (email.Outcome == InboundEmailOutcome.Failed)
            logger.LogWarning("Email {GmailId} of mailbox {MailboxId} not imported: {Error}", email.GmailMessageId, email.MailboxId, email.Error);
    }

    private async Task FailedAsync(SupportMailbox mailbox, GmailException ex, CancellationToken ct)
    {
        logger.LogWarning("Reading mailbox {MailboxId} failed ({Kind}): {Error}", mailbox.Id, ex.Kind, ex.Message);
        if (ex.Kind == GmailErrorKind.Transient) mailbox.SyncFailed(ex.Message, clock.GetUtcNow());
        else await mailboxes.ReportAsync(mailbox, ex.Message, ct);
        await db.SaveChangesAsync(ct);
    }
}
