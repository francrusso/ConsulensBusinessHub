using ConsulensHub.Core.Modules.Sync;
using ConsulensHub.Core.Persistence;

namespace ConsulensHub.Worker;

/// <summary>
/// Alignment with ActiveCampaign and ClickUp (D-159): every minute it checks what is due for each system and runs it, one system at a time
/// (SyncRunner decides: a run asked from the status page, the nightly full run, or the incremental one every 15 minutes).
/// With the alignment switched off (Modules:Sync:*:Enabled) it does nothing.
/// </summary>
public sealed class SyncWorker(IServiceScopeFactory scopes, ILogger<SyncWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Check = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Check);
        do
        {
            foreach (var system in SyncSystems.All)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
                    var started = DateTimeOffset.UtcNow;
                    var ran = await scope.ServiceProvider.GetRequiredService<SyncRunner>().TickAsync(system, stoppingToken);
                    if (ran is { } kind)
                        logger.LogInformation("Alignment with {System} ({Kind}) done in {Seconds:0} s", system, kind, (DateTimeOffset.UtcNow - started).TotalSeconds);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The runner records the failures of a run; this is only for a failure around it (database not reachable).
                    logger.LogWarning("Alignment with {System} not checked: {Error}; retrying in {Check}", system, ex.GetType().Name, Check);
                }
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
