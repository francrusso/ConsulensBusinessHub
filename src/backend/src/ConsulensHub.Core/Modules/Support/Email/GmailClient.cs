using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConsulensHub.Core.Modules.Support.Email;

/// <summary>
/// Configuration "Modules:Support:Email" (API_SPECIFICATION §6). Client id and secret default to the Google client of the staff
/// sign-in (Authentication:Google): the mailbox callback address must be added to its authorized redirect URIs.
/// </summary>
public sealed class SupportEmailOptions
{
    public const string SectionName = "Modules:Support:Email";

    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    /// <summary>Return address after the Google consent; empty = https://&lt;this site&gt;/api/v1/support/mailboxes/callback.</summary>
    public string? RedirectUri { get; set; }
    /// <summary>How often each mailbox is read.</summary>
    public int PollSeconds { get; set; } = 60;
    /// <summary>A chat reply not read in the widget within these minutes goes by email (D-093).</summary>
    public int UnreadChatMinutes { get; set; } = 2;
    public int MaxAttempts { get; set; } = 8;
    /// <summary>Limit of emails to one recipient in an hour: beyond it they wait (SECURITY §11.5).</summary>
    public int MaxPerRecipientPerHour { get; set; } = 20;
    /// <summary>Link in the email of an unread Platform chat, e.g. https://app2.consulens.online.</summary>
    public string? PlatformChatUrl { get; set; }
    /// <summary>Link in the email of an unread website chat, e.g. https://consulens.online.</summary>
    public string? WebsiteChatUrl { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public enum GmailErrorKind { Unauthorized, HistoryExpired, Transient, Permanent }

public sealed class GmailException(GmailErrorKind kind, string message) : Exception(message)
{
    public GmailErrorKind Kind { get; } = kind;
}

public sealed record GmailAuthorization(string RefreshToken, string EmailAddress, string HistoryId);
public sealed record GmailProfile(string EmailAddress, string HistoryId);
public sealed record GmailHistory(IReadOnlyList<string> MessageIds, string HistoryId);

/// <summary>The few Gmail API calls the Hub needs: one mailbox at a time, with its own refresh token.</summary>
public interface IGmailClient
{
    string AuthorizationUrl(string redirectUri, string state, string loginHint);
    /// <summary>Consent page asking for the given scopes (email 1:1 of a person: send and read-only, D-071).</summary>
    string AuthorizationUrlFor(string redirectUri, string state, string? loginHint, IReadOnlyList<string> scopes);
    Task<GmailAuthorization> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct);
    Task<GmailProfile> GetProfileAsync(string refreshToken, CancellationToken ct);
    /// <summary>Messages added to the inbox after the given history position. <see cref="GmailErrorKind.HistoryExpired"/> when too old.</summary>
    Task<GmailHistory> ListNewInboxMessagesAsync(string refreshToken, string startHistoryId, CancellationToken ct);
    Task<byte[]> GetRawAsync(string refreshToken, string messageId, CancellationToken ct);
    /// <summary>Ids of the conversations (threads) matching a Gmail search, e.g. "before:1765756800". Used by the Tidio history import (D-112).</summary>
    Task<IReadOnlyList<string>> ListThreadIdsAsync(string refreshToken, string query, CancellationToken ct);
    /// <summary>Ids of the emails of a thread, oldest first.</summary>
    Task<IReadOnlyList<string>> GetThreadMessageIdsAsync(string refreshToken, string threadId, CancellationToken ct);
    /// <summary>Sends a complete RFC 5322 message; returns the Gmail id.</summary>
    Task<string> SendAsync(string refreshToken, byte[] raw, CancellationToken ct);
    /// <summary>Sends a message, in an existing thread when given; returns the Gmail id and the thread id.</summary>
    Task<(string Id, string ThreadId)> SendInThreadAsync(string refreshToken, byte[] raw, string? threadId, CancellationToken ct);
    Task RevokeAsync(string refreshToken, CancellationToken ct);
}

/// <summary>Gmail REST API over HttpClient (no extra library). Access tokens are kept in memory until they expire.</summary>
public sealed class HttpGmailClient(SupportEmailOptions options, TimeProvider clock) : IGmailClient, IDisposable
{
    public static readonly string[] Scopes = ["https://www.googleapis.com/auth/gmail.modify", "https://www.googleapis.com/auth/gmail.send"];
    private const string Api = "https://gmail.googleapis.com/gmail/v1/users/me";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
        Timeout = TimeSpan.FromSeconds(100),
    };
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expires)> accessTokens = new();

    public string AuthorizationUrl(string redirectUri, string state, string loginHint) => AuthorizationUrlFor(redirectUri, state, loginHint, Scopes);

    public string AuthorizationUrlFor(string redirectUri, string state, string? loginHint, IReadOnlyList<string> scopes)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = options.ClientId!,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = string.Join(' ', scopes),
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["state"] = state,
        };
        if (!string.IsNullOrEmpty(loginHint)) query["login_hint"] = loginHint;
        return "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join('&', query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
    }

    public async Task<GmailAuthorization> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
    {
        var token = await TokenRequestAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri,
        }, ct);
        if (string.IsNullOrEmpty(token.RefreshToken))
            throw new GmailException(GmailErrorKind.Permanent, "Google non ha restituito l'autorizzazione permanente: riprova.");
        Remember(token.RefreshToken, token);
        var profile = await GetProfileAsync(token.RefreshToken, ct);
        return new GmailAuthorization(token.RefreshToken, profile.EmailAddress, profile.HistoryId);
    }

    public async Task<GmailProfile> GetProfileAsync(string refreshToken, CancellationToken ct)
    {
        var profile = await GetJsonAsync<ProfileResponse>(refreshToken, $"{Api}/profile", ct);
        return new GmailProfile(profile.EmailAddress ?? "", profile.HistoryId ?? "");
    }

    public async Task<GmailHistory> ListNewInboxMessagesAsync(string refreshToken, string startHistoryId, CancellationToken ct)
    {
        var ids = new List<string>();
        string? page = null;
        var latest = startHistoryId;
        do
        {
            var url = $"{Api}/history?startHistoryId={Uri.EscapeDataString(startHistoryId)}&historyTypes=messageAdded&labelId=INBOX&maxResults=500"
                      + (page is null ? "" : $"&pageToken={Uri.EscapeDataString(page)}");
            var response = await GetJsonAsync<HistoryResponse>(refreshToken, url, ct, notFound: GmailErrorKind.HistoryExpired);
            foreach (var h in response.History ?? [])
            foreach (var added in h.MessagesAdded ?? [])
                if (added.Message?.Id is { } id && !ids.Contains(id)) ids.Add(id);
            latest = response.HistoryId ?? latest;
            page = response.NextPageToken;
        }
        while (page is not null);
        return new GmailHistory(ids, latest);
    }

    public async Task<byte[]> GetRawAsync(string refreshToken, string messageId, CancellationToken ct)
    {
        var message = await GetJsonAsync<RawMessage>(refreshToken, $"{Api}/messages/{Uri.EscapeDataString(messageId)}?format=raw", ct);
        return Base64UrlDecode(message.Raw ?? "");
    }

    public async Task<IReadOnlyList<string>> ListThreadIdsAsync(string refreshToken, string query, CancellationToken ct)
    {
        var ids = new List<string>();
        string? page = null;
        do
        {
            var url = $"{Api}/threads?q={Uri.EscapeDataString(query)}&maxResults=500" + (page is null ? "" : $"&pageToken={Uri.EscapeDataString(page)}");
            var response = await GetJsonAsync<ThreadList>(refreshToken, url, ct);
            ids.AddRange((response.Threads ?? []).Select(t => t.Id).OfType<string>());
            page = response.NextPageToken;
        }
        while (page is not null);
        return ids;
    }

    public async Task<IReadOnlyList<string>> GetThreadMessageIdsAsync(string refreshToken, string threadId, CancellationToken ct)
    {
        var thread = await GetJsonAsync<ThreadDetail>(refreshToken, $"{Api}/threads/{Uri.EscapeDataString(threadId)}?format=minimal", ct);
        return (thread.Messages ?? []).Select(m => m.Id).OfType<string>().ToList();
    }

    public async Task<string> SendAsync(string refreshToken, byte[] raw, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api}/messages/send")
        {
            Content = JsonContent(new { raw = Base64UrlEncode(raw) }),
        };
        var sent = await SendJsonAsync<RawMessage>(refreshToken, request, ct);
        return sent.Id ?? "";
    }

    public async Task<(string Id, string ThreadId)> SendInThreadAsync(string refreshToken, byte[] raw, string? threadId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api}/messages/send")
        {
            Content = JsonContent(threadId is null ? new { raw = Base64UrlEncode(raw) } : new { raw = Base64UrlEncode(raw), threadId }),
        };
        var sent = await SendJsonAsync<RawMessage>(refreshToken, request, ct);
        return (sent.Id ?? "", sent.ThreadId ?? "");
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        accessTokens.TryRemove(Key(refreshToken), out _);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
        try
        {
            using var _ = await http.PostAsync("https://oauth2.googleapis.com/revoke", content, ct);
        }
        catch (HttpRequestException)
        {
            // Best effort: the token is removed from the Hub anyway and can be revoked from the Google console.
        }
    }

    private async Task<T> GetJsonAsync<T>(string refreshToken, string url, CancellationToken ct, GmailErrorKind notFound = GmailErrorKind.Permanent)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendJsonAsync<T>(refreshToken, request, ct, notFound);
    }

    private async Task<T> SendJsonAsync<T>(string refreshToken, HttpRequestMessage request, CancellationToken ct,
        GmailErrorKind notFound = GmailErrorKind.Permanent)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(refreshToken, ct));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new GmailException(GmailErrorKind.Transient, ex is TaskCanceledException ? "Tempo scaduto" : ex.Message);
        }
        using (response)
        {
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new GmailException(GmailErrorKind.Transient, "Risposta vuota da Gmail");
            var detail = $"Gmail {(int)response.StatusCode} {response.ReasonPhrase}";
            if (response.StatusCode == HttpStatusCode.Unauthorized) accessTokens.TryRemove(Key(refreshToken), out _);
            throw new GmailException(response.StatusCode switch
            {
                HttpStatusCode.NotFound => notFound,
                HttpStatusCode.Unauthorized => GmailErrorKind.Transient, // expired access token: a new one is asked next time
                HttpStatusCode.Forbidden => GmailErrorKind.Unauthorized,
                HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout => GmailErrorKind.Transient,
                >= HttpStatusCode.InternalServerError => GmailErrorKind.Transient,
                _ => GmailErrorKind.Permanent,
            }, detail);
        }
    }

    private async Task<string> AccessTokenAsync(string refreshToken, CancellationToken ct)
    {
        if (accessTokens.TryGetValue(Key(refreshToken), out var cached) && cached.Expires > clock.GetUtcNow()) return cached.Token;
        var token = await TokenRequestAsync(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, ct);
        Remember(refreshToken, token);
        return token.AccessToken!;
    }

    private void Remember(string refreshToken, TokenResponse token) =>
        accessTokens[Key(refreshToken)] = (token.AccessToken!, clock.GetUtcNow().AddSeconds(Math.Max(60, token.ExpiresIn - 120)));

    private async Task<TokenResponse> TokenRequestAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        if (!options.IsConfigured) throw new GmailException(GmailErrorKind.Permanent, "Client Google per le caselle non configurato.");
        form["client_id"] = options.ClientId!;
        form["client_secret"] = options.ClientSecret!;
        using var content = new FormUrlEncodedContent(form);
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync("https://oauth2.googleapis.com/token", content, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new GmailException(GmailErrorKind.Transient, ex is TaskCanceledException ? "Tempo scaduto" : ex.Message);
        }
        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                var token = await response.Content.ReadFromJsonAsync<TokenResponse>(Json, ct);
                if (token?.AccessToken is null) throw new GmailException(GmailErrorKind.Transient, "Risposta di Google senza token");
                return token;
            }
            string? error;
            try
            {
                error = JsonSerializer.Deserialize<TokenError>(await response.Content.ReadAsStringAsync(ct), Json)?.Error;
            }
            catch (JsonException)
            {
                error = null;
            }
            if (error is "invalid_grant" or "unauthorized_client")
                throw new GmailException(GmailErrorKind.Unauthorized, "Autorizzazione revocata o scaduta: autorizza di nuovo la casella.");
            throw new GmailException((int)response.StatusCode >= 500 ? GmailErrorKind.Transient : GmailErrorKind.Permanent,
                $"Google {(int)response.StatusCode}{(error is null ? "" : $" {error}")}");
        }
    }

    private static string Key(string refreshToken) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

    private static StringContent JsonContent(object value) => new(JsonSerializer.Serialize(value, Json), Encoding.UTF8, "application/json");

    internal static string Base64UrlEncode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] Base64UrlDecode(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    public void Dispose() => http.Dispose();

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
    private sealed record TokenError([property: JsonPropertyName("error")] string? Error);
    private sealed record ProfileResponse(string? EmailAddress, string? HistoryId);
    private sealed record HistoryResponse(List<HistoryRecord>? History, string? HistoryId, string? NextPageToken);
    private sealed record HistoryRecord(List<MessageAdded>? MessagesAdded);
    private sealed record MessageAdded(MessageRef? Message);
    private sealed record MessageRef(string? Id);
    private sealed record RawMessage(string? Id, string? Raw, string? ThreadId = null);
    private sealed record ThreadList(List<MessageRef>? Threads, string? NextPageToken);
    private sealed record ThreadDetail(List<MessageRef>? Messages);
}
