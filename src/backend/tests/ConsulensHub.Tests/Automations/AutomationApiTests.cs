using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Tests.Automations;

/// <summary>Automations (REQ-AUT-001…003, 010): draft, problems by block, simulation, activation. All data is fictitious.</summary>
public sealed class AutomationApiTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    public AutomationApiTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> StaffAsync(bool superAdmin = true, string email = "anna@consulens.test")
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var staff = await _factory.AddStaffAsync(email, superAdmin, "Anna Neri");
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage With(HttpMethod method, string url, object body, int version)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return request;
    }

    private static object Graph(bool complete) => new
    {
        nodes = new object[]
        {
            new { id = "start", type = "Start", config = new { @event = "LeadCreated", channels = new[] { "Manual" } } },
            new { id = "c1", type = "Condition", config = new { condition = "marketingConsent" } },
            new { id = "a1", type = "Action", config = complete
                ? new { action = "createTask", title = "Chiamare il lead", assignee = "owner", dueInDays = 1 }
                : (object)new { action = "createTask" } },
            new { id = "end", type = "End", config = new { } },
        },
        edges = new object[]
        {
            new { from = "start", to = "c1", port = "next" },
            new { from = "c1", to = "a1", port = "yes" },
            new { from = "c1", to = "end", port = "no" },
            new { from = "a1", to = "end", port = "next" },
        },
    };

    [Fact]
    public async Task A_draft_is_checked_simulated_on_past_events_and_activated_only_with_a_fresh_simulation()
    {
        var client = await StaffAsync();
        foreach (var (email, consent) in new[] { ("primo@esempio.it", true), ("secondo@esempio.it", false) })
            await Json(await client.PostAsJsonAsync("/api/v1/opportunities",
                new { email, firstName = "Luca", lastName = "Bianchi", taxRegime = "Forfettario", marketingConsent = consent, source = new { channel = "Manual" } }));
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<AutomationEvent>().CountAsync(e => e.Kind == AutomationEventKinds.LeadCreated && e.SubjectId != "")));

        var created = await Json(await client.PostAsJsonAsync("/api/v1/automations", new { name = "Primo contatto" }));
        var id = created.GetProperty("automation").GetProperty("id").GetInt64();
        var version = created.GetProperty("automation").GetProperty("version").GetInt32();
        Assert.StartsWith("AU-", created.GetProperty("automation").GetProperty("number").GetString());

        // An incomplete drawing is saved, with its problems by block, but cannot be simulated.
        var incomplete = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/automations/{id}", new { graph = Graph(false) }, version)));
        version = incomplete.GetProperty("automation").GetProperty("version").GetInt32();
        var problems = incomplete.GetProperty("problems").EnumerateArray().ToList();
        Assert.Contains(problems, p => p.GetProperty("nodeId").GetString() == "a1" && p.GetProperty("message").GetString()!.Contains("Titolo"));
        var refused = await client.PostAsJsonAsync($"/api/v1/automations/{id}/simulate", new { days = 30 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains("\"problems\"", await refused.Content.ReadAsStringAsync());

        var complete = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/automations/{id}", new { graph = Graph(true) }, version)));
        version = complete.GetProperty("automation").GetProperty("version").GetInt32();
        Assert.True(complete.GetProperty("problems").GetArrayLength() == 0, complete.GetProperty("problems").GetRawText());

        var sim = await Json(await client.PostAsJsonAsync($"/api/v1/automations/{id}/simulate", new { days = 30 }));
        Assert.Equal(2, sim.GetProperty("matches").GetInt32());
        Assert.Equal(1, sim.GetProperty("actionCounts").GetProperty("Crea un'attività").GetInt32());
        var simulationId = sim.GetProperty("id").GetInt64();

        // A change after the simulation needs a new one; so does a simulation older than 24 hours.
        var changed = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/automations/{id}", new { graph = Graph(true), name = "Primo contatto lead" }, version)));
        version = changed.GetProperty("automation").GetProperty("version").GetInt32();
        // Renaming does not change the drawing: the simulation is still valid.
        await Json(await client.SendAsync(With(HttpMethod.Post, $"/api/v1/automations/{id}/activate", new { simulationId }, version)));
        var detail = await Json(await client.GetAsync($"/api/v1/automations/{id}"));
        Assert.Equal("Active", detail.GetProperty("automation").GetProperty("state").GetString());
        Assert.Equal(1, detail.GetProperty("automation").GetProperty("activeVersionNumber").GetInt32());
        version = detail.GetProperty("automation").GetProperty("version").GetInt32();

        var other = new { nodes = JsonSerializer.SerializeToElement(Graph(true)).GetProperty("nodes"), edges = new object[]
        {
            new { from = "start", to = "c1", port = "next" }, new { from = "c1", to = "end", port = "yes" },
            new { from = "c1", to = "a1", port = "no" }, new { from = "a1", to = "end", port = "next" },
        } };
        var edited = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/automations/{id}", new { graph = other }, version)));
        Assert.True(edited.GetProperty("automation").GetProperty("draftDiffers").GetBoolean());
        version = edited.GetProperty("automation").GetProperty("version").GetInt32();
        var stale = await client.SendAsync(With(HttpMethod.Post, $"/api/v1/automations/{id}/activate", new { simulationId }, version));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var sim2 = (await Json(await client.PostAsJsonAsync($"/api/v1/automations/{id}/simulate", new { days = 30 }))).GetProperty("id").GetInt64();
        _factory.Clock.SetUtcNow(Now.AddHours(25));
        client = await StaffAsync(email: "anna.dopo@consulens.test"); // the session of the day before has expired
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(With(HttpMethod.Post, $"/api/v1/automations/{id}/activate", new { simulationId = sim2 }, version))).StatusCode);

        var paused = await Json(await client.PostAsync($"/api/v1/automations/{id}/pause", null));
        Assert.Equal("Paused", paused.GetProperty("automation").GetProperty("state").GetString());
        Assert.Single((await Json(await client.GetAsync($"/api/v1/automations/{id}/versions"))).EnumerateArray());
    }

    [Fact]
    public async Task Without_the_dedicated_permission_automations_can_be_read_but_not_changed()
    {
        var client = await StaffAsync(superAdmin: false, email: "luca@consulens.test");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/automations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/automations", new { name = "Prova" })).StatusCode);
    }
}
