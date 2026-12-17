using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;

namespace ConsulensHub.Tests.Api;

public sealed class PresenceApiTests : IDisposable
{
    private readonly HubApiFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    /// <summary>Signed-in staff member with the anti-forgery header already set.</summary>
    private async Task<(HttpClient Client, Guid StaffId)> SignedInAsync(string email, string displayName)
    {
        var staff = await _factory.AddStaffAsync(email, displayName: displayName);
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return (client, staff.Id);
    }

    private static async Task<List<(Guid Id, string Name)>> OnlineAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/presence");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("staffUserId").GetGuid(), i.GetProperty("displayName").GetString()!))
            .ToList();
    }

    [Fact]
    public async Task Heartbeat_then_list_includes_the_caller_ordered_by_name()
    {
        var (sara, saraId) = await SignedInAsync("sara@consulens.test", "Sara Ricci");
        var (anna, annaId) = await SignedInAsync("anna@consulens.test", "Anna Bianchi");
        await SignedInAsync("luca@consulens.test", "Luca Verdi"); // signed in but no heartbeat

        Assert.Empty(await OnlineAsync(sara));
        Assert.Equal(HttpStatusCode.NoContent, (await sara.PostAsync("/api/v1/presence/heartbeat", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PostAsync("/api/v1/presence/heartbeat", null)).StatusCode);

        var online = await OnlineAsync(sara);
        Assert.Equal([(annaId, "Anna Bianchi"), (saraId, "Sara Ricci")], online);
    }

    [Fact]
    public async Task Stale_heartbeats_and_deactivated_staff_are_excluded()
    {
        var (sara, saraId) = await SignedInAsync("sara@consulens.test", "Sara Ricci");
        var (anna, annaId) = await SignedInAsync("anna@consulens.test", "Anna Bianchi");
        var (luca, lucaId) = await SignedInAsync("luca@consulens.test", "Luca Verdi");

        await anna.PostAsync("/api/v1/presence/heartbeat", null);
        _factory.Clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        await sara.PostAsync("/api/v1/presence/heartbeat", null);
        await luca.PostAsync("/api/v1/presence/heartbeat", null);
        await _factory.DeactivateAsync(lucaId);

        Assert.Equal([(saraId, "Sara Ricci")], await OnlineAsync(sara));
        Assert.DoesNotContain(annaId, (await OnlineAsync(sara)).Select(p => p.Id));
    }

    [Fact]
    public async Task Heartbeat_exactly_two_minutes_old_still_counts()
    {
        var (sara, saraId) = await SignedInAsync("sara@consulens.test", "Sara Ricci");
        await sara.PostAsync("/api/v1/presence/heartbeat", null);
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal([(saraId, "Sara Ricci")], await OnlineAsync(sara));
    }

    [Fact]
    public async Task Heartbeat_without_antiforgery_token_is_refused()
    {
        var staff = await _factory.AddStaffAsync("sara@consulens.test");
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();

        var response = await client.PostAsync("/api/v1/presence/heartbeat", null);
        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(await OnlineAsync(client));
    }

    [Fact]
    public async Task Requires_sign_in()
    {
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/presence")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/v1/presence/heartbeat", null)).StatusCode);
    }
}
