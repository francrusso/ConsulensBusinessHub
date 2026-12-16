extern alias worker;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AutomationWorker = worker::ConsulensHub.Worker.Automations.AutomationWorker;

namespace ConsulensHub.Tests.Automations;

/// <summary>Automations run by Elsa (D-132, REQ-AUT-005, 010, 011), with Elsa in memory. All data is fictitious.</summary>
public sealed class AutomationRunTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false, automationEngine: true);
    public AutomationRunTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> StaffAsync()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var staff = await _factory.AddStaffAsync("anna@consulens.test", true, "Anna Neri");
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

    private async Task<DispatchResult> DispatchAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await AutomationWorker.RunOnceAsync(scope.ServiceProvider, CancellationToken.None);
    }

    private async Task<long> ActiveAutomationAsync(HttpClient client, object graph, int? hourlyLimit = null)
    {
        var created = await Json(await client.PostAsJsonAsync("/api/v1/automations", new { name = "Primo contatto" }));
        var id = created.GetProperty("automation").GetProperty("id").GetInt64();
        var saved = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/automations/{id}", new { graph, hourlyLimit },
            created.GetProperty("automation").GetProperty("version").GetInt32())));
        Assert.True(saved.GetProperty("problems").GetArrayLength() == 0, saved.GetProperty("problems").GetRawText());
        var sim = await Json(await client.PostAsJsonAsync($"/api/v1/automations/{id}/simulate", new { days = 30 }));
        await Json(await client.SendAsync(With(HttpMethod.Post, $"/api/v1/automations/{id}/activate", new { simulationId = sim.GetProperty("id").GetInt64() },
            saved.GetProperty("automation").GetProperty("version").GetInt32())));
        return id;
    }

    private static async Task LeadAsync(HttpClient client, string email) =>
        await Json(await client.PostAsJsonAsync("/api/v1/opportunities",
            new { email, firstName = "Luca", lastName = "Bianchi", taxRegime = "Forfettario", marketingConsent = true, source = new { channel = "Manual" } }));

    private static readonly object CallThenNote = new
    {
        nodes = new object[]
        {
            new { id = "start", type = "Start", config = new { @event = "LeadCreated" } },
            new { id = "task", type = "Action", config = new { action = "createTask", title = "Chiamare {{nome}}", assignee = "creator" } },
            new { id = "wait", type = "Wait", config = new { mode = "event", eventKind = "TaskCompleted", timeoutDays = 3 } },
            new { id = "note", type = "Action", config = new { action = "addNote", text = "Lead chiamato" } },
            new { id = "end", type = "End", config = new { } },
            new { id = "late", type = "End", config = new { } },
        },
        edges = new object[]
        {
            new { from = "start", to = "task", port = "next" },
            new { from = "task", to = "wait", port = "next" },
            new { from = "wait", to = "note", port = "next" },
            new { from = "wait", to = "late", port = "timeout" },
            new { from = "note", to = "end", port = "next" },
        },
    };

    [Fact]
    public async Task A_lead_gets_a_task_the_run_waits_for_it_with_Elsa_and_goes_on_when_it_is_done()
    {
        var client = await StaffAsync();
        var automationId = await ActiveAutomationAsync(client, CallThenNote);
        await LeadAsync(client, "lead@esempio.it");

        var first = await DispatchAsync();
        Assert.Single(first.Start);
        var run = await _factory.WithHubAsync(db => db.Set<AutomationRun>().SingleAsync());
        Assert.Equal(RunState.Waiting, run.State);
        Assert.Equal("TaskCompleted", run.WaitingForEvent);
        Assert.NotNull(run.ElsaInstanceId);
        var task = await _factory.WithHubAsync(db => db.Set<WorkTask>().SingleAsync());
        Assert.Equal("Chiamare Luca", task.Title);

        // The same event never starts the automation twice.
        Assert.Empty((await DispatchAsync()).Start);

        var detail = await Json(await client.GetAsync($"/api/v1/tasks/{task.Id}"));
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{task.Id}", new { status = "Done" },
            detail.GetProperty("task").GetProperty("version").GetInt32())));
        var second = await DispatchAsync();
        Assert.Single(second.Resume);

        run = await _factory.WithHubAsync(db => db.Set<AutomationRun>().AsNoTracking().SingleAsync());
        var debug = string.Join(" | ", await _factory.WithHubAsync(db => db.Set<AutomationRunStep>().OrderBy(x => x.Id).Select(x => x.StepKey + ":" + x.Outcome + ":" + x.Detail).ToListAsync()));
        Assert.True(run.State == RunState.Completed, $"{run.State} {run.Error} :: {debug}");
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Set<CrmNote>().CountAsync(n => n.Body.Contains("Lead chiamato"))));
        var steps = await Json(await client.GetAsync($"/api/v1/automation-runs/{run.Id}"));
        Assert.Contains(steps.GetProperty("steps").EnumerateArray(), s => s.GetProperty("detail").GetString() == "È successo");
        var forPerson = await Json(await client.GetAsync($"/api/v1/automation-runs?contactId={run.ContactId}"));
        Assert.Equal(automationId, forPerson.EnumerateArray().Single().GetProperty("automationId").GetInt64());
        Assert.Equal("Luca Bianchi", forPerson.EnumerateArray().Single().GetProperty("personLabel").GetString());
    }

    [Fact]
    public async Task When_the_awaited_event_does_not_happen_in_time_the_run_takes_the_timeout_branch()
    {
        var client = await StaffAsync();
        await ActiveAutomationAsync(client, CallThenNote);
        await LeadAsync(client, "lead@esempio.it");
        await DispatchAsync();

        _factory.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Empty((await DispatchAsync()).Resume);
        _factory.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Single((await DispatchAsync()).Resume);

        var run = await _factory.WithHubAsync(db => db.Set<AutomationRun>().AsNoTracking().SingleAsync());
        Assert.Equal(RunState.Completed, run.State);
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<CrmNote>().CountAsync(n => n.Body.Contains("Lead chiamato"))));
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Set<AutomationRunStep>().CountAsync(x => x.Detail == "Tempo scaduto")));
    }

    [Fact]
    public async Task Over_the_hourly_limit_the_automation_pauses_and_tells_who_created_it()
    {
        var client = await StaffAsync();
        var automationId = await ActiveAutomationAsync(client, CallThenNote, hourlyLimit: 2);
        foreach (var n in Enumerable.Range(1, 3)) await LeadAsync(client, $"lead{n}@esempio.it");

        var result = await DispatchAsync();
        Assert.Equal(2, result.Start.Count);
        var automation = await _factory.WithHubAsync(db => db.Set<Automation>().SingleAsync(a => a.Id == automationId));
        Assert.Equal(AutomationState.Paused, automation.State);
        Assert.Equal(PauseReason.RateLimit, automation.PausedReason);
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Notifications.CountAsync(x => x.Kind == ConsulensHub.Core.Modules.Notifications.NotificationKind.AutomationPaused)));
    }
}
