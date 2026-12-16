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
                logger.LogWarning(ex, "Cases from orders not read; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>
/// Every 15 minutes: open cases follow the advisor's micro team (D-017), the SLA alerts (D-036), the task reminders (B.11), the deadline events of the
/// project tasks and the recurring tasks on a calendar (REQ-PRJ-310, 311).
/// </summary>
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
                using (var scope = scopes.CreateScope())
                {
                    var raised = await scope.ServiceProvider.GetRequiredService<WorkTaskService>().RaiseDeadlineEventsAsync(stoppingToken);
                    if (raised > 0) logger.LogInformation("{Count} task deadline events for the automations", raised);
                }
                using (var scope = scopes.CreateScope())
                {
                    var spawned = await scope.ServiceProvider.GetRequiredService<RecurrenceService>().SpawnScheduledAsync(
                        scope.ServiceProvider.GetRequiredService<WorkTaskService>(), stoppingToken);
                    if (spawned > 0) logger.LogInformation("{Count} recurring tasks created", spawned);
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

/// <summary>
/// Every hour: sales inactivity (D-066: warning at 30 days, lost after 90), contacts linked to the Platform customer with the same email
/// (REQ-CRM-007), website form submissions removed after 90 days (SECURITY §13.3).
/// </summary>
public sealed class CrmMonitor(IServiceScopeFactory scopes, ILogger<CrmMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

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
                    var (warned, closed) = await scope.ServiceProvider.GetRequiredService<Core.Modules.Crm.CrmService>().ApplyInactivityAsync(stoppingToken);
                    if (warned + closed > 0) logger.LogInformation("Sales inactivity: {Warned} warned, {Closed} closed as lost", warned, closed);
                }
                using (var scope = scopes.CreateScope())
                {
                    var linked = await scope.ServiceProvider.GetRequiredService<Core.Modules.Crm.CrmService>().MatchCustomersAsync(stoppingToken);
                    if (linked > 0) logger.LogInformation("{Count} sales contacts linked to a customer", linked);
                }
                using (var scope = scopes.CreateScope())
                {
                    var purged = await scope.ServiceProvider.GetRequiredService<Core.Modules.Crm.LeadFormService>().PurgeAsync(stoppingToken);
                    if (purged > 0) logger.LogInformation("Removed {Count} website form submissions older than 90 days", purged);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Sales check failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Keeps the folders of the micro teams in the micro team space (D-046, REQ-PRJ-101): every 15 minutes.</summary>
public sealed class ProjectFolderMonitor(IServiceScopeFactory scopes, ILogger<ProjectFolderMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
                var changes = await scope.ServiceProvider.GetRequiredService<Core.Modules.Projects.ProjectFeatureService>().SyncMicroTeamFoldersAsync(stoppingToken);
                if (changes > 0) logger.LogInformation("Micro team folders: {Count} changes", changes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Micro team folder check failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Timers left on longer than 12 hours stop by themselves (B.19): checked every 10 minutes.</summary>
public sealed class ForgottenTimerMonitor(IServiceScopeFactory scopes, ILogger<ForgottenTimerMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
                var stopped = await scope.ServiceProvider.GetRequiredService<Core.Modules.Tasks.TimeTrackingService>().StopForgottenTimersAsync(stoppingToken);
                if (stopped > 0) logger.LogInformation("Timers stopped after 12 hours: {Count}", stopped);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Forgotten timer check failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

