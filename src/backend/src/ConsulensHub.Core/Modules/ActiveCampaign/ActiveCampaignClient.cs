using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.ActiveCampaign;

public sealed class ActiveCampaignOptions
{
    public const string SectionName = "Modules:ActiveCampaign";
    /// <summary>Account address, e.g. https://account.api-us1.com (Impostazioni › Sviluppatore). Empty: nothing is sent.</summary>
    public string? BaseUrl { get; set; }
    /// <summary>API key. A secret of the server (SECURITY §14.3), never in the repository.</summary>
    public string? ApiToken { get; set; }
    /// <summary>Secret in the webhook path (AC does not sign its webhooks). Empty: the webhook answers 404.</summary>
    public string? WebhookSecret { get; set; }
    /// <summary>
    /// Sends the queued commands to AC (tags, lists, fields, contacts: REQ-AUT-006). Off by default: the key alone only lets the Hub read
    /// (sync, catalogs), so reading real AC data never writes to it by mistake (SECURITY §18.2, D-161).
    /// </summary>
    public bool SendCommands { get; set; }
    /// <summary>At most this many requests a second (AC allows 5).</summary>
    public int MaxRequestsPerSecond { get; set; } = 4;
    /// <summary>AC field with the next renewal date (REQ-AUT-014). Empty: not updated.</summary>
    public string? RenewalDateFieldId { get; set; }
    /// <summary>AC field with the subscription status (REQ-AUT-014). Empty: not updated.</summary>
    public string? SubscriptionStatusFieldId { get; set; }
    /// <summary>Leads that enter the Hub are sent to AC too (REQ-AUT-007).</summary>
    public bool SyncLeads { get; set; } = true;
}

/// <summary>An error answered by ActiveCampaign. Permanent errors (400, 403, 404, 422) are not retried.</summary>
public sealed class AcApiException(string message, bool permanent) : Exception(message)
{
    public bool Permanent { get; } = permanent;
}

public sealed record AcContactData(string? FirstName, string? LastName, string? Phone);
public sealed record AcNamedItem(string Id, string Name);

public interface IActiveCampaignClient
{
    bool IsConfigured { get; }
    Task<long> SyncContactAsync(string email, AcContactData? data, CancellationToken ct);
    Task SetFieldAsync(string email, string fieldId, string value, CancellationToken ct);
    Task AddTagAsync(long contactId, string tagId, CancellationToken ct);
    Task RemoveTagAsync(long contactId, string tagId, CancellationToken ct);
    Task<bool> HasTagAsync(long contactId, string tagId, CancellationToken ct);
    Task SetListStatusAsync(long contactId, string listId, bool subscribed, CancellationToken ct);
    Task AddToAutomationAsync(long contactId, string automationId, CancellationToken ct);
    Task<long?> FindContactAsync(string email, CancellationToken ct);
    Task<IReadOnlyList<AcNamedItem>> ListAsync(string resource, CancellationToken ct);
}

/// <summary>
/// Read-only access to ActiveCampaign for the alignment (D-159, SECURITY §18.1): GET only, paged, sharing the request rate with the commands.
/// </summary>
public interface IAcReader
{
    bool IsConfigured { get; }
    /// <summary>GET /api/3/{pathAndQuery}. Null on 404. Waits and tries again on 429 and on server errors (at most 4 tries).</summary>
    Task<JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct);
}

