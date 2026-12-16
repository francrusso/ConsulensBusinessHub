using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Email;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.ActiveCampaign;

public enum AcWebhookOutcome { Applied, Ignored }

/// <summary>
/// Unsubscribes and bounces from ActiveCampaign (REQ-AUT-007, SECURITY §14.5): an unsubscribe withdraws the marketing consent of the sales contact
/// and excludes the address from marketing emails; a hard bounce excludes it from every bulk email. Applying the same event twice changes nothing.
/// </summary>
public sealed class AcWebhookService(HubDbContext db, AuditTrail audit, TimeProvider clock)
{
    public async Task<AcWebhookOutcome> ApplyAsync(string? type, string? email, string? bounceType, CancellationToken ct)
    {
        var clean = email?.Trim().ToLowerInvariant();
        if (clean is not { Length: > 3 } || !clean.Contains('@') || clean.Length > 320) return AcWebhookOutcome.Ignored;
        var now = clock.GetUtcNow();
        switch (type?.Trim().ToLowerInvariant())
        {
            case "unsubscribe":
                foreach (var contact in await db.Set<CrmContact>().Where(c => c.Email == clean).ToListAsync(ct))
                {
                    if (!contact.MarketingConsent && contact.UnsubscribedAt is not null) continue;
                    var before = contact.AuditView();
                    contact.UnsubscribedInAc(now);
                    audit.Record(null, "crm.contact_unsubscribed_ac", "CrmContact", contact.Id, before, contact.AuditView());
                }
                await SuppressAsync(clean, SuppressionReason.Unsubscribed, SuppressionScope.Marketing, now, ct);
                break;
            case "bounce" when bounceType?.Trim().ToLowerInvariant() is "hard" or "hard bounce" or "hardbounce":
                await SuppressAsync(clean, SuppressionReason.HardBounce, SuppressionScope.All, now, ct);
                break;
            default:
                return AcWebhookOutcome.Ignored;
        }
        await db.SaveChangesAsync(ct);
        return AcWebhookOutcome.Applied;
    }

    private async Task SuppressAsync(string email, SuppressionReason reason, SuppressionScope scope, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Set<EmailSuppression>().SingleOrDefaultAsync(s => s.Email == email, ct);
        if (existing is null) db.Set<EmailSuppression>().Add(EmailSuppression.Create(email, reason, scope, "ActiveCampaign", now));
        else existing.Widen(reason, scope, "ActiveCampaign", now);
    }
}
