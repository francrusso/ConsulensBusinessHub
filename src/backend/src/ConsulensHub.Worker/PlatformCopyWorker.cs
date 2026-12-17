using System.Net;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>
/// Refreshes the local copy of the Platform customers from the Platform read API every 15 minutes (D-157, API_SPECIFICATION §2bis).
/// Does nothing until PlatformApi is configured; a failed run leaves the copy as it is and is retried at the next tick.
/// </summary>
public sealed class PlatformCopyWorker(IServiceScopeFactory scopes, IOptions<PlatformApiOptions> options, ILogger<PlatformCopyWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (scopes.CreateScope().ServiceProvider.GetService<PlatformSource>() is { UsesViews: true })
        {
            logger.LogInformation("Customer copy not used: the Platform customers are read from the views (ConnectionStrings:Platform)");
            return;
        }
        if (!options.Value.IsConfigured)
        {
            logger.LogWarning("Customer copy not refreshed: PlatformApi:BaseUrl (https) and PlatformApi:ApiKey are not configured");
            return;
        }

        using var http = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
        })
        { Timeout = TimeSpan.FromSeconds(15) };

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetService<HubDbContext>() is null) continue;
                var r = await scope.ServiceProvider.GetRequiredService<PlatformCopySync>().SyncAllAsync(http, stoppingToken);
                logger.LogInformation("Customer copy refreshed: {Customers} customers, {Details} details read, {Removed} removed, {Advisors} advisors",
                    r.Customers, r.DetailsRead, r.Removed, r.Advisors);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Customer copy not refreshed; the copy stays as it is, retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
