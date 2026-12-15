using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support.Email;

public sealed record MailboxView(Guid Id, string Address, string DisplayName, bool IsActive, bool IsDefault, bool IsAuthorized,
    DateTimeOffset? AuthorizedAt, string? AuthorizedBy, DateTimeOffset? LastSyncAt, string? LastError, int Version);

/// <summary>
/// Mailboxes used for tickets (D-097, D-100, SECURITY §11.6). Only a Super Administrator adds, changes, authorizes or
/// disconnects them; every change is audited. The Google token is encrypted with Data Protection and never shown.
/// </summary>
public sealed class MailboxService(HubDbContext db, AuditTrail audit, NotificationService notifications, IGmailClient gmail,
    IDataProtectionProvider protection, IOptions<SupportEmailOptions> options, TimeProvider clock)
{
    private const string TokenPurpose = "ConsulensHub.Support.MailboxToken";
    private const string StatePurpose = "ConsulensHub.Support.MailboxAuthorization";

    public bool IsConfigured => options.Value.IsConfigured;

    public async Task<IReadOnlyList<MailboxView>> ListAsync(CancellationToken ct)
    {
        var rows = await db.Set<SupportMailbox>().AsNoTracking().OrderByDescending(m => m.IsDefault).ThenBy(m => m.Address).ToListAsync(ct);
        var by = rows.Select(m => m.AuthorizedByStaffUserId).OfType<Guid>().ToHashSet();
        var names = by.Count == 0 ? [] : await db.StaffUsers.Where(s => by.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return rows.Select(m => View(m, m.AuthorizedByStaffUserId is { } s ? names.GetValueOrDefault(s) : null)).ToList();
    }

    public async Task<MailboxView> CreateAsync(Guid me, string? address, string? displayName, CancellationToken ct)
    {
        await EnsureSuperAdminAsync(me, ct);
        var clean = WidgetService.NormalizeEmail(address) ?? throw HubException.Validation("Indirizzo email non valido.");
        if (await db.Set<SupportMailbox>().AnyAsync(m => m.Address == clean, ct)) throw HubException.Conflict("Questa casella è già collegata.");
        var first = !await db.Set<SupportMailbox>().AnyAsync(ct);
        var mailbox = SupportMailbox.Create(clean, displayName ?? "", first, clock.GetUtcNow());
        db.Set<SupportMailbox>().Add(mailbox);
        audit.Record(me, "support.mailbox_created", "SupportMailbox", mailbox.Id, null, new { mailbox.Address, mailbox.DisplayName, mailbox.IsDefault });
        await db.SaveChangesAsync(ct);
        return View(mailbox, null);
    }

    public async Task<MailboxView> UpdateAsync(Guid me, Guid id, int? expectedVersion, string? displayName, bool? isActive, bool? isDefault,
        CancellationToken ct)
    {
        await EnsureSuperAdminAsync(me, ct);
        var mailbox = await LoadAsync(id, ct);
        VersionCheck.Ensure(mailbox, expectedVersion);
        var before = new { mailbox.DisplayName, mailbox.IsActive, mailbox.IsDefault };
        mailbox.Update(displayName, isActive);
        if (isDefault == true)
        {
            foreach (var other in await db.Set<SupportMailbox>().Where(m => m.IsDefault && m.Id != id).ToListAsync(ct)) other.SetDefault(false);
            mailbox.SetDefault(true);
        }
        else if (isDefault == false)
        {
            mailbox.SetDefault(false);
        }
        audit.Record(me, "support.mailbox_changed", "SupportMailbox", id, before, new { mailbox.DisplayName, mailbox.IsActive, mailbox.IsDefault });
        await db.SaveChangesAsync(ct);
        return await ViewAsync(mailbox, ct);
    }

    /// <summary>Address of the Google consent page for this mailbox. The state is signed, tied to who asked and valid 10 minutes.</summary>
    public async Task<string> AuthorizationUrlAsync(Guid me, Guid id, string redirectUri, CancellationToken ct)
    {
        await EnsureSuperAdminAsync(me, ct);
        if (!options.Value.IsConfigured) throw HubException.Conflict("Il client Google per le caselle non è configurato sul server.");
        var mailbox = await LoadAsync(id, ct);
        var state = protection.CreateProtector(StatePurpose).ToTimeLimitedDataProtector()
            .Protect(JsonSerializer.Serialize(new AuthorizationState(mailbox.Id, me)), TimeSpan.FromMinutes(10));
        return gmail.AuthorizationUrl(redirectUri, state, mailbox.Address);
    }

    /// <summary>
    /// Return from Google. Refused if the state is not valid or not of this person, or if the account used is not the mailbox's own:
    /// in that case the token just received is revoked at once.
    /// </summary>
    public async Task<MailboxView> CompleteAuthorizationAsync(Guid me, string? state, string? code, string? error, string redirectUri,
        CancellationToken ct)
    {
        await EnsureSuperAdminAsync(me, ct);
        AuthorizationState? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AuthorizationState>(protection.CreateProtector(StatePurpose).ToTimeLimitedDataProtector().Unprotect(state ?? ""));
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            throw HubException.Validation("Richiesta di autorizzazione scaduta o non valida: riprova dalla pagina delle caselle.");
        }
        if (parsed is null || parsed.StaffId != me) throw HubException.Validation("Richiesta di autorizzazione non valida: riprova dalla pagina delle caselle.");

        // From here the outcome is kept on the mailbox: the page shows it (the address after the return never carries it).
        var mailbox = await LoadAsync(parsed.MailboxId, ct);
        async Task<HubException> RefusedAsync(string why)
        {
            mailbox.SyncFailed(why, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            return HubException.Validation(why);
        }
        if (!string.IsNullOrEmpty(error)) throw await RefusedAsync("Autorizzazione annullata su Google.");
        if (string.IsNullOrEmpty(code)) throw await RefusedAsync("Google non ha restituito il codice di autorizzazione.");
        GmailAuthorization granted;
        try
        {
            granted = await gmail.ExchangeCodeAsync(code, redirectUri, ct);
        }
        catch (GmailException ex)
        {
            throw await RefusedAsync($"Autorizzazione non riuscita: {ex.Message}");
        }
        if (!string.Equals(granted.EmailAddress, mailbox.Address, StringComparison.OrdinalIgnoreCase))
        {
            await gmail.RevokeAsync(granted.RefreshToken, ct);
            throw await RefusedAsync($"Hai effettuato l'accesso con {granted.EmailAddress}: per questa casella accedi con {mailbox.Address}.");
        }
        mailbox.Authorized(Protector().Protect(granted.RefreshToken), granted.HistoryId, me, clock.GetUtcNow());
        audit.Record(me, "support.mailbox_authorized", "SupportMailbox", mailbox.Id, null, new { mailbox.Address });
        await db.SaveChangesAsync(ct);
        return await ViewAsync(mailbox, ct);
    }

    /// <summary>Removes the authorization: the token is revoked at Google and deleted from the Hub.</summary>
    public async Task<MailboxView> DisconnectAsync(Guid me, Guid id, CancellationToken ct)
    {
        await EnsureSuperAdminAsync(me, ct);
        var mailbox = await LoadAsync(id, ct);
        if (TokenOf(mailbox) is { } token) await gmail.RevokeAsync(token, ct);
        mailbox.Disconnected();
        audit.Record(me, "support.mailbox_disconnected", "SupportMailbox", id, new { mailbox.Address }, null);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(mailbox, ct);
    }

    /// <summary>The refresh token in clear, only inside the server; null when not authorized or not readable with these keys.</summary>
    internal string? TokenOf(SupportMailbox mailbox)
    {
        if (mailbox.RefreshTokenProtected is null) return null;
        try
        {
            return Protector().Unprotect(mailbox.RefreshTokenProtected);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    /// <summary>A mailbox stopped working: its error is kept and the Super Administrators are told (once a day).</summary>
    internal async Task ReportAsync(SupportMailbox mailbox, string error, CancellationToken ct)
    {
        mailbox.SyncFailed(error, clock.GetUtcNow());
        var day = clock.GetUtcNow().ToString("yyyy-MM-dd");
        foreach (var admin in await db.StaffUsers.Where(s => s.IsActive && s.IsSuperAdmin).Select(s => s.Id).ToListAsync(ct))
            await notifications.NotifyAsync(admin, NotificationKind.SupportEmailError, $"Casella {mailbox.Address}: serve un intervento", error,
                "/amministrazione/assistenza", null, null, $"mailbox:{mailbox.Id}:{day}:{admin}", ct);
    }

    private IDataProtector Protector() => protection.CreateProtector(TokenPurpose);

    private async Task EnsureSuperAdminAsync(Guid me, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Le caselle email le gestisce solo un Super Amministratore.");
    }

    private async Task<SupportMailbox> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Set<SupportMailbox>().SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw HubException.NotFound("Casella");

    private async Task<MailboxView> ViewAsync(SupportMailbox m, CancellationToken ct) => View(m, m.AuthorizedByStaffUserId is { } s
        ? await db.StaffUsers.Where(x => x.Id == s).Select(x => x.DisplayName).SingleOrDefaultAsync(ct) : null);

    private static MailboxView View(SupportMailbox m, string? authorizedBy) => new(m.Id, m.Address, m.DisplayName, m.IsActive, m.IsDefault,
        m.IsAuthorized, m.AuthorizedAt, authorizedBy, m.LastSyncAt, m.LastError, m.Version);

    private sealed record AuthorizationState(Guid MailboxId, Guid StaffId);
}
