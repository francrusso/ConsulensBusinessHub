using System.Diagnostics;
using System.Globalization;
using System.Text;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Tasks;

/// <summary>Configuration "Modules:Projects" of the second release (SECURITY §16.4).</summary>
public sealed class ProjectsOptions
{
    public const string SectionName = "Modules:Projects";
    /// <summary>The report by person stays off until the duties towards the staff are settled (OI-37).</summary>
    public bool TimeReportEnabled { get; set; }
}

public sealed record TimerView(long TaskId, string TaskTitle, DateTimeOffset StartedAt);

public sealed record TimeEntryView(Guid Id, long TaskId, DateOnly Day, int Minutes, string? Note, TimeEntrySource Source, int Version);

/// <summary>The time of a task: one's own entries, one's total and the total of everyone (never split by person, D-143).</summary>
public sealed record TaskTimeView(IReadOnlyList<TimeEntryView> Mine, int MyMinutes, int TotalMinutes, int? EstimateMinutes, TimerView? MyTimer);

public sealed record MyTimeRow(Guid Id, DateOnly Day, int Minutes, string? Note, long TaskId, string TaskTitle, long? ProjectId, string? ProjectName,
    CustomerRefView? Customer, int Version);

public sealed record MyTimeView(DateOnly From, DateOnly To, IReadOnlyList<MyTimeRow> Entries, int TotalMinutes);

public sealed record NamedMinutes(string Key, string Name, int Minutes);

public sealed record CustomerTimeView(int MonthMinutes, int Last12MonthsMinutes, IReadOnlyList<NamedMinutes> ByMonth, IReadOnlyList<NamedMinutes> ByProject);

public sealed record TimeReportRow(Guid StaffUserId, string StaffName, int? CustomerId, string CustomerName, int Minutes);

public sealed record TimeReportView(string Month, IReadOnlyList<TimeReportRow> Rows, int TotalMinutes);

