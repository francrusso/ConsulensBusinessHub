using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Search;
using ConsulensHub.Core.Persistence;

namespace ConsulensHub.Worker;

/// <summary>
/// Rebuilds the global search index from `hub.CustomerSearch` at start and every 5 minutes (DATABASE_SCHEMA A.7, B.6).
/// A failed run is logged and retried at the next tick; the previous index stays usable meanwhile.
/// </summary>
public sealed class SearchIndexRefresher(IServiceScopeFactory scopes, ILogger<SearchIndexRefresher> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var platform = scope.ServiceProvider.GetService<PlatformDbContext>();
        if (platform is null || scope.ServiceProvider.GetService<HubDbContext>() is null)
        {
            logger.LogWarning("Search index not refreshed: ConnectionStrings:Hub or ConnectionStrings:Platform is not configured");
            return;
        }
        try
        {
            var (added, updated, removed) = await scope.ServiceProvider.GetRequiredService<SearchService>().RefreshCustomersAsync(platform, ct);
            logger.LogInformation("Search index refreshed: {Added} added, {Updated} updated, {Removed} removed", added, updated, removed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Search index refresh failed; retrying in {Interval}", Interval);
        }
    }
}
