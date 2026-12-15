using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ConsulensHub.Core.Modules.Email;

/// <summary>Configuration "Modules:Email" (API_SPECIFICATION "Email (base Fase 6)"). Keys and secrets only in the server's protected configuration.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Modules:Email";

    /// <summary>Brevo API key (secret). Empty: bulk email off.</summary>
    public string? BrevoApiKey { get; set; }
    public string BrevoApiUrl { get; set; } = "https://api.brevo.com/v3";
    /// <summary>Long random secret in the webhook address configured in Brevo (secret). Empty: webhook off.</summary>
    public string? BrevoWebhookSecret { get; set; }
    /// <summary>Optional: addresses Brevo calls the webhook from; empty = not checked (the secret is).</summary>
    public List<string> BrevoWebhookIps { get; set; } = [];
    /// <summary>Senders allowed for bulk email (authenticated domain, SPF/DKIM/DMARC).</summary>
    public List<string> AllowedSenders { get; set; } = [];
    /// <summary>Domains a test may go to; empty = the domains of the allowed senders.</summary>
    public List<string> TestDomains { get; set; } = [];
    /// <summary>Public address of the Hub for the unsubscribe link, e.g. https://hub.consulens.online.</summary>
    public string? PublicBaseUrl { get; set; }
    /// <summary>Emails sent at each Worker round (every 10 seconds).</summary>
    public int BatchSize { get; set; } = 40;
    /// <summary>Return address of the Gmail consent of a person; empty = https://&lt;this site&gt;/api/v1/me/gmail/callback.</summary>
    public string? GmailRedirectUri { get; set; }
    /// <summary>Threads read for replies: those with a message in the last N days.</summary>
    public int ReplyWindowDays { get; set; } = 60;

    public bool BrevoConfigured => !string.IsNullOrWhiteSpace(BrevoApiKey);

    public IEnumerable<string> EffectiveTestDomains => (TestDomains.Count > 0 ? TestDomains : AllowedSenders.Select(s => s.Split('@').Last()))
        .Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 0).Distinct();
}

public enum BulkErrorKind { Transient, Permanent }

public sealed class BulkEmailException(BulkErrorKind kind, string message) : Exception(message)
{
    public BulkErrorKind Kind { get; } = kind;
}

public sealed record BulkEmail(string FromName, string FromEmail, string To, string? ToName, string Subject, string Html, string Text,
    string? UnsubscribeUrl, string Tag);

/// <summary>The bulk email service (D-058): Brevo today, replaceable.</summary>
public interface IBulkEmailSender
{
    /// <summary>Sends one email; returns the message id of the provider.</summary>
    Task<string> SendAsync(BulkEmail email, CancellationToken ct);
}

/// <summary>Brevo transactional API (POST /v3/smtp/email), one recipient per call, over HttpClient (no SDK).</summary>
public sealed class BrevoEmailSender(EmailOptions options) : IBulkEmailSender, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<string> SendAsync(BulkEmail email, CancellationToken ct)
    {
        if (!options.BrevoConfigured) throw new BulkEmailException(BulkErrorKind.Permanent, "Brevo non è configurato sul server.");
        var headers = email.UnsubscribeUrl is { } u
            ? new Dictionary<string, string> { ["List-Unsubscribe"] = $"<{u}>", ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click" }
            : null;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.BrevoApiUrl.TrimEnd('/')}/smtp/email")
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                sender = new { name = email.FromName, email = email.FromEmail },
                to = new[] { new { email = email.To, name = email.ToName } },
                subject = email.Subject,
                htmlContent = email.Html,
                textContent = email.Text,
                headers,
                tags = new[] { email.Tag },
            }, Json), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("api-key", options.BrevoApiKey);
        request.Headers.Accept.ParseAdd("application/json");
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new BulkEmailException(BulkErrorKind.Transient, ex is TaskCanceledException ? "Tempo scaduto" : ex.Message);
        }
        using (response)
        {
            if (response.IsSuccessStatusCode)
                return (await response.Content.ReadFromJsonAsync<SendResponse>(Json, ct))?.MessageId ?? "";
            var transient = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500
                            || response.StatusCode == HttpStatusCode.Unauthorized; // a wrong key is fixed in the configuration, then sending resumes
            throw new BulkEmailException(transient ? BulkErrorKind.Transient : BulkErrorKind.Permanent, $"Brevo {(int)response.StatusCode} {response.ReasonPhrase}");
        }
    }

    public void Dispose() => http.Dispose();

    private sealed record SendResponse(string? MessageId);
}

