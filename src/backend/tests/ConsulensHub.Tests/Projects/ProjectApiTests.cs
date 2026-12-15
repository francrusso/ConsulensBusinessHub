using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Tests.Api;

namespace ConsulensHub.Tests.Projects;

/// <summary>Spaces and projects (base of phase 5, REQ-PRJ-001…004) through the API. All data is fictitious.</summary>
public sealed class ProjectApiTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    public ProjectApiTests() => _factory.Clock.SetUtcNow(Now);
    public void Dispose() => _factory.Dispose();

    private async Task<(HttpClient Client, Guid Id)> StaffAsync(string email, bool superAdmin = false, string name = "Mario Rossi")
    {
        var staff = await _factory.AddStaffAsync(email, superAdmin, name);
        var client = _factory.CreateClient();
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

    private static HttpRequestMessage With(HttpMethod method, string url, object body, int version)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return request;
    }

    private async Task<(HttpClient Client, Guid Me, JsonElement Project)> ProjectAsync()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var space = await Json(await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "Marketing", color = "#2f6fdf" }));
        var (client, me) = await StaffAsync("operatore@consulens.test");
        var project = await Json(await client.PostAsJsonAsync("/api/v1/projects", new
        {
            spaceId = space.GetProperty("id").GetGuid(), name = "Nuovo sito", ownerStaffUserId = me, dueDate = "2026-12-01",
        }));
        return (client, me, project);
    }

    [Fact]
    public async Task Only_a_super_administrator_creates_spaces_and_everybody_sees_them()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (client, _) = await StaffAsync("operatore@consulens.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/spaces", new { name = "Mio" })).StatusCode);
        var (admin, adminId) = await StaffAsync("admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var space = await Json(await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "Amministrazione", members = new[] { adminId } }));
        Assert.Equal("Anna Admin", space.GetProperty("members")[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "X", color = "blu" })).StatusCode);
        var list = await Json(await client.GetAsync("/api/v1/spaces"));
        Assert.Equal("Amministrazione", list[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_project_starts_with_three_statuses_and_its_tasks_follow_the_status_category()
    {
        var (client, me, project) = await ProjectAsync();
        var id = project.GetProperty("project").GetProperty("id").GetInt64();
        Assert.Equal($"PJ-{id}", project.GetProperty("project").GetProperty("number").GetString()); // from 1000 on SQL Server
        Assert.True(project.GetProperty("project").GetProperty("overdue").GetBoolean());
        var statuses = project.GetProperty("statuses");
        Assert.Equal(["Da fare", "In corso", "Fatto"], statuses.EnumerateArray().Select(s => s.GetProperty("name").GetString()));

        var task = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Testi della home", assigneeStaffUserId = me, projectId = id })))
            .GetProperty("task");
        Assert.Equal(statuses[0].GetProperty("id").GetGuid(), task.GetProperty("projectStatusId").GetGuid());
        Assert.Equal("Todo", task.GetProperty("status").GetString());

        var done = (await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{task.GetProperty("id").GetInt64()}",
            new { projectStatusId = statuses[2].GetProperty("id").GetGuid() }, task.GetProperty("version").GetInt32())))).GetProperty("task");
        Assert.Equal("Done", done.GetProperty("status").GetString());

        // From the general task list: "in progress" goes to the first status of that category.
        var back = (await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{done.GetProperty("id").GetInt64()}",
            new { status = "InProgress" }, done.GetProperty("version").GetInt32())))).GetProperty("task");
        Assert.Equal(statuses[1].GetProperty("id").GetGuid(), back.GetProperty("projectStatusId").GetGuid());

        // Another person's task shows up in the project view.
        var (other, otherId) = await StaffAsync("altro@consulens.test", name: "Bruno Neri");
        await Json(await other.PostAsJsonAsync("/api/v1/tasks", new { title = "Foto", assigneeStaffUserId = otherId, projectId = id }));
        var tasks = await Json(await client.GetAsync($"/api/v1/tasks?projectId={id}&status=all"));
        Assert.Equal(2, tasks.GetProperty("items").GetArrayLength());

        var list = await Json(await client.GetAsync("/api/v1/projects"));
        Assert.Equal((0, 2), (list[0].GetProperty("tasksDone").GetInt32(), list[0].GetProperty("tasksTotal").GetInt32()));
    }

    [Fact]
    public async Task A_status_in_use_is_removed_only_saying_where_its_tasks_go()
    {
        var (client, me, project) = await ProjectAsync();
        var id = project.GetProperty("project").GetProperty("id").GetInt64();
        var s = project.GetProperty("statuses");
        var (todo, doing, done) = (s[0].GetProperty("id").GetGuid(), s[1].GetProperty("id").GetGuid(), s[2].GetProperty("id").GetGuid());
        var task = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Bozza", assigneeStaffUserId = me, projectId = id, projectStatusId = doing })))
            .GetProperty("task");
        var version = project.GetProperty("project").GetProperty("version").GetInt32();

        object[] statuses =
        [
            new { id = todo, name = "Da fare", category = "Todo" },
            new { name = "Revisione", color = "#aa7700", category = "InProgress" },
            new { id = done, name = "Pubblicato", category = "Done" },
        ];
        var noMove = await client.SendAsync(With(HttpMethod.Put, $"/api/v1/projects/{id}/statuses", new { statuses }, version));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noMove.StatusCode);
        Assert.Contains("1 attività", await noMove.Content.ReadAsStringAsync());
        var noDone = await client.SendAsync(With(HttpMethod.Put, $"/api/v1/projects/{id}/statuses",
            new { statuses = new object[] { new { id = todo, name = "Da fare", category = "Todo" } } }, version));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noDone.StatusCode);

        var saved = await Json(await client.SendAsync(With(HttpMethod.Put, $"/api/v1/projects/{id}/statuses",
            new { statuses, moves = new Dictionary<Guid, int> { [doing] = 1 } }, version)));
        Assert.Equal(["Da fare", "Revisione", "Pubblicato"], saved.GetProperty("statuses").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal(1, saved.GetProperty("statuses")[1].GetProperty("tasks").GetInt32());
        var moved = (await Json(await client.GetAsync($"/api/v1/tasks/{task.GetProperty("id").GetInt64()}"))).GetProperty("task");
        Assert.Equal(saved.GetProperty("statuses")[1].GetProperty("id").GetGuid(), moved.GetProperty("projectStatusId").GetGuid());
        Assert.Equal("InProgress", moved.GetProperty("status").GetString());

        // Archived: no new tasks.
        var archived = await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/projects/{id}", new { status = "Archived" },
            saved.GetProperty("project").GetProperty("version").GetInt32())));
        Assert.Equal("Archived", archived.GetProperty("project").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Tardi", assigneeStaffUserId = me, projectId = id })).StatusCode);
    }
}
