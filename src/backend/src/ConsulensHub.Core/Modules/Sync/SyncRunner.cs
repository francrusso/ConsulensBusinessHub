using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Integration;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Sync;

public sealed record SyncStatusView(string System, bool Enabled, bool Configured, DateTimeOffset? LastSuccessAt, DateTimeOffset? LastIncrementalAt,
    DateTimeOffset? LastFullAt, int ConsecutiveFailures, string? LastError, bool Stale, string? RequestedKind, DateTimeOffset? NextFullAt,
    IReadOnlyList<SyncRunView> Runs);

public sealed record SyncRunView(long Id, string Kind, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int Read, int Created, int Updated,
    int Removed, string? Detail, string? Error);

/// <summary>
/// One check of the alignment with a system (REQ-SYN-001, 006, 007), called by the Worker every minute: it runs what is due (a run asked from
/// the status page, the nightly full run, or the incremental one every IntervalMinutes), keeps the state and the run log, and tells the
/// Super Admins once when a system has not been updated for StaleHours. A run that fails leaves the watermark where it was.
/// </summary>
public sealed class SyncRunner(HubDbContext db, IServiceProvider services, IOptionsMonitor<SyncOptions> options, TimeProvider clock)
{
    private static readonly TimeZoneInfo Office = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    public static string Job(string system, SyncKind kind) => $"sync.{system.ToLowerInvariant()}.{kind.ToString().ToLowerInvariant()}";

    public bool IsConfigured(string system) => system switch
    {
        SyncSystems.ActiveCampaign => services.GetService<IAcReader>()?.IsConfigured == true,
        SyncSystems.ClickUp => services.GetService<IClickUpReader>()?.IsConfigured == true,
        _ => false,
    };

    /// <summary>Runs what is due for the system, if anything; returns the kind that ran.</summary>
    public async Task<SyncKind?> TickAsync(string system, CancellationToken ct)
    {
        var o = options.CurrentValue;
        if (!o.IsEnabled(system) || !IsConfigured(system)) return null;
        var state = await StateAsync(system, ct);
        var now = clock.GetUtcNow();
        var prefix = $"sync.{system.ToLowerInvariant()}.";
        var lastAttempt = await db.Set<IntegrationRun>().AsNoTracking().Where(r => r.Job.StartsWith(prefix))
            .OrderByDescending(r => r.StartedAt).Select(r => (DateTimeOffset?)r.StartedAt).FirstOrDefaultAsync(ct);
        // A run asked from the status page goes at once; otherwise one run every IntervalMinutes at most, failed ones included, so a system
        // that is down is not called every minute. The first run, and the nightly one, read everything.
        var kind = state.TakeRequest()
            ?? (lastAttempt is { } last && last > now.AddMinutes(-Math.Max(1, o.IntervalMinutes)) ? null
            : state.LastFullAt is null || FullDue(state, now, o) ? SyncKind.Full
            : SyncKind.Incremental);
        if (kind is null)
        {
            await NotifyIfStaleAsync(state, now, o, ct);
            await db.SaveChangesAsync(ct);
            return null;
        }
        await db.SaveChangesAsync(ct);
        await RunAsync(state, kind.Value, o, ct);
        return kind;
    }

