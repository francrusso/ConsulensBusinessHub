using System.Globalization;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>SLA targets of D-036, in the unit people think of them: chat in minutes, ticket in hours, fiscal question in days (all working time).</summary>
public sealed record SlaTargets(int ChatFirstResponseMinutes, int TicketFirstResponseHours, int FiscalResponseDays)
{
    public static readonly SlaTargets Default = new(5, 4, 2);
}

public sealed record OfficeHoursView(DayOfWeek DayOfWeek, TimeOnly OpensAt, TimeOnly ClosesAt);

public sealed record HolidayView(DateOnly Date, string Name);

/// <summary>The support configuration as one document; <see cref="Revision"/> is its ETag.</summary>
public sealed record SupportSettingsView(int AutoCloseDays, SlaTargets Sla, IReadOnlyList<OfficeHoursView> Hours,
    IReadOnlyList<HolidayView> Holidays, string HoursDescription, int Revision);

public sealed record SupportSettingsUpdate(int AutoCloseDays, SlaTargets Sla, IReadOnlyList<OfficeHoursView> Hours, IReadOnlyList<HolidayView> Holidays);

/// <summary>Configuration read once per request: calendar, automatic closing and SLA targets.</summary>
public sealed record SupportConfig(SupportCalendar Calendar, int AutoCloseDays, SlaTargets Sla, int Revision);

/// <summary>
/// Office hours, holidays, automatic closing and SLA targets (REQ-SUP-003, 010, 017; D-035, D-036, D-038, D-096).
/// Everybody reads them; only a Super Administrator changes them (API_SPECIFICATION §1 Assistenza), with audit.
/// </summary>
public sealed class SupportSettingsService(HubDbContext db, AuditTrail audit, IOptions<SupportOptions> options, TimeProvider clock)
{
    internal const string AutoCloseDaysKey = "Support:AutoCloseDays";
    internal const string ChatKey = "Support:Sla:ChatFirstResponseMinutes";
    internal const string TicketKey = "Support:Sla:TicketFirstResponseHours";
    internal const string FiscalKey = "Support:Sla:FiscalResponseDays";
    internal const string RevisionKey = "Support:Revision";
    private const int MaxHolidays = 200;

    private SupportConfig? _config;

