using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConsulensHub.Core.Modules.Automations;

/// <summary>What the Worker has to ask Elsa: runs to start, and waiting runs whose event has happened.</summary>
public sealed record DispatchResult(IReadOnlyList<long> Start, IReadOnlyList<(long RunId, string ElsaInstanceId)> Resume, int Events);

/// <summary>
/// Reads the new events (REQ-AUT-003, 010): starts the active automations they match, once per automation and event; wakes the runs waiting for
/// that event of the same person. Guards: events too deep in a chain of automations are dropped; over the hourly limit the automation pauses.
/// </summary>
public sealed class AutomationDispatcher(HubDbContext db, TimeProvider clock, AuditTrail audit, NotificationService notifications,
    ILogger<AutomationDispatcher> log)
{
    public const int Batch = 200;
    public static readonly TimeSpan StartRecovery = TimeSpan.FromMinutes(2);

    public async Task<DispatchResult> DispatchAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var events = await db.Set<AutomationEvent>().Where(e => e.ProcessedAt == null).OrderBy(e => e.Id).Take(Batch).ToListAsync(ct);
        var start = new List<long>();
        var resume = new List<(long, string)>();
        if (events.Count > 0)
        {
            var kinds = events.Select(e => e.Kind).Distinct().ToList();
            var automations = await db.Set<Automation>().Where(a => a.State == AutomationState.Active && a.ActiveTrigger != null && kinds.Contains(a.ActiveTrigger))
                .ToListAsync(ct);
            var graphs = new Dictionary<long, AutomationGraph>();
            foreach (var a in automations)
                graphs[a.Id] = AutomationGraph.Parse(await db.Set<AutomationVersion>().AsNoTracking()
                    .Where(v => v.AutomationId == a.Id && v.Number == a.ActiveVersionNumber).Select(v => v.Graph).SingleAsync(ct));
            var newRuns = new List<AutomationRun>();
            foreach (var e in events)
            {
                e.Processed(now);
                if (e.Depth > AutomationEvent.MaxDepth)
                {
                    log.LogWarning("Automation event {EventId} ({Kind}) dropped: chain deeper than {Max}", e.Id, e.Kind, AutomationEvent.MaxDepth);
                    continue;
                }
                await WakeWaitingAsync(e, resume, ct);
                foreach (var a in automations.Where(a => a.ActiveTrigger == e.Kind && a.State == AutomationState.Active))
                {
                    if (!AutomationRules.StartMatches(graphs[a.Id].StartNode, e, a.Id)) continue;
                    if (await db.Set<AutomationRun>().AnyAsync(r => r.AutomationId == a.Id && r.EventId == e.Id, ct)) continue;
                    var lastHour = await db.Set<AutomationRun>().CountAsync(r => r.AutomationId == a.Id && r.StartedAt >= now.AddHours(-1), ct)
                                   + newRuns.Count(r => r.AutomationId == a.Id);
                    if (lastHour >= a.HourlyLimit)
                    {
                        a.Pause(PauseReason.RateLimit, null, now);
                        audit.Record(null, "automation.paused_rate_limit", AutomationService.EntityType, a.Id, after: new { a.State, a.HourlyLimit });
                        await notifications.NotifyAsync(a.CreatedByStaffUserId, NotificationKind.AutomationPaused, $"{a.Number} · {a.Name} sospesa",
                            $"Più di {a.HourlyLimit} esecuzioni in un'ora: l'automazione si è sospesa da sola. Controllala prima di riprenderla.",
                            $"/automazioni/{a.Id}", null, null, $"automation-paused:{a.Id}:{now.UtcTicks}", ct);
                        continue;
                    }
                    var run = AutomationRun.Start(a, e, e.CustomerId, e.ContactId, now);
                    db.Set<AutomationRun>().Add(run);
                    newRuns.Add(run);
                }
            }
            await db.SaveChangesAsync(ct);
            start.AddRange(newRuns.Select(r => r.Id));
        }

        // Waits for an event whose maximum time ran out: resumed on the "timeout" branch (the run still has WaitingForEvent set).
        var expired = await db.Set<AutomationRun>().Where(r => r.State == RunState.Waiting && r.WaitingForEvent != null && r.ElsaInstanceId != null
                && r.WaitingUntil != null && r.WaitingUntil <= now)
            .Select(r => new { r.Id, r.ElsaInstanceId }).Take(Batch).ToListAsync(ct);
        resume.AddRange(expired.Where(x => resume.All(r => r.Item1 != x.Id)).Select(x => (x.Id, x.ElsaInstanceId!)));

        // A run created but never handed to Elsa (the Worker stopped in between) is started again.
        var stuck = await db.Set<AutomationRun>().Where(r => r.State == RunState.Running && r.ElsaInstanceId == null && r.StartedAt < now - StartRecovery)
            .Select(r => r.Id).Take(Batch).ToListAsync(ct);
        start.AddRange(stuck.Where(id => !start.Contains(id)));
        return new(start, resume, events.Count);
    }

    private async Task WakeWaitingAsync(AutomationEvent e, List<(long, string)> resume, CancellationToken ct)
    {
        if (e.CustomerId is null && e.ContactId is null) return;
        var waiting = await db.Set<AutomationRun>().Where(r => r.State == RunState.Waiting && r.WaitingForEvent == e.Kind && r.ElsaInstanceId != null
                && r.EventId != e.Id && (e.CustomerId != null && r.CustomerId == e.CustomerId || e.ContactId != null && r.ContactId == e.ContactId))
            .ToListAsync(ct);
        foreach (var r in waiting)
        {
            r.EventArrived();
            resume.Add((r.Id, r.ElsaInstanceId!));
        }
    }
}
