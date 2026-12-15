using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Email;

/// <summary>Who receives a campaign. Customers: by tax regime code of the Platform. Leads: by regime of their latest opportunity.</summary>
public sealed record CampaignFilter(IReadOnlyList<string>? RegimeCodes = null, IReadOnlyList<TaxRegime>? LeadRegimes = null, bool IncludeCustomersAmongLeads = false);

public sealed record CampaignInput(string? Name, CampaignKind? Kind, CampaignAudience? Audience, CampaignFilter? Filter, string? Subject, string? Body,
    string? FromName, string? FromEmail);

public sealed record CampaignView(long Id, string Name, CampaignKind Kind, CampaignAudience Audience, CampaignFilter Filter, string Subject, string Body,
    string FromName, string FromEmail, CampaignStatus Status, DateTimeOffset? TestSentAt, string? TestSentTo, int RecipientCount, DateTimeOffset? StartedAt,
    DateTimeOffset? SentAt, DateTimeOffset CreatedAt, string? CreatedBy, string? SentBy, string? LastError, int Version);

public sealed record CampaignRecipientView(string Email, string? Name, string? SkipReason);
public sealed record RecipientPreview(int Count, int Skipped, IReadOnlyList<CampaignRecipientView> First, IReadOnlyDictionary<string, int> SkippedByReason);
public sealed record CampaignStats(int Recipients, int Skipped, int Pending, int Sent, int Delivered, int Opened, int Clicked, int SoftBounces, int HardBounces,
    int Complaints, int Unsubscribed, int Failed);
public sealed record AudienceOptions(IReadOnlyList<RegimeOption> CustomerRegimes, IReadOnlyList<string> Senders, IReadOnlyList<string> TestDomains,
    bool BrevoConfigured);
public sealed record RegimeOption(string Code, int Customers);
public sealed record SuppressionView(string Email, SuppressionReason Reason, SuppressionScope Scope, DateTimeOffset At, string Source);

