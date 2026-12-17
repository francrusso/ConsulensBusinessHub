using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Sync;

/// <summary>Configuration "Modules:ClickUp" of the alignment with ClickUp (SECURITY §18.1).</summary>
public sealed class ClickUpOptions
{
    public const string SectionName = "Modules:ClickUp";
    /// <summary>Personal API token of ClickUp. A secret of the server, never in the repository.</summary>
    public string? ApiToken { get; set; }
    /// <summary>The workspace ("team" in the API) the Hub reads.</summary>
    public string? TeamId { get; set; }
    /// <summary>At most this many requests a minute (ClickUp allows 100 on the base plans).</summary>
    public int MaxRequestsPerMinute { get; set; } = 80;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiToken) && !string.IsNullOrWhiteSpace(TeamId);
}

public sealed class ClickUpApiException(string message) : Exception(message);

public interface IClickUpReader
{
    bool IsConfigured { get; }
    string TeamId { get; }
    /// <summary>GET /api/v2/{pathAndQuery}. Null on 404. Waits and tries again on 429 and on server errors (at most 4 tries).</summary>
    Task<JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct);
}

/// <summary>ClickUp API v2, read only (D-159): GET requests spaced to stay under the rate limit.</summary>
public sealed class ClickUpReader(HttpClient http, IOptions<ClickUpOptions> options, TimeProvider clock) : IClickUpReader
{
    private readonly ClickUpOptions _o = options.Value;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset _last = DateTimeOffset.MinValue;

    public bool IsConfigured => _o.IsConfigured;
    public string TeamId => _o.TeamId ?? "";

    public async Task<JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        if (!IsConfigured) throw new ClickUpApiException("ClickUp non è configurato");
        for (var attempt = 1; ; attempt++)
        {
            await ThrottleAsync(ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.clickup.com/api/v2/{pathAndQuery}");
            request.Headers.TryAddWithoutValidation("Authorization", _o.ApiToken);
            using var response = await http.SendAsync(request, ct);
            var code = (int)response.StatusCode;
            if (code == 404) return null;
            if (response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                try { return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text); }
                catch (JsonException) { throw new ClickUpApiException($"ClickUp: risposta non leggibile su GET {Path(pathAndQuery)}"); }
            }
            // The body is left out of the message: it can hold task text (SECURITY §18.5).
            if (!(code == 429 || code >= 500) || attempt >= 4) throw new ClickUpApiException($"ClickUp {code} su GET {Path(pathAndQuery)}");
            var wait = TimeSpan.FromSeconds(10 * attempt);
            if (response.Headers.TryGetValues("X-RateLimit-Reset", out var reset)
                && long.TryParse(reset.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix))
                wait = DateTimeOffset.FromUnixTimeSeconds(unix) - clock.GetUtcNow() + TimeSpan.FromSeconds(1);
            await Task.Delay(wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : wait, ct);
        }
    }

    /// <summary>Only the resource names, never ids or query values, go into messages.</summary>
    private static string Path(string pathAndQuery) =>
        string.Join('/', pathAndQuery.Split('?')[0].Split('/').Select(p => p.Any(char.IsDigit) ? "…" : p));

    private async Task ThrottleAsync(CancellationToken ct)
    {
        var gap = TimeSpan.FromMilliseconds(60_000.0 / Math.Clamp(_o.MaxRequestsPerMinute, 1, 1000));
        await Gate.WaitAsync(ct);
        try
        {
            var wait = _last + gap - clock.GetUtcNow();
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _last = clock.GetUtcNow();
        }
        finally { Gate.Release(); }
    }
}
