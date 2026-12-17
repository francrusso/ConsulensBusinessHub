using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Sync;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Sync;

/// <summary>While ClickUp is aligned its tasks are read only in the Hub (REQ-SYN-005); comments of the Hub stay free. Fictitious data.</summary>
public sealed class SourceManagedApiTests : IDisposable
{
    private readonly HubApiFactory _factory = new(syncEnabled: true);

    public SourceManagedApiTests() => _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task A_task_from_ClickUp_cannot_be_changed_but_can_be_commented()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var me = await _factory.AddStaffAsync("lucia@consulens.test", isSuperAdmin: true, displayName: "Lucia Bianchi");
        var lucia = new { id = 1, username = "Lucia", email = "lucia@consulens.test" };
        var cu = _factory.ClickUpReader;
        cu.Routes["team/900/space"] = _ => new { spaces = new[] { new { id = "s1", name = "IT", archived = false, statuses = new[] { new { status = "da fare", type = "open", orderindex = 0 }, new { status = "fatto", type = "closed", orderindex = 1 } } } } };
        cu.Routes["space/s1/list"] = q => q.GetValueOrDefault("archived") == "true" ? new { lists = Array.Empty<object>() } : new { lists = new[] { new { id = "l1", name = "Bug", archived = false } } };
        cu.Routes["list/l1/task"] = q => new
        {
            tasks = q.GetValueOrDefault("archived") == "true" ? Array.Empty<object>()
                : [new { id = "t1", name = "Errore", status = new { status = "da fare", type = "open" }, date_created = "1765000000000", archived = false, creator = lucia, assignees = new[] { lucia }, list = new { id = "l1" } }],
            last_page = true,
        };
        using (var scope = _factory.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<ClickUpSyncService>().RunAsync(SyncKind.Full, null, default);
        var task = await _factory.WithHubAsync(db => db.Set<WorkTask>().AsNoTracking().SingleAsync());

        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={me.Id}")).EnsureSuccessStatusCode();
        var token = (await client.GetAsync("/api/v1/me")).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));

        var detail = await (await client.GetAsync($"/api/v1/tasks/{task.Id}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ClickUp", detail.GetProperty("task").GetProperty("managedBy").GetString());
        Assert.True(detail.GetProperty("task").GetProperty("readOnly").GetBoolean());

        var patch = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/tasks/{task.Id}") { Content = JsonContent.Create(new { title = "Cambiato nel Hub" }) };
        patch.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{task.Version}\""));
        var refused = await client.SendAsync(patch);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("source_managed", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var comment = await client.PostAsJsonAsync($"/api/v1/tasks/{task.Id}/comments", new { body = "Nota solo nel Hub" });
        Assert.True(comment.IsSuccessStatusCode);
    }
}