/// <summary>
/// The text the operator writes becomes HTML here (REQ-EML-002, simple editor): everything is escaped, then only paragraphs, line breaks,
/// **bold**, [text](https://link) and bare https links are added. No HTML from outside ever reaches the email: nothing to clean.
/// </summary>
public static partial class CampaignText
{
    public const string FirstNamePlaceholder = "{{nome}}";

    public static string Personal(string text, string? firstName) => text.Replace(FirstNamePlaceholder, string.IsNullOrWhiteSpace(firstName) ? "" : firstName.Trim());

    public static string Html(string text, string? unsubscribeUrl)
    {
        var body = new StringBuilder();
        foreach (var paragraph in Paragraphs().Split(text.ReplaceLineEndings("\n").Trim()))
        {
            if (paragraph.Trim().Length == 0) continue;
            body.Append("<p style=\"margin:0 0 16px\">").Append(Inline(paragraph.Trim()).Replace("\n", "<br>")).Append("</p>");
        }
        var footer = unsubscribeUrl is null ? "" :
            $"<p style=\"margin:32px 0 0;font-size:12px;color:#6b7c93\">Non vuoi più ricevere queste email? <a href=\"{Encode(unsubscribeUrl)}\" style=\"color:#6b7c93\">Annulla l'iscrizione</a>.</p>";
        return "<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"></head>"
               + "<body style=\"margin:0;padding:24px;background:#ffffff;font-family:Arial,Helvetica,sans-serif;font-size:15px;line-height:1.5;color:#1d2b3e\">"
               + $"<div style=\"max-width:600px;margin:0 auto\">{body}{footer}</div></body></html>";
    }

    public static string PlainText(string text, string? unsubscribeUrl)
    {
        var t = Bold().Replace(Link().Replace(text, "$1 ($2)"), "$1");
        return unsubscribeUrl is null ? t : $"{t}\n\n--\nPer non ricevere più queste email: {unsubscribeUrl}";
    }

    /// <summary>Only the characters that matter in HTML: accented letters stay as they are (the email is UTF-8).</summary>
    private static string Encode(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    private static string Inline(string text)
    {
        var parts = new StringBuilder();
        var last = 0;
        foreach (Match m in Token().Matches(text))
        {
            parts.Append(Encode(text[last..m.Index]));
            if (m.Groups["bold"].Success) parts.Append("<strong>").Append(Encode(m.Groups["bold"].Value)).Append("</strong>");
            else
            {
                var url = m.Groups["url"].Success ? m.Groups["url"].Value : m.Groups["bare"].Value;
                var label = m.Groups["label"].Success ? m.Groups["label"].Value : url;
                parts.Append($"<a href=\"{Encode(url)}\" style=\"color:#2f6fdf\">{Encode(label)}</a>");
            }
            last = m.Index + m.Length;
        }
        return parts.Append(Encode(text[last..])).ToString();
    }

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex Paragraphs();
    [GeneratedRegex(@"\*\*(?<bold>[^*\n]{1,300})\*\*|\[(?<label>[^\]\n]{1,200})\]\((?<url>https://[^\s)]{1,2000})\)|(?<bare>https://[^\s<>()]{1,2000}[^\s<>().,;:!?])")]
    private static partial Regex Token();
    [GeneratedRegex(@"\[([^\]\n]{1,200})\]\((https://[^\s)]{1,2000})\)")]
    private static partial Regex Link();
    [GeneratedRegex(@"\*\*([^*\n]{1,300})\*\*")]
    private static partial Regex Bold();
}
