using System.Net;
using ConsulensHub.Core.Modules.PlatformSync;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>
/// Delivers the outbox to the Platform every 5 seconds, so a revoked tax analyst loses access within seconds (D-022).
/// Does nothing until PlatformApi is configured (the Platform API is still to be built, D-079).
/// </summary>
public sealed class PlatformSyncWorker(IServiceScopeFactory scopes, IOptions<PlatformApiOptions> options, ILogger<PlatformSyncWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.IsConfigured)
        {
            logger.LogWarning("Platform sync disabled: PlatformApi:BaseUrl (https) and PlatformApi:ApiKey are not configured; changes wait in the outbox");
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
                var dispatcher = scope.ServiceProvider.GetRequiredService<PlatformSyncDispatcher>();
                await dispatcher.DispatchDueAsync(http, batchSize: 20, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Platform sync run failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
