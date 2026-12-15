using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>
/// Closes resolved conversations after the configured days without customer messages (D-096) and removes attachments uploaded
/// but never sent within 24 hours (D-094). Only with the module on.
/// </summary>
public sealed class SupportAutoCloser(IServiceScopeFactory scopes, IOptions<SupportOptions> options, ILogger<SupportAutoCloser> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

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
                var closed = await scope.ServiceProvider.GetRequiredService<SupportService>().CloseResolvedAsync(stoppingToken);
                if (closed > 0) logger.LogInformation("Closed {Count} resolved support conversations", closed);
                var removed = await scope.ServiceProvider.GetRequiredService<AttachmentService>().RemoveUnsentAsync(stoppingToken);
                if (removed > 0) logger.LogInformation("Removed {Count} support attachments never sent", removed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Support housekeeping (closing, unsent attachments) failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
