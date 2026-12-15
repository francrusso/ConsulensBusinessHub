using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsulensHub.Core.Modules.Support.Import;

public enum TidioSenderKind { Visitor, Operator, Automatic }

/// <summary>One line of a Tidio chat transcript, already cleaned: plain text, or a file to download (<see cref="FileUrl"/>).</summary>
public sealed record TidioChatLine(DateTimeOffset At, string Sender, TidioSenderKind Kind, string Text, string? FileUrl)
{
    /// <summary>Operator name without the " | Consulens" brand part.</summary>
    public string OperatorName => Kind == TidioSenderKind.Operator ? Sender.Split(" | ")[0].Trim() : Sender;
}

/// <summary>A chat session of one visitor: the messages with less than the configured gap between them (D-112).</summary>
public sealed record TidioChatSession(string VisitorId, string ExternalId, IReadOnlyList<TidioChatLine> Lines)
{
    /// <summary>The visitor's email, when the visitor wrote with one (the sender of their lines).</summary>
    public string? VisitorEmail => Lines.Where(l => l.Kind == TidioSenderKind.Visitor).Select(l => WidgetService.NormalizeEmail(l.Sender)).FirstOrDefault(e => e is not null);
    public string VisitorName => VisitorEmail ?? "Visitatore Tidio";
}

/// <summary>
/// Reads the CSV that Tidio's "Export transcript to .CSV" produces (format described in MIGRATION_PLAN.md, D-112):
/// file "visitorID=&lt;id&gt;.csv", columns time,sender,content; time "dd/MM/yy, HH:mm" in local time without seconds.
/// One file holds every chat of a visitor: it is split into sessions where two messages are more than the gap apart.
/// </summary>
public static partial class TidioChatCsv
{
    /// <summary>The Tidio visitor id from the exported file name, or null if the name is not a Tidio export.</summary>
    public static string? VisitorIdFromFileName(string fileName) =>
        FileName().Match(Path.GetFileName(fileName)) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

    public static IReadOnlyList<TidioChatSession> Parse(string fileName, string text, TimeZoneInfo zone, IReadOnlyCollection<string> automaticSenders,
        IReadOnlyCollection<string> fileHosts, TimeSpan sessionGap)
    {
        var visitorId = VisitorIdFromFileName(fileName) ?? throw new FormatException("Il nome del file non è quello dell'esportazione Tidio (visitorID=<id>.csv).");
        var records = ReadRecords(text);
        if (records.Count == 0 || !records[0].Select(h => h.Trim().ToLowerInvariant()).SequenceEqual(["time", "sender", "content"]))
            throw new FormatException("Intestazione attesa: time,sender,content.");

        var lines = new List<TidioChatLine>();
        for (var i = 1; i < records.Count; i++)
        {
            var record = records[i];
            if (record.Length == 1 && string.IsNullOrWhiteSpace(record[0])) continue; // empty last line
            if (record.Length != 3) throw new FormatException($"Riga {i + 1}: attese 3 colonne, trovate {record.Length}.");
            var at = ParseTime(record[0], zone) ?? throw new FormatException($"Riga {i + 1}: data non riconosciuta «{record[0]}».");
            var sender = record[1].Trim();
            if (sender.Length == 0) throw new FormatException($"Riga {i + 1}: mittente vuoto.");
            var content = record[2].Trim();
            if (content.Length == 0) continue;
            var kind = SenderKind(sender, automaticSenders);
            var file = FileUrl(content, fileHosts);
            lines.Add(new TidioChatLine(at, sender, kind, file is null ? Clean(content) : "", file));
        }

        var sessions = new List<TidioChatSession>();
        var current = new List<TidioChatLine>();
        foreach (var line in lines)
        {
            if (current.Count > 0 && line.At - current[^1].At > sessionGap)
            {
                sessions.Add(Session(visitorId, current));
                current = [];
            }
            current.Add(line);
        }
        if (current.Count > 0) sessions.Add(Session(visitorId, current));
        return sessions;
    }

    private static TidioChatSession Session(string visitorId, List<TidioChatLine> lines) =>
        new(visitorId, $"chat:{visitorId}:{lines[0].At.UtcDateTime:yyyyMMddHHmm}", lines);

    /// <summary>
    /// The visitor writes with their email; Flows and system lines are listed in the configuration ("text*" = starts with);
    /// anyone else is an operator, shown by Tidio as "Clara | Consulens" or just "Giuliana" (real exports, 2026-12-15).
    /// </summary>
    internal static TidioSenderKind SenderKind(string sender, IReadOnlyCollection<string> automaticSenders)
    {
        if (WidgetService.NormalizeEmail(sender) is not null) return TidioSenderKind.Visitor;
        if (automaticSenders.Any(a => Matches(a.Trim(), sender))) return TidioSenderKind.Automatic;
        return TidioSenderKind.Operator;
    }

    private static bool Matches(string pattern, string sender) =>
        pattern.EndsWith('*')
            ? sender.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
            : string.Equals(pattern, sender, StringComparison.OrdinalIgnoreCase);

    /// <summary>"30/06/26, 12:44" in the given zone. Times in the spring-forward gap take the standard offset.</summary>
    internal static DateTimeOffset? ParseTime(string value, TimeZoneInfo zone)
    {
        if (!DateTime.TryParseExact(value.Trim(), ["dd/MM/yy, HH:mm", "d/M/yy, H:mm", "dd/MM/yyyy, HH:mm"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local)) return null;
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>A message that is only a link to a file Tidio stored: the file is downloaded, only from the allowed hosts.</summary>
    internal static string? FileUrl(string content, IReadOnlyCollection<string> fileHosts) =>
        !content.Contains(' ') && !content.Contains('\n') && Uri.TryCreate(content, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && fileHosts.Any(h => string.Equals(h, uri.Host, StringComparison.OrdinalIgnoreCase))
            ? uri.AbsoluteUri
            : null;

    /// <summary>Plain text: HTML entities decoded, Markdown links "[x](x)" reduced to the address.</summary>
    internal static string Clean(string content)
    {
        var text = WebUtility.HtmlDecode(content).Replace("\r\n", "\n").Replace('\r', '\n');
        text = MarkdownLink().Replace(text, m => m.Groups[1].Value == m.Groups[2].Value ? m.Groups[2].Value : $"{m.Groups[1].Value} ({m.Groups[2].Value})");
        return text.Trim();
    }

    /// <summary>RFC 4180: fields in double quotes may hold commas, new lines and doubled quotes.</summary>
    internal static List<string[]> ReadRecords(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var records = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var wasQuoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"' when field.Length == 0 && !wasQuoted:
                    quoted = wasQuoted = true;
                    break;
                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    wasQuoted = false;
                    break;
                case '\r':
                    break;
                case '\n':
                    fields.Add(field.ToString());
                    records.Add([.. fields]);
                    fields.Clear();
                    field.Clear();
                    wasQuoted = false;
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }
        if (quoted) throw new FormatException("Virgolette non chiuse alla fine del file.");
        if (field.Length > 0 || fields.Count > 0 || wasQuoted)
        {
            fields.Add(field.ToString());
            records.Add([.. fields]);
        }
        return records;
    }

    [GeneratedRegex(@"^visitorID=([0-9a-fA-F]{8,40})(?: ?\(\d+\))?\.csv$")]
    private static partial Regex FileName();
    [GeneratedRegex(@"\[([^\]\n]+)\]\((https?://[^)\s]+)\)")]
    private static partial Regex MarkdownLink();
}
