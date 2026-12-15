using System.Globalization;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>
/// Office hours and holidays in the office time zone (D-035). SLA times count only the minutes inside the office hours
/// of working days (D-036): a ticket arrived on Friday at 17:00 has waited 30 minutes on Monday at 9:00.
/// </summary>
public sealed class SupportCalendar
{
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    private readonly TimeZoneInfo _zone;
    private readonly Dictionary<DayOfWeek, (TimeOnly Opens, TimeOnly Closes)> _hours;
    private readonly HashSet<DateOnly> _holidays;

    public SupportCalendar(TimeZoneInfo zone, IEnumerable<(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes)> hours, IEnumerable<DateOnly> holidays)
    {
        _zone = zone;
        _hours = hours.Where(h => h.Closes > h.Opens).ToDictionary(h => h.Day, h => (h.Opens, h.Closes));
        _holidays = holidays.ToHashSet();
    }

    public bool IsOpen(DateTimeOffset at)
    {
        var local = TimeZoneInfo.ConvertTime(at, _zone);
        var date = DateOnly.FromDateTime(local.DateTime);
        if (_holidays.Contains(date) || !_hours.TryGetValue(local.DayOfWeek, out var h)) return false;
        var time = TimeOnly.FromDateTime(local.DateTime);
        return time >= h.Opens && time < h.Closes;
    }

    /// <summary>A day with office hours that is not a holiday.</summary>
    public bool IsWorkingDay(DateOnly day) => !_holidays.Contains(day) && _hours.ContainsKey(day.DayOfWeek);

    /// <summary>Minutes of office time between two instants (0 if <paramref name="to"/> is not after <paramref name="from"/>).</summary>
    public double WorkingMinutes(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from) return 0;
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, _zone).DateTime);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(to, _zone).DateTime);
        if (last.DayNumber - first.DayNumber > 1000) last = first.AddDays(1000); // far beyond any target: no need to count further
        double total = 0;
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            if (_holidays.Contains(day) || !_hours.TryGetValue(day.DayOfWeek, out var h)) continue;
            var opens = ToUtc(day, h.Opens);
            var closes = ToUtc(day, h.Closes);
            var start = opens > from ? opens : from;
            var end = closes < to ? closes : to;
            if (end > start) total += (end - start).TotalMinutes;
        }
        return total;
    }

    /// <summary>Average length of an open day, to turn "working days" into minutes (2 days at 9:00–17:30 = 1020 minutes).</summary>
    public double MinutesPerWorkingDay => _hours.Count == 0 ? 0 : _hours.Values.Average(h => (h.Closes - h.Opens).TotalMinutes);

    /// <summary>"lunedì–venerdì, 9:00–17:30", or the single days when they differ.</summary>
    public string Describe()
    {
        if (_hours.Count == 0) return "nessun orario configurato";
        var days = Enumerable.Range(0, 7).Select(i => (DayOfWeek)((i + 1) % 7)).Where(_hours.ContainsKey).ToList(); // Monday first
        var distinct = days.Select(d => _hours[d]).Distinct().ToList();
        var consecutive = days.Select(Order).Zip(days.Skip(1).Select(Order), (a, b) => b - a).All(step => step == 1);
        if (distinct.Count == 1 && consecutive)
        {
            var span = days.Count == 1 ? DayName(days[0]) : $"{DayName(days[0])}–{DayName(days[^1])}";
            return $"{span}, {Range(distinct[0])}";
        }
        return string.Join("; ", days.Select(d => $"{DayName(d)} {Range(_hours[d])}"));

        static int Order(DayOfWeek d) => d == DayOfWeek.Sunday ? 7 : (int)d;
        static string DayName(DayOfWeek d) => Italian.DateTimeFormat.GetDayName(d);
        static string Range((TimeOnly Opens, TimeOnly Closes) h) => $"{h.Opens:H:mm}–{h.Closes:H:mm}";
    }

    private DateTimeOffset ToUtc(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        // A time skipped by the change to summer time does not exist: the next valid hour is used.
        if (_zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, _zone), TimeSpan.Zero);
    }
}
