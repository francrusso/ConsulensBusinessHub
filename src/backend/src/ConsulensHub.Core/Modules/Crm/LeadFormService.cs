using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Crm;

/// <summary>Configuration of the sales module (section <c>Modules:Crm</c>). The salt is a secret: from the server configuration, never in the code.</summary>
public sealed class CrmOptions
{
    public const string SectionName = "Modules:Crm";
    /// <summary>Origins of the website allowed to post the lead form, e.g. https://www.consulens.it.</summary>
    public string[] LeadFormAllowedOrigins { get; set; } = [];
    /// <summary>Salt of the IP fingerprint (SECURITY §13.3). Without it the public form is off.</summary>
    public string? IpHashSalt { get; set; }
    public int MinFillSeconds { get; set; } = 3;
    public int MaxPerIpPerDay { get; set; } = 50;
}

public sealed record LeadFormInput(string? FormKey, string? Email, string? FirstName, string? LastName, string? Phone, TaxRegime? TaxRegime,
    string? Message, bool MarketingConsent, string? ConsentText, string? UtmSource, string? UtmCampaign, string? UtmAdSet, string? UtmAd,
    string? Website, int? FillMs);

/// <summary>
/// The website lead form (API_SPECIFICATION: public leads, SECURITY §13.3). Always "accepted" to the caller, whatever happens, so the answer never
/// reveals whether an email is known. Spam (honeypot filled, sent too fast, too many from one IP) is recorded and dropped silently.
/// The same email with an opportunity opened in the last 30 days becomes a note on it instead of a duplicate.
/// </summary>
public sealed class LeadFormService(HubDbContext db, CrmService crm, AuditTrail audit, IOptions<CrmOptions> options, TimeProvider clock,
    ILogger<LeadFormService> logger)
{
    public static readonly TimeSpan MergeWindow = TimeSpan.FromDays(30);
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private static readonly string[] MetaSources = ["facebook", "fb", "instagram", "ig", "meta"];

    public bool Enabled => !string.IsNullOrWhiteSpace(options.Value.IpHashSalt);

    public bool IsAllowedOrigin(string? origin) =>
        !string.IsNullOrWhiteSpace(origin) && options.Value.LeadFormAllowedOrigins.Any(o => string.Equals(o.TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));

    public async Task<FormOutcome> SubmitAsync(LeadFormInput input, string? ip, CancellationToken ct)
    {
        if (!Enabled) throw HubException.NotFound("Modulo");
        var now = clock.GetUtcNow();
        var ipHash = Fingerprint(ip ?? "");
        var formKey = CrmContact.Clean(input.FormKey, 60) ?? "sito";
        // What is stored of the submission: never the IP, never the honeypot.
        var payload = JsonSerializer.Serialize(input with { Website = null });

        var outcome = await ClassifyAsync(input, ipHash, now, ct);
        long? opportunityId = null;
        if (outcome is null)
        {
            try { (outcome, opportunityId) = await AcceptAsync(input, formKey, now, ct); }
            catch (HubException ex) when (ex.Kind == HubErrorKind.Validation)
            {
                outcome = FormOutcome.Rejected;
                logger.LogInformation("Lead form {Form} rejected: {Reason}", formKey, ex.Message);
            }
        }
        db.ChangeTracker.Clear(); // a rejected submission leaves nothing half-made behind
        db.Set<CrmFormSubmission>().Add(CrmFormSubmission.Create(formKey, ipHash, payload, outcome.Value, opportunityId, now));
        await db.SaveChangesAsync(ct);
        return outcome.Value;
    }

    /// <summary>Removes submissions older than 90 days (SECURITY §13.3). Returns how many.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var before = clock.GetUtcNow() - Retention;
        var old = await db.Set<CrmFormSubmission>().Where(s => s.ReceivedAt < before).Take(5000).ToListAsync(ct);
        db.Set<CrmFormSubmission>().RemoveRange(old);
        await db.SaveChangesAsync(ct);
        return old.Count;
    }

    private async Task<FormOutcome?> ClassifyAsync(LeadFormInput input, string ipHash, DateTimeOffset now, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(input.Website)) return FormOutcome.Spam;
        if (input.FillMs is not { } ms || ms < options.Value.MinFillSeconds * 1000) return FormOutcome.Spam;
        var dayAgo = now.AddDays(-1);
        if (await db.Set<CrmFormSubmission>().CountAsync(s => s.IpHash == ipHash && s.ReceivedAt >= dayAgo, ct) >= options.Value.MaxPerIpPerDay)
            return FormOutcome.Spam;
        return null;
    }

    private async Task<(FormOutcome, long?)> AcceptAsync(LeadFormInput input, string formKey, DateTimeOffset now, CancellationToken ct)
    {
        var email = CrmContact.NormalizeEmail(input.Email);
        var consentSource = input.MarketingConsent ? $"Modulo del sito \"{formKey}\": {CrmContact.Clean(input.ConsentText, 150) ?? "consenso marketing"}" : null;
        var since = now - MergeWindow;
        var recent = await db.Set<Opportunity>().Include(o => o.Contact)
            .Where(o => o.Contact!.Email == email && o.ClosedAt == null && o.OpenedAt >= since).OrderByDescending(o => o.OpenedAt).FirstOrDefaultAsync(ct);
        if (recent is not null)
        {
            var text = $"Nuova richiesta dal modulo \"{formKey}\"" + (CrmContact.Clean(input.Message, 3000) is { } m ? $":\n{m}" : ".");
            db.Set<CrmNote>().Add(CrmNote.Create(recent.ContactId, recent.Id, null, text, CrmNoteSource.WebsiteForm, now));
            recent.Contact!.Complete(input.FirstName, input.LastName, input.Phone, now);
            if (input.MarketingConsent) recent.Contact.SetConsent(true, consentSource, now);
            recent.Touched(now);
            db.Set<OpportunityEvent>().Add(OpportunityEvent.For(recent, OpportunityEventKind.Merged, null, null, null, $"Nuova richiesta dal modulo \"{formKey}\"", now));
            audit.Record(null, "opportunity.form_merged", CrmService.EntityType, recent.Id, after: new { formKey });
            await db.SaveChangesAsync(ct);
            return (FormOutcome.Merged, recent.Id);
        }
        var channel = MetaSources.Contains(input.UtmSource?.Trim().ToLowerInvariant()) ? LeadChannel.MetaAds : LeadChannel.WebsiteForm;
        var created = await crm.CreateAsync(null, new NewOpportunity(email, input.FirstName, input.LastName, input.Phone, input.TaxRegime,
            new LeadSource(channel, input.UtmCampaign, input.UtmAdSet, input.UtmAd, formKey), null, null, CrmContact.Clean(input.Message, 3000),
            input.MarketingConsent ? true : null, consentSource), ct);
        return (FormOutcome.Created, created.Opportunity.Id);
    }

    private string Fingerprint(string ip)
    {
        var bytes = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.IpHashSalt ?? ""), Encoding.UTF8.GetBytes(ip));
        return Convert.ToHexString(bytes);
    }
}