/// <summary>
/// Time tracking (B.19, REQ-PRJ-206…210, D-142, D-143): a timer or manual entries on tasks; everyone sees only their own entries; totals by task,
/// project and customer carry no person; the report by person needs "time.report" and is logged in the access log.
/// </summary>
public sealed class TimeTrackingService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, NotificationService notifications,
    IOptions<SupportOptions> support, IOptions<ProjectsOptions> options, TimeProvider clock)
{
    public const string EntityType = "TimeEntry";
    /// <summary>A timer left on longer stops by itself at this length (B.19).</summary>
    public static readonly TimeSpan MaxTimer = TimeSpan.FromHours(12);

    // ---------------------------------------------------------------- timer

    public async Task<TimerView?> TimerAsync(Guid me, CancellationToken ct)
    {
        var timer = await db.Set<RunningTimer>().AsNoTracking().SingleOrDefaultAsync(t => t.StaffUserId == me, ct);
        return timer is null ? null : await ViewAsync(timer, ct);
    }

    /// <summary>Starts a timer on a task; one already running is stopped and saved first.</summary>
    public async Task<TimerView> StartAsync(Guid me, long taskId, CancellationToken ct)
    {
        await RequireTaskAsync(taskId, ct);
        var current = await db.Set<RunningTimer>().SingleOrDefaultAsync(t => t.StaffUserId == me, ct);
        if (current is not null)
        {
            if (current.TaskId == taskId) return await ViewAsync(current, ct);
            await StopTimerAsync(me, current, clock.GetUtcNow(), ct);
            await db.SaveChangesAsync(ct);
        }
        var timer = RunningTimer.Start(me, taskId, clock.GetUtcNow());
        db.Set<RunningTimer>().Add(timer);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(timer, ct);
    }

    /// <summary>Stops the timer and turns it into entries, one per day (Rome time). Null when none was running.</summary>
    public async Task<IReadOnlyList<TimeEntryView>?> StopAsync(Guid me, CancellationToken ct)
    {
        var timer = await db.Set<RunningTimer>().SingleOrDefaultAsync(t => t.StaffUserId == me, ct);
        if (timer is null) return null;
        var entries = await StopTimerAsync(me, timer, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return entries.Select(View).ToList();
    }

    /// <summary>Worker: timers on longer than 12 hours stop at 12 hours and the person is told (B.19). Returns how many.</summary>
    public async Task<int> StopForgottenTimersAsync(CancellationToken ct)
    {
        var limit = clock.GetUtcNow() - MaxTimer;
        var timers = await db.Set<RunningTimer>().Where(t => t.StartedAt <= limit).ToListAsync(ct);
        foreach (var timer in timers)
        {
            var title = await db.Set<WorkTask>().Where(t => t.Id == timer.TaskId).Select(t => t.Title).SingleOrDefaultAsync(ct) ?? "attività";
            await StopTimerAsync(timer.StaffUserId, timer, timer.StartedAt + MaxTimer, ct);
            await notifications.NotifyAsync(timer.StaffUserId, NotificationKind.TimerAutoStopped, "Timer fermato dopo 12 ore",
                $"Il timer su \"{title}\" era acceso da 12 ore: è stato fermato e il tempo registrato. Correggilo se serve.", $"/attivita/{timer.TaskId}",
                null, null, $"timer-stopped:{timer.StaffUserId}:{timer.StartedAt.UtcTicks}", ct);
        }
        if (timers.Count > 0) await db.SaveChangesAsync(ct);
        return timers.Count;
    }

    private async Task<List<TimeEntry>> StopTimerAsync(Guid me, RunningTimer timer, DateTimeOffset end, CancellationToken ct)
    {
        if (end - timer.StartedAt > MaxTimer) end = timer.StartedAt + MaxTimer;
        db.Set<RunningTimer>().Remove(timer);
        var zone = Zone();
        var entries = new List<TimeEntry>();
        var from = timer.StartedAt;
        // One entry per local day the timer ran on.
        while (from < end)
        {
            var local = TimeZoneInfo.ConvertTime(from, zone);
            var nextMidnight = new DateTimeOffset(local.Date.AddDays(1), zone.GetUtcOffset(local.Date.AddDays(1)));
            var until = nextMidnight < end ? nextMidnight : end;
            var minutes = (int)Math.Round((until - from).TotalMinutes, MidpointRounding.AwayFromZero);
            if (minutes >= 1)
                entries.Add(TimeEntry.Create(timer.TaskId, me, DateOnly.FromDateTime(local.Date), Math.Min(minutes, TimeEntry.MaxMinutes), null,
                    TimeEntrySource.Timer, clock.GetUtcNow()));
            from = until;
        }
        db.Set<TimeEntry>().AddRange(entries);
        foreach (var e in entries) audit.Record(me, "time.entry_created", EntityType, e.Id, after: e.AuditView());
        await Task.CompletedTask;
        return entries;
    }

    // ---------------------------------------------------------------- entries

    public async Task<TaskTimeView> TaskTimeAsync(Guid me, long taskId, CancellationToken ct)
    {
        var task = await RequireTaskAsync(taskId, ct);
        var mine = await db.Set<TimeEntry>().AsNoTracking().Where(e => e.TaskId == taskId && e.StaffUserId == me)
            .OrderByDescending(e => e.Day).ThenByDescending(e => e.CreatedAt).ToListAsync(ct);
        var total = await db.Set<TimeEntry>().Where(e => e.TaskId == taskId).SumAsync(e => (int?)e.Minutes, ct) ?? 0;
        var timer = await db.Set<RunningTimer>().AsNoTracking().SingleOrDefaultAsync(t => t.StaffUserId == me && t.TaskId == taskId, ct);
        return new TaskTimeView(mine.Select(View).ToList(), mine.Sum(e => e.Minutes), total, task.EstimateMinutes,
            timer is null ? null : new TimerView(taskId, task.Title, timer.StartedAt));
    }

    public async Task<TimeEntryView> AddAsync(Guid me, long taskId, DateOnly day, int minutes, string? note, CancellationToken ct)
    {
        await RequireTaskAsync(taskId, ct);
        var entry = TimeEntry.Create(taskId, me, day, minutes, note, TimeEntrySource.Manual, clock.GetUtcNow());
        db.Set<TimeEntry>().Add(entry);
        audit.Record(me, "time.entry_created", EntityType, entry.Id, after: entry.AuditView());
        await db.SaveChangesAsync(ct);
        return View(entry);
    }

    public async Task<TimeEntryView> UpdateAsync(Guid me, Guid id, int? expectedVersion, DateOnly? day, int? minutes, string? note, bool clearNote, CancellationToken ct)
    {
        var entry = await OwnAsync(me, id, ct);
        VersionCheck.Ensure(entry, expectedVersion);
        var before = entry.AuditView();
        entry.Set(day ?? entry.Day, minutes ?? entry.Minutes, clearNote ? null : note ?? entry.Note);
        audit.Record(me, "time.entry_updated", EntityType, entry.Id, before, entry.AuditView());
        await db.SaveChangesAsync(ct);
        return View(entry);
    }

    public async Task DeleteAsync(Guid me, Guid id, int? expectedVersion, CancellationToken ct)
    {
        var entry = await OwnAsync(me, id, ct);
        VersionCheck.Ensure(entry, expectedVersion);
        db.Set<TimeEntry>().Remove(entry);
        audit.Record(me, "time.entry_deleted", EntityType, entry.Id, entry.AuditView());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>"Il mio tempo" (REQ-PRJ-209): at most 93 days at a time.</summary>
    public async Task<MyTimeView> MyTimeAsync(Guid me, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var end = to ?? Today();
        var start = from ?? end.AddDays(-6);
        if (start > end) throw HubException.Validation("Il periodo non è valido.");
        if (end.DayNumber - start.DayNumber > 92) throw HubException.Validation("Al massimo tre mesi alla volta.");
        var rows = await db.Set<TimeEntry>().AsNoTracking().Where(e => e.StaffUserId == me && e.Day >= start && e.Day <= end)
            .Join(db.Set<WorkTask>(), e => e.TaskId, t => t.Id, (e, t) => new { e, t.Title, t.ProjectId, t.CustomerId })
            .OrderByDescending(x => x.e.Day).ThenByDescending(x => x.e.CreatedAt).ToListAsync(ct);
        var projectIds = rows.Where(r => r.ProjectId is not null).Select(r => r.ProjectId!.Value).Distinct().ToList();
        var projects = await db.Set<Projects.Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var customers = await CustomerNamesAsync(rows.Where(r => r.CustomerId is not null).Select(r => r.CustomerId!.Value), ct);
        return new MyTimeView(start, end, rows.Select(r => new MyTimeRow(r.e.Id, r.e.Day, r.e.Minutes, r.e.Note, r.e.TaskId, r.Title, r.ProjectId,
            r.ProjectId is { } pid ? projects.GetValueOrDefault(pid) : null,
            r.CustomerId is { } cid ? new CustomerRefView(cid, customers.GetValueOrDefault(cid, $"Cliente {cid}"), null) : null, r.e.Version)).ToList(),
            rows.Sum(r => r.e.Minutes));
    }

    // ---------------------------------------------------------------- totals and report

    /// <summary>Time of a customer (REQ-PRJ-208): tasks of the customer or of one of their cases; no person.</summary>
    public async Task<CustomerTimeView> CustomerTimeAsync(int customerId, CancellationToken ct)
    {
        var today = Today();
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var yearStart = monthStart.AddMonths(-11);
        var caseIds = db.Set<Cases.Case>().Where(c => c.CustomerId == customerId).Select(c => c.Id);
        var rows = await db.Set<TimeEntry>().AsNoTracking().Where(e => e.Day >= yearStart)
            .Join(db.Set<WorkTask>(), e => e.TaskId, t => t.Id, (e, t) => new { e.Day, e.Minutes, t.ProjectId, t.CustomerId, t.CaseId })
            .Where(x => x.CustomerId == customerId || (x.CaseId != null && caseIds.Contains(x.CaseId.Value)))
            .ToListAsync(ct);
        var projectIds = rows.Where(r => r.ProjectId is not null).Select(r => r.ProjectId!.Value).Distinct().ToList();
        var projects = await db.Set<Projects.Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var it = CultureInfo.GetCultureInfo("it-IT");
        var byMonth = Enumerable.Range(0, 12).Select(i => yearStart.AddMonths(i)).Select(m => new NamedMinutes(m.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            m.ToString("MMM yyyy", it), rows.Where(r => r.Day.Year == m.Year && r.Day.Month == m.Month).Sum(r => r.Minutes))).ToList();
        var byProject = rows.GroupBy(r => r.ProjectId).Select(g => new NamedMinutes(g.Key?.ToString(CultureInfo.InvariantCulture) ?? "",
            g.Key is { } pid ? projects.GetValueOrDefault(pid, "Progetto") : "Fuori dai progetti", g.Sum(r => r.Minutes))).OrderByDescending(x => x.Minutes).ToList();
        return new CustomerTimeView(rows.Where(r => r.Day >= monthStart).Sum(r => r.Minutes), rows.Sum(r => r.Minutes), byMonth, byProject);
    }

    /// <summary>
    /// Monthly report by person and customer (REQ-PRJ-210): only with "time.report" (checked by the endpoint) and when switched on; every reading
    /// goes in the access log.
    /// </summary>
    public async Task<TimeReportView> ReportAsync(Guid me, string month, Guid? staffId, int? customerId, CancellationToken ct, bool export = false)
    {
        if (!options.Value.TimeReportEnabled)
            throw HubException.Unavailable("Il rapporto del tempo per persona non è ancora attivo (OI-37).");
        if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
            throw HubException.Validation("Il mese va indicato come AAAA-MM.");
        var last = first.AddMonths(1).AddDays(-1);
        var q = db.Set<TimeEntry>().AsNoTracking().Where(e => e.Day >= first && e.Day <= last);
        if (staffId is { } s) q = q.Where(e => e.StaffUserId == s);
        var rows = await q.Join(db.Set<WorkTask>(), e => e.TaskId, t => t.Id, (e, t) => new { e.StaffUserId, e.Minutes, t.CustomerId, t.CaseId }).ToListAsync(ct);
        var caseIds = rows.Where(r => r.CustomerId is null && r.CaseId is not null).Select(r => r.CaseId!.Value).Distinct().ToList();
        var caseCustomers = await db.Set<Cases.Case>().AsNoTracking().Where(c => caseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.CustomerId, ct);
        var withCustomer = rows.Select(r => new { r.StaffUserId, r.Minutes, CustomerId = r.CustomerId ?? (r.CaseId is { } c ? caseCustomers.GetValueOrDefault(c) : (int?)null) })
            .Where(r => customerId is null || r.CustomerId == customerId).ToList();
        var staffIds = withCustomer.Select(r => r.StaffUserId).Distinct().ToList();
        var staff = await db.StaffUsers.AsNoTracking().Where(x => staffIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var customers = await CustomerNamesAsync(withCustomer.Where(r => r.CustomerId is not null).Select(r => r.CustomerId!.Value), ct);
        var report = withCustomer.GroupBy(r => (r.StaffUserId, r.CustomerId)).Select(g => new TimeReportRow(g.Key.StaffUserId,
                staff.GetValueOrDefault(g.Key.StaffUserId, "—"), g.Key.CustomerId,
                g.Key.CustomerId is { } cid ? customers.GetValueOrDefault(cid, $"Cliente {cid}") : "Senza cliente", g.Sum(r => r.Minutes)))
            .OrderBy(r => r.StaffName).ThenByDescending(r => r.Minutes).ToList();
        var filter = $"{(export ? "csv" : "view")}:{month}:{staffId?.ToString("N")[..8] ?? "*"}:{customerId?.ToString(CultureInfo.InvariantCulture) ?? "*"}";
        db.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), me, customerId, "TimeReport", Activity.Current?.TraceId.ToString(), filter));
        await db.SaveChangesAsync(ct);
        return new TimeReportView(month, report, report.Sum(r => r.Minutes));
    }

    /// <summary>The report as CSV (semicolon, for Excel in Italian); generated on the fly, never stored (SECURITY §16.3).</summary>
    public static string ToCsv(TimeReportView report)
    {
        var sb = new StringBuilder("Mese;Persona;Cliente;Ore;Minuti\r\n");
        foreach (var r in report.Rows)
            sb.Append(report.Month).Append(';').Append(Csv(r.StaffName)).Append(';').Append(Csv(r.CustomerName)).Append(';')
                .Append((r.Minutes / 60m).ToString("0.00", CultureInfo.GetCultureInfo("it-IT"))).Append(';').Append(r.Minutes).Append("\r\n");
        return sb.ToString();
    }

    private static string Csv(string value)
    {
        // A cell starting with = + - @ would be read as a formula by spreadsheets.
        var v = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return v.Contains(';') || v.Contains('"') || v.Contains('\n') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    // ---------------------------------------------------------------- helpers

    private async Task<WorkTask> RequireTaskAsync(long taskId, CancellationToken ct) =>
        await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId && t.DeletedAt == null, ct) ?? throw HubException.NotFound("Attività");

    private async Task<TimeEntry> OwnAsync(Guid me, Guid id, CancellationToken ct)
    {
        var entry = await db.Set<TimeEntry>().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw HubException.NotFound("Registrazione");
        // Someone else's entry is not even acknowledged (D-143).
        return entry.StaffUserId == me ? entry : throw HubException.NotFound("Registrazione");
    }

    private async Task<TimerView> ViewAsync(RunningTimer timer, CancellationToken ct) =>
        new(timer.TaskId, await db.Set<WorkTask>().Where(t => t.Id == timer.TaskId).Select(t => t.Title).SingleOrDefaultAsync(ct) ?? "", timer.StartedAt);

    private static TimeEntryView View(TimeEntry e) => new(e.Id, e.TaskId, e.Day, e.Minutes, e.Note, e.Source, e.Version);

    private async Task<Dictionary<int, string>> CustomerNamesAsync(IEnumerable<int> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        var rows = await platform.Customers.Where(c => list.Contains(c.CustomerId)).ToListAsync(ct);
        return rows.ToDictionary(c => c.CustomerId, c => !string.IsNullOrWhiteSpace(c.BusinessName) ? c.BusinessName! : $"{c.FirstName} {c.LastName}".Trim());
    }

    private TimeZoneInfo Zone() => TimeZoneInfo.FindSystemTimeZoneById(support.Value.TimeZone);

    private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Zone()).DateTime);
}
