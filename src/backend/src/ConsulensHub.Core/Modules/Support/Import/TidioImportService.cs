using System.Text;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Support.Email;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ConsulensHub.Core.Modules.Support.Import;

/// <summary>What an import run did (or, with a trial run, would do). Never contains message texts.</summary>
public sealed class TidioImportReport(bool dryRun)
{
    public bool DryRun { get; } = dryRun;
    /// <summary>CSV files or Gmail threads read.</summary>
    public int Sources { get; set; }
    public int Conversations { get; set; }
    /// <summary>Imported, or to import in a trial run.</summary>
    public int Imported { get; set; }
    public int AlreadyImported { get; set; }
    public int Skipped { get; set; }
    public int Messages { get; set; }
    public int Attachments { get; set; }
    public int AttachmentsNotRecovered { get; set; }
    public int LinkedToCustomer { get; set; }
    /// <summary>Operator names not matched to a staff member: their messages keep the name as text.</summary>
    public SortedDictionary<string, int> UnmatchedOperators { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>CSV senders that are neither an email nor an operator: visitors without email, or Flows to add to AutomaticSenders.</summary>
    public SortedDictionary<string, int> OtherSenders { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Email: sender domains and the role given to them, to check the operators are recognized.</summary>
    public SortedDictionary<string, int> SenderDomains { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Problems { get; } = [];

    internal static void Count(SortedDictionary<string, int> map, string key) => map[key] = map.GetValueOrDefault(key) + 1;
}

/// <summary>
/// One-off import of the Tidio history into the Hub (REQ-SUP-013, D-112): chats from the CSV transcripts exported from Tidio,
/// email tickets from the threads of a connected mailbox. Every conversation arrives closed with its original dates and
/// <see cref="SupportSource.Tidio"/>; it is never imported twice (Source + ExternalId), so a run can be repeated at any time.
/// No notification, email or realtime event is sent.
/// </summary>
public sealed class TidioImportService(HubDbContext db, AttachmentService attachments, MailboxService mailboxes, IGmailClient gmail,
    ITidioFileSource files, IOptions<TidioImportOptions> options, IOptions<SupportOptions> supportOptions, TimeProvider clock,
    ILogger<TidioImportService> logger, PlatformDbContext? platform = null)
{
    private TidioImportOptions Options => options.Value;

    // ---------------------------------------------------------------- chats

    /// <summary>Imports every "visitorID=*.csv" of the folder. With <paramref name="dryRun"/> nothing is written and no file is downloaded.</summary>
    public async Task<TidioImportReport> ImportChatsAsync(string folder, bool dryRun, CancellationToken ct)
    {
        if (!Directory.Exists(folder)) throw HubException.Validation($"Cartella non trovata: {folder}");
        var report = new TidioImportReport(dryRun);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(supportOptions.Value.TimeZone);
        var staff = await StaffMatcher.LoadAsync(db, ct);
        var gap = TimeSpan.FromHours(Math.Max(1, Options.SessionGapHours));

        foreach (var path in Directory.GetFiles(folder, "*.csv").Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (TidioChatCsv.VisitorIdFromFileName(name) is null)
            {
                report.Problems.Add($"{name}: non è un'esportazione Tidio (nome visitorID=<id>.csv), ignorato.");
                continue;
            }
            report.Sources++;
            IReadOnlyList<TidioChatSession> sessions;
            try
            {
                sessions = TidioChatCsv.Parse(name, await File.ReadAllTextAsync(path, Encoding.UTF8, ct), zone, Options.AutomaticSenders, Options.FileHosts, gap);
            }
            catch (FormatException ex)
            {
                report.Problems.Add($"{name}: {ex.Message}");
                continue;
            }
            foreach (var session in sessions)
            {
                try
                {
                    await ImportSessionAsync(session, staff, report, dryRun, ct);
                }
                catch (Exception ex) when (ex is DbUpdateException or HubException)
                {
                    report.Problems.Add($"{name} ({session.ExternalId}): non importata, {ex.Message}");
                    logger.LogWarning(ex, "Tidio chat {ExternalId} not imported", session.ExternalId);
                }
            }
        }
        if (!dryRun) await AuditAsync("chat", report, ct);
        return report;
    }

    private async Task ImportSessionAsync(TidioChatSession session, StaffMatcher staff, TidioImportReport report, bool dryRun, CancellationToken ct)
    {
        report.Conversations++;
        if (await ExistsAsync(session.ExternalId, ct))
        {
            report.AlreadyImported++;
            return;
        }
        foreach (var line in session.Lines)
        {
            if (line.Kind == TidioSenderKind.Operator && staff.Find(null, line.OperatorName) is null)
                TidioImportReport.Count(report.UnmatchedOperators, line.OperatorName);
            if (line.Kind == TidioSenderKind.Visitor && WidgetService.NormalizeEmail(line.Sender) is null)
                TidioImportReport.Count(report.OtherSenders, line.Sender);
        }
        var email = session.VisitorEmail;
        var customerId = email is null ? null : await CustomerByEmailAsync(email, ct);
        report.Imported++;
        report.Messages += session.Lines.Count;
        report.Attachments += session.Lines.Count(l => l.FileUrl is not null);
        if (customerId is not null) report.LinkedToCustomer++;
        if (dryRun) return;

        // Files first (on disk, outside the transaction, as for the emails): a failed run leaves them unsent and the clean-up removes them.
        var fileOf = new Dictionary<int, Guid>();
        var textOf = new Dictionary<int, string>();
        for (var i = 0; i < session.Lines.Count; i++)
        {
            var line = session.Lines[i];
            if (line.FileUrl is null) continue;
            var kind = line.Kind == TidioSenderKind.Operator ? AttachmentUploaderKind.Staff : AttachmentUploaderKind.Visitor;
            if (await DownloadAsync(line.FileUrl, kind, ct) is { } id) fileOf[i] = id;
            else
            {
                report.AttachmentsNotRecovered++;
                report.Attachments--;
                textOf[i] = $"[Allegato non recuperato da Tidio: {line.FileUrl}]";
            }
        }

        var lines = session.Lines;
        var first = lines[0].At;
        var last = lines[^1].At;
        DateTimeOffset? FirstAt(TidioSenderKind k) => lines.FirstOrDefault(l => l.Kind == k)?.At;
        DateTimeOffset? LastAt(TidioSenderKind k) => lines.LastOrDefault(l => l.Kind == k)?.At;

        await InTransactionAsync(async () =>
        {
            var contact = email is null ? null : await ContactAsync(email, email, customerId, ct);
            var conversation = SupportConversation.Imported(session.ExternalId, ConversationChannel.WebsiteChat, contact?.Name ?? session.VisitorName,
                email, customerId ?? contact?.CustomerId, contact?.Id, null, null, first, FirstAt(TidioSenderKind.Operator),
                LastAt(TidioSenderKind.Visitor), LastAt(TidioSenderKind.Operator), last);
            db.Set<SupportConversation>().Add(conversation);
            await db.SaveChangesAsync(ct);

            var messages = new List<(SupportMessage Message, Guid? File)>();
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var (kind, author, body) = line.Kind switch
                {
                    TidioSenderKind.Operator when staff.Find(null, line.OperatorName) is { } id => (SupportMessageKind.Agent, (Guid?)id, line.Text),
                    TidioSenderKind.Operator => (SupportMessageKind.Agent, (Guid?)null, Prefixed(line.OperatorName, line.Text)),
                    TidioSenderKind.Automatic => (SupportMessageKind.System, (Guid?)null, line.Text),
                    _ => (SupportMessageKind.Customer, (Guid?)null, line.Text),
                };
                if (textOf.TryGetValue(i, out var note)) body = string.IsNullOrEmpty(body) ? note : $"{body}\n{note}";
                var message = SupportMessage.Imported(conversation.Id, kind, author, body, line.At, $"{session.ExternalId}:{i}");
                db.Set<SupportMessage>().Add(message);
                messages.Add((message, fileOf.TryGetValue(i, out var file) ? file : null));
            }
            AddEvents(conversation, first, last);
            await db.SaveChangesAsync(ct);
            await AttachAsync(messages, ct);
        }, ct);
    }

    private async Task<Guid?> DownloadAsync(string url, AttachmentUploaderKind kind, CancellationToken ct)
    {
        try
        {
            await using var stream = await files.OpenAsync(url, ct);
            if (stream is null) return null;
            var name = Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath));
            return (await attachments.UploadAsync(kind, $"tidio:{Guid.CreateVersion7():N}", name, null, stream, ct)).Id;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is TaskCanceledException && !ct.IsCancellationRequested)
                                   || ex is HubException { Kind: HubErrorKind.Validation })
        {
            logger.LogWarning("Tidio file not downloaded: {Error}", ex.Message);
            return null;
        }
    }

    // ---------------------------------------------------------------- email tickets

    /// <summary>
    /// Imports the threads of a connected mailbox whose emails are all older than <paramref name="before"/> (the switch to the Hub).
    /// Threads already partly in the Hub, or continued after the switch, are left out and listed in the report.
    /// </summary>
    public async Task<TidioImportReport> ImportEmailsAsync(string mailboxAddress, DateTimeOffset before, bool dryRun, CancellationToken ct)
    {
        var address = WidgetService.NormalizeEmail(mailboxAddress) ?? throw HubException.Validation("Indirizzo della casella non valido.");
        var mailbox = await db.Set<SupportMailbox>().AsNoTracking().SingleOrDefaultAsync(m => m.Address == address, ct)
                      ?? throw HubException.Validation($"La casella {address} non è collegata al Hub.");
        var token = mailboxes.TokenOf(mailbox) ?? throw HubException.Validation($"La casella {address} non è autorizzata: autorizzala dal Hub.");
        var own = await db.Set<SupportMailbox>().Select(m => m.Address).ToListAsync(ct);
        var staff = await StaffMatcher.LoadAsync(db, ct);
        var report = new TidioImportReport(dryRun);

        var threads = await gmail.ListThreadIdsAsync(token, $"before:{before.ToUnixTimeSeconds()}", ct);
        foreach (var threadId in threads)
        {
            ct.ThrowIfCancellationRequested();
            report.Sources++;
            var externalId = $"gmail:{threadId}";
            if (await ExistsAsync(externalId, ct))
            {
                report.Conversations++;
                report.AlreadyImported++;
                continue;
            }
            try
            {
                await ImportThreadAsync(mailbox, token, threadId, externalId, before, own, staff, report, dryRun, ct);
            }
            catch (GmailException ex) when (ex.Kind != GmailErrorKind.Unauthorized)
            {
                report.Problems.Add($"Discussione {threadId}: Gmail non l'ha restituita ({ex.Message}), da rifare con un nuovo giro.");
            }
            catch (Exception ex) when (ex is DbUpdateException or HubException)
            {
                report.Problems.Add($"Discussione {threadId}: non importata, {ex.Message}");
                logger.LogWarning(ex, "Gmail thread {ThreadId} not imported", threadId);
            }
            if (Options.GmailPauseMilliseconds > 0) await Task.Delay(Options.GmailPauseMilliseconds, ct);
        }
        if (!dryRun) await AuditAsync("email", report, ct);
        return report;
    }

    private sealed record ThreadEmail(string GmailId, MimeMessage Message, string From, string? FromName, DateTimeOffset At);

    private async Task ImportThreadAsync(SupportMailbox mailbox, string token, string threadId, string externalId, DateTimeOffset before,
        List<string> own, StaffMatcher staff, TidioImportReport report, bool dryRun, CancellationToken ct)
    {
        var emails = new List<ThreadEmail>();
        foreach (var gmailId in await gmail.GetThreadMessageIdsAsync(token, threadId, ct))
        {
            MimeMessage message;
            try
            {
                using var stream = new MemoryStream(await gmail.GetRawAsync(token, gmailId, ct), writable: false);
                message = await MimeMessage.LoadAsync(stream, ct);
            }
            catch (FormatException)
            {
                report.Problems.Add($"Discussione {threadId}: un'email non è leggibile ed è stata saltata.");
                continue;
            }
            var sender = message.From.Mailboxes.FirstOrDefault();
            if (WidgetService.NormalizeEmail(sender?.Address) is not { } from) continue;
            if (EmailText.IsAutomatic(message, from)) continue;
            var at = message.Date == default ? emails.LastOrDefault()?.At ?? before.AddSeconds(-1) : message.Date.ToUniversalTime();
            emails.Add(new ThreadEmail(gmailId, message, from, sender!.Name, at));
        }
        report.Conversations++;
        emails = emails.OrderBy(e => e.At).ToList();

        if (emails.Any(e => e.At >= before))
        {
            report.Skipped++;
            report.Problems.Add($"Discussione {threadId}: continua dopo la data del passaggio, non importata (le email nuove sono già nel Hub).");
            return;
        }
        var rfcIds = emails.Select(e => e.Message.MessageId).OfType<string>().ToList();
        if (rfcIds.Count > 0
            && (await db.Set<SupportInboundEmail>().AnyAsync(e => e.RfcMessageId != null && rfcIds.Contains(e.RfcMessageId), ct)
                || await db.Set<SupportOutboundEmail>().AnyAsync(e => e.RfcMessageId != null && rfcIds.Contains(e.RfcMessageId), ct)))
        {
            report.Skipped++;
            report.Problems.Add($"Discussione {threadId}: alcune email sono già in un ticket del Hub, non importata.");
            return;
        }

        bool IsAgent(string from) =>
            own.Contains(from) || staff.Find(from, null) is not null || Options.AgentEmailDomains.Any(d => from.EndsWith("@" + d.Trim().ToLowerInvariant(), StringComparison.Ordinal));
        var customer = emails.FirstOrDefault(e => !IsAgent(e.From));
        if (customer is null)
        {
            report.Skipped++;
            report.Problems.Add($"Discussione {threadId}: nessuna email di un cliente (solo messaggi interni), non importata.");
            return;
        }
        foreach (var e in emails)
        {
            var role = IsAgent(e.From) ? "operatore" : e.From == customer.From ? "cliente" : "altro esterno";
            TidioImportReport.Count(report.SenderDomains, $"{e.From.Split('@')[1]} → {role}");
            if (IsAgent(e.From) && !own.Contains(e.From) && staff.Find(e.From, e.FromName) is null)
                TidioImportReport.Count(report.UnmatchedOperators, string.IsNullOrWhiteSpace(e.FromName) ? e.From : e.FromName.Trim());
        }
        var customerId = await CustomerByEmailAsync(customer.From, ct);
        report.Imported++;
        report.Messages += emails.Count;
        if (customerId is not null) report.LinkedToCustomer++;
        if (dryRun)
        {
            report.Attachments += emails.Sum(e => Math.Min(SupportAttachment.MaxPerMessage, e.Message.Attachments.OfType<MimePart>().Count()));
            return;
        }

        var filesOf = new Dictionary<string, List<Guid>>();
        var notesOf = new Dictionary<string, string>();
        foreach (var e in emails)
        {
            var kind = IsAgent(e.From) ? AttachmentUploaderKind.Staff : AttachmentUploaderKind.Email;
            var ids = new List<Guid>();
            var skipped = 0;
            foreach (var part in e.Message.Attachments.OfType<MimePart>())
            {
                if (ids.Count >= SupportAttachment.MaxPerMessage) { skipped++; continue; }
                using var content = new MemoryStream();
                await part.Content.DecodeToAsync(content, ct);
                content.Position = 0;
                try
                {
                    ids.Add((await attachments.UploadAsync(kind, $"tidio:{Guid.CreateVersion7():N}", part.FileName ?? "allegato", part.ContentType.MimeType, content, ct)).Id);
                }
                catch (HubException ex) when (ex.Kind == HubErrorKind.Validation)
                {
                    skipped++;
                }
            }
            report.Attachments += ids.Count;
            report.AttachmentsNotRecovered += skipped;
            filesOf[e.GmailId] = ids;
            if (skipped > 0) notesOf[e.GmailId] = $"[{skipped} allegati non importati (oltre 25 MB, vuoti o oltre {SupportAttachment.MaxPerMessage} per email): sono nell'email in Gmail.]";
        }

        var first = emails[0].At;
        var last = emails[^1].At;
        var agents = emails.Where(e => IsAgent(e.From)).ToList();
        var customers = emails.Where(e => !IsAgent(e.From)).ToList();
        await InTransactionAsync(async () =>
        {
            var name = string.IsNullOrWhiteSpace(customer.FromName) ? customer.From.Split('@')[0] : customer.FromName.Trim();
            var contact = await ContactAsync(customer.From, name, customerId, ct);
            var conversation = SupportConversation.Imported(externalId, ConversationChannel.Email, name, customer.From, customerId ?? contact.CustomerId,
                contact.Id, mailbox.Id, emails[0].Message.Subject, first, agents.FirstOrDefault()?.At, customers.LastOrDefault()?.At, agents.LastOrDefault()?.At, last);
            db.Set<SupportConversation>().Add(conversation);
            await db.SaveChangesAsync(ct);

            var messages = new List<(SupportMessage Message, IReadOnlyList<Guid> Files)>();
            foreach (var e in emails)
            {
                var body = EmailText.Body(e.Message);
                if (body.Length == 0) body = filesOf[e.GmailId].Count > 0 ? "" : "(email senza testo)";
                if (notesOf.TryGetValue(e.GmailId, out var note)) body = $"{body}\n\n{note}".Trim();
                SupportMessage message;
                if (IsAgent(e.From))
                {
                    var author = staff.Find(e.From, e.FromName);
                    if (author is null && !own.Contains(e.From)) body = Prefixed(string.IsNullOrWhiteSpace(e.FromName) ? e.From : e.FromName.Trim(), body);
                    message = SupportMessage.Imported(conversation.Id, SupportMessageKind.Agent, author, body, e.At, $"gmail:{e.GmailId}");
                }
                else
                {
                    if (e.From != customer.From) body = Prefixed(e.From, body);
                    message = SupportMessage.Imported(conversation.Id, SupportMessageKind.Customer, null, body, e.At, $"gmail:{e.GmailId}");
                }
                db.Set<SupportMessage>().Add(message);
                messages.Add((message, filesOf[e.GmailId]));
            }
            AddEvents(conversation, first, last);
            await db.SaveChangesAsync(ct);
            foreach (var (message, ids) in messages)
            {
                var rows = await db.Set<SupportAttachment>().Where(a => ids.Contains(a.Id) && a.MessageId == null).ToListAsync(ct);
                AttachmentService.Attach(rows, message);
            }
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    // ---------------------------------------------------------------- shared

    private static string Prefixed(string name, string body) => string.IsNullOrEmpty(body) ? $"[{name}]" : $"[{name}] {body}";

    private Task<bool> ExistsAsync(string externalId, CancellationToken ct) =>
        db.Set<SupportConversation>().AnyAsync(c => c.Source == SupportSource.Tidio && c.ExternalId == externalId, ct);

    private void AddEvents(SupportConversation conversation, DateTimeOffset first, DateTimeOffset last)
    {
        db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(conversation.Id, ConversationEventKind.Created, null,
            conversation.Channel.ToString(), null, first));
        db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(conversation.Id, ConversationEventKind.StatusChanged, "Tidio",
            ConversationStatus.Closed.ToString(), null, last));
    }

    private async Task AttachAsync(List<(SupportMessage Message, Guid? File)> messages, CancellationToken ct)
    {
        var ids = messages.Where(m => m.File is not null).Select(m => m.File!.Value).ToList();
        if (ids.Count == 0) return;
        var rows = await db.Set<SupportAttachment>().Where(a => ids.Contains(a.Id) && a.MessageId == null).ToDictionaryAsync(a => a.Id, ct);
        foreach (var (message, file) in messages)
            if (file is { } id && rows.TryGetValue(id, out var row)) AttachmentService.Attach([row], message);
        await db.SaveChangesAsync(ct);
    }

    private async Task<SupportContact> ContactAsync(string email, string name, int? customerId, CancellationToken ct)
    {
        var contact = await db.Set<SupportContact>().SingleOrDefaultAsync(c => c.Email == email, ct);
        if (contact is null)
        {
            contact = SupportContact.Create(email, name.Length > 200 ? name[..200] : name, ContactSource.Tidio, clock.GetUtcNow());
            db.Set<SupportContact>().Add(contact);
        }
        contact.Update(contact.Name, customerId ?? contact.CustomerId);
        return contact;
    }

    private async Task<int?> CustomerByEmailAsync(string email, CancellationToken ct)
    {
        if (platform is null) return null;
        var matches = await platform.Customers.Where(c => c.Email == email).Select(c => c.CustomerId).Take(2).ToListAsync(ct);
        return matches.Count == 1 ? matches[0] : null;
    }

    private async Task InTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            await work();
            if (transaction is not null) await transaction.CommitAsync(ct);
        });
        db.ChangeTracker.Clear();
    }

    private async Task AuditAsync(string kind, TidioImportReport report, CancellationToken ct)
    {
        var after = JsonSerializer.Serialize(new
        {
            report.Sources, report.Conversations, report.Imported, report.AlreadyImported, report.Skipped, report.Messages, report.Attachments,
            report.AttachmentsNotRecovered, report.LinkedToCustomer, Problems = report.Problems.Count,
        });
        db.AuditLog.Add(AuditEntry.Create(clock.GetUtcNow(), null, "support.tidio_import", "SupportConversation", $"tidio-{kind}", null, after, null));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Staff by email, by full name or by first name ("Clara | Consulens" → "Clara"). A first name shared by two people matches no one:
    /// better the name as text than a message given to the wrong person.
    /// </summary>
    private sealed class StaffMatcher
    {
        private readonly Dictionary<string, Guid> _byEmail = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Guid?> _byName = new(StringComparer.OrdinalIgnoreCase);

        public static async Task<StaffMatcher> LoadAsync(HubDbContext db, CancellationToken ct)
        {
            var matcher = new StaffMatcher();
            foreach (var s in await db.StaffUsers.AsNoTracking().Select(s => new { s.Id, s.Email, s.DisplayName }).ToListAsync(ct))
            {
                matcher._byEmail[s.Email] = s.Id;
                var full = s.DisplayName.Trim();
                foreach (var key in new[] { full, full.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "" }.Distinct())
                    if (key.Length > 0) matcher._byName[key] = matcher._byName.ContainsKey(key) ? null : s.Id;
            }
            return matcher;
        }

        public Guid? Find(string? email, string? name)
        {
            if (email is not null && _byEmail.TryGetValue(email, out var byEmail)) return byEmail;
            var text = (name ?? "").Trim().Trim('"');
            if (text.Length == 0) return null;
            if (_byName.TryGetValue(text, out var full)) return full;
            var firstName = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            return _byName.TryGetValue(firstName, out var byFirst) ? byFirst : null;
        }
    }
}
