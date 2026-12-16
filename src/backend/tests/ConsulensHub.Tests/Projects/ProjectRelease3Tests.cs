using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Automations;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Projects;

/// <summary>Third release of the full projects (REQ-PRJ-301…312): chat, audit access, goals, dashboards, recurrences, project automations. Fictitious data.</summary>
public sealed class ProjectRelease3Tests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);

    public ProjectRelease3Tests() => _factory.Clock.SetUtcNow(Now);

    public void Dispose() => _factory.Dispose();

    private static async Task<(HttpClient Client, Guid Id)> StaffAsync(HubApiFactory factory, string email, bool superAdmin = false, string name = "Mario Rossi")
    {
        var staff = await factory.AddStaffAsync(email, superAdmin, name);
        var client = factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staff.Id}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return (client, staff.Id);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage With(HttpMethod method, string url, object body, int? version = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        if (version is { } v) request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{v}\""));
        return request;
    }

    private static async Task<(HttpClient Admin, HttpClient Client, Guid Me, Guid SpaceId, long ProjectId)> ProjectAsync(HubApiFactory factory)
    {
        await factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (admin, _) = await StaffAsync(factory, "admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var space = await Json(await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "IT & Bugs" }));
        var (client, me) = await StaffAsync(factory, "operatore@consulens.test");
        var spaceId = space.GetProperty("id").GetGuid();
        var project = await Json(await client.PostAsJsonAsync("/api/v1/projects", new { spaceId, name = "Rilascio" }));
        return (admin, client, me, spaceId, project.GetProperty("project").GetProperty("id").GetInt64());
    }

    private static async Task<JsonElement> TaskAsync(HttpClient client, object body) => (await Json(await client.PostAsJsonAsync("/api/v1/tasks", body))).GetProperty("task");

    private static async Task<int> VersionOf(HttpClient client, long id) =>
        (await Json(await client.GetAsync($"/api/v1/tasks/{id}"))).GetProperty("task").GetProperty("version").GetInt32();

    [Fact]
    public async Task Direct_messages_are_read_only_by_their_members_not_even_by_a_super_admin()
    {
        var (admin, client, me, _, _) = await ProjectAsync(_factory);
        var (bruno, brunoId) = await StaffAsync(_factory, "bruno@consulens.test", name: "Bruno Neri");
        var direct = await Json(await client.PostAsJsonAsync("/api/v1/chat/direct", new { staffUserIds = new[] { brunoId } }));
        var channelId = direct.GetProperty("id").GetGuid();
        // The same people open the same conversation again.
        Assert.Equal(channelId, (await Json(await bruno.PostAsJsonAsync("/api/v1/chat/direct", new { staffUserIds = new[] { me } }))).GetProperty("id").GetGuid());

        var message = await Json(await client.PostAsJsonAsync($"/api/v1/chat/channels/{channelId}/messages", new { body = $"Ciao <@{brunoId}>, guardi il bug?" }));
        Assert.Contains(brunoId, message.GetProperty("mentions").EnumerateArray().Select(x => x.GetGuid()));
        Assert.Equal(1, (await Json(await bruno.GetAsync("/api/v1/chat/unread"))).GetProperty("count").GetInt32());
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Notifications.CountAsync(n => n.RecipientStaffUserId == brunoId)));

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/chat/channels/{channelId}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/v1/chat/channels/{channelId}/messages", new { body = "Intruso" })).StatusCode);
        Assert.Empty((await Json(await admin.GetAsync("/api/v1/chat/search?q=bug"))).EnumerateArray());
        Assert.Single((await Json(await bruno.GetAsync("/api/v1/chat/search?q=bug"))).EnumerateArray());

        // The audit access is a role permission, and it stays off here.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/v1/chat/audit/{channelId}", new { reason = "Richiesta dell'autorità giudiziaria n. 12" })).StatusCode);
    }

    [Fact]
    public async Task Everyone_is_in_the_general_channel_and_the_space_channel_of_their_team()
    {
        var (admin, client, me, spaceId, _) = await ProjectAsync(_factory);
        var (bruno, _) = await StaffAsync(_factory, "bruno@consulens.test", name: "Bruno Neri");
        var team = await Json(await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "Team operativo", members = new[] { me } }));

        var mine = (await Json(await client.GetAsync("/api/v1/chat/channels"))).EnumerateArray().ToList();
        var brunos = (await Json(await bruno.GetAsync("/api/v1/chat/channels"))).EnumerateArray().ToList();
        var general = Assert.Single(mine, c => c.GetProperty("kind").GetString() == "General");
        Assert.Equal("Consulens", general.GetProperty("name").GetString());
        // One general channel for all Consulens, the same for everyone.
        Assert.Equal(general.GetProperty("id").GetGuid(), Assert.Single(brunos, c => c.GetProperty("kind").GetString() == "General").GetProperty("id").GetGuid());
        Assert.Single((await Json(await admin.GetAsync("/api/v1/chat/channels"))).EnumerateArray(), c => c.GetProperty("kind").GetString() == "General");

        // The space of a team: only its members; a shared space: everyone.
        var teamId = team.GetProperty("id").GetGuid();
        Assert.Contains(mine, c => c.GetProperty("kind").GetString() == "Space" && c.GetProperty("spaceId").GetGuid() == teamId);
        Assert.DoesNotContain(brunos, c => c.GetProperty("kind").GetString() == "Space" && c.GetProperty("spaceId").GetGuid() == teamId);
        Assert.Contains(brunos, c => c.GetProperty("kind").GetString() == "Space" && c.GetProperty("spaceId").GetGuid() == spaceId);

        var generalId = general.GetProperty("id").GetGuid();
        await Json(await client.PostAsJsonAsync($"/api/v1/chat/channels/{generalId}/messages", new { body = "Buongiorno a tutti" }));
        Assert.Equal(1, (await Json(await bruno.GetAsync("/api/v1/chat/unread"))).GetProperty("count").GetInt32());
        // Nobody leaves it, and @canale to everyone is for the Super Administrators.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await bruno.DeleteAsync($"/api/v1/chat/channels/{generalId}/members/{(await Json(await bruno.GetAsync("/api/v1/me"))).GetProperty("id").GetGuid()}")).StatusCode);
        await StaffAsync(_factory, "c1@consulens.test", name: "C Uno");
        Assert.True((await admin.PostAsJsonAsync($"/api/v1/chat/channels/{generalId}/messages", new { body = "@canale riunione alle 10" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task The_audit_access_needs_the_switch_a_reason_and_is_logged()
    {
        using var factory = new HubApiFactory(supportEnabled: false, chatAudit: true);
        factory.Clock.SetUtcNow(Now);
        var (admin, client, me, _, _) = await ProjectAsync(factory);
        var (_, brunoId) = await StaffAsync(factory, "bruno@consulens.test", name: "Bruno Neri");
        var channelId = (await Json(await client.PostAsJsonAsync("/api/v1/chat/direct", new { staffUserIds = new[] { brunoId } }))).GetProperty("id").GetGuid();
        await Json(await client.PostAsJsonAsync($"/api/v1/chat/channels/{channelId}/messages", new { body = "Messaggio riservato" }));

        var role = (await Json(await admin.GetAsync("/api/v1/roles"))).EnumerateArray().Single(r => r.GetProperty("isDefault").GetBoolean());
        var codes = role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).Append(Permissions.ChatAudit).ToArray();
        await Json(await admin.SendAsync(With(HttpMethod.Put, $"/api/v1/roles/{role.GetProperty("id").GetGuid()}/permissions", new { permissions = codes },
            role.GetProperty("version").GetInt32())));
        ((MemoryCache)factory.Services.GetRequiredService<IMemoryCache>()).Clear();
        var (auditor, auditorId) = await StaffAsync(factory, "carla@consulens.test", name: "Carla Bianchi");

        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync($"/api/v1/chat/audit/{channelId}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await auditor.PostAsJsonAsync($"/api/v1/chat/audit/{channelId}", new { reason = "controllo" })).StatusCode);
        await Json(await auditor.PostAsJsonAsync($"/api/v1/chat/audit/{channelId}", new { reason = "Richiesta dell'autorità giudiziaria n. 12" }));
        var page = await Json(await auditor.GetAsync($"/api/v1/chat/audit/{channelId}/messages"));
        Assert.Equal("Messaggio riservato", page.GetProperty("items")[0].GetProperty("body").GetString());
        Assert.True(await factory.WithHubAsync(db => db.AccessLog.AnyAsync(e => e.Section == "ChatAudit" && e.StaffUserId == auditorId)));
        // Reading, never writing.
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.PostAsJsonAsync($"/api/v1/chat/channels/{channelId}/messages", new { body = "Scrivo" })).StatusCode);
    }

    [Fact]
    public async Task A_message_becomes_a_task_and_a_project_has_its_channel()
    {
        var (_, client, me, _, projectId) = await ProjectAsync(_factory);
        var channel = await Json(await client.GetAsync($"/api/v1/chat/projects/{projectId}"));
        var channelId = channel.GetProperty("id").GetGuid();
        var message = await Json(await client.PostAsJsonAsync($"/api/v1/chat/channels/{channelId}/messages", new { body = "Il login non funziona su Safari" }));
        var task = await Json(await client.PostAsJsonAsync($"/api/v1/chat/messages/{message.GetProperty("id").GetInt64()}/task", new { projectId, assigneeStaffUserId = me }));
        var taskId = task.GetProperty("taskId").GetInt64();
        var after = await Json(await client.GetAsync($"/api/v1/chat/channels/{channelId}/messages"));
        Assert.Equal(taskId, after.GetProperty("items").EnumerateArray().Single().GetProperty("taskId").GetInt64());
    }

    [Fact]
    public async Task A_recurring_task_creates_the_next_copy_when_completed_and_moves_the_recurrence()
    {
        var (_, client, me, _, projectId) = await ProjectAsync(_factory);
        var task = await TaskAsync(client, new { title = "Backup mensile", projectId, assigneeStaffUserId = me, dueDate = "2026-12-03", checklist = new[] { "Verifica" } });
        var id = task.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.SendAsync(With(HttpMethod.Put, $"/api/v1/tasks/{id}/recurrence",
            new { unit = "Week", interval = 0, mode = "OnCompletion" }))).StatusCode);
        var rec = await Json(await client.SendAsync(With(HttpMethod.Put, $"/api/v1/tasks/{id}/recurrence", new { unit = "Week", interval = 1, mode = "OnCompletion" })));
        Assert.Equal("2026-12-10", rec.GetProperty("nextDueDate").GetString());

        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{id}", new { status = "Done" }, await VersionOf(client, id))));
        var copies = await _factory.WithHubAsync(db => db.Set<WorkTask>().Where(t => t.RecurrenceSourceTaskId == id).ToListAsync());
        var copy = Assert.Single(copies);
        Assert.Equal(new DateOnly(2026, 12, 10), copy.DueDate);
        Assert.Equal("Backup mensile", copy.Title);
        // The recurrence follows the copy; completing the original again does not duplicate.
        Assert.Equal(JsonValueKind.Null, (await Json(await client.GetAsync($"/api/v1/tasks/{id}/recurrence"))).GetProperty("recurrence").ValueKind);
        Assert.Equal("2026-12-17", (await Json(await client.GetAsync($"/api/v1/tasks/{copy.Id}/recurrence"))).GetProperty("recurrence").GetProperty("nextDueDate").GetString());
    }

    [Fact]
    public async Task Goal_progress_averages_targets_and_only_the_owner_updates_values()
    {
        var (_, client, me, _, projectId) = await ProjectAsync(_factory);
        var (bruno, _) = await StaffAsync(_factory, "bruno@consulens.test", name: "Bruno Neri");
        var t1 = await TaskAsync(client, new { title = "A", projectId, assigneeStaffUserId = me });
        var t2 = await TaskAsync(client, new { title = "B", projectId, assigneeStaffUserId = me });
        var goal = await Json(await client.PostAsJsonAsync("/api/v1/goals", new { name = "Nuovi clienti 2027", dueDate = "2027-12-31" }));
        var goalId = goal.GetProperty("id").GetGuid();
        goal = await Json(await client.PostAsJsonAsync($"/api/v1/goals/{goalId}/targets", new { name = "Clienti acquisiti", kind = "Number", startValue = 0, targetValue = 100 }));
        goal = await Json(await client.PostAsJsonAsync($"/api/v1/goals/{goalId}/targets",
            new { name = "Lavori", kind = "Tasks", taskIds = new[] { t1.GetProperty("id").GetInt64(), t2.GetProperty("id").GetInt64() } }));
        var numberId = goal.GetProperty("targets")[0].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await bruno.PostAsJsonAsync($"/api/v1/goals/{goalId}/targets/{numberId}/value", new { value = 40 })).StatusCode);
        goal = await Json(await client.PostAsJsonAsync($"/api/v1/goals/{goalId}/targets/{numberId}/value", new { value = 40, note = "Novembre" }));
        var t1Id = t1.GetProperty("id").GetInt64();
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{t1Id}", new { status = "Done" }, await VersionOf(client, t1Id))));
        goal = await Json(await client.GetAsync($"/api/v1/goals/{goalId}"));
        Assert.Equal(45m, goal.GetProperty("progress").GetDecimal()); // (40 + 50) / 2
        Assert.Single((await Json(await client.GetAsync($"/api/v1/goals/{goalId}/targets/{numberId}/history"))).EnumerateArray());

        var dashboard = await Json(await client.GetAsync($"/api/v1/projects/{projectId}/dashboard"));
        Assert.Equal(1, dashboard.GetProperty("open").GetInt32());
        Assert.Equal(1, dashboard.GetProperty("done").GetInt32());
        Assert.Single(dashboard.GetProperty("goals").EnumerateArray());
    }

    [Fact]
    public async Task Dashboards_count_overdue_and_workload_without_time_per_person()
    {
        var (_, client, me, spaceId, projectId) = await ProjectAsync(_factory);
        await TaskAsync(client, new { title = "In ritardo", projectId, assigneeStaffUserId = me, dueDate = "2026-11-25" });
        await TaskAsync(client, new { title = "Questa settimana", projectId, assigneeStaffUserId = me, dueDate = "2026-12-04" });
        await TaskAsync(client, new { title = "Senza responsabile", projectId });
        var d = await Json(await client.GetAsync($"/api/v1/spaces/{spaceId}/dashboard"));
        Assert.Equal(1, d.GetProperty("overdue").GetInt32());
        Assert.Equal(1, d.GetProperty("dueThisWeek").GetInt32());
        Assert.Equal(2, d.GetProperty("workload").EnumerateArray().Single(w => w.GetProperty("name").GetString() == "Mario Rossi").GetProperty("count").GetInt32());
        Assert.DoesNotContain("staffName", d.GetRawText());
    }

    [Fact]
    public async Task Project_tasks_raise_the_events_the_automations_start_from()
    {
        var (_, client, me, _, projectId) = await ProjectAsync(_factory);
        var (_, brunoId) = await StaffAsync(_factory, "bruno@consulens.test", name: "Bruno Neri");
        var task = await TaskAsync(client, new { title = "Revisione", projectId, assigneeStaffUserId = me, dueDate = "2026-12-02" });
        var id = task.GetProperty("id").GetInt64();
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{id}", new { assigneeStaffUserId = brunoId, changeAssignee = true, priority = "High" },
            await VersionOf(client, id))));
        await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{id}/comments", new { body = "Pronto per la revisione" }));
        // A task outside projects raises none of these.
        await TaskAsync(client, new { title = "Telefonata", assigneeStaffUserId = me });

        using (var scope = _factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<WorkTaskService>().RaiseDeadlineEventsAsync(CancellationToken.None));
        using (var scope = _factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<WorkTaskService>().RaiseDeadlineEventsAsync(CancellationToken.None));

        var kinds = await _factory.WithHubAsync(db => db.Set<AutomationEvent>().Select(e => e.Kind).ToListAsync());
        Assert.Equal(new[] { AutomationEventKinds.TaskAssigneeChanged, AutomationEventKinds.TaskCommented, AutomationEventKinds.TaskCreated,
            AutomationEventKinds.TaskDueSoon, AutomationEventKinds.TaskPriorityChanged }, kinds.Order().ToArray());
    }
}
