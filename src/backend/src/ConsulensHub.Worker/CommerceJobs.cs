using ConsulensHub.Core.Modules.Commerce;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Persistence;

namespace ConsulensHub.Worker;

/// <summary>
/// Copy of orders and subscriptions (D-129): every 5 minutes what changed in WooCommerce since the last point, and the "renewal due" events.
/// Webhooks refresh single objects in between. Without the WooCommerce settings it does nothing.
/// </summary>
public sealed class CommerceWorker(IServiceScopeFactory scopes, ILogger<CommerceWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetService<HubDbContext>() is null || scope.ServiceProvider.GetService<PlatformDbContext>() is null) return;
                var service = scope.ServiceProvider.GetRequiredService<CommerceSyncService>();
                if (!service.IsConfigured) continue;
                var r = await service.SyncAsync(stoppingToken);
                if (r.Orders + r.Subscriptions + r.Events > 0)
                    logger.LogInformation("WooCommerce: {Orders} orders, {Subscriptions} subscriptions, {Events} events", r.Orders, r.Subscriptions, r.Events);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "WooCommerce copy not refreshed; retrying in {Interval}", Interval);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
