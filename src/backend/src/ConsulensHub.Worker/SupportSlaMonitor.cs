using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>Every minute: notifies when a ticket or fiscal question passes its response target (D-036). Only with the module on.</summary>
public sealed class SupportSlaMonitor(IServiceScopeFactory scopes, IOptions<SupportOptions> options, ILogger<SupportSlaMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(Interval);
        do
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
            try
            {
                var sent = await scope.ServiceProvider.GetRequiredService<SupportService>().AlertSlaBreachesAsync(stoppingToken);
                if (sent > 0) logger.LogInformation("Sent {Count} support SLA notifications", sent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Support SLA check failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
