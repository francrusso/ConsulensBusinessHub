using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Projects;

/// <summary>Second release of the full projects (REQ-PRJ-201…211): dates, Gantt, dependencies, rescheduling, time. Fictitious data.</summary>
public sealed class ProjectRelease2Tests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);

    public ProjectRelease2Tests() => _factory.Clock.SetUtcNow(Now);

    public void Dispose() => _factory.Dispose();

    private static async Task<(HttpClient Client, Guid Id)> StaffAsync(HubApiFactory factory, string email, bool superAdmin = false, string name = "Mario Rossi")
    {
        var staff = await factory.AddStaffAsync(email, superAdmin, name);
        return (await SignInAsync(factory, staff.Id), staff.Id);
    }

    private static async Task<HttpClient> SignInAsync(HubApiFactory factory, Guid staffId)
    {
        var client = factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staffId}")).EnsureSuccessStatusCode();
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

    private static async Task<(HttpClient Admin, HttpClient Client, Guid Me, long ProjectId)> ProjectAsync(HubApiFactory factory)
    {
        await factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (admin, _) = await StaffAsync(factory, "admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var space = await Json(await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "IT & Bugs" }));
        var (client, me) = await StaffAsync(factory, "operatore@consulens.test");
        var project = await Json(await client.PostAsJsonAsync("/api/v1/projects", new { spaceId = space.GetProperty("id").GetGuid(), name = "Rilascio", startDate = "2026-12-01" }));
        return (admin, client, me, project.GetProperty("project").GetProperty("id").GetInt64());
    }

    private static async Task<JsonElement> TaskAsync(HttpClient client, object body) => (await Json(await client.PostAsJsonAsync("/api/v1/tasks", body))).GetProperty("task");

    private static async Task<JsonElement> GetTaskAsync(HttpClient client, long id) => await Json(await client.GetAsync($"/api/v1/tasks/{id}"));

    [Fact]
    public async Task Dependencies_move_later_tasks_forward_in_a_chain_and_refuse_loops()
    {
        var (_, client, me, projectId) = await ProjectAsync(_factory);
        var (_, otherId) = await StaffAsync(_factory, "bruno@consulens.test", name: "Bruno Neri");
        var a = await TaskAsync(client, new { title = "Analisi", projectId, assigneeStaffUserId = me, startDate = "2026-12-01", dueDate = "2026-12-03" });
        var b = await TaskAsync(client, new { title = "Sviluppo", projectId, assigneeStaffUserId = me, startDate = "2026-12-02", dueDate = "2026-12-04" });
        var c = await TaskAsync(client, new { title = "Collaudo", projectId, assigneeStaffUserId = otherId, dueDate = "2026-12-04" });
        var done = await TaskAsync(client, new { title = "Documento", projectId, assigneeStaffUserId = me, dueDate = "2026-12-02" });
        await TaskAsync(client, new { title = "Senza date", projectId, assigneeStaffUserId = me });
        var (aId, bId, cId, doneId) = (a.GetProperty("id").GetInt64(), b.GetProperty("id").GetInt64(), c.GetProperty("id").GetInt64(), done.GetProperty("id").GetInt64());
        Assert.Equal("2026-12-01", a.GetProperty("startDate").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Al contrario", projectId, startDate = "2026-12-05", dueDate = "2026-12-04" })).StatusCode);

        // A completed task never moves.
        var dv = (await GetTaskAsync(client, doneId)).GetProperty("task").GetProperty("version").GetInt32();
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{doneId}", new { status = "Done" }, dv)));
        await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{doneId}/dependencies", new { dependsOnTaskId = aId }));

        // B waits for A: B starts before A ends, so it moves forward by one day keeping its length.
        var bDetail = await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{bId}/dependencies", new { dependsOnTaskId = aId }));
        Assert.Equal(("2026-12-03", "2026-12-05"), (bDetail.GetProperty("task").GetProperty("startDate").GetString(), bDetail.GetProperty("task").GetProperty("dueDate").GetString()));
        Assert.Equal(aId, bDetail.GetProperty("waitingOn")[0].GetProperty("id").GetInt64());
        await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{cId}/dependencies", new { dependsOnTaskId = bId }));
        Assert.Equal("2026-12-05", (await GetTaskAsync(client, cId)).GetProperty("task").GetProperty("dueDate").GetString());

        // A loop is refused.
        var loop = await client.PostAsJsonAsync($"/api/v1/tasks/{aId}/dependencies", new { dependsOnTaskId = cId });
        Assert.Equal(HttpStatusCode.Conflict, loop.StatusCode);
        Assert.Contains("dependency-cycle", await loop.Content.ReadAsStringAsync());

        // Preview, then the real move: A ends three days later, B and C follow.
        var preview = await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{aId}/reschedule-preview", new { startDate = "2026-12-01", dueDate = "2026-12-06" }));
        Assert.Equal(2, preview.GetArrayLength());
        Assert.Equal("2026-12-05", (await GetTaskAsync(client, cId)).GetProperty("task").GetProperty("dueDate").GetString()); // nothing saved
        var av = (await GetTaskAsync(client, aId)).GetProperty("task").GetProperty("version").GetInt32();
        var moved = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{aId}", new { dueDate = "2026-12-06" }, av)));
        Assert.Equal(2, moved.GetProperty("rescheduled").GetArrayLength());
        var bNow = (await GetTaskAsync(client, bId)).GetProperty("task");
        Assert.Equal(("2026-12-06", "2026-12-08"), (bNow.GetProperty("startDate").GetString(), bNow.GetProperty("dueDate").GetString()));
        Assert.Equal("2026-12-08", (await GetTaskAsync(client, cId)).GetProperty("task").GetProperty("dueDate").GetString());
        Assert.Equal("2026-12-02", (await GetTaskAsync(client, doneId)).GetProperty("task").GetProperty("dueDate").GetString());
        // C's responsible hears of it; the person who moved A does not notify themselves.
        Assert.True(await _factory.WithHubAsync(db => db.Set<Notification>().AnyAsync(n => n.RecipientStaffUserId == otherId && n.Kind == NotificationKind.TaskRescheduled)));
        Assert.False(await _factory.WithHubAsync(db => db.Set<Notification>().AnyAsync(n => n.RecipientStaffUserId == me && n.Kind == NotificationKind.TaskRescheduled)));
        // Moving A earlier moves nothing back.
        av = (await GetTaskAsync(client, aId)).GetProperty("task").GetProperty("version").GetInt32();
        var back = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{aId}", new { dueDate = "2026-12-02" }, av)));
        Assert.Equal(0, back.GetProperty("rescheduled").GetArrayLength());

        // Completing B while A is open asks for a confirmation.
        var bv = bNow.GetProperty("version").GetInt32();
        var refused = await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{bId}", new { status = "Done" }, bv));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("open-dependencies", await refused.Content.ReadAsStringAsync());
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{bId}", new { status = "Done", confirmOpenDependencies = true }, bv)));

        var gantt = await Json(await client.GetAsync($"/api/v1/projects/{projectId}/gantt"));
        Assert.Equal(4, gantt.GetProperty("tasks").GetArrayLength());
        Assert.Equal(3, gantt.GetProperty("links").GetArrayLength());
        Assert.Equal(1, gantt.GetProperty("undated").GetInt32());

        var detail = await Json(await client.DeleteAsync($"/api/v1/tasks/{cId}/dependencies/{bId}"));
        Assert.Equal(0, detail.GetProperty("waitingOn").GetArrayLength());
    }

    [Fact]
    public async Task Time_is_tracked_by_timer_or_by_hand_and_each_person_sees_only_their_own()
    {
        var (_, client, me, projectId) = await ProjectAsync(_factory);
        var (other, otherId) = await StaffAsync(_factory, "bruno@consulens.test", name: "Bruno Neri");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9101, FirstName = "Giulia", LastName = "Verdi", Email = "giulia@esempio.it" }));
        var task = await TaskAsync(client, new { title = "Bilancio", projectId, assigneeStaffUserId = me, customerId = 101, estimateMinutes = 240 });
        var id = task.GetProperty("id").GetInt64();
        Assert.Equal(240, task.GetProperty("estimateMinutes").GetInt32());

        // The timer: 90 minutes; starting another one stops it first.
        await Json(await client.PostAsync($"/api/v1/tasks/{id}/timer/start", null));
        Assert.Equal(id, (await Json(await client.GetAsync("/api/v1/timer"))).GetProperty("timer").GetProperty("taskId").GetInt64());
        _factory.Clock.Advance(TimeSpan.FromMinutes(90));
        (client, other) = (await SignInAsync(_factory, me), await SignInAsync(_factory, otherId)); // sessions expire after an idle hour
        var stopped = await Json(await client.PostAsync("/api/v1/timer/stop", null));
        Assert.Equal(90, stopped[0].GetProperty("minutes").GetInt32());
        Assert.Equal(JsonValueKind.Null, (await Json(await client.GetAsync("/api/v1/timer"))).GetProperty("timer").ValueKind);

        await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{id}/time-entries", new { day = "2026-11-30", minutes = 30, note = "Telefonata" }));
        var otherEntry = await Json(await other.PostAsJsonAsync($"/api/v1/tasks/{id}/time-entries", new { day = "2026-12-01", minutes = 45 }));

        var mine = await Json(await client.GetAsync($"/api/v1/tasks/{id}/time-entries"));
        Assert.Equal(2, mine.GetProperty("mine").GetArrayLength());
        Assert.Equal((120, 165), (mine.GetProperty("myMinutes").GetInt32(), mine.GetProperty("totalMinutes").GetInt32()));
        // Someone else's entry is invisible and untouchable.
        var foreign = With(HttpMethod.Patch, $"/api/v1/time-entries/{otherEntry.GetProperty("id").GetGuid()}", new { minutes = 1 }, otherEntry.GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreign)).StatusCode);

        var summary = (await GetTaskAsync(client, id)).GetProperty("task");
        Assert.Equal(165, summary.GetProperty("timeMinutes").GetInt32());
        var customer = await Json(await client.GetAsync("/api/v1/customers/101/time"));
        Assert.Equal(165, customer.GetProperty("last12MonthsMinutes").GetInt32());
        Assert.Equal(135, customer.GetProperty("monthMinutes").GetInt32()); // the 30 minutes are in November
        Assert.DoesNotContain("bruno", customer.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var myTime = await Json(await client.GetAsync("/api/v1/me/time?from=2026-11-25&to=2026-12-01"));
        Assert.Equal(120, myTime.GetProperty("totalMinutes").GetInt32());
        Assert.Equal("Giulia Verdi", myTime.GetProperty("entries")[0].GetProperty("customer").GetProperty("name").GetString());

        // A timer across midnight (Rome) makes two entries; one forgotten stops at 12 hours with a notification.
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 2, 22, 0, 0, TimeSpan.Zero)); // 23:00 in Rome
        other = await SignInAsync(_factory, otherId); // a day later: a fresh session
        await Json(await other.PostAsync($"/api/v1/tasks/{id}/timer/start", null));
        _factory.Clock.Advance(TimeSpan.FromMinutes(150));
        other = await SignInAsync(_factory, otherId);
        var split = await Json(await other.PostAsync("/api/v1/timer/stop", null));
        Assert.Equal(new[] { 60, 90 }, split.EnumerateArray().Select(e => e.GetProperty("minutes").GetInt32()).ToArray());
        await Json(await other.PostAsync($"/api/v1/tasks/{id}/timer/start", null));
        _factory.Clock.Advance(TimeSpan.FromHours(13));
        using (var scope = _factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<TimeTrackingService>().StopForgottenTimersAsync(CancellationToken.None));
        Assert.True(await _factory.WithHubAsync(db => db.Set<TimeEntry>().AnyAsync(e => e.StaffUserId == otherId && e.Minutes == 60 && e.Source == TimeEntrySource.Timer)));
        Assert.Equal(720, await _factory.WithHubAsync(db => db.Set<TimeEntry>().Where(e => e.StaffUserId == otherId && e.CreatedAt == _factory.Clock.GetUtcNow()).SumAsync(e => e.Minutes)));
        Assert.True(await _factory.WithHubAsync(db => db.Set<Notification>().AnyAsync(n => n.RecipientStaffUserId == otherId && n.Kind == NotificationKind.TimerAutoStopped)));
    }

    [Fact]
    public async Task The_report_by_person_needs_its_own_permission_and_is_logged()
    {
        using var factory = new HubApiFactory(supportEnabled: false, timeReport: true);
        factory.Clock.SetUtcNow(Now);
        var (admin, client, me, projectId) = await ProjectAsync(factory);
        var task = await TaskAsync(client, new { title = "Bilancio", projectId, assigneeStaffUserId = me });
        await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{task.GetProperty("id").GetInt64()}/time-entries", new { day = "2026-12-01", minutes = 75 }));

        // Not even a Super Administrator sees it without the permission given through a role.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/v1/reports/time?month=2026-12")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/reports/time?month=2026-12")).StatusCode);

        var role = (await Json(await admin.GetAsync("/api/v1/roles"))).EnumerateArray().Single(r => r.GetProperty("isDefault").GetBoolean());
        var codes = role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).Append(Permissions.TimeReport).ToArray();
        await Json(await admin.SendAsync(With(HttpMethod.Put, $"/api/v1/roles/{role.GetProperty("id").GetGuid()}/permissions", new { permissions = codes },
            role.GetProperty("version").GetInt32())));
        ((MemoryCache)factory.Services.GetRequiredService<IMemoryCache>()).Clear();

        var report = await Json(await client.GetAsync("/api/v1/reports/time?month=2026-12"));
        Assert.Equal(75, report.GetProperty("totalMinutes").GetInt32());
        Assert.Equal("Mario Rossi", report.GetProperty("rows")[0].GetProperty("staffName").GetString());
        var csv = await client.GetAsync("/api/v1/reports/time.csv?month=2026-12");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("Mario Rossi;Senza cliente;1,25;75", await csv.Content.ReadAsStringAsync());
        Assert.Equal(2, await factory.WithHubAsync(db => db.AccessLog.CountAsync(e => e.Section == "TimeReport" && e.StaffUserId == me)));

    }

    [Fact]
    public async Task The_report_by_person_stays_off_until_switched_on()
    {
        var (admin, client, _, _) = await ProjectAsync(_factory);
        var role = (await Json(await admin.GetAsync("/api/v1/roles"))).EnumerateArray().Single(r => r.GetProperty("isDefault").GetBoolean());
        var codes = role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).Append(Permissions.TimeReport).ToArray();
        await Json(await admin.SendAsync(With(HttpMethod.Put, $"/api/v1/roles/{role.GetProperty("id").GetGuid()}/permissions", new { permissions = codes },
            role.GetProperty("version").GetInt32())));
        ((MemoryCache)_factory.Services.GetRequiredService<IMemoryCache>()).Clear();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/v1/reports/time?month=2026-12")).StatusCode);
        Assert.Equal(0, await _factory.WithHubAsync(db => db.AccessLog.CountAsync(e => e.Section == "TimeReport")));
    }
}