/// <summary>ActiveCampaign API v3 (D-125): only the calls listed in the API document, with at most N requests a second.</summary>
public sealed class ActiveCampaignClient(HttpClient http, IOptions<ActiveCampaignOptions> options, TimeProvider clock) : IActiveCampaignClient, IAcReader
{
    private readonly ActiveCampaignOptions _o = options.Value;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset _last = DateTimeOffset.MinValue;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_o.BaseUrl) && !string.IsNullOrWhiteSpace(_o.ApiToken);

    public async Task<long> SyncContactAsync(string email, AcContactData? data, CancellationToken ct)
    {
        var contact = new JsonObject { ["email"] = email };
        if (data?.FirstName is { Length: > 0 } f) contact["firstName"] = f;
        if (data?.LastName is { Length: > 0 } l) contact["lastName"] = l;
        if (data?.Phone is { Length: > 0 } p) contact["phone"] = p;
        var json = await SendAsync(HttpMethod.Post, "contact/sync", new JsonObject { ["contact"] = contact }, ct);
        return IdOf(json?["contact"]) ?? throw new AcApiException("ActiveCampaign non ha restituito il contatto", false);
    }

    public async Task SetFieldAsync(string email, string fieldId, string value, CancellationToken ct) =>
        await SendAsync(HttpMethod.Post, "contact/sync", new JsonObject
        {
            ["contact"] = new JsonObject { ["email"] = email, ["fieldValues"] = new JsonArray(new JsonObject { ["field"] = fieldId, ["value"] = value }) },
        }, ct);

    public async Task AddTagAsync(long contactId, string tagId, CancellationToken ct) =>
        await SendAsync(HttpMethod.Post, "contactTags", new JsonObject { ["contactTag"] = new JsonObject { ["contact"] = Id(contactId), ["tag"] = tagId } }, ct);

    public async Task RemoveTagAsync(long contactId, string tagId, CancellationToken ct)
    {
        foreach (var link in await ContactTagsAsync(contactId, ct))
            if (link.TagId == tagId) await SendAsync(HttpMethod.Delete, $"contactTags/{Uri.EscapeDataString(link.Id)}", null, ct);
    }

    public async Task<bool> HasTagAsync(long contactId, string tagId, CancellationToken ct) =>
        (await ContactTagsAsync(contactId, ct)).Any(t => t.TagId == tagId);

    public async Task SetListStatusAsync(long contactId, string listId, bool subscribed, CancellationToken ct) =>
        await SendAsync(HttpMethod.Post, "contactLists", new JsonObject
        {
            ["contactList"] = new JsonObject { ["list"] = listId, ["contact"] = Id(contactId), ["status"] = subscribed ? 1 : 2 },
        }, ct);

    public async Task AddToAutomationAsync(long contactId, string automationId, CancellationToken ct) =>
        await SendAsync(HttpMethod.Post, "contactAutomations", new JsonObject
        {
            ["contactAutomation"] = new JsonObject { ["contact"] = Id(contactId), ["automation"] = automationId },
        }, ct);

    public async Task<long?> FindContactAsync(string email, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Get, $"contacts?email={Uri.EscapeDataString(email)}", null, ct);
        return json?["contacts"] is JsonArray { Count: > 0 } list ? IdOf(list[0]) : null;
    }

    /// <summary>tags, lists, fields or automations, every page.</summary>
    public async Task<IReadOnlyList<AcNamedItem>> ListAsync(string resource, CancellationToken ct)
    {
        var nameKey = resource switch { "tags" => "tag", "fields" => "title", _ => "name" };
        var items = new List<AcNamedItem>();
        for (var offset = 0; offset < 20_000; offset += 100)
        {
            var json = await SendAsync(HttpMethod.Get, $"{resource}?limit=100&offset={offset}", null, ct);
            if (json?[resource] is not JsonArray page || page.Count == 0) break;
            foreach (var item in page)
                if (item?["id"]?.ToString() is { Length: > 0 } id) items.Add(new AcNamedItem(id, item[nameKey]?.ToString() ?? id));
            if (page.Count < 100) break;
        }
        return items;
    }

    private async Task<List<(string Id, string TagId)>> ContactTagsAsync(long contactId, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Get, $"contacts/{contactId}/contactTags", null, ct);
        return json?["contactTags"] is JsonArray list
            ? list.Where(x => x is not null).Select(x => (x!["id"]?.ToString() ?? "", x["tag"]?.ToString() ?? "")).ToList()
            : [];
    }

    public async Task<JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        if (!IsConfigured) throw new AcApiException("ActiveCampaign non è configurato", false);
        for (var attempt = 1; ; attempt++)
        {
            await ThrottleAsync(ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_o.BaseUrl!.TrimEnd('/')}/api/3/{pathAndQuery}");
            request.Headers.Add("Api-Token", _o.ApiToken);
            using var response = await http.SendAsync(request, ct);
            var code = (int)response.StatusCode;
            if (code == 404) return null;
            if (response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                try { return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text); }
                catch (JsonException) { throw new AcApiException($"ActiveCampaign: risposta non leggibile su GET {pathAndQuery.Split('?')[0]}", false); }
            }
            var retry = code == 429 || code >= 500;
            // The body is left out of the message: it can hold contacts' data, and the message ends up in the sync state (SECURITY §18.5).
            if (!retry || attempt >= 4) throw new AcApiException($"ActiveCampaign {code} su GET {pathAndQuery.Split('?')[0]}", code is 400 or 401 or 403 or 422);
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5 * attempt);
            await Task.Delay(wait > TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : wait, ct);
        }
    }

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        if (!IsConfigured) throw new AcApiException("ActiveCampaign non è configurato", false);
        await ThrottleAsync(ct);
        using var request = new HttpRequestMessage(method, $"{_o.BaseUrl!.TrimEnd('/')}/api/3/{path}");
        request.Headers.Add("Api-Token", _o.ApiToken);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            var permanent = code is 400 or 403 or 404 or 422;
            throw new AcApiException($"ActiveCampaign {code} su {method} {path.Split('?')[0]}: {Short(text)}", permanent);
        }
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    /// <summary>One request every 1/N seconds across the whole process.</summary>
    private async Task ThrottleAsync(CancellationToken ct)
    {
        var gap = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(_o.MaxRequestsPerSecond, 1, 5));
        await Gate.WaitAsync(ct);
        try
        {
            var wait = _last + gap - clock.GetUtcNow();
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _last = clock.GetUtcNow();
        }
        finally { Gate.Release(); }
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static long? IdOf(JsonNode? node) => long.TryParse(node?["id"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
    private static string Short(string text) => text.Length > 300 ? text[..300] : text;
}
