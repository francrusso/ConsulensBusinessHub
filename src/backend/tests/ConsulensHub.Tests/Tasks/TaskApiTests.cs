using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Tasks;

/// <summary>Operational tasks (Fase 3, REQ-ATT-001…007). All data is fictitious.</summary>
public sealed class TaskApiTests : IDisposable
{
    // Wednesday 16/12/2026 10:00 in Rome.
    private static readonly DateTimeOffset Open = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    public TaskApiTests() => _factory.Clock.SetUtcNow(Open);

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email, bool superAdmin = false, string name = "Mario Rossi")
    {
        var staff = await _factory.AddStaffAsync(email, superAdmin, name);
        return (await SignInAsync(staff.Id), staff.Id);
    }

    private async Task<HttpClient> SignInAsync(Guid staffId)
    {
        var client = _factory.CreateClient();
        (await client.GetAsync($"/__test/sign-in?staffId={staffId}")).EnsureSuccessStatusCode();
        var me = await client.GetAsync("/api/v1/me");
        var token = me.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        client.DefaultRequestHeaders.Add(HubAntiforgery.HeaderName, Uri.UnescapeDataString(token));
        return client;
    }

    private async Task SeedCustomersAsync()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        await _factory.SeedPlatformAsync(p =>
        {
            p.Add(new PlatformCustomer { CustomerId = 101, WordPressId = 9101, FirstName = "Giulia", LastName = "De Santis", Email = "giulia@esempio.it" });
            p.Add(new PlatformCustomer { CustomerId = 102, WordPressId = 9102, FirstName = "Luca", LastName = "Neri", Email = "luca@esempio.it" });
        });
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static HttpRequestMessage Patch(string url, object body, int version)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return request;
    }

    [Fact]
    public async Task A_task_created_from_a_case_inherits_its_customer_and_a_different_one_is_refused()
    {
        await SeedCustomersAsync();
        var (staff, me) = await StaffAsync("operatore@consulens.test");
        var caseId = (await Json(await staff.PostAsJsonAsync("/api/v1/cases",
            new { customerId = 101, caseTypeId = CaseType.ServicePlusId, serviceName = "Rateizzazione" }))).GetProperty("id").GetInt64();

        var created = await staff.PostAsJsonAsync("/api/v1/tasks",
            new { title = "Chiedere l'estratto di ruolo", caseId, assigneeStaffUserId = me, dueDate = "2026-12-18", checklist = new[] { "Delega", "Richiesta" } });
        created.EnsureSuccessStatusCode();
        var task = (await Json(created)).GetProperty("task");
        Assert.Equal(101, task.GetProperty("customer").GetProperty("customerId").GetInt32());
        Assert.Equal($"PR-{caseId}", task.GetProperty("caseNumber").GetString());
        Assert.Equal(2, task.GetProperty("checklistTotal").GetInt32());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await staff.PostAsJsonAsync("/api/v1/tasks",
            new { title = "Altro", caseId, customerId = 102, assigneeStaffUserId = me })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await staff.PostAsJsonAsync("/api/v1/tasks", new { title = "Senza assegnatario" })).StatusCode);

        var forCase = await Json(await staff.GetAsync($"/api/v1/tasks?caseId={caseId}"));
        Assert.Single(forCase.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Checklist_and_completion_record_who_and_when_with_if_match()
    {
        await SeedCustomersAsync();
        var (staff, me) = await StaffAsync("operatore@consulens.test");
        var detail = await Json(await staff.PostAsJsonAsync("/api/v1/tasks",
            new { title = "Inviare F24", customerId = 101, assigneeStaffUserId = me, checklist = new[] { "Calcolo" } }));
        var id = detail.GetProperty("task").GetProperty("id").GetInt64();
        var item = detail.GetProperty("checklist")[0].GetProperty("id").GetGuid();

        var ticked = await Json(await staff.PatchAsJsonAsync($"/api/v1/tasks/{id}/checklist/{item}", new { isDone = true }));
        Assert.Equal(1, ticked.GetProperty("task").GetProperty("checklistDone").GetInt32());
        var version = ticked.GetProperty("task").GetProperty("version").GetInt32();

        Assert.Equal(HttpStatusCode.PreconditionRequired, (await staff.PatchAsJsonAsync($"/api/v1/tasks/{id}", new { status = "Done" })).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await staff.SendAsync(Patch($"/api/v1/tasks/{id}", new { status = "Done" }, version - 1))).StatusCode);
        var done = await Json(await staff.SendAsync(Patch($"/api/v1/tasks/{id}", new { status = "Done" }, version)));
        Assert.Equal("Done", done.GetProperty("task").GetProperty("status").GetString());
        Assert.Equal(me, done.GetProperty("completedBy").GetProperty("staffUserId").GetGuid());

        // Done tasks leave the default list.
        Assert.Empty((await Json(await staff.GetAsync("/api/v1/tasks"))).GetProperty("items").EnumerateArray());
        Assert.Single((await Json(await staff.GetAsync("/api/v1/tasks?status=done"))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task The_assignee_is_notified_and_only_author_assignee_or_super_admin_delete()
    {
        await SeedCustomersAsync();
        var (author, _) = await StaffAsync("autore@consulens.test", name: "Anna Autrice");
        var (assignee, assigneeId) = await StaffAsync("assegnatario@consulens.test");
        var (other, _) = await StaffAsync("altro@consulens.test");
        var detail = await Json(await author.PostAsJsonAsync("/api/v1/tasks", new { title = "Richiamare il cliente", customerId = 102, assigneeStaffUserId = assigneeId }));
        var id = detail.GetProperty("task").GetProperty("id").GetInt64();
        var version = detail.GetProperty("task").GetProperty("version").GetInt32();

        var n = await _factory.WithHubAsync(db => db.Notifications.SingleAsync(x => x.Kind == NotificationKind.TaskAssigned));
        Assert.Equal(assigneeId, n.RecipientStaffUserId);
        Assert.Equal("Anna Autrice ti ha assegnato un'attività", n.Title);

        var deleteByOther = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/tasks/{id}");
        deleteByOther.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.SendAsync(deleteByOther)).StatusCode);
        var deleteByAssignee = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/tasks/{id}");
        deleteByAssignee.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        Assert.Equal(HttpStatusCode.NoContent, (await assignee.SendAsync(deleteByAssignee)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync($"/api/v1/tasks/{id}")).StatusCode);
    }

    [Fact]
    public async Task Reminders_are_sent_once_from_half_past_eight_and_work_today_lists_due_tasks()
    {
        await SeedCustomersAsync();
        var (staff, me) = await StaffAsync("operatore@consulens.test");
        var otherId = (await _factory.AddStaffAsync("collega@consulens.test")).Id;
        (await staff.PostAsJsonAsync("/api/v1/tasks", new { title = "Scade domani", assigneeStaffUserId = otherId, dueDate = "2026-12-17" })).EnsureSuccessStatusCode();
        (await staff.PostAsJsonAsync("/api/v1/tasks", new { title = "Scaduta ieri", assigneeStaffUserId = otherId, dueDate = "2026-12-15" })).EnsureSuccessStatusCode();

        async Task<int> RemindAsync()
        {
            using var scope = _factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<WorkTaskService>().SendRemindersAsync(CancellationToken.None);
        }

        // Thursday 8:00 in Rome: too early.
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 7, 0, 0, TimeSpan.Zero));
        Assert.Equal(0, await RemindAsync());
        // Thursday 9:00: one "due today", one "overdue"; never twice.
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        Assert.Equal(2, await RemindAsync());
        Assert.Equal(0, await RemindAsync());
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Notifications.CountAsync(x => x.Kind == NotificationKind.TaskDueToday && x.RecipientStaffUserId == otherId)));
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Notifications.CountAsync(x => x.Kind == NotificationKind.TaskOverdue)));

        var other = await SignInAsync(otherId); // signed in after the clock moved: the session is current
        var todayResponse = await other.GetAsync("/api/v1/me/work-today");
        Assert.True(todayResponse.IsSuccessStatusCode, await todayResponse.Content.ReadAsStringAsync());
        var today = await Json(todayResponse);
        var tasks = today.GetProperty("tasks").EnumerateArray().ToList();
        Assert.Equal(2, tasks.Count);
        Assert.True(tasks.Single(t => t.GetProperty("title").GetString() == "Scaduta ieri").GetProperty("overdue").GetBoolean());
        Assert.Equal(JsonValueKind.Null, today.GetProperty("assignedConversations").ValueKind); // support off
        Assert.Empty((await Json(await (await SignInAsync(me)).GetAsync("/api/v1/me/work-today"))).GetProperty("tasks").EnumerateArray());
    }
}
