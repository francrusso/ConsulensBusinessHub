using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Email;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>
/// Email of the support (API_SPECIFICATION §6): every 10 seconds sends the queue, every minute reads the connected mailboxes.
/// Only with the module on and the Google client configured; a mailbox in error does not stop the others.
/// </summary>
public sealed class SupportEmailWorker(IServiceScopeFactory scopes, IOptions<SupportOptions> support, IOptions<SupportEmailOptions> email,
    TimeProvider clock, ILogger<SupportEmailWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!support.Value.Enabled) return;
        if (!email.Value.IsConfigured)
        {
            logger.LogWarning("Support email off: Google client (Modules:Support:Email or Authentication:Google) not configured");
            return;
        }
        var pollEvery = TimeSpan.FromSeconds(Math.Max(30, email.Value.PollSeconds));
        var nextPoll = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(Tick);
        do
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetService<HubDbContext>() is null) return;
            try
            {
                if (clock.GetUtcNow() >= nextPoll)
                {
                    nextPoll = clock.GetUtcNow() + pollEvery;
                    var read = await scope.ServiceProvider.GetRequiredService<InboundEmailService>().PollAllAsync(stoppingToken);
                    if (read > 0) logger.LogInformation("Read {Count} support emails", read);
                }
                await scope.ServiceProvider.GetRequiredService<OutboundEmailService>().DispatchDueAsync(20, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Support email round failed; retrying in {Tick}", Tick);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
