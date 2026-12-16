using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Calendly;

public sealed class CalendlyOptions
{
    public const string SectionName = "Modules:Calendly";
    public string ApiBaseUrl { get; set; } = "https://api.calendly.com";
    /// <summary>Personal access token, to read the event types. A secret of the server (SECURITY §14.3).</summary>
    public string? ApiToken { get; set; }
    /// <summary>Signing key of the webhook subscription. Empty: the webhook answers 404.</summary>
    public string? WebhookSigningKey { get; set; }
    /// <summary>Organization URI; empty: the one of the token's user.</summary>
    public string? OrganizationUri { get; set; }
}

public sealed record CalendlyEventType(string Uri, string Name);

public interface ICalendlyClient
{
    bool IsConfigured { get; }
    Task<IReadOnlyList<CalendlyEventType>> EventTypesAsync(CancellationToken ct);
}

/// <summary>Calendly API v2, read only: the event types for the editor (D-128).</summary>
public sealed class CalendlyClient(HttpClient http, IOptions<CalendlyOptions> options) : ICalendlyClient
{
    private readonly CalendlyOptions _o = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_o.ApiToken);

    public async Task<IReadOnlyList<CalendlyEventType>> EventTypesAsync(CancellationToken ct)
    {
        var org = _o.OrganizationUri;
        if (string.IsNullOrWhiteSpace(org))
            org = (await GetAsync($"{_o.ApiBaseUrl.TrimEnd('/')}/users/me", ct))?["resource"]?["current_organization"]?.ToString()
                  ?? throw new InvalidOperationException("Calendly: organizzazione non trovata");
        var list = new List<CalendlyEventType>();
        string? next = $"{_o.ApiBaseUrl.TrimEnd('/')}/event_types?organization={Uri.EscapeDataString(org)}&count=100";
        for (var page = 0; next is not null && page < 50; page++)
        {
            var json = await GetAsync(next, ct);
            if (json?["collection"] is JsonArray items)
                foreach (var e in items)
                    if (e?["uri"]?.ToString() is { Length: > 0 } uri) list.Add(new CalendlyEventType(uri, e["name"]?.ToString() ?? uri));
            next = json?["pagination"]?["next_page"]?.ToString() is { Length: > 0 } n && n.StartsWith(_o.ApiBaseUrl, StringComparison.OrdinalIgnoreCase) ? n : null;
        }
        return list;
    }

    private async Task<JsonNode?> GetAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _o.ApiToken);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
    }
}
