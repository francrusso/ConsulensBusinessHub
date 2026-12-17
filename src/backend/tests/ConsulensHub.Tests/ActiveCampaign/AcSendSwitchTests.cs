using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Tests.ActiveCampaign;

/// <summary>The AC key alone lets the Hub read; commands are queued and sent only with SendCommands on (SECURITY §18.2).</summary>
public sealed class AcSendSwitchTests
{
    private static AcOutbox Outbox(bool send) => new(
        new HubDbContext(new DbContextOptionsBuilder<HubDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
        Options.Create(new ActiveCampaignOptions { BaseUrl = "https://prova.api-us1.com", ApiToken = "chiave", SendCommands = send }),
        TimeProvider.System);

    [Fact]
    public void Key_alone_does_not_switch_sending_on() => Assert.False(Outbox(send: false).IsConfigured);

    [Fact]
    public void Sending_needs_the_switch() => Assert.True(Outbox(send: true).IsConfigured);
}
