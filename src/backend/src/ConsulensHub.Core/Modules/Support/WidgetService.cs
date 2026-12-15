using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support;

public sealed record WidgetSessionStarted(string Token, DateTimeOffset ExpiresAt, string DisplayName);

public sealed record WidgetStatus(bool Open, string? ClosedMessage, string ConsentTextVersion, string HoursDescription);

/// <summary>What the customer sees: never internal notes, never staff surnames or ids.</summary>
public sealed record WidgetMessage(long Id, string Kind, string? AuthorName, string Body, DateTimeOffset CreatedAt, IReadOnlyList<AttachmentView> Attachments);

public sealed record WidgetConversation(long Id, ConversationStatus Status, DateTimeOffset CreatedAt, DateTimeOffset LastActivityAt,
    string? LastMessagePreview, bool CanRate, int? Rating);

public sealed record WidgetPost(long ConversationId, WidgetMessage Message, bool StartedNewConversation);

/// <summary>
/// The support widget (API §4, REQ-SUP-001, 003, 014, 016, 017): sessions, the customer's own conversations, messages and rating.
/// A widget session only ever reaches its own conversations.
/// </summary>
public sealed class WidgetService(HubDbContext db, SupportSettingsService schedule, SupportService support, ISupportRealtime realtime,
    AttachmentService attachments, IOptions<SupportOptions> options, TimeProvider clock, PlatformDbContext? platform = null)
{
    public async Task<WidgetStatus> StatusAsync(CancellationToken ct)
    {
        var hours = (await schedule.ConfigAsync(ct)).Calendar.Describe();
        return await schedule.IsOpenAsync(ct)
            ? new WidgetStatus(true, null, options.Value.ConsentTextVersion, hours)
            : new WidgetStatus(false, await schedule.ClosedMessageAsync(ct), options.Value.ConsentTextVersion, hours);
    }

    /// <summary>Website visitor (D-095): name, email and privacy consent before the first message. The honeypot must stay empty.</summary>
    public async Task<WidgetSessionStarted> StartVisitorSessionAsync(string? name, string? email, bool consent, string? consentTextVersion,
        string? honeypot, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(honeypot)) throw HubException.Validation("Richiesta non valida.");
        var cleanName = (name ?? "").Trim();
        if (cleanName.Length is 0 or > 200) throw HubException.Validation("Inserisci il tuo nome.");
        var cleanEmail = NormalizeEmail(email) ?? throw HubException.Validation("Inserisci un indirizzo email valido.");
        if (!consent) throw HubException.Validation("Per scriverci serve il consenso al trattamento dei dati.");
        if (consentTextVersion != options.Value.ConsentTextVersion)
            throw HubException.Validation("L'informativa privacy è stata aggiornata: ricarica la pagina.");

        var now = clock.GetUtcNow();
        var contact = await db.Set<SupportContact>().SingleOrDefaultAsync(c => c.Email == cleanEmail, ct);
        if (contact is null)
        {
            contact = SupportContact.Create(cleanEmail, cleanName, ContactSource.Website, now);
            db.Set<SupportContact>().Add(contact);
        }
        // Linked to a customer by email for the staff only: never verified identity (D-095).
        contact.Update(cleanName, await FindCustomerByEmailAsync(cleanEmail, ct) ?? contact.CustomerId);
        contact.Consent(options.Value.ConsentTextVersion, now);

        var (token, hash) = NewToken();
        var session = SupportWidgetSession.Create(hash, WidgetSessionKind.Visitor, null, contact.Id, cleanName, cleanEmail, now,
            TimeSpan.FromDays(options.Value.VisitorSessionDays));
        db.Set<SupportWidgetSession>().Add(session);
        await db.SaveChangesAsync(ct);
        return new WidgetSessionStarted(token, session.ExpiresAt, cleanName);
    }

    /// <summary>The session for a bearer token, or null if unknown, expired or revoked.</summary>
    public async Task<SupportWidgetSession?> AuthenticateAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return null;
        var hash = Hash(token);
        var session = await db.Set<SupportWidgetSession>().SingleOrDefaultAsync(s => s.TokenHash == hash, ct);
        var now = clock.GetUtcNow();
        if (session is null || !session.IsValid(now)) return null;
        if (now - session.LastSeenAt > TimeSpan.FromMinutes(5))
        {
            session.Seen(now);
            await db.SaveChangesAsync(ct);
        }
        return session;
    }

    public async Task<IReadOnlyList<WidgetConversation>> ListConversationsAsync(SupportWidgetSession session, CancellationToken ct)
    {
        var rows = await Own(session).AsNoTracking().OrderByDescending(c => c.Id).Take(50).ToListAsync(ct);
        var summaries = await support.SummariesAsync(rows, ct);
        return summaries.Select(s => new WidgetConversation(s.Id, s.Status, s.CreatedAt, s.LastActivityAt, s.LastMessagePreview,
            s.Status == ConversationStatus.Resolved && s.Rating is null, s.Rating)).ToList();
    }

    public async Task<IReadOnlyList<WidgetMessage>> GetMessagesAsync(SupportWidgetSession session, long conversationId, CancellationToken ct)
    {
        if (!await Own(session).AnyAsync(c => c.Id == conversationId, ct)) throw HubException.NotFound("Conversazione");
        var rows = await db.Set<SupportMessage>().AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Kind != SupportMessageKind.InternalNote && m.DeletedAt == null)
            .OrderBy(m => m.Id).Take(500).ToListAsync(ct);
        var names = await FirstNamesAsync(rows.Select(m => m.AuthorStaffUserId), ct);
        var files = await attachments.ForMessagesAsync(rows.Select(m => m.Id).ToList(), ct);
        return rows.Select(m => ToWidget(m, names, files[m.Id].ToList())).ToList();
    }

    /// <summary>A message from the customer. A new conversation if none is given or the given one is closed (D-096).</summary>
    public async Task<WidgetPost> PostAsync(SupportWidgetSession session, long? conversationId, string body, string? clientMessageId,
        IReadOnlyCollection<Guid>? attachmentIds, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        SupportConversation? conversation = null;
        if (conversationId is { } id)
        {
            conversation = await Own(session).SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Conversazione");
            if (clientMessageId is not null && await db.Set<SupportMessage>()
                    .SingleOrDefaultAsync(m => m.ConversationId == id && m.ClientMessageId == clientMessageId, ct) is { } repeated)
                return new WidgetPost(id, ToWidget(repeated, new Dictionary<Guid, string>(),
                    (await attachments.ForMessagesAsync([repeated.Id], ct))[repeated.Id].ToList()), false); // same send repeated
        }

        var files = await attachments.TakeForMessageAsync(session.Id.ToString(), attachmentIds, ct);
        var started = conversation is null || conversation.IsClosed;
        if (started)
        {
            var channel = session.Kind == WidgetSessionKind.Customer ? ConversationChannel.PlatformChat : ConversationChannel.WebsiteChat;
            var contact = session.ContactId is { } contactId ? await db.Set<SupportContact>().SingleAsync(c => c.Id == contactId, ct) : null;
            conversation = SupportConversation.Open(channel, session.DisplayName, session.Email, session.CustomerId ?? contact?.CustomerId,
                session.ContactId, session.Kind == WidgetSessionKind.Customer, session.Kind == WidgetSessionKind.Visitor ? session.Id : null,
                conversation?.Id, now);
            db.Set<SupportConversation>().Add(conversation);
            await db.SaveChangesAsync(ct); // the id is needed by messages and events
            db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(conversation.Id, ConversationEventKind.Created, null,
                channel.ToString(), null, now));
        }

        var message = SupportMessage.Create(conversation!.Id, SupportMessageKind.Customer, null, body, clientMessageId, now, files.Count > 0);
        db.Set<SupportMessage>().Add(message);
        if (files.Count > 0)
        {
            await db.SaveChangesAsync(ct); // the message id is needed to tie the files
            AttachmentService.Attach(files, message);
        }
        var statusBefore = conversation.Status;
        conversation.CustomerWrote(now);
        if (statusBefore != conversation.Status)
            db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(conversation.Id, ConversationEventKind.StatusChanged,
                statusBefore.ToString(), conversation.Status.ToString(), null, now));

        // Outside office hours the first message gets the automatic answer (D-035).
        SupportMessage? closedNotice = null;
        if (started && !await schedule.IsOpenAsync(ct))
        {
            closedNotice = SupportMessage.Create(conversation.Id, SupportMessageKind.System, null, await schedule.ClosedMessageAsync(ct), null, now);
            conversation.MarkOpenedOutOfHours();
            db.Set<SupportMessage>().Add(closedNotice);
        }
        await db.SaveChangesAsync(ct);

        var summary = (await support.SummariesAsync([conversation], ct))[0];
        var empty = new Dictionary<Guid, string>();
        var views = files.Select(AttachmentView.Of).ToList();
        await realtime.MessageAddedAsync(summary, StaffView(message, views), ct);
        if (closedNotice is not null) await realtime.MessageAddedAsync(summary, StaffView(closedNotice, []), ct);
        return new WidgetPost(conversation.Id, ToWidget(message, empty, views), started);
    }

    /// <summary>
    /// The chat is open and shows the messages up to this one: a staff reply seen here does not go by email (D-093).
    /// The widget calls it only while the chat is visible, not when it is loaded but closed.
    /// </summary>
    public async Task MarkReadAsync(SupportWidgetSession session, long conversationId, long messageId, CancellationToken ct)
    {
        var conversation = await Own(session).SingleOrDefaultAsync(c => c.Id == conversationId, ct) ?? throw HubException.NotFound("Conversazione");
        var last = await db.Set<SupportMessage>().Where(m => m.ConversationId == conversationId && m.Id <= messageId
            && m.Kind != SupportMessageKind.InternalNote && m.DeletedAt == null).MaxAsync(m => (long?)m.Id, ct);
        if (last is not { } seen || conversation.CustomerReadMessageId >= seen) return;
        conversation.CustomerRead(seen);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The conversation changed meanwhile: the widget sends the reading again with the next messages.
        }
    }

    public async Task RateAsync(SupportWidgetSession session, long conversationId, int score, string? comment, CancellationToken ct)
    {
        var conversation = await Own(session).SingleOrDefaultAsync(c => c.Id == conversationId, ct) ?? throw HubException.NotFound("Conversazione");
        conversation.Rate(score, comment, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await realtime.ConversationChangedAsync((await support.SummariesAsync([conversation], ct))[0], ct);
    }

    /// <summary>The conversations a session may see (SECURITY §11.3).</summary>
    private IQueryable<SupportConversation> Own(SupportWidgetSession session) => session.Kind == WidgetSessionKind.Customer
        ? db.Set<SupportConversation>().Where(c => c.CustomerId == session.CustomerId && c.Channel != ConversationChannel.WebsiteChat)
        : db.Set<SupportConversation>().Where(c => c.OwnerSessionId == session.Id);

    private async Task<int?> FindCustomerByEmailAsync(string email, CancellationToken ct)
    {
        if (platform is null) return null;
        var matches = await platform.Customers.Where(c => c.Email == email).Select(c => c.CustomerId).Take(2).ToListAsync(ct);
        return matches.Count == 1 ? matches[0] : null;
    }

    private async Task<Dictionary<Guid, string>> FirstNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var set = ids.OfType<Guid>().ToHashSet();
        if (set.Count == 0) return [];
        var names = await db.StaffUsers.Where(s => set.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return names.ToDictionary(n => n.Key, n => n.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Consulens");
    }

    /// <summary>Uploads a file of the customer or visitor (REQ-SUP-015): sent later with a message.</summary>
    public Task<AttachmentView> UploadAsync(SupportWidgetSession session, string? fileName, string? contentType, Stream content, CancellationToken ct) =>
        attachments.UploadAsync(session.Kind == WidgetSessionKind.Customer ? AttachmentUploaderKind.Customer : AttachmentUploaderKind.Visitor,
            session.Id.ToString(), fileName, contentType, content, ct);

    /// <summary>Download of a file the session may see: never one of an internal note.</summary>
    public Task<AttachmentContent> OpenAttachmentAsync(SupportWidgetSession session, Guid id, CancellationToken ct) =>
        attachments.OpenForWidgetAsync(Own(session), session.Id.ToString(), id, ct);

    private static WidgetMessage ToWidget(SupportMessage m, IReadOnlyDictionary<Guid, string> firstNames, IReadOnlyList<AttachmentView> files) => new(m.Id,
        m.Kind switch { SupportMessageKind.Customer => "customer", SupportMessageKind.Agent => "agent", _ => "system" },
        m.Kind == SupportMessageKind.Agent ? (m.AuthorStaffUserId is { } a ? firstNames.GetValueOrDefault(a) : null) ?? "Consulens" : null,
        m.Body, m.CreatedAt, files);

    private static SupportMessageView StaffView(SupportMessage m, IReadOnlyList<AttachmentView> files) =>
        new(m.Id, m.ConversationId, m.Kind, null, null, m.Body, m.CreatedAt, [], files);

    internal static string? NormalizeEmail(string? email)
    {
        var text = (email ?? "").Trim().ToLowerInvariant();
        if (text.Length is 0 or > 320 || !MailAddress.TryCreate(text, out var address) || address.Address != text || !text.Contains('.'))
            return null;
        return text;
    }

    private static (string Token, string Hash) NewToken()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (token, Hash(token));
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
