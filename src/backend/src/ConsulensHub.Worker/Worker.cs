namespace ConsulensHub.Worker;

/// <summary>
/// Background host for the Hub: outbox to the Platform, periodic checks (failed renewals),
/// search index refresh. Jobs are added with the Phase 1 features.
/// </summary>
public sealed class Worker(ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("ConsulensHub Worker started");
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            logger.LogDebug("Worker heartbeat");
        }
    }
}
