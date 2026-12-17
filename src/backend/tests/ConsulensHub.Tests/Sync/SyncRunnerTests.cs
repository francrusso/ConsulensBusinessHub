using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Integration;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Sync;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Sync;

/// <summary>When the Worker runs the alignment, what it keeps and who is told when it stops working (REQ-SYN-001, 006, 007).</summary>
public sealed class SyncRunnerTests : IDisposable
{
    private readonly HubApiFactory _factory = new(syncEnabled: true);

    public SyncRunnerTests()
    {
        // 10:00 in Rome: the nightly full run of today (02:30) is already past.
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));
        _factory.ClickUpReader.Routes["team/900/space"] = _ => new { spaces = Array.Empty<object>() };
    }

    public void Dispose() => _factory.Dispose();

    private async Task<SyncKind?> TickAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SyncRunner>().TickAsync(SyncSystems.ClickUp, default);
    }

    [Fact]
    public async Task The_first_run_reads_everything_then_one_run_every_15_minutes_and_a_requested_run_goes_at_once()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var admin = await _factory.AddStaffAsync("admin@consulens.test", isSuperAdmin: true, displayName: "Anna Admin");

        Assert.Equal(SyncKind.Full, await TickAsync());
        Assert.Null(await TickAsync());
        _factory.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(SyncKind.Incremental, await TickAsync());

        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={admin.Id}")).EnsureSuccessStatusCode();
        var token = (await client.GetAsync("/api/v1/me")).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/v1/admin/sync/clickup/run", new { kind = "full" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/v1/admin/sync/clickup/run", new { kind = "incremental" })).StatusCode);
        Assert.Equal(SyncKind.Full, await TickAsync());

        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/admin/sync");
        var clickUp = status.EnumerateArray().Single(s => s.GetProperty("system").GetString() == "ClickUp");
        Assert.False(clickUp.GetProperty("stale").GetBoolean());
        Assert.Equal(3, clickUp.GetProperty("runs").GetArrayLength());
        Assert.False(status.EnumerateArray().Single(s => s.GetProperty("system").GetString() == "ActiveCampaign").GetProperty("runs").EnumerateArray().Any());
    }

    [Fact]
    public async Task A_system_that_is_down_keeps_its_watermark_is_retried_every_15_minutes_and_the_Super_Admins_are_told_once()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var admin = await _factory.AddStaffAsync("admin@consulens.test", isSuperAdmin: true, displayName: "Anna Admin");
        var colleague = await _factory.AddStaffAsync("luca@consulens.test", displayName: "Luca Neri");
        Assert.Equal(SyncKind.Full, await TickAsync());
        var watermark = await _factory.WithHubAsync(db => db.Set<SyncState>().AsNoTracking().SingleAsync(s => s.System == SyncSystems.ClickUp));

        _factory.ClickUpReader.FailWith = new HttpRequestException("ClickUp non raggiungibile");
        for (var i = 0; i < 12; i++)
        {
            _factory.Clock.Advance(TimeSpan.FromMinutes(15));
            await TickAsync();
            Assert.Null(await TickAsync());
        }

        var state = await _factory.WithHubAsync(db => db.Set<SyncState>().AsNoTracking().SingleAsync(s => s.System == SyncSystems.ClickUp));
        Assert.Equal(watermark.Watermark, state.Watermark);
        Assert.Equal(12, state.ConsecutiveFailures);
        Assert.StartsWith("HttpRequestException", state.LastError);
        Assert.Equal(12, await _factory.WithHubAsync(db => db.Set<IntegrationRun>().CountAsync(r => r.Job == "sync.clickup.incremental" && r.Error != null)));
        var told = await _factory.WithHubAsync(db => db.Notifications.Where(n => n.Kind == NotificationKind.SyncStale).Select(n => n.RecipientStaffUserId).ToListAsync());
        Assert.Equal([admin.Id], told);

        _factory.ClickUpReader.FailWith = null;
        _factory.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(SyncKind.Incremental, await TickAsync());
        state = await _factory.WithHubAsync(db => db.Set<SyncState>().AsNoTracking().SingleAsync(s => s.System == SyncSystems.ClickUp));
        Assert.Equal(0, state.ConsecutiveFailures);
        Assert.Null(state.StaleNotifiedAt);
        _ = colleague;
    }
}