    public async Task<SupportConfig> ConfigAsync(CancellationToken ct)
    {
        if (_config is not null) return _config;
        var settings = await db.Set<AppSetting>().AsNoTracking().Where(s => s.Key.StartsWith("Support:")).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var hours = await db.Set<BusinessHours>().AsNoTracking().ToListAsync(ct);
        var holidays = await db.Set<Holiday>().AsNoTracking().Select(h => h.Date).ToListAsync(ct);
        int Read(string key, int fallback) => settings.TryGetValue(key, out var v) && int.TryParse(v, CultureInfo.InvariantCulture, out var n) ? n : fallback;
        var calendar = new SupportCalendar(TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone),
            hours.Select(h => (h.DayOfWeek, h.OpensAt, h.ClosesAt)), holidays);
        var sla = new SlaTargets(Read(ChatKey, SlaTargets.Default.ChatFirstResponseMinutes), Read(TicketKey, SlaTargets.Default.TicketFirstResponseHours),
            Read(FiscalKey, SlaTargets.Default.FiscalResponseDays));
        return _config = new SupportConfig(calendar, Read(AutoCloseDaysKey, options.Value.AutoCloseDays), sla, Read(RevisionKey, 1));
    }

    public async Task<bool> IsOpenAsync(CancellationToken ct) => (await ConfigAsync(ct)).Calendar.IsOpen(clock.GetUtcNow());

    /// <summary>The automatic answer outside office hours (D-035), with the hours as configured.</summary>
    public async Task<string> ClosedMessageAsync(CancellationToken ct) =>
        $"Grazie per averci scritto. In questo momento siamo chiusi ({(await ConfigAsync(ct)).Calendar.Describe()}): ti rispondiamo appena possibile, anche via email.";

    public async Task<SupportSettingsView> GetAsync(CancellationToken ct)
    {
        var config = await ConfigAsync(ct);
        var hours = await db.Set<BusinessHours>().AsNoTracking().ToListAsync(ct);
        var holidays = await db.Set<Holiday>().AsNoTracking().OrderBy(h => h.Date).ToListAsync(ct);
        return new SupportSettingsView(config.AutoCloseDays, config.Sla,
            hours.OrderBy(h => h.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)h.DayOfWeek).Select(h => new OfficeHoursView(h.DayOfWeek, h.OpensAt, h.ClosesAt)).ToList(),
            holidays.Select(h => new HolidayView(h.Date, h.Name)).ToList(), config.Calendar.Describe(), config.Revision);
    }

    public async Task<SupportSettingsView> UpdateAsync(Guid me, int? expectedRevision, SupportSettingsUpdate update, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Orari, festività, chiusura automatica e SLA li cambia solo un Super Amministratore.");
        Validate(update);
        var before = await GetAsync(ct);
        if (expectedRevision is null)
            throw new HubException(HubErrorKind.PreconditionRequired, "Versione del dato mancante (If-Match). Ricarica e riprova.");
        if (expectedRevision != before.Revision) throw HubException.Stale();

        var now = clock.GetUtcNow();
        await SetAsync(AutoCloseDaysKey, update.AutoCloseDays, me, now, ct);
        await SetAsync(ChatKey, update.Sla.ChatFirstResponseMinutes, me, now, ct);
        await SetAsync(TicketKey, update.Sla.TicketFirstResponseHours, me, now, ct);
        await SetAsync(FiscalKey, update.Sla.FiscalResponseDays, me, now, ct);
        await SetAsync(RevisionKey, before.Revision + 1, me, now, ct);

        // Updated in place: a row removed and added again with the same key in one save is not allowed.
        var hours = await db.Set<BusinessHours>().ToListAsync(ct);
        db.Set<BusinessHours>().RemoveRange(hours.Where(h => update.Hours.All(u => u.DayOfWeek != h.DayOfWeek)));
        foreach (var u in update.Hours)
        {
            if (hours.SingleOrDefault(h => h.DayOfWeek == u.DayOfWeek) is { } existing) existing.Set(u.OpensAt, u.ClosesAt);
            else db.Set<BusinessHours>().Add(BusinessHours.Create(u.DayOfWeek, u.OpensAt, u.ClosesAt));
        }
        var holidays = await db.Set<Holiday>().ToListAsync(ct);
        db.Set<Holiday>().RemoveRange(holidays.Where(h => update.Holidays.All(u => u.Date != h.Date)));
        foreach (var u in update.Holidays)
        {
            if (holidays.SingleOrDefault(h => h.Date == u.Date) is { } existing) existing.Rename(u.Name);
            else db.Set<Holiday>().Add(Holiday.Create(u.Date, u.Name));
        }

        audit.Record(me, "support.settings_updated", "SupportSettings", "support",
            new { before.AutoCloseDays, before.Sla, before.Hours, before.Holidays },
            new { update.AutoCloseDays, update.Sla, update.Hours, update.Holidays });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) // includes concurrency: someone else saved the settings in the meantime
        {
            throw HubException.Stale();
        }
        _config = null;
        return await GetAsync(ct);
    }

    private static void Validate(SupportSettingsUpdate u)
    {
        if (u.AutoCloseDays is < 1 or > 90) throw HubException.Validation("La chiusura automatica va da 1 a 90 giorni.");
        if (u.Sla.ChatFirstResponseMinutes is < 1 or > 240) throw HubException.Validation("L'obiettivo per la chat va da 1 a 240 minuti.");
        if (u.Sla.TicketFirstResponseHours is < 1 or > 200) throw HubException.Validation("L'obiettivo per i ticket va da 1 a 200 ore lavorative.");
        if (u.Sla.FiscalResponseDays is < 1 or > 30) throw HubException.Validation("L'obiettivo per le domande fiscali va da 1 a 30 giorni lavorativi.");
        if (u.Hours.Count == 0) throw HubException.Validation("Serve almeno un giorno di apertura.");
        if (u.Hours.Select(h => h.DayOfWeek).Distinct().Count() != u.Hours.Count) throw HubException.Validation("Ogni giorno può comparire una sola volta.");
        if (u.Hours.Any(h => h.ClosesAt <= h.OpensAt)) throw HubException.Validation("L'orario di chiusura deve essere dopo quello di apertura.");
        if (u.Holidays.Count > MaxHolidays) throw HubException.Validation($"Al massimo {MaxHolidays} festività.");
        if (u.Holidays.Select(h => h.Date).Distinct().Count() != u.Holidays.Count) throw HubException.Validation("Ogni festività può comparire una sola volta.");
        if (u.Holidays.Any(h => (h.Name ?? "").Trim().Length is 0 or > 100)) throw HubException.Validation("Ogni festività deve avere un nome da 1 a 100 caratteri.");
    }

    private async Task SetAsync(string key, int value, Guid me, DateTimeOffset now, CancellationToken ct)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        if (await db.Set<AppSetting>().SingleOrDefaultAsync(s => s.Key == key, ct) is { } existing) existing.Set(text, me, now);
        else db.Set<AppSetting>().Add(AppSetting.Create(key, text, me, now));
    }
}