/// <summary>
/// Bulk email with Brevo (REQ-EML-002…004, SECURITY §13.5). A campaign goes out only after a test to internal addresses and with the
/// confirmation of the exact number of recipients; offers reach only people with a recorded marketing consent; excluded addresses are
/// skipped with their reason. The Worker sends the recipients in batches.
/// </summary>
public sealed class CampaignService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, IBulkEmailSender sender,
    IDataProtectionProvider protection, IOptions<EmailOptions> options, TimeProvider clock, ILogger<CampaignService> log)
{
    public const string EntityType = "EmailCampaign";
    private const string UnsubscribePurpose = "ConsulensHub.Email.Unsubscribe";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private EmailOptions O => options.Value;

    // ---------------------------------------------------------------- campaigns

    public async Task<IReadOnlyList<CampaignView>> ListAsync(CancellationToken ct)
    {
        var rows = await db.Set<EmailCampaign>().AsNoTracking().OrderByDescending(c => c.Id).Take(200).ToListAsync(ct);
        return await ViewsAsync(rows, ct);
    }

    public async Task<CampaignView> GetAsync(long id, CancellationToken ct) => (await ViewsAsync([await LoadAsync(id, ct, tracking: false)], ct))[0];

    public async Task<AudienceOptions> OptionsAsync(CancellationToken ct)
    {
        var active = await platform.Customers.Where(c => !c.IsDisabled).Select(c => c.CustomerId).ToListAsync(ct);
        var regimes = (await platform.TaxProfiles.Where(p => p.TaxRegimeCode != null).Select(p => new { p.CustomerId, p.TaxRegimeCode }).ToListAsync(ct))
            .Where(p => active.Contains(p.CustomerId)).GroupBy(p => p.TaxRegimeCode!).Select(g => new RegimeOption(g.Key, g.Count()))
            .OrderByDescending(r => r.Customers).ToList();
        return new AudienceOptions(regimes, O.AllowedSenders, O.EffectiveTestDomains.ToList(), O.BrevoConfigured);
    }

    public async Task<CampaignView> CreateAsync(Guid me, CampaignInput input, CancellationToken ct)
    {
        var campaign = EmailCampaign.Create(me, clock.GetUtcNow());
        Apply(campaign, input);
        db.Set<EmailCampaign>().Add(campaign);
        await db.SaveChangesAsync(ct);
        audit.Record(me, "campaign.created", EntityType, campaign.Id, after: campaign.AuditView());
        await db.SaveChangesAsync(ct);
        return await GetAsync(campaign.Id, ct);
    }

    public async Task<CampaignView> UpdateAsync(Guid me, long id, int? expectedVersion, CampaignInput input, CancellationToken ct)
    {
        var campaign = await LoadAsync(id, ct);
        VersionCheck.Ensure(campaign, expectedVersion);
        var before = campaign.AuditView();
        Apply(campaign, input);
        audit.Record(me, "campaign.updated", EntityType, id, before, campaign.AuditView());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<RecipientPreview> PreviewAsync(long id, CancellationToken ct)
    {
        var campaign = await LoadAsync(id, ct, tracking: false);
        var all = await RecipientsAsync(campaign, ct);
        var sendable = all.Where(r => r.SkipReason is null).ToList();
        return new RecipientPreview(sendable.Count, all.Count - sendable.Count,
            all.OrderBy(r => r.SkipReason is not null).Take(50).Select(r => new CampaignRecipientView(r.Email, r.FirstName, r.SkipReason)).ToList(),
            all.Where(r => r.SkipReason is not null).GroupBy(r => r.SkipReason!).ToDictionary(g => g.Key, g => g.Count()));
    }

    /// <summary>Test to internal addresses only (domains of the senders, or configured): required before sending, again after any change.</summary>
    public async Task<CampaignView> TestAsync(Guid me, long id, int? expectedVersion, IReadOnlyList<string>? to, CancellationToken ct)
    {
        var campaign = await LoadAsync(id, ct);
        VersionCheck.Ensure(campaign, expectedVersion);
        if (!campaign.IsEditable) throw HubException.Conflict("L'invio è già partito.");
        Ready(campaign);
        var domains = O.EffectiveTestDomains.ToHashSet();
        var addresses = new List<string>();
        foreach (var raw in to ?? [])
        {
            string email;
            try { email = CrmContact.NormalizeEmail(raw); }
            catch (HubException) { throw HubException.Validation($"Indirizzo di prova non valido: {raw}"); }
            if (!domains.Contains(email.Split('@')[1])) throw HubException.Validation($"La prova va solo a indirizzi interni ({string.Join(", ", domains)}).");
            if (!addresses.Contains(email)) addresses.Add(email);
        }
        if (addresses.Count is 0 or > 5) throw HubException.Validation("Indica da 1 a 5 indirizzi interni per la prova.");
        var firstName = await db.StaffUsers.Where(s => s.Id == me).Select(s => s.DisplayName).SingleAsync(ct);
        foreach (var address in addresses)
        {
            try
            {
                await sender.SendAsync(Compose(campaign, address, firstName.Split(' ')[0], test: true), ct);
            }
            catch (BulkEmailException ex)
            {
                throw HubException.Unavailable($"Prova non inviata: {ex.Message}");
            }
        }
        campaign.Tested(string.Join(", ", addresses), clock.GetUtcNow());
        audit.Record(me, "campaign.tested", EntityType, id, null, new { To = campaign.TestSentTo });
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// The real send: refused without a test, or if the number confirmed is not the number of recipients now. The recipients are fixed
    /// here (one row each, excluded ones with their reason); the Worker sends them in batches.
    /// </summary>
    public async Task<CampaignView> SendAsync(Guid me, long id, int? expectedVersion, int? confirmRecipientCount, CancellationToken ct)
    {
        var campaign = await LoadAsync(id, ct);
        VersionCheck.Ensure(campaign, expectedVersion);
        if (campaign.Status != CampaignStatus.Tested) throw HubException.Conflict("Prima dell'invio serve l'invio di prova della versione attuale.");
        if (!O.BrevoConfigured) throw HubException.Unavailable("Brevo non è configurato sul server.");
        Ready(campaign);
        var all = await RecipientsAsync(campaign, ct);
        var count = all.Count(r => r.SkipReason is null);
        if (count == 0) throw HubException.Validation("Nessun destinatario.");
        if (confirmRecipientCount != count)
            throw HubException.Conflict($"I destinatari ora sono {count}: controlla e conferma di nuovo il numero.");
        foreach (var r in all) db.Set<EmailCampaignRecipient>().Add(EmailCampaignRecipient.Create(id, r.Email, r.FirstName, r.CustomerId, r.ContactId, r.SkipReason));
        campaign.StartSending(me, count, clock.GetUtcNow());
        audit.Record(me, "campaign.sent", EntityType, id, null, new { campaign.Kind, campaign.Audience, campaign.FilterJson, Recipients = count, Skipped = all.Count - count });
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<CampaignView> CancelAsync(Guid me, long id, CancellationToken ct)
    {
        var campaign = await LoadAsync(id, ct);
        campaign.Cancel();
        foreach (var r in await db.Set<EmailCampaignRecipient>().Where(r => r.CampaignId == id && r.Status == RecipientStatus.Pending).ToListAsync(ct))
            r.Skip("Invio annullato");
        audit.Record(me, "campaign.cancelled", EntityType, id);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<CampaignStats> StatsAsync(long id, CancellationToken ct)
    {
        await LoadAsync(id, ct, tracking: false);
        var counts = await db.Set<EmailCampaignRecipient>().AsNoTracking().Where(r => r.CampaignId == id).GroupBy(r => r.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        int C(params RecipientStatus[] s) => s.Sum(x => counts.GetValueOrDefault(x));
        // Each step includes the later ones: an opened email was also delivered.
        return new CampaignStats(C(Enum.GetValues<RecipientStatus>().Where(s => s != RecipientStatus.Skipped).ToArray()), C(RecipientStatus.Skipped),
            C(RecipientStatus.Pending),
            C(RecipientStatus.Sent, RecipientStatus.Delivered, RecipientStatus.Opened, RecipientStatus.Clicked, RecipientStatus.SoftBounce, RecipientStatus.HardBounce,
                RecipientStatus.Complaint, RecipientStatus.Unsubscribed),
            C(RecipientStatus.Delivered, RecipientStatus.Opened, RecipientStatus.Clicked, RecipientStatus.Complaint, RecipientStatus.Unsubscribed),
            C(RecipientStatus.Opened, RecipientStatus.Clicked), C(RecipientStatus.Clicked), C(RecipientStatus.SoftBounce), C(RecipientStatus.HardBounce),
            C(RecipientStatus.Complaint), C(RecipientStatus.Unsubscribed), C(RecipientStatus.Failed));
    }

    // ---------------------------------------------------------------- worker

    /// <summary>
    /// One round of the Worker: up to BatchSize pending recipients of the campaigns being sent. An address excluded in the meantime is
    /// skipped; a temporary error stops the round (it resumes at the next), a permanent one marks that recipient as failed.
    /// </summary>
    public async Task<int> SendBatchAsync(CancellationToken ct)
    {
        var sending = await db.Set<EmailCampaign>().Where(c => c.Status == CampaignStatus.Sending).OrderBy(c => c.Id).ToListAsync(ct);
        var sent = 0;
        foreach (var campaign in sending)
        {
            var batch = await db.Set<EmailCampaignRecipient>().Where(r => r.CampaignId == campaign.Id && r.Status == RecipientStatus.Pending)
                .OrderBy(r => r.Email).Take(Math.Max(1, O.BatchSize - sent)).ToListAsync(ct);
            if (batch.Count == 0)
            {
                campaign.Finished(clock.GetUtcNow());
                await db.SaveChangesAsync(ct);
                continue;
            }
            var emails = batch.Select(r => r.Email).ToList();
            var suppressed = await db.Set<EmailSuppression>().AsNoTracking().Where(s => emails.Contains(s.Email)).ToDictionaryAsync(s => s.Email, ct);
            foreach (var r in batch)
            {
                if (suppressed.TryGetValue(r.Email, out var s) && (s.Scope == SuppressionScope.All || campaign.Kind == CampaignKind.Marketing))
                {
                    r.Skip(SkipReasonOf(s));
                    continue;
                }
                try
                {
                    r.Sent(await sender.SendAsync(Compose(campaign, r.Email, r.FirstName, test: false), ct), clock.GetUtcNow());
                    sent++;
                }
                catch (BulkEmailException ex) when (ex.Kind == BulkErrorKind.Permanent)
                {
                    r.Fail(ex.Message);
                }
                catch (BulkEmailException ex)
                {
                    r.Retry();
                    if (r.Attempts >= 8) r.Fail(ex.Message);
                    campaign.Problem(ex.Message);
                    log.LogWarning("Invio della campagna {Id} sospeso: {Error}", campaign.Id, ex.Message);
                    await db.SaveChangesAsync(ct);
                    return sent;
                }
            }
            await db.SaveChangesAsync(ct);
            if (sent >= O.BatchSize) break;
        }
        return sent;
    }

    // ---------------------------------------------------------------- suppressions, unsubscribe, webhook

    public async Task<IReadOnlyList<SuppressionView>> SuppressionsAsync(string? q, CancellationToken ct)
    {
        var query = db.Set<EmailSuppression>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(s => s.Email.Contains(q.Trim().ToLower()));
        return await query.OrderByDescending(s => s.At).Take(200)
            .Select(s => new SuppressionView(s.Email, s.Reason, s.Scope, s.At, s.Source)).ToListAsync(ct);
    }

    public async Task<SuppressionView> SuppressAsync(Guid me, string? email, SuppressionScope scope, CancellationToken ct)
    {
        string clean;
        try { clean = CrmContact.NormalizeEmail(email); }
        catch (HubException) { throw HubException.Validation("Indirizzo email non valido."); }
        await SuppressCoreAsync(clean, SuppressionReason.Manual, scope, "Manuale", ct);
        audit.Record(me, "email.suppression_added", "EmailSuppression", clean, null, new { Email = clean, scope });
        await db.SaveChangesAsync(ct);
        var s = await db.Set<EmailSuppression>().AsNoTracking().SingleAsync(x => x.Email == clean, ct);
        return new SuppressionView(s.Email, s.Reason, s.Scope, s.At, s.Source);
    }

    public async Task RemoveSuppressionAsync(Guid me, string email, CancellationToken ct)
    {
        var clean = email.Trim().ToLowerInvariant();
        var s = await db.Set<EmailSuppression>().SingleOrDefaultAsync(x => x.Email == clean, ct) ?? throw HubException.NotFound("Esclusione");
        if (s.Reason == SuppressionReason.Unsubscribed)
            throw HubException.Conflict("Chi ha annullato l'iscrizione torna a ricevere offerte solo dando di nuovo il consenso.");
        db.Set<EmailSuppression>().Remove(s);
        audit.Record(me, "email.suppression_removed", "EmailSuppression", s.Email, new { s.Email, s.Reason, s.Scope }, null);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Signed token of one address for the unsubscribe link: no personal data readable in the address.</summary>
    public string UnsubscribeToken(string email) =>
        Base64Url(protection.CreateProtector(UnsubscribePurpose).Protect(Encoding.UTF8.GetBytes(email)));

    public string? UnsubscribeUrl(string email) =>
        string.IsNullOrWhiteSpace(O.PublicBaseUrl) ? null : $"{O.PublicBaseUrl.TrimEnd('/')}/u/{UnsubscribeToken(email)}";

    /// <summary>The address of a token, or null if the token is not valid.</summary>
    public string? EmailOfToken(string token)
    {
        try
        {
            return Encoding.UTF8.GetString(protection.CreateProtector(UnsubscribePurpose).Unprotect(FromBase64Url(token)));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Unsubscribe from offers (one click, D-056): excluded from marketing, consent of the contacts withdrawn. Idempotent.</summary>
    public async Task<bool> UnsubscribeAsync(string token, string source, CancellationToken ct)
    {
        if (EmailOfToken(token) is not { } email) return false;
        await UnsubscribedAsync(email, source, ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public bool WebhookEnabled => !string.IsNullOrWhiteSpace(O.BrevoWebhookSecret);

    public bool WebhookAllowed(string? secret, string? ip)
    {
        if (!WebhookEnabled || secret is null) return false;
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(O.BrevoWebhookSecret!));
        return ok && (O.BrevoWebhookIps.Count == 0 || (ip is not null && O.BrevoWebhookIps.Contains(ip)));
    }

    /// <summary>An outcome from Brevo (REQ-EML-004), applied once. Bounces and complaints exclude the address from everything, unsubscribing from offers.</summary>
    public async Task HandleWebhookAsync(string payload, CancellationToken ct)
    {
        BrevoEvent? e;
        try { e = JsonSerializer.Deserialize<BrevoEvent>(payload, Json); }
        catch (JsonException) { throw HubException.Validation("Evento non leggibile."); }
        if (e?.Event is null) throw HubException.Validation("Evento senza tipo.");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{e.Event}|{e.MessageId}|{e.Email}|{e.TsEvent}|{e.Date}")));
        if (await db.Set<BrevoWebhookEvent>().AnyAsync(x => x.Id == key, ct)) return;
        var email = e.Email?.Trim().ToLowerInvariant();
        var row = BrevoWebhookEvent.Create(key, e.Event, email, e.MessageId, payload, clock.GetUtcNow());
        db.Set<BrevoWebhookEvent>().Add(row);
        var at = e.TsEvent is { } ts ? DateTimeOffset.FromUnixTimeSeconds(ts) : clock.GetUtcNow();
        RecipientStatus? outcome = e.Event.ToLowerInvariant() switch
        {
            "delivered" => RecipientStatus.Delivered,
            "opened" or "unique_opened" or "proxy_open" or "unique_proxy_open" => RecipientStatus.Opened,
            "click" => RecipientStatus.Clicked,
            "soft_bounce" or "deferred" => RecipientStatus.SoftBounce,
            "hard_bounce" => RecipientStatus.HardBounce,
            "spam" or "complaint" => RecipientStatus.Complaint,
            "unsubscribed" => RecipientStatus.Unsubscribed,
            "blocked" or "invalid_email" or "error" => RecipientStatus.Failed,
            _ => null,
        };
        if (outcome is { } o)
        {
            var recipient = e.MessageId is { } mid ? await db.Set<EmailCampaignRecipient>().SingleOrDefaultAsync(r => r.BrevoMessageId == mid, ct) : null;
            recipient?.Event(o, at);
            if (email is not null)
            {
                if (o == RecipientStatus.HardBounce) await SuppressCoreAsync(email, SuppressionReason.HardBounce, SuppressionScope.All, "Brevo", ct);
                if (o == RecipientStatus.Complaint) await SuppressCoreAsync(email, SuppressionReason.Complaint, SuppressionScope.All, "Brevo", ct);
                if (o == RecipientStatus.Unsubscribed) await UnsubscribedAsync(email, "Brevo", ct);
            }
        }
        row.Done();
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task UnsubscribedAsync(string email, string source, CancellationToken ct)
    {
        await SuppressCoreAsync(email, SuppressionReason.Unsubscribed, SuppressionScope.Marketing, source, ct);
        foreach (var contact in await db.Set<CrmContact>().Where(c => c.Email == email && c.MarketingConsent).ToListAsync(ct))
        {
            var before = contact.AuditView();
            contact.SetConsent(false, source, clock.GetUtcNow());
            audit.Record(null, "crm.consent_withdrawn", "CrmContact", contact.Id, before, contact.AuditView());
        }
    }

    private async Task SuppressCoreAsync(string email, SuppressionReason reason, SuppressionScope scope, string source, CancellationToken ct)
    {
        var existing = await db.Set<EmailSuppression>().SingleOrDefaultAsync(s => s.Email == email, ct)
                       ?? db.Set<EmailSuppression>().Local.SingleOrDefault(s => s.Email == email);
        if (existing is null) db.Set<EmailSuppression>().Add(EmailSuppression.Create(email, reason, scope, source, clock.GetUtcNow()));
        else existing.Widen(reason, scope, source, clock.GetUtcNow());
    }

    private sealed record Candidate(string Email, string? FirstName, int? CustomerId, long? ContactId, string? SkipReason);

    /// <summary>Every address the campaign would reach, once each, with the reason it is skipped (excluded, no consent).</summary>
    private async Task<List<Candidate>> RecipientsAsync(EmailCampaign campaign, CancellationToken ct)
    {
        var filter = FilterOf(campaign);
        var people = new Dictionary<string, (string? FirstName, int? CustomerId, long? ContactId)>();
        if (campaign.Audience == CampaignAudience.Customers)
        {
            var customers = await platform.Customers.Where(c => !c.IsDisabled && c.Email != "")
                .Select(c => new { c.CustomerId, c.Email, c.FirstName }).ToListAsync(ct);
            if (filter.RegimeCodes is { Count: > 0 } codes)
            {
                var allowed = (await platform.TaxProfiles.Where(p => p.TaxRegimeCode != null && codes.Contains(p.TaxRegimeCode)).Select(p => p.CustomerId)
                    .ToListAsync(ct)).ToHashSet();
                customers = customers.Where(c => allowed.Contains(c.CustomerId)).ToList();
            }
            foreach (var c in customers)
            {
                var email = c.Email.Trim().ToLowerInvariant();
                if (email.Contains('@')) people.TryAdd(email, (c.FirstName, c.CustomerId, null));
            }
        }
        else
        {
            var contacts = db.Set<CrmContact>().AsNoTracking();
            if (!filter.IncludeCustomersAmongLeads) contacts = contacts.Where(c => c.CustomerId == null);
            var list = await contacts.Select(c => new { c.Id, c.Email, c.FirstName, c.CustomerId }).ToListAsync(ct);
            if (filter.LeadRegimes is { Count: > 0 } regimes)
            {
                var latest = (await db.Set<Opportunity>().AsNoTracking().Select(o => new { o.Id, o.ContactId, o.TaxRegime }).ToListAsync(ct))
                    .GroupBy(o => o.ContactId).Select(g => g.MaxBy(o => o.Id)!).ToList();
                var ok = latest.Where(l => l.TaxRegime is { } r && regimes.Contains(r)).Select(l => l.ContactId).ToHashSet();
                list = list.Where(c => ok.Contains(c.Id)).ToList();
            }
            foreach (var c in list) people.TryAdd(c.Email, (c.FirstName, c.CustomerId, c.Id));
        }

        var emails = people.Keys.ToList();
        var suppressed = (await db.Set<EmailSuppression>().AsNoTracking().ToListAsync(ct)).Where(s => people.ContainsKey(s.Email)).ToDictionary(s => s.Email);
        var consenting = campaign.Kind == CampaignKind.Marketing
            ? (await db.Set<CrmContact>().AsNoTracking().Where(c => c.MarketingConsent && c.UnsubscribedAt == null).Select(c => c.Email).ToListAsync(ct)).ToHashSet()
            : [];
        return emails.Select(email =>
        {
            var p = people[email];
            string? skip = null;
            if (suppressed.TryGetValue(email, out var s) && (s.Scope == SuppressionScope.All || campaign.Kind == CampaignKind.Marketing)) skip = SkipReasonOf(s);
            else if (campaign.Kind == CampaignKind.Marketing && !consenting.Contains(email)) skip = "Senza consenso marketing";
            return new Candidate(email, p.FirstName, p.CustomerId, p.ContactId, skip);
        }).OrderBy(c => c.Email).ToList();
    }

    private static string SkipReasonOf(EmailSuppression s) => s.Reason switch
    {
        SuppressionReason.Unsubscribed => "Iscrizione annullata",
        SuppressionReason.HardBounce => "Indirizzo inesistente",
        SuppressionReason.Complaint => "Segnalata come spam",
        _ => "Escluso a mano",
    };

    private BulkEmail Compose(EmailCampaign c, string to, string? firstName, bool test)
    {
        var unsubscribe = c.Kind == CampaignKind.Marketing ? UnsubscribeUrl(to) : null;
        var text = CampaignText.Personal(c.BodyText, firstName);
        return new BulkEmail(c.FromName, c.FromEmail, to, firstName, (test ? "[PROVA] " : "") + CampaignText.Personal(c.Subject, firstName),
            CampaignText.Html(text, unsubscribe), CampaignText.PlainText(text, unsubscribe), unsubscribe, $"hub-campaign-{c.Id}");
    }

    /// <summary>What must be true before a test or a send.</summary>
    private void Ready(EmailCampaign c)
    {
        if (string.IsNullOrWhiteSpace(c.Subject) || string.IsNullOrWhiteSpace(c.BodyText)) throw HubException.Validation("Oggetto e testo sono obbligatori.");
        if (!O.AllowedSenders.Contains(c.FromEmail, StringComparer.OrdinalIgnoreCase)) throw HubException.Validation("Il mittente non è tra quelli ammessi.");
        if (c.Kind == CampaignKind.Marketing && string.IsNullOrWhiteSpace(O.PublicBaseUrl))
            throw HubException.Unavailable("Manca l'indirizzo pubblico del Hub per il link di disiscrizione (Modules:Email:PublicBaseUrl).");
    }

    private void Apply(EmailCampaign c, CampaignInput i)
    {
        var name = (i.Name ?? c.Name).Trim();
        if (name.Length is 0 or > 200) throw HubException.Validation("Il nome dell'invio è obbligatorio (massimo 200 caratteri).");
        var subject = (i.Subject ?? c.Subject).Trim();
        if (subject.Length > 300) throw HubException.Validation("L'oggetto è troppo lungo.");
        var body = i.Body ?? c.BodyText;
        if (body.Length > EmailCampaign.MaxBodyLength) throw HubException.Validation("Il testo è troppo lungo.");
        var fromEmail = (i.FromEmail ?? c.FromEmail).Trim().ToLowerInvariant();
        if (fromEmail.Length == 0) fromEmail = O.AllowedSenders.FirstOrDefault()?.ToLowerInvariant() ?? "";
        if (fromEmail.Length > 0 && !O.AllowedSenders.Contains(fromEmail, StringComparer.OrdinalIgnoreCase))
            throw HubException.Validation("Il mittente non è tra quelli ammessi.");
        var fromName = (i.FromName ?? c.FromName).Trim();
        if (fromName.Length == 0) fromName = "Consulens";
        if (fromName.Length > 100) throw HubException.Validation("Il nome del mittente è troppo lungo.");
        var filter = i.Filter ?? FilterOf(c);
        if (filter.RegimeCodes?.Count > 50) throw HubException.Validation("Troppi regimi nel filtro.");
        var json = JsonSerializer.Serialize(filter, Json);
        if (json.Length > 4000) throw HubException.Validation("Filtro troppo lungo.");
        c.Edit(name, i.Kind ?? c.Kind, i.Audience ?? c.Audience, json, subject, body, fromName, fromEmail);
    }

    private static CampaignFilter FilterOf(EmailCampaign c)
    {
        try { return JsonSerializer.Deserialize<CampaignFilter>(c.FilterJson, Json) ?? new CampaignFilter(); }
        catch (JsonException) { return new CampaignFilter(); }
    }

    private async Task<EmailCampaign> LoadAsync(long id, CancellationToken ct, bool tracking = true)
    {
        var set = tracking ? db.Set<EmailCampaign>() : db.Set<EmailCampaign>().AsNoTracking();
        return await set.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Invio");
    }

    private async Task<List<CampaignView>> ViewsAsync(IReadOnlyList<EmailCampaign> rows, CancellationToken ct)
    {
        var ids = rows.SelectMany(c => new[] { c.CreatedByStaffUserId, c.SentByStaffUserId ?? Guid.Empty }).Distinct().ToList();
        var names = await db.StaffUsers.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return rows.Select(c => new CampaignView(c.Id, c.Name, c.Kind, c.Audience, FilterOf(c), c.Subject, c.BodyText, c.FromName, c.FromEmail, c.Status,
            c.TestSentAt, c.TestSentTo, c.RecipientCount, c.StartedAt, c.SentAt, c.CreatedAt, names.GetValueOrDefault(c.CreatedByStaffUserId),
            c.SentByStaffUserId is { } s ? names.GetValueOrDefault(s) : null, c.LastError, c.Version)).ToList();
    }

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    private sealed record BrevoEvent(
        string? Event,
        string? Email,
        [property: System.Text.Json.Serialization.JsonPropertyName("message-id")] string? MessageId,
        [property: System.Text.Json.Serialization.JsonPropertyName("ts_event")] long? TsEvent,
        string? Date);
}
