using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Persistence;

namespace ConsulensHub.Worker;

/// <summary>
/// Sends the ActiveCampaign queue every 2 seconds (at most 4 requests a second, D-125) and refreshes the names of AC and Calendly for the editor
/// every 6 hours. Without the settings it does nothing.
/// </summary>
public sealed class ActiveCampaignWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ActiveCampaignWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan CatalogInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        var nextCatalog = clock.GetUtcNow().AddMinutes(1);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
                var sender = scope.ServiceProvider.GetRequiredService<AcCommandSender>();
                if (sender.IsConfigured)
                {
                    var r = await sender.SendDueAsync(stoppingToken);
                    if (r.GaveUp > 0) logger.LogWarning("ActiveCampaign: {GaveUp} commands given up", r.GaveUp);
                }
                if (clock.GetUtcNow() >= nextCatalog)
                {
                    nextCatalog = clock.GetUtcNow() + CatalogInterval;
                    var catalog = scope.ServiceProvider.GetRequiredService<ExternalCatalogSource>();
                    if (catalog.ActiveCampaignConfigured || catalog.CalendlyConfigured) await catalog.RefreshAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "ActiveCampaign queue or catalog not processed; retrying");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
