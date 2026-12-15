using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Text;

namespace ConsulensHub.Core.Modules.Support.Email;

/// <summary>Reading an email for the Hub (API_SPECIFICATION §6, SECURITY §11.5): plain text only, never HTML to run.</summary>
internal static partial class EmailText
{
    /// <summary>The text of the email without the quoted earlier messages; the HTML version is reduced to text.</summary>
    public static string Body(MimeMessage message)
    {
        var text = message.TextBody;
        if (string.IsNullOrWhiteSpace(text) && message.HtmlBody is { } html)
            text = new HtmlToText().Convert(html);
        text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        return StripQuoted(text).Trim();
    }

    /// <summary>Removes the history the mail programs add under the reply ("Il … ha scritto:", "On … wrote:", "> …").</summary>
    internal static string StripQuoted(string text)
    {
        var lines = text.Split('\n');
        var cut = lines.Length;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (WroteLine().IsMatch(line))
            {
                // Long "Il <data> <nome> ha scritto:" lines are often wrapped: the start is then on the line before.
                cut = !StartOfWrote().IsMatch(line) && i > 0 && StartOfWrote().IsMatch(lines[i - 1].Trim()) ? i - 1 : i;
                break;
            }
            if (Separator().IsMatch(line) || (OutlookFrom().IsMatch(line) && i + 1 < lines.Length && OutlookSent().IsMatch(lines[i + 1].Trim())))
            {
                cut = i;
                break;
            }
        }
        var kept = lines.Take(cut).ToList();
        while (kept.Count > 0 && (kept[^1].TrimStart().StartsWith('>') || string.IsNullOrWhiteSpace(kept[^1]))) kept.RemoveAt(kept.Count - 1);
        var result = string.Join('\n', kept).Trim();
        return result.Length == 0 ? text.Trim() : result; // never an empty message because of the cutting
    }

    /// <summary>Out-of-office answers, bounces and automatic mails: never tickets, never answered (no email loops).</summary>
    public static bool IsAutomatic(MimeMessage message, string fromAddress)
    {
        var autoSubmitted = message.Headers[HeaderId.AutoSubmitted];
        if (!string.IsNullOrWhiteSpace(autoSubmitted) && !autoSubmitted.Trim().Equals("no", StringComparison.OrdinalIgnoreCase)) return true;
        if (message.Headers.Contains("X-Autoreply") || message.Headers.Contains("X-Autorespond")) return true;
        if (message.Headers[HeaderId.Precedence]?.Trim().ToLowerInvariant() is "bulk" or "junk" or "auto_reply") return true;
        var local = fromAddress.Split('@')[0];
        if (local is "mailer-daemon" or "postmaster" or "noreply" or "no-reply" or "donotreply" or "do-not-reply") return true;
        if (message.Body is MultipartReport) return true;
        var subject = (message.Subject ?? "").Trim().ToLowerInvariant();
        return AutomaticSubjects.Any(subject.StartsWith);
    }

    private static readonly string[] AutomaticSubjects =
        ["risposta automatica", "fuori sede", "fuori ufficio", "out of office", "automatic reply", "auto:", "autoreply", "undeliverable", "delivery status notification", "mail delivery"];

    /// <summary>"[#1234]" in the subject: the number of the ticket the email answers.</summary>
    public static long? TicketNumber(string? subject) =>
        subject is not null && TicketTag().Match(subject) is { Success: true } m && long.TryParse(m.Groups[1].Value, out var id) ? id : null;

    /// <summary>Subject of an email of the Hub: always with "[#1234]", once.</summary>
    public static string Subject(string? subject, long conversationId, bool reply)
    {
        var text = TicketTag().Replace(subject ?? "", "").Trim();
        if (text.Length == 0) text = "La tua richiesta di assistenza";
        if (reply && !ReplyPrefix().IsMatch(text)) text = "Re: " + text;
        return $"{text} [#{conversationId}]";
    }

    [GeneratedRegex(@"\[#(\d{1,12})\]")]
    private static partial Regex TicketTag();
    [GeneratedRegex(@"^(re|r|aw|sv)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex ReplyPrefix();
    [GeneratedRegex(@"(ha scritto|wrote|a écrit|escribió|schrieb)\s*:\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex WroteLine();
    [GeneratedRegex(@"^(Il|On|Le|El|Am)\s", RegexOptions.IgnoreCase)]
    private static partial Regex StartOfWrote();
    [GeneratedRegex(@"^-{2,}\s*(Original Message|Messaggio originale|Messaggio inoltrato|Forwarded message)\s*-{2,}$", RegexOptions.IgnoreCase)]
    private static partial Regex Separator();
    [GeneratedRegex(@"^(From|Da)\s*:\s", RegexOptions.IgnoreCase)]
    private static partial Regex OutlookFrom();
    [GeneratedRegex(@"^(Sent|Inviato|Data|Date)\s*:\s", RegexOptions.IgnoreCase)]
    private static partial Regex OutlookSent();
}
