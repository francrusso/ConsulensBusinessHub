using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Support.Email;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ConsulensHub.Core.Modules.Email;

public sealed record GmailStatus(bool Configured, bool Connected, string? GoogleEmail, DateTimeOffset? GrantedAt, string? LastError);

public sealed record DirectEmailView(long Id, string Direction, string Status, string FromEmail, string ToEmail, string Subject, string BodyText,
    DateTimeOffset At, string? StaffName, int? CustomerId, long? ContactId, long? OpportunityId, string? Error);

public sealed record NewDirectEmail(int? CustomerId, long? ContactId, long? OpportunityId, string? To, string? Subject, string? Body);

/// <summary>
/// Email 1:1 with the account of the person (REQ-EML-001, D-071, SECURITY §13.4): their own consent, token encrypted, and only threads
/// started by the Hub are ever read back for replies (no mailbox synchronization).
/// </summary>
public sealed class DirectEmailService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, IGmailClient gmail,
    IDataProtectionProvider protection, IOptions<SupportEmailOptions> google, TimeProvider clock, ILogger<DirectEmailService> log)
{
    public static readonly string[] Scopes = ["https://www.googleapis.com/auth/gmail.send", "https://www.googleapis.com/auth/gmail.readonly"];
    private const string TokenPurpose = "ConsulensHub.Email.StaffGmailToken";
    private const string StatePurpose = "ConsulensHub.Email.StaffGmailAuthorization";

    public async Task<GmailStatus> StatusAsync(Guid me, CancellationToken ct)
    {
        var grant = await db.Set<StaffGmailGrant>().AsNoTracking().SingleOrDefaultAsync(g => g.StaffUserId == me, ct);
        return new GmailStatus(google.Value.IsConfigured, grant?.IsUsable == true, grant?.IsUsable == true ? grant.GoogleEmail : null, grant?.GrantedAt,
            grant?.LastError);
    }

    /// <summary>Google consent page for this person; the state is signed, tied to them and valid 10 minutes.</summary>
    public async Task<string> ConnectUrlAsync(Guid me, string redirectUri, CancellationToken ct)
    {
        if (!google.Value.IsConfigured) throw HubException.Conflict("Il client Google non è configurato sul server.");
        var email = await db.StaffUsers.Where(s => s.Id == me && s.IsActive).Select(s => s.Email).SingleOrDefaultAsync(ct)
                    ?? throw HubException.Forbidden("Utente non attivo.");
        var state = protection.CreateProtector(StatePurpose).ToTimeLimitedDataProtector().Protect(me.ToString(), TimeSpan.FromMinutes(10));
        return gmail.AuthorizationUrlFor(redirectUri, state, email, Scopes);
    }

    /// <summary>Return from Google: only the account of the person's own Hub email is accepted; otherwise the token is revoked at once.</summary>
    public async Task CompleteAsync(Guid me, string? state, string? code, string? error, string redirectUri, CancellationToken ct)
    {
        string staffId;
        try
        {
            staffId = protection.CreateProtector(StatePurpose).ToTimeLimitedDataProtector().Unprotect(state ?? "");
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw HubException.Validation("Richiesta di collegamento scaduta o non valida: riprova.");
        }
        if (staffId != me.ToString()) throw HubException.Validation("Richiesta di collegamento non valida: riprova.");
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code)) throw HubException.Validation("Collegamento annullato su Google.");
        var staffEmail = await db.StaffUsers.Where(s => s.Id == me && s.IsActive).Select(s => s.Email).SingleOrDefaultAsync(ct)
                         ?? throw HubException.Forbidden("Utente non attivo.");
        GmailAuthorization granted;
        try
        {
            granted = await gmail.ExchangeCodeAsync(code, redirectUri, ct);
        }
        catch (GmailException ex)
        {
            throw HubException.Validation($"Collegamento non riuscito: {ex.Message}");
        }
        if (!string.Equals(granted.EmailAddress, staffEmail, StringComparison.OrdinalIgnoreCase))
        {
            await gmail.RevokeAsync(granted.RefreshToken, ct);
            throw HubException.Validation($"Hai effettuato l'accesso con {granted.EmailAddress}: collega il tuo account {staffEmail}.");
        }
        var grant = await db.Set<StaffGmailGrant>().SingleOrDefaultAsync(g => g.StaffUserId == me, ct);
        if (grant is null) db.Set<StaffGmailGrant>().Add(grant = StaffGmailGrant.Create(me));
        grant.Granted(granted.EmailAddress.ToLowerInvariant(), Protector().Protect(granted.RefreshToken), string.Join(' ', Scopes), clock.GetUtcNow());
        audit.Record(me, "email.gmail_connected", "StaffGmailGrant", me, null, new { grant.GoogleEmail });
        await db.SaveChangesAsync(ct);
    }

    public async Task<GmailStatus> DisconnectAsync(Guid me, CancellationToken ct)
    {
        var grant = await db.Set<StaffGmailGrant>().SingleOrDefaultAsync(g => g.StaffUserId == me, ct);
        if (grant is not null && TokenOf(grant, evenIfRevoking: true) is { } token)
        {
            await gmail.RevokeAsync(token, ct);
            grant.Revoked(clock.GetUtcNow());
            audit.Record(me, "email.gmail_disconnected", "StaffGmailGrant", me, new { grant.GoogleEmail }, null);
            await db.SaveChangesAsync(ct);
        }
        return await StatusAsync(me, ct);
    }

    public async Task<IReadOnlyList<DirectEmailView>> ListAsync(int? customerId, long? contactId, long? opportunityId, CancellationToken ct)
    {
        if (customerId is null && contactId is null && opportunityId is null) throw HubException.Validation("Indica cliente, contatto o opportunità.");
        var q = db.Set<DirectEmail>().AsNoTracking();
        q = q.Where(e => (customerId != null && e.CustomerId == customerId) || (contactId != null && e.ContactId == contactId)
                         || (opportunityId != null && e.OpportunityId == opportunityId));
        var rows = await q.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(200).ToListAsync(ct);
        var ids = rows.Select(e => e.StaffUserId).Distinct().ToList();
        var names = await db.StaffUsers.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return rows.Select(e => View(e, names.GetValueOrDefault(e.StaffUserId))).ToList();
    }

    /// <summary>Sends now with the person's Gmail; a reply goes in the thread of the last email with the same recipient and subject.</summary>
    public async Task<DirectEmailView> SendAsync(Guid me, NewDirectEmail input, CancellationToken ct)
    {
        var subject = (input.Subject ?? "").Trim();
        var body = (input.Body ?? "").Trim();
        if (subject.Length == 0) throw HubException.Validation("L'oggetto è obbligatorio.");
        if (subject.Length > DirectEmail.MaxSubjectLength) throw HubException.Validation("L'oggetto è troppo lungo.");
        if (body.Length == 0) throw HubException.Validation("Il testo è obbligatorio.");
        if (body.Length > DirectEmail.MaxBodyLength) throw HubException.Validation("Il testo è troppo lungo.");
        string to;
        try
        {
            to = CrmContact.NormalizeEmail(input.To);
        }
        catch (HubException)
        {
            throw HubException.Validation("Indirizzo del destinatario non valido.");
        }

        var (customerId, contactId, opportunityId) = await LinksAsync(input, ct);
        var grant = await db.Set<StaffGmailGrant>().SingleOrDefaultAsync(g => g.StaffUserId == me, ct);
        var token = grant is null ? null : TokenOf(grant, evenIfRevoking: false);
        if (grant is null || token is null) throw HubException.Conflict("Collega prima il tuo account Gmail.");
        var staffName = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleAsync(ct);

        var previous = await db.Set<DirectEmail>().AsNoTracking()
            .Where(e => e.StaffUserId == me && e.ToEmail == to && e.GmailThreadId != null && e.Direction == DirectEmailDirection.Out
                        && (e.Subject == subject || "Re: " + e.Subject == subject))
            .OrderByDescending(e => e.At).FirstOrDefaultAsync(ct);

        var email = DirectEmail.Outgoing(me, customerId, contactId, opportunityId, grant.GoogleEmail, to, subject, body, clock.GetUtcNow());
        db.Set<DirectEmail>().Add(email);
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(staffName, grant.GoogleEmail));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };
        message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId(grant.GoogleEmail.Split('@').Last());
        using var raw = new MemoryStream();
        await message.WriteToAsync(raw, ct);
        try
        {
            var (id, thread) = await gmail.SendInThreadAsync(token, raw.ToArray(), previous?.GmailThreadId, ct);
            email.Sent(id, thread);
        }
        catch (GmailException ex)
        {
            email.SendFailed(ex.Message);
            if (ex.Kind == GmailErrorKind.Unauthorized) grant.Failed("Autorizzazione revocata o scaduta: collega di nuovo Gmail.");
        }
        await db.SaveChangesAsync(ct);
        if (email.Status == DirectEmailStatus.Failed) throw HubException.Unavailable($"Email non inviata: {email.Error}");
        return View(email, staffName);
    }

    /// <summary>
    /// Worker: reads the threads started by the Hub in the last days and keeps the messages not yet known (replies). The mailbox is never
    /// listed: only those thread ids are asked for (D-071).
    /// </summary>
    public async Task<int> CollectRepliesAsync(int windowDays, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddDays(-windowDays);
        var threads = await db.Set<DirectEmail>().AsNoTracking()
            .Where(e => e.GmailThreadId != null && e.At >= since)
            .GroupBy(e => new { e.StaffUserId, e.GmailThreadId })
            .Select(g => new { g.Key.StaffUserId, ThreadId = g.Key.GmailThreadId!, First = g.Min(e => e.Id) })
            .ToListAsync(ct);
        var grants = await db.Set<StaffGmailGrant>().Where(g => g.RefreshTokenProtected != null && g.RevokedAt == null && g.RevokeRequestedAt == null)
            .ToDictionaryAsync(g => g.StaffUserId, ct);
        var added = 0;
        foreach (var t in threads)
        {
            if (!grants.TryGetValue(t.StaffUserId, out var grant) || TokenOf(grant, evenIfRevoking: false) is not { } token) continue;
            try
            {
                var ids = await gmail.GetThreadMessageIdsAsync(token, t.ThreadId, ct);
                var known = (await db.Set<DirectEmail>().Where(e => e.GmailMessageId != null && ids.Contains(e.GmailMessageId)).Select(e => e.GmailMessageId!)
                    .ToListAsync(ct)).ToHashSet();
                var started = await db.Set<DirectEmail>().AsNoTracking().SingleAsync(e => e.Id == t.First, ct);
                foreach (var id in ids.Where(i => !known.Contains(i)))
                {
                    using var stream = new MemoryStream(await gmail.GetRawAsync(token, id, ct));
                    var message = await MimeMessage.LoadAsync(stream, ct);
                    var from = message.From.Mailboxes.FirstOrDefault()?.Address ?? "";
                    var mine = string.Equals(from, grant.GoogleEmail, StringComparison.OrdinalIgnoreCase);
                    db.Set<DirectEmail>().Add(DirectEmail.FromThread(started, mine ? DirectEmailDirection.Out : DirectEmailDirection.In, from,
                        string.Join(", ", message.To.Mailboxes.Select(m => m.Address)), message.Subject ?? "", EmailText.Body(message), id,
                        message.Date == DateTimeOffset.MinValue ? clock.GetUtcNow() : message.Date));
                    added++;
                }
                await db.SaveChangesAsync(ct);
            }
            catch (GmailException ex) when (ex.Kind == GmailErrorKind.Unauthorized)
            {
                grant.Failed("Autorizzazione revocata o scaduta: collega di nuovo Gmail.");
                await db.SaveChangesAsync(ct);
            }
            catch (GmailException ex)
            {
                log.LogWarning("Lettura delle risposte del thread non riuscita: {Error}", ex.Message);
            }
        }
        return added;
    }

    /// <summary>Worker: grants of people who left or were deactivated are revoked at Google and deleted (D-077).</summary>
    public async Task<int> RevokeRequestedAsync(CancellationToken ct)
    {
        var pending = await db.Set<StaffGmailGrant>().Where(g => g.RevokeRequestedAt != null && g.RefreshTokenProtected != null).ToListAsync(ct);
        foreach (var grant in pending)
        {
            if (TokenOf(grant, evenIfRevoking: true) is { } token) await gmail.RevokeAsync(token, ct);
            grant.Revoked(clock.GetUtcNow());
        }
        await db.SaveChangesAsync(ct);
        return pending.Count;
    }

    private async Task<(int? Customer, long? Contact, long? Opportunity)> LinksAsync(NewDirectEmail input, CancellationToken ct)
    {
        long? contactId = input.ContactId;
        int? customerId = input.CustomerId;
        if (input.OpportunityId is { } oid)
        {
            var opportunity = await db.Set<Opportunity>().AsNoTracking().SingleOrDefaultAsync(o => o.Id == oid, ct)
                              ?? throw HubException.Validation("L'opportunità non esiste.");
            contactId ??= opportunity.ContactId;
            if (contactId != opportunity.ContactId) throw HubException.Validation("Il contatto non è quello dell'opportunità.");
        }
        if (contactId is { } cid)
        {
            var contact = await db.Set<CrmContact>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == cid, ct) ?? throw HubException.Validation("Il contatto non esiste.");
            customerId ??= contact.CustomerId;
        }
        if (customerId is { } cust && !await platform.Customers.AnyAsync(c => c.CustomerId == cust, ct)) throw HubException.Validation("Il cliente non esiste.");
        if (customerId is null && contactId is null) throw HubException.Validation("Indica il cliente o il contatto.");
        return (customerId, contactId, input.OpportunityId);
    }

    private string? TokenOf(StaffGmailGrant grant, bool evenIfRevoking)
    {
        if (grant.RefreshTokenProtected is null || grant.RevokedAt is not null || (!evenIfRevoking && grant.RevokeRequestedAt is not null)) return null;
        try
        {
            return Protector().Unprotect(grant.RefreshTokenProtected);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private IDataProtector Protector() => protection.CreateProtector(TokenPurpose);

    private static DirectEmailView View(DirectEmail e, string? staffName) => new(e.Id, e.Direction.ToString(), e.Status.ToString(), e.FromEmail, e.ToEmail,
        e.Subject, e.BodyText, e.At, staffName, e.CustomerId, e.ContactId, e.OpportunityId, e.Error);
}
