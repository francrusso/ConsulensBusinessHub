using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>Office hours and holidays (D-035): Monday–Friday 9:00–17:30 Rome time unless configured otherwise.</summary>
public sealed class SupportSchedule(HubDbContext db, IOptions<SupportOptions> options, TimeProvider clock)
{
    public async Task<bool> IsOpenAsync(CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone);
        var date = DateOnly.FromDateTime(local.DateTime);
        if (await db.Set<Holiday>().AnyAsync(h => h.Date == date, ct)) return false;
        var day = local.DayOfWeek;
        var hours = await db.Set<BusinessHours>().AsNoTracking().SingleOrDefaultAsync(h => h.DayOfWeek == day, ct);
        var time = TimeOnly.FromDateTime(local.DateTime);
        return hours is not null && time >= hours.OpensAt && time < hours.ClosesAt;
    }

    public const string ClosedMessage =
        "Grazie per averci scritto. In questo momento siamo chiusi (lunedì–venerdì, 9:00–17:30): ti rispondiamo appena possibile, anche via email.";
}
