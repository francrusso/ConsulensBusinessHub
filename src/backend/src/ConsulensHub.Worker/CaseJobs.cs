using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;

namespace ConsulensHub.Worker;

/// <summary>Every 5 minutes: cases from the paid orders (REQ-PRA-001). Waits quietly until the Platform exposes the orders (D-081).</summary>
public sealed class CaseOrderWorker(IServiceScopeFactory scopes, ILogger<CaseOrderWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetService<HubDbContext>() is null || scope.ServiceProvider.GetService<PlatformDbContext>() is null) return;
            try
            {
                var result = await scope.ServiceProvider.GetRequiredService<CaseOrderImporter>().RunAsync(stoppingToken);
                if (result.Created > 0) logger.LogInformation("Cases from orders: {Created} created from {Read} lines", result.Created, result.Read);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Cases from orders not read (hub.Orders available after D-081?); retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Every 15 minutes: open cases follow the advisor's micro team (D-017), the SLA alerts (D-036), the task reminders (B.11).</summary>
public sealed class CaseMonitor(IServiceScopeFactory scopes, ILogger<CaseMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using (var scope = scopes.CreateScope())
                {
                    if (scope.ServiceProvider.GetService<HubDbContext>() is null || scope.ServiceProvider.GetService<PlatformDbContext>() is null) return;
                    var moved = await scope.ServiceProvider.GetRequiredService<CaseService>().FollowAdvisorChangesAsync(stoppingToken);
                    if (moved > 0) logger.LogInformation("{Count} open cases moved to the new advisor's micro team", moved);
                }
                using (var scope = scopes.CreateScope())
                {
                    var sent = await scope.ServiceProvider.GetRequiredService<CaseService>().AlertSlaAsync(stoppingToken);
                    if (sent > 0) logger.LogInformation("Sent {Count} case SLA notifications", sent);
                }
                using (var scope = scopes.CreateScope())
                {
                    var sent = await scope.ServiceProvider.GetRequiredService<WorkTaskService>().SendRemindersAsync(stoppingToken);
                    if (sent > 0) logger.LogInformation("Sent {Count} task reminders", sent);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Case check failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
