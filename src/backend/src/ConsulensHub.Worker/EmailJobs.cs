using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Email;
using ConsulensHub.Core.Persistence;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Worker;

/// <summary>
/// Email (base of phase 6): every 10 seconds a batch of the campaigns being sent (Brevo); every 5 minutes the replies in the threads of
/// the email 1:1 (Gmail of each person) and the revocation of the Gmail consents of people who left (D-077).
/// </summary>
public sealed class EmailWorker(IServiceScopeFactory scopes, ILogger<EmailWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GmailInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        var nextGmail = DateTimeOffset.MinValue;
        do
        {
            try
            {
                using (var scope = scopes.CreateScope())
                {
                    if (scope.ServiceProvider.GetService<HubDbContext>() is null || scope.ServiceProvider.GetService<PlatformDbContext>() is null) return;
                    var sent = await scope.ServiceProvider.GetRequiredService<CampaignService>().SendBatchAsync(stoppingToken);
                    if (sent > 0) logger.LogInformation("Bulk email: {Count} sent", sent);
                }
                if (DateTimeOffset.UtcNow >= nextGmail)
                {
                    nextGmail = DateTimeOffset.UtcNow + GmailInterval;
                    using var scope = scopes.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<DirectEmailService>();
                    var revoked = await service.RevokeRequestedAsync(stoppingToken);
                    if (revoked > 0) logger.LogInformation("Gmail consents revoked: {Count}", revoked);
                    var days = scope.ServiceProvider.GetRequiredService<IOptions<EmailOptions>>().Value.ReplyWindowDays;
                    var replies = await service.CollectRepliesAsync(days, stoppingToken);
                    if (replies > 0) logger.LogInformation("Email 1:1: {Count} new messages in threads", replies);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Email job failed; retrying in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