    private async Task RunAsync(SyncState state, SyncKind kind, SyncOptions o, CancellationToken ct)
    {
        var startedAt = clock.GetUtcNow();
        var run = IntegrationRun.Start(Job(state.System, kind), startedAt);
        db.Add(run);
        await db.SaveChangesAsync(ct);
        var since = kind == SyncKind.Full ? null : state.Watermark?.AddMinutes(-Math.Max(0, o.OverlapMinutes));
        try
        {
            // Each run works in its own scope: a failed run leaves nothing tracked in this one.
            using var scope = services.CreateScope();
            var counts = state.System == SyncSystems.ActiveCampaign
                ? await scope.ServiceProvider.GetRequiredService<AcSyncService>().RunAsync(kind, since, ct)
                : await scope.ServiceProvider.GetRequiredService<ClickUpSyncService>().RunAsync(kind, since, ct);
            var now = clock.GetUtcNow();
            run.Finish(counts.Read, counts.Created + counts.Updated + counts.Removed, 0,
                $"creati: {counts.Created}; aggiornati: {counts.Updated}; rimossi: {counts.Removed}; richieste: {counts.Requests}"
                + (counts.Notes.Count > 0 ? "; " + counts.Detail() : ""), null, now);
            state.Succeeded(kind, startedAt, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only the kind of failure and the technical message: never a response body or personal data (SECURITY §18.5).
            var error = $"{ex.GetType().Name}: {ex.Message}";
            run.Finish(0, 0, 0, null, error, clock.GetUtcNow());
            state.Failed(error);
            await NotifyIfStaleAsync(state, clock.GetUtcNow(), o, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task NotifyIfStaleAsync(SyncState state, DateTimeOffset now, SyncOptions o, CancellationToken ct)
    {
        if (!IsStale(state, now, o) || state.StaleNotifiedAt is not null) return;
        state.NotifiedStale(now);
        var notifications = services.GetRequiredService<NotificationService>();
        var admins = await db.StaffUsers.AsNoTracking().Where(s => s.IsSuperAdmin && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        foreach (var admin in admins)
            await notifications.NotifyAsync(admin, NotificationKind.SyncStale, $"{state.System} non aggiornato",
                $"L'ultimo allineamento riuscito è di più di {o.StaleHours} ore fa. I dati di {state.System} nel Hub potrebbero non essere aggiornati.",
                "/amministrazione/allineamento", null, null, $"sync-stale:{state.System}:{now:yyyyMMddHHmm}", ct);
    }

    public async Task<IReadOnlyList<SyncStatusView>> StatusAsync(Guid me, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        var o = options.CurrentValue;
        var now = clock.GetUtcNow();
        var states = await db.Set<SyncState>().AsNoTracking().ToDictionaryAsync(s => s.System, ct);
        var result = new List<SyncStatusView>();
        foreach (var system in SyncSystems.All)
        {
            var prefix = $"sync.{system.ToLowerInvariant()}.";
            var runs = await db.Set<IntegrationRun>().AsNoTracking().Where(r => r.Job.StartsWith(prefix))
                .OrderByDescending(r => r.StartedAt).Take(20).ToListAsync(ct);
            var s = states.GetValueOrDefault(system);
            result.Add(new SyncStatusView(system, o.IsEnabled(system), IsConfigured(system), s?.LastSuccessAt, s?.LastIncrementalAt, s?.LastFullAt,
                s?.ConsecutiveFailures ?? 0, s?.LastError, o.IsEnabled(system) && (s is null || IsStale(s, now, o)), s?.RequestedKind?.ToString(),
                o.IsEnabled(system) ? NextFull(now, o) : null,
                runs.Select(r => new SyncRunView(r.Id, r.Job.EndsWith(".full", StringComparison.Ordinal) ? "Full" : "Incremental", r.StartedAt, r.EndedAt,
                    r.Read, Count(r.Detail, "creati"), Count(r.Detail, "aggiornati"), Count(r.Detail, "rimossi"), r.Detail, r.Error)).ToList()));
        }
        return result;
    }

    /// <summary>Asks the Worker for a run now (REQ-SYN-006); refused while the system is switched off or one is already waiting.</summary>
    public async Task RequestAsync(Guid me, string system, SyncKind kind, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        if (!SyncSystems.All.Contains(system)) throw HubException.NotFound("Sistema");
        if (!options.CurrentValue.IsEnabled(system)) throw HubException.Validation($"L'allineamento con {system} è spento.");
        if (!IsConfigured(system)) throw HubException.Validation($"Manca la configurazione di {system} sul server.");
        var state = await StateAsync(system, ct);
        if (state.RequestedKind is not null) throw HubException.Conflict("C'è già un allineamento in attesa: parte entro un minuto.");
        state.Request(kind);
        services.GetRequiredService<Audit.AuditTrail>().Record(me, "sync.requested", "SyncState", system, null, new { System = system, Kind = kind.ToString() });
        await db.SaveChangesAsync(ct);
    }

    private async Task RequireSuperAdminAsync(Guid me, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Solo un Super Amministratore vede e avvia l'allineamento.");
    }

    private async Task<SyncState> StateAsync(string system, CancellationToken ct)
    {
        var state = await db.Set<SyncState>().SingleOrDefaultAsync(s => s.System == system, ct);
        if (state is null) { state = SyncState.For(system); db.Add(state); }
        return state;
    }

    private static bool IsStale(SyncState s, DateTimeOffset now, SyncOptions o) =>
        s.LastSuccessAt is not { } at || at < now.AddHours(-Math.Max(1, o.StaleHours));

    /// <summary>The nightly full run is due once the time of today's has passed and none has run since then.</summary>
    private static bool FullDue(SyncState s, DateTimeOffset now, SyncOptions o)
    {
        var today = TodayFullAt(now, o);
        if (now < today) today = today.AddDays(-1);
        return s.LastFullAt is null || s.LastFullAt < today;
    }

    private static DateTimeOffset NextFull(DateTimeOffset now, SyncOptions o)
    {
        var today = TodayFullAt(now, o);
        return today > now ? today : today.AddDays(1);
    }

    private static DateTimeOffset TodayFullAt(DateTimeOffset now, SyncOptions o)
    {
        var at = TimeOnly.TryParse(o.FullAt, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : new TimeOnly(2, 30);
        var local = TimeZoneInfo.ConvertTime(now, Office);
        var wall = local.Date + at.ToTimeSpan();
        return new DateTimeOffset(wall, Office.GetUtcOffset(wall));
    }

    private static int Count(string? detail, string key)
    {
        if (detail is null) return 0;
        var i = detail.IndexOf(key + ": ", StringComparison.Ordinal);
        if (i < 0) return 0;
        var start = i + key.Length + 2;
        var end = start;
        while (end < detail.Length && char.IsDigit(detail[end])) end++;
        return int.TryParse(detail.AsSpan(start, end - start), out var n) ? n : 0;
    }
}
