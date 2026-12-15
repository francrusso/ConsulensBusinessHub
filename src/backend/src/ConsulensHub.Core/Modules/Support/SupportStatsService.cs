using ConsulensHub.Core.Common;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support;

public sealed record CountItem(string Key, string Label, int Count);

public sealed record DayCount(DateOnly Date, int Count);

/// <summary>Durations in working minutes (office hours only, D-035): median and average over the conversations that have one.</summary>
public sealed record DurationStats(int Count, int? MedianMinutes, int? AverageMinutes);

/// <summary>First responses within their target (D-036, D-107), by kind and in total.</summary>
public sealed record SlaStats(int Measured, int Met, IReadOnlyList<SlaKindStats> ByKind);

public sealed record SlaKindStats(SlaKind Kind, int TargetMinutes, int Measured, int Met);

public sealed record RatingStats(int Count, double? Average, IReadOnlyList<int> Distribution);

public sealed record SupportStats(DateOnly From, DateOnly To, int Conversations, int Resolved, int OpenNow,
    IReadOnlyList<DayCount> PerDay, IReadOnlyList<CountItem> ByChannel, IReadOnlyList<CountItem> ByCategory,
    DurationStats FirstResponse, DurationStats Resolution, SlaStats Sla, RatingStats Ratings);

/// <summary>
/// Support statistics (REQ-SUP-011, D-039), computed when asked from conversations, events and ratings: at 300–1.000
/// conversations a month (D-098) no summary table is needed. The period is in office days (Europe/Rome), at most one year.
/// Times count only office hours; SLA compliance is measured on the first response against the target of its kind.
/// </summary>
public sealed class SupportStatsService(HubDbContext db, SupportSettingsService settings, IOptions<SupportOptions> options, TimeProvider clock)
{
    public const int MaxDays = 366;

    private static readonly Dictionary<ConversationChannel, string> ChannelLabels = new()
    {
        [ConversationChannel.PlatformChat] = "Chat Piattaforma", [ConversationChannel.WebsiteChat] = "Chat sito", [ConversationChannel.Email] = "Email",
    };

    public async Task<SupportStats> GetAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
        var last = to ?? today;
        var first = from ?? last.AddDays(-29);
        if (first > last) throw HubException.Validation("La data di inizio è dopo quella di fine.");
        if (last.DayNumber - first.DayNumber + 1 > MaxDays) throw HubException.Validation($"Il periodo può essere al massimo di {MaxDays} giorni.");
        var start = Utc(first, zone);
        var end = Utc(last.AddDays(1), zone);

        var config = await settings.ConfigAsync(ct);
        // The Tidio history (D-112) is left out: the statistics measure the work done in the Hub.
        var rows = await db.Set<SupportConversation>().AsNoTracking()
            .Where(c => c.Source == SupportSource.Hub && c.CreatedAt >= start && c.CreatedAt < end).ToListAsync(ct);
        var categories = await db.Set<SupportCategory>().AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var openNow = await db.Set<SupportConversation>().CountAsync(c =>
            c.Status == ConversationStatus.New || c.Status == ConversationStatus.Assigned || c.Status == ConversationStatus.WaitingOnCustomer, ct);

        var perDay = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays)
            .GroupJoin(rows, d => d, c => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.CreatedAt, zone).DateTime), (d, cs) => new DayCount(d, cs.Count()))
            .ToList();
        var byChannel = Enum.GetValues<ConversationChannel>()
            .Select(ch => new CountItem(ch.ToString(), ChannelLabels[ch], rows.Count(c => c.Channel == ch))).ToList();
        var byCategory = rows.GroupBy(c => c.CategoryId)
            .Select(g => g.Key is { } id && categories.TryGetValue(id, out var cat)
                ? new CountItem(id.ToString(), cat.Name, g.Count())
                : new CountItem("none", "Senza categoria", g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Label).ToList();

        var firstResponses = rows.Where(c => c.FirstResponseAt is not null)
            .Select(c => (Conversation: c, Minutes: config.Calendar.WorkingMinutes(c.CreatedAt, c.FirstResponseAt!.Value))).ToList();
        var resolutions = rows.Where(c => c.ResolvedAt is not null || c.ClosedAt is not null)
            .Select(c => config.Calendar.WorkingMinutes(c.CreatedAt, c.ResolvedAt ?? c.ClosedAt!.Value)).ToList();

        var sla = firstResponses.Select(x =>
        {
            var fiscal = x.Conversation.CategoryId is { } id && categories.TryGetValue(id, out var cat) && cat.RouteToCustomerMicroTeam;
            var kind = fiscal ? SlaKind.Fiscal : x.Conversation.Channel == ConversationChannel.Email || x.Conversation.OpenedOutOfHours ? SlaKind.Ticket : SlaKind.Chat;
            return (Kind: kind, Met: x.Minutes <= SupportSla.TargetMinutes(kind, config));
        }).ToList();
        var byKind = Enum.GetValues<SlaKind>().Select(k => new SlaKindStats(k, SupportSla.TargetMinutes(k, config), sla.Count(s => s.Kind == k), sla.Count(s => s.Kind == k && s.Met))).ToList();

        var rated = rows.Where(c => c.Rating is not null).Select(c => c.Rating!.Value).ToList();
        var ratings = new RatingStats(rated.Count, rated.Count == 0 ? null : Math.Round(rated.Average(), 1),
            Enumerable.Range(1, 5).Select(score => rated.Count(r => r == score)).ToList());

        return new SupportStats(first, last, rows.Count, rows.Count(c => c.ResolvedAt is not null || c.ClosedAt is not null), openNow, perDay,
            byChannel, byCategory, Durations(firstResponses.Select(x => x.Minutes).ToList()), Durations(resolutions),
            new SlaStats(sla.Count, sla.Count(s => s.Met), byKind), ratings);
    }

    private static DurationStats Durations(List<double> minutes)
    {
        if (minutes.Count == 0) return new DurationStats(0, null, null);
        var sorted = minutes.Order().ToList();
        var mid = sorted.Count / 2;
        var median = sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        return new DurationStats(sorted.Count, (int)Math.Round(median), (int)Math.Round(sorted.Average()));
    }

    private static DateTimeOffset Utc(DateOnly day, TimeZoneInfo zone) =>
        new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), zone), TimeSpan.Zero);
}
