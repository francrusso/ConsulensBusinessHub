using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.PlatformSync;

/// <summary>
/// Configuration section "PlatformApi" (API_SPECIFICATION §2). Without BaseUrl nothing is sent: messages wait in the outbox.
/// The key is a secret: user-secrets in development, environment variables on the server, never in the repository.
/// </summary>
public sealed class PlatformApiOptions
{
    public const string SectionName = "PlatformApi";
    /// <summary>Internal address of the Platform, e.g. https://app2.consulens.online (https only).</summary>
    public string? BaseUrl { get; set; }
    /// <summary>Dedicated key of the "BusinessHub" client, sent as Bearer token.</summary>
    public string? ApiKey { get; set; }
    public int MaxAttempts { get; set; } = 10;

    public bool IsConfigured => Uri.TryCreate(BaseUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>
/// Sends the outbox to the Platform (D-022, D-078): revocations first, then oldest first. Each message carries its
/// Idempotency-Key, so a retry never applies a change twice.
/// - 2xx: sent. 409 (newer version already applied): sent, nothing to do.
/// - other 4xx: permanent failure, administrators notified.
/// - 5xx, timeout, network: retried after 30 s, 1, 2, 4 … minutes (max 1 hour); after MaxAttempts, failure and notification.
/// </summary>
public sealed class PlatformSyncDispatcher(HubDbContext db, NotificationService notifications, IOptions<PlatformApiOptions> options,
    TimeProvider clock, ILogger<PlatformSyncDispatcher> logger)
{
    public const string ApiPrefix = "/api/hub/v1";
    public const string CaseStatusChanged = "CaseStatusChanged";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Sends the messages that are due. Returns how many were handled (sent, retried or failed).</summary>
    public async Task<int> DispatchDueAsync(HttpClient http, int batchSize, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.IsConfigured) return 0;
        var now = clock.GetUtcNow();
        var due = await db.PlatformSyncOutbox
            .Where(m => m.Status == PlatformSyncStatus.Pending && m.NextAttemptAt <= now)
            .OrderByDescending(m => m.Priority).ThenBy(m => m.CreatedAt)
            .Take(batchSize).ToListAsync(ct);

        foreach (var message in due)
        {
            await SendAsync(http, o, message, ct);
            await db.SaveChangesAsync(ct); // one at a time: a crash never loses the outcome of the ones already sent
        }
        return due.Count;
    }

    private async Task SendAsync(HttpClient http, PlatformApiOptions o, PlatformSyncMessage message, CancellationToken ct)
    {
        HttpRequestMessage request;
        try
        {
            request = BuildRequest(o, message);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            await FailAsync(message, $"Messaggio non valido: {ex.Message}", ct);
            return;
        }

        try
        {
            using (request)
            using (var response = await http.SendAsync(request, ct))
            {
                var now = clock.GetUtcNow();
                if (response.IsSuccessStatusCode)
                {
                    message.MarkSent(now);
                }
                else if (response.StatusCode == HttpStatusCode.Conflict)
                {
                    message.MarkSent(now, "409: la Piattaforma ha già una versione più recente");
                }
                else if ((int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
                {
                    await RetryOrFailAsync(o, message, $"{(int)response.StatusCode} {response.ReasonPhrase}", ct);
                }
                else
                {
                    var detail = await ReadDetailAsync(response, ct);
                    await FailAsync(message, $"{(int)response.StatusCode} {response.ReasonPhrase}{(detail is null ? "" : $": {detail}")}", ct);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            await RetryOrFailAsync(o, message, ex is TaskCanceledException ? "Tempo scaduto" : ex.Message, ct);
        }
    }

    internal static HttpRequestMessage BuildRequest(PlatformApiOptions o, PlatformSyncMessage message)
    {
        var payload = JsonNode.Parse(message.PayloadJson)?.AsObject() ?? throw new InvalidOperationException("payload vuoto");
        Guid MicroTeamId() => payload["microTeamId"]?.GetValue<Guid>() ?? throw new InvalidOperationException("microTeamId mancante");
        var baseUrl = o.BaseUrl!.TrimEnd('/');
        HttpRequestMessage request;
        switch (message.Kind)
        {
            case CaseStatusChanged:
                // State of the tax return shown to the customer (API §2, D-116).
                var customerId = payload["customerId"]?.GetValue<int>() ?? throw new InvalidOperationException("customerId mancante");
                var taxYear = payload["taxYear"]?.GetValue<int>() ?? throw new InvalidOperationException("taxYear mancante");
                request = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}{ApiPrefix}/tax-returns/{customerId}/{taxYear}")
                {
                    Content = new StringContent(payload.ToJsonString(Json), Encoding.UTF8, "application/json"),
                };
                break;
            case "MicroTeamChanged":
                var microTeamId = MicroTeamId();
                payload.Remove("microTeamId");
                request = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}{ApiPrefix}/micro-teams/{microTeamId}")
                {
                    Content = new StringContent(payload.ToJsonString(Json), Encoding.UTF8, "application/json"),
                };
                break;
            case "MicroTeamMemberRevoked":
                var email = payload["email"]?.GetValue<string>() ?? throw new InvalidOperationException("email mancante");
                request = new HttpRequestMessage(HttpMethod.Delete,
                    $"{baseUrl}{ApiPrefix}/micro-teams/{MicroTeamId()}/members/{Uri.EscapeDataString(email)}");
                break;
            default:
                throw new InvalidOperationException($"tipo sconosciuto {message.Kind}");
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
        request.Headers.Add("Idempotency-Key", message.IdempotencyKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    /// <summary>30 s, 1, 2, 4 … minutes, at most 1 hour.</summary>
    internal static TimeSpan Backoff(int attemptsSoFar) =>
        TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Max(0, attemptsSoFar))));

    private async Task RetryOrFailAsync(PlatformApiOptions o, PlatformSyncMessage message, string error, CancellationToken ct)
    {
        if (message.Attempts + 1 >= o.MaxAttempts)
        {
            await FailAsync(message, $"{error} (dopo {message.Attempts + 1} tentativi)", ct);
            return;
        }
        logger.LogWarning("Platform sync {Kind} {Id} failed ({Error}); retrying", message.Kind, message.Id, error);
        message.ScheduleRetry(error, clock.GetUtcNow() + Backoff(message.Attempts));
    }

    private async Task FailAsync(PlatformSyncMessage message, string error, CancellationToken ct)
    {
        logger.LogError("Platform sync {Kind} {Id} failed permanently: {Error}", message.Kind, message.Id, error);
        message.MarkFailed(error);
        var admins = await db.StaffUsers.Where(s => s.IsActive && s.IsSuperAdmin).Select(s => s.Id).ToListAsync(ct);
        var what = message.Kind switch
        {
            "MicroTeamMemberRevoked" => "la revoca di un tax analyst",
            CaseStatusChanged => "lo stato di una dichiarazione dei redditi",
            _ => "una modifica a un micro team",
        };
        var link = message.Kind == CaseStatusChanged ? "/pratiche" : "/amministrazione/micro-team";
        foreach (var admin in admins)
        {
            await notifications.NotifyAsync(admin, NotificationKind.MicroTeamSyncError,
                $"La Piattaforma non ha ricevuto {what}", error, link, null, null,
                $"sync-failed:{message.Id}:{admin}", ct);
        }
    }

    private static async Task<string?> ReadDetailAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return JsonNode.Parse(body)?["detail"]?.GetValue<string>();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
