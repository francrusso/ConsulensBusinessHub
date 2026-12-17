using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Email;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.ActiveCampaign;

public sealed record AcSendResult(int Sent, int Retrying, int GaveUp);

/// <summary>
/// Sends the queued calls (B.17, REQ-AUT-006): in order for each email (the contact first), with retries. Marketing commands are checked again
/// against the consent at the moment of sending (SECURITY §14.4): a consent withdrawn meanwhile stops them.
/// </summary>
public sealed class AcCommandSender(HubDbContext db, IActiveCampaignClient client, Microsoft.Extensions.Options.IOptions<ActiveCampaignOptions> options,
    TimeProvider clock, ILogger<AcCommandSender> log)
{
    public const int Batch = 40;

    public bool IsConfigured => client.IsConfigured && options.Value.SendCommands;

    public async Task<AcSendResult> SendDueAsync(CancellationToken ct)
    {
        if (!IsConfigured) return new(0, 0, 0);
        var now = clock.GetUtcNow();
        var due = await db.Set<AcCommand>().Where(c => c.DoneAt == null && c.NextAttemptAt <= now).OrderBy(c => c.Id).Take(Batch).ToListAsync(ct);
        if (due.Count == 0) return new(0, 0, 0);
        var emails = due.Select(c => c.Email).Distinct().ToList();
        // The oldest open command of each email goes first: a later one waits while an earlier one waits for its retry.
        var oldest = await db.Set<AcCommand>().Where(c => c.DoneAt == null && emails.Contains(c.Email))
            .GroupBy(c => c.Email).Select(g => new { g.Key, Id = g.Min(c => c.Id) }).ToDictionaryAsync(x => x.Key, x => x.Id, ct);
        var blocked = new HashSet<string>();
        int sent = 0, retrying = 0, gaveUp = 0;
        for (var i = 0; i < due.Count; i++)
        {
            var cmd = due[i];
            if (blocked.Contains(cmd.Email)) continue;
            if (oldest[cmd.Email] != cmd.Id) { blocked.Add(cmd.Email); continue; }
            var finished = await SendOneAsync(cmd, ct);
            await db.SaveChangesAsync(ct);
            if (!finished) { retrying++; blocked.Add(cmd.Email); continue; }
            if (cmd.GaveUp) gaveUp++; else sent++;
            var next = due.Skip(i + 1).FirstOrDefault(c => c.Email == cmd.Email);
            if (next is null) oldest.Remove(cmd.Email); else oldest[cmd.Email] = next.Id;
            if (next is null) blocked.Add(cmd.Email); // later ones are not in this batch
        }
        return new(sent, retrying, gaveUp);
    }

    /// <summary>True when the command is finished (sent, skipped or given up); false when it waits for a retry.</summary>
    private async Task<bool> SendOneAsync(AcCommand cmd, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        try
        {
            if (cmd.Marketing && cmd.Kind != AcCommandKind.UpsertContact && !await HasMarketingConsentAsync(cmd.Email, ct))
            {
                cmd.Failed("Non inviato: la persona non ha più il consenso marketing", permanent: true, now);
                return true;
            }
            switch (cmd.Kind)
            {
                case AcCommandKind.UpsertContact:
                    await UpsertAsync(cmd, ct);
                    break;
                case AcCommandKind.SetField:
                    await client.SetFieldAsync(cmd.Email, cmd.Target!, cmd.Value ?? "", ct);
                    break;
                case AcCommandKind.AddTag:
                    await client.AddTagAsync(await ContactIdAsync(cmd.Email, ct), cmd.Target!, ct);
                    break;
                case AcCommandKind.RemoveTag:
                    if (await ExistingContactIdAsync(cmd.Email, ct) is { } removeFrom) await client.RemoveTagAsync(removeFrom, cmd.Target!, ct);
                    break;
                case AcCommandKind.AddToList:
                    await client.SetListStatusAsync(await ContactIdAsync(cmd.Email, ct), cmd.Target!, true, ct);
                    break;
                case AcCommandKind.RemoveFromList:
                    if (await ExistingContactIdAsync(cmd.Email, ct) is { } unlist) await client.SetListStatusAsync(unlist, cmd.Target!, false, ct);
                    break;
                case AcCommandKind.AddToAutomation:
                    await client.AddToAutomationAsync(await ContactIdAsync(cmd.Email, ct), cmd.Target!, ct);
                    break;
            }
            cmd.Done(clock.GetUtcNow());
            return true;
        }
        catch (Exception ex) when (ex is AcApiException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var permanent = ex is AcApiException { Permanent: true };
            var retry = cmd.Failed(ex.Message, permanent, clock.GetUtcNow());
            if (!retry) log.LogWarning("ActiveCampaign command {Id} ({Kind}) given up: {Error}", cmd.Id, cmd.Kind, cmd.Error);
            return !retry;
        }
    }

    private async Task UpsertAsync(AcCommand cmd, CancellationToken ct)
    {
        var data = cmd.Value is { Length: > 0 } v ? JsonSerializer.Deserialize<AcContactData>(v) : null;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{cmd.Email}|{data?.FirstName}|{data?.LastName}|{data?.Phone}")));
        var link = await db.Set<AcContact>().SingleOrDefaultAsync(c => c.Email == cmd.Email, ct);
        if (link?.LastPushedHash == hash) return; // nothing changed since the last time
        var id = await client.SyncContactAsync(cmd.Email, data, ct);
        if (link is null) db.Set<AcContact>().Add(link = AcContact.Create(cmd.Email, id));
        link.Pushed(id, hash, clock.GetUtcNow());
    }

    /// <summary>The AC contact: the known link, otherwise created with the email only.</summary>
    private async Task<long> ContactIdAsync(string email, CancellationToken ct)
    {
        if (await KnownContactIdAsync(email, ct) is { } known) return known;
        var id = await client.SyncContactAsync(email, null, ct);
        db.Set<AcContact>().Add(AcContact.Create(email, id));
        return id;
    }

    /// <summary>For removals: a contact that is not in AC has nothing to remove, so it is not created.</summary>
    private async Task<long?> ExistingContactIdAsync(string email, CancellationToken ct)
    {
        if (await KnownContactIdAsync(email, ct) is { } known) return known;
        if (await client.FindContactAsync(email, ct) is not { } found) return null;
        db.Set<AcContact>().Add(AcContact.Create(email, found));
        return found;
    }

    private async Task<long?> KnownContactIdAsync(string email, CancellationToken ct) =>
        await db.Set<AcContact>().Where(c => c.Email == email).Select(c => (long?)c.AcContactId).SingleOrDefaultAsync(ct)
        ?? db.Set<AcContact>().Local.Where(c => c.Email == email).Select(c => (long?)c.AcContactId).SingleOrDefault();

    /// <summary>Consent recorded on the sales contact, not withdrawn, and the address not excluded.</summary>
    internal async Task<bool> HasMarketingConsentAsync(string email, CancellationToken ct) =>
        await db.Set<CrmContact>().AnyAsync(c => c.Email == email && c.MarketingConsent && c.UnsubscribedAt == null, ct)
        && !await db.Set<EmailSuppression>().AnyAsync(s => s.Email == email, ct);
}
