using System.Text.Json;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.ActiveCampaign;

/// <summary>
/// Puts calls to ActiveCampaign in the queue, inside the current unit of work (they are saved with the change that caused them). Only the data
/// allowed by SECURITY §14.4: email, first and last name, phone; the fields chosen in the blocks.
/// </summary>
public sealed class AcOutbox(HubDbContext db, IOptions<ActiveCampaignOptions> options, TimeProvider clock)
{
    private readonly ActiveCampaignOptions _o = options.Value;

    /// <summary>Commands are queued only when they will be sent: key present and sending switched on (SECURITY §18.2).</summary>
    public bool IsConfigured => _o.SendCommands && !string.IsNullOrWhiteSpace(_o.BaseUrl) && !string.IsNullOrWhiteSpace(_o.ApiToken);
    public ActiveCampaignOptions Options => _o;

    public void Upsert(string email, string? firstName, string? lastName, string? phone, bool marketing, long? runId) =>
        db.Set<AcCommand>().Add(AcCommand.Create(email, AcCommandKind.UpsertContact, null,
            JsonSerializer.Serialize(new AcContactData(Clean(firstName), Clean(lastName), Clean(phone))), marketing, runId, clock.GetUtcNow()));

    public void Add(string email, AcCommandKind kind, string? target, string? value, bool marketing, long? runId) =>
        db.Set<AcCommand>().Add(AcCommand.Create(email, kind, target, value, marketing, runId, clock.GetUtcNow()));

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is { Length: > 100 } t ? t[..100] : s.Trim();
}
