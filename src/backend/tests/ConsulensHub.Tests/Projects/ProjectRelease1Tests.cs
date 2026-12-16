using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Projects;

/// <summary>First release of the full projects (REQ-PRJ-101…112): subtasks, participants, fields, table, templates, folders, ClickUp. Fictitious data.</summary>
public sealed class ProjectRelease1Tests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);
    private readonly string _folder = Directory.CreateTempSubdirectory("clickup-import-test-").FullName;

    public ProjectRelease1Tests() => _factory.Clock.SetUtcNow(Now);

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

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

    private async Task<(HttpClient Admin, HttpClient Client, Guid Me, Guid SpaceId, long ProjectId)> ProjectAsync()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var (admin, _) = await StaffAsync("admin@consulens.test", superAdmin: true, name: "Anna Admin");
        var space = await Json(await admin.PostAsJsonAsync("/api/v1/spaces", new { name = "IT & Bugs" }));
        var (client, me) = await StaffAsync("operatore@consulens.test");
        var project = await Json(await client.PostAsJsonAsync("/api/v1/projects", new { spaceId = space.GetProperty("id").GetGuid(), name = "Bug", startDate = "2026-12-01" }));
        return (admin, client, me, space.GetProperty("id").GetGuid(), project.GetProperty("project").GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Subtasks_need_a_confirmation_to_close_their_parent_and_go_with_it()
    {
        var (_, client, me, _, projectId) = await ProjectAsync();
        // A project task may have nobody responsible yet.
        var parent = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Rilascio", projectId, priority = "High" }))).GetProperty("task");
        Assert.Equal("High", parent.GetProperty("priority").GetString());
        var parentId = parent.GetProperty("id").GetInt64();
        var sub = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Test", parentTaskId = parentId, assigneeStaffUserId = me }))).GetProperty("task");
        Assert.Equal(projectId, sub.GetProperty("projectId").GetInt64());
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Nipote", parentTaskId = sub.GetProperty("id").GetInt64() })).StatusCode);

        var detail = await Json(await client.GetAsync($"/api/v1/tasks/{parentId}"));
        Assert.Equal(1, detail.GetProperty("subtasks").GetArrayLength());
        Assert.Equal((0, 1), (detail.GetProperty("task").GetProperty("subtasksDone").GetInt32(), detail.GetProperty("task").GetProperty("subtasksTotal").GetInt32()));
        var version = detail.GetProperty("task").GetProperty("version").GetInt32();

        var refused = await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{parentId}", new { status = "Done" }, version));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("open-subtasks", await refused.Content.ReadAsStringAsync());
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{parentId}", new { status = "Done", confirmOpenSubtasks = true }, version)));

        var top = await Json(await client.GetAsync($"/api/v1/tasks?projectId={projectId}&status=all&topLevelOnly=true"));
        Assert.Equal(1, top.GetProperty("items").GetArrayLength());
        var current = await Json(await client.GetAsync($"/api/v1/tasks/{parentId}"));
        var del = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/tasks/{parentId}");
        del.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{current.GetProperty("task").GetProperty("version").GetInt32()}\""));
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(del)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/tasks/{sub.GetProperty("id").GetInt64()}")).StatusCode);
    }

    [Fact]
    public async Task Participants_follow_a_task_and_hear_of_comments_and_status_changes()
    {
        var (_, client, me, _, projectId) = await ProjectAsync();
        var (other, otherId) = await StaffAsync("bruno@consulens.test", name: "Bruno Neri");
        var task = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Fattura", projectId, assigneeStaffUserId = me, participants = new[] { otherId, me } })))
            .GetProperty("task");
        var id = task.GetProperty("id").GetInt64();
        Assert.Equal(1, task.GetProperty("participants").GetInt32()); // the responsible is not also a participant
        Assert.Equal(1, await _factory.WithHubAsync(db => db.Set<Notification>().CountAsync(n => n.RecipientStaffUserId == otherId && n.Kind == NotificationKind.TaskFollowed)));

        var followed = await Json(await other.GetAsync("/api/v1/tasks?followedBy=me"));
        Assert.Equal(id, followed.GetProperty("items")[0].GetProperty("id").GetInt64());

        await Json(await client.PostAsJsonAsync($"/api/v1/tasks/{id}/comments", new { body = "Inviata al cliente" }));
        var version = (await Json(await client.GetAsync($"/api/v1/tasks/{id}"))).GetProperty("task").GetProperty("version").GetInt32();
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/tasks/{id}", new { status = "InProgress" }, version)));
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<Notification>().CountAsync(n => n.RecipientStaffUserId == otherId && n.Kind == NotificationKind.TaskFollowedActivity)));

        var left = await Json(await other.DeleteAsync($"/api/v1/tasks/{id}/follow"));
        Assert.False(left.GetProperty("followedByMe").GetBoolean());
        Assert.Equal(0, (await Json(await other.GetAsync("/api/v1/tasks?followedBy=me"))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Custom_fields_are_checked_by_type_shown_in_the_table_and_options_in_use_need_a_confirmation()
    {
        var (admin, client, me, spaceId, projectId) = await ProjectAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/custom-fields", new { spaceId, name = "Cliente", type = "Text" })).StatusCode);
        await Json(await admin.PostAsJsonAsync("/api/v1/custom-fields", new { spaceId, name = "Link", type = "Url" }));
        var gravity = await Json(await client.PostAsJsonAsync("/api/v1/custom-fields", new
        {
            projectId, name = "Gravità", type = "Dropdown", options = new[] { new { id = "alta", label = "Alta" }, new { id = "bassa", label = "Bassa" } },
        }));
        var fieldId = gravity.GetProperty("id").GetGuid();

        var a = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Crash al login", projectId }))).GetProperty("task");
        var b = (await Json(await client.PostAsJsonAsync("/api/v1/tasks", new { title = "Refuso", projectId }))).GetProperty("task");
        var aId = a.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.SendAsync(With(HttpMethod.Put, $"/api/v1/tasks/{aId}/fields/{fieldId}", new { value = "media" }, a.GetProperty("version").GetInt32()))).StatusCode);
        var withValue = await Json(await client.SendAsync(With(HttpMethod.Put, $"/api/v1/tasks/{aId}/fields/{fieldId}", new { value = "alta" }, a.GetProperty("version").GetInt32())));
        Assert.Equal("alta", withValue.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("fieldId").GetGuid() == fieldId).GetProperty("value").GetString());
        var linkField = withValue.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("name").GetString() == "Link").GetProperty("fieldId").GetGuid();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.SendAsync(With(HttpMethod.Put, $"/api/v1/tasks/{aId}/fields/{linkField}",
            new { value = "javascript:alert(1)" }, withValue.GetProperty("task").GetProperty("version").GetInt32()))).StatusCode);

        var table = await Json(await client.PostAsJsonAsync($"/api/v1/projects/{projectId}/table", new
        {
            filters = new[] { new { column = fieldId.ToString(), op = "eq", value = "alta" } },
        }));
        Assert.Equal(1, table.GetProperty("total").GetInt32());
        Assert.Equal(aId, table.GetProperty("rows")[0].GetProperty("task").GetProperty("id").GetInt64());
        Assert.Equal(2, (await Json(await client.PostAsJsonAsync($"/api/v1/projects/{projectId}/table", new { sort = fieldId.ToString() }))).GetProperty("total").GetInt32());
        Assert.NotEqual(0, b.GetProperty("id").GetInt64());

        var shrink = new { options = new[] { new { id = "bassa", label = "Bassa" } } };
        var asked = await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/custom-fields/{fieldId}", shrink, gravity.GetProperty("version").GetInt32()));
        Assert.Equal(HttpStatusCode.Conflict, asked.StatusCode);
        await Json(await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/custom-fields/{fieldId}",
            new { shrink.options, confirmRemovedOptions = true }, gravity.GetProperty("version").GetInt32())));
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<WorkTaskFieldValue>().CountAsync(v => v.FieldId == fieldId)));

        var view = await Json(await client.PutAsJsonAsync($"/api/v1/projects/{projectId}/table-view", new { columns = new[] { "title", fieldId.ToString() } }));
        Assert.Equal(2, view.GetProperty("columns").GetArrayLength());
        Assert.NotEqual(Guid.Empty, me);
    }

    [Fact]
    public async Task A_task_template_makes_one_task_with_its_subtasks_and_relative_due_dates()
    {
        var (_, client, me, spaceId, projectId) = await ProjectAsync();
        var template = await Json(await client.PostAsJsonAsync("/api/v1/task-templates", new
        {
            spaceId, name = "Nuovo bug",
            content = new { title = "Bug: ", checklist = new[] { "Riprodurre" }, priority = "Urgent", dueInDays = 2, subtasks = new[] { new { title = "Correggere", dueInDays = 1 } } },
        }));
        var made = await Json(await client.PostAsJsonAsync($"/api/v1/task-templates/{template.GetProperty("template").GetProperty("id").GetGuid()}/instantiate",
            new { projectId, startDate = "2026-12-10" }));
        Assert.Equal("2026-12-12", made.GetProperty("task").GetProperty("dueDate").GetString());
        Assert.Equal("Urgent", made.GetProperty("task").GetProperty("priority").GetString());
        Assert.Equal("2026-12-11", made.GetProperty("subtasks")[0].GetProperty("dueDate").GetString());
        Assert.Equal(1, made.GetProperty("checklist").GetArrayLength());
        // A template for every space needs a Super Administrator.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/v1/task-templates", new { name = "Globale", content = new { title = "X" } })).StatusCode);

        var saved = await Json(await client.PostAsJsonAsync($"/api/v1/projects/{projectId}/save-as-template", new { name = "Progetto bug" }));
        var copy = await Json(await client.PostAsJsonAsync($"/api/v1/project-templates/{saved.GetProperty("template").GetProperty("id").GetGuid()}/instantiate",
            new { spaceId, name = "Bug 2027", startDate = "2027-01-01" }));
        Assert.Equal(3, copy.GetProperty("statuses").GetArrayLength());
        var tasks = await Json(await client.GetAsync($"/api/v1/tasks?projectId={copy.GetProperty("project").GetProperty("id").GetInt64()}&status=all"));
        Assert.Equal(2, tasks.GetProperty("items").GetArrayLength()); // the task and its subtask
        Assert.NotEqual(Guid.Empty, me);
    }

    [Fact]
    public async Task Folders_hold_projects_and_the_micro_team_folders_keep_themselves()
    {
        var (_, client, _, spaceId, projectId) = await ProjectAsync();
        var folder = await Json(await client.PostAsJsonAsync($"/api/v1/spaces/{spaceId}/folders", new { name = "Sviluppo" }));
        var project = await Json(await client.GetAsync($"/api/v1/projects/{projectId}"));
        var moved = await Json(await client.SendAsync(With(HttpMethod.Put, $"/api/v1/projects/{projectId}/folder",
            new { folderId = folder.GetProperty("id").GetGuid() }, project.GetProperty("project").GetProperty("version").GetInt32())));
        Assert.Equal("Sviluppo", moved.GetProperty("project").GetProperty("folderName").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.SendAsync(With(HttpMethod.Patch, $"/api/v1/folders/{folder.GetProperty("id").GetGuid()}",
            new { isArchived = true }, folder.GetProperty("version").GetInt32()))).StatusCode);

        var advisor = await _factory.AddStaffAsync("consulente@consulens.test", displayName: "Carla Consulente");
        var (operativo, team) = await _factory.WithHubAsync(async db =>
        {
            var space = Space.Create("Operativo", null, null, Now);
            db.Set<Space>().Add(space);
            var t = MicroTeam.Create("T-1 Alfonso-Stefania", advisor.Id, 77, Now);
            db.MicroTeams.Add(t);
            await db.SaveChangesAsync();
            return (space.Id, t.Id);
        });
        using (var scope = _factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ProjectFeatureService>();
            Assert.Equal(1, await service.SyncMicroTeamFoldersAsync(default));
            Assert.Equal(0, await service.SyncMicroTeamFoldersAsync(default));
        }
        var folders = await Json(await client.GetAsync($"/api/v1/spaces/{operativo}/folders"));
        Assert.Equal(team, folders[0].GetProperty("microTeamId").GetGuid());
    }

    [Fact]
    public async Task The_ClickUp_import_brings_spaces_tasks_comments_and_cancellations_once()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var lead = await _factory.AddStaffAsync("lucia@consulens.test", displayName: "Lucia Bianchi");
        var dev = await _factory.AddStaffAsync("dario@consulens.test", isSuperAdmin: true, displayName: "Dario Verdi");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 701, WordPressId = 9701, FirstName = "Elena", LastName = "Neri", Email = "elena@esempio.it" }));
        WriteExport();

        var dry = await ImportAsync(dryRun: true);
        Assert.Equal(1, dry.Counts["Pratiche Disdetta create"]);
        Assert.Equal(0, await _factory.WithHubAsync(db => db.Set<WorkTask>().CountAsync()));

        var report = await ImportAsync(dryRun: false);
        Assert.Equal(1, report.Counts["Progetti creati"]);
        Assert.Equal(1, report.Counts["Sotto-attività create"]);
        Assert.Equal(1, report.Skipped["Disdette senza un'email di un cliente della Piattaforma"]);
        Assert.Equal(1, report.UnknownPeople["Esterno"]);

        await _factory.WithHubAsync(async db =>
        {
            var tasks = await db.Set<WorkTask>().AsNoTracking().OrderBy(t => t.Id).ToListAsync();
            Assert.Equal(2, tasks.Count);
            var parent = tasks.Single(t => t.ClickUpId == "t1");
            Assert.Equal(lead.Id, parent.AssigneeStaffUserId);
            Assert.Equal(TaskPriority.Urgent, parent.Priority);
            Assert.Equal(701, parent.CustomerId);
            Assert.Equal(new DateTimeOffset(2026, 3, 2, 10, 0, 0, TimeSpan.Zero), parent.CreatedAt);
            Assert.Equal(parent.Id, tasks.Single(t => t.ClickUpId == "t2").ParentTaskId);
            Assert.Equal(dev.Id, (await db.Set<WorkTaskParticipant>().SingleAsync()).StaffUserId);
            var comments = await db.Set<WorkTaskComment>().AsNoTracking().OrderBy(c => c.CreatedAt).ToListAsync();
            Assert.Equal([lead.Id, null], comments.Select(c => c.AuthorStaffUserId));
            Assert.Equal("Esterno", comments[1].ImportedAuthorName);
            var statuses = await db.Set<ProjectStatus>().AsNoTracking().OrderBy(s => s.SortOrder).Select(s => s.Name).ToListAsync();
            Assert.Equal(["backlog", "in sviluppo", "pubblicato"], statuses);
            var cancellation = await db.Set<Case>().AsNoTracking().SingleAsync();
            Assert.Equal((CaseType.CancellationId, CaseType.CancellationStageEnded), (cancellation.CaseTypeId, cancellation.StageId));
            Assert.Equal(1, await db.Set<CaseNote>().CountAsync(n => n.CaseId == cancellation.Id));
            return true;
        });

        var again = await ImportAsync(dryRun: false);
        Assert.False(again.Counts.ContainsKey("Attività create"));
        Assert.Equal(1, again.Counts["Disdette già importate"]);
        Assert.Equal(2, await _factory.WithHubAsync(db => db.Set<WorkTask>().CountAsync()));
    }

    private async Task<ClickUpImportReport> ImportAsync(bool dryRun)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ClickUpImportService>().ImportAsync(_folder, dryRun, default);
    }

    private static string Ms(int month, int day, int hour = 10) =>
        new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds().ToString();

    private void WriteExport()
    {
        void Lines(string name, params object[] rows) =>
            File.WriteAllLines(Path.Combine(_folder, name + ".jsonl"), rows.Select(r => JsonSerializer.Serialize(r)));
        object Status(string name, string type, int order) => new { status = name, type, orderindex = order, color = "#888888" };
        var lucia = new { id = 1, username = "Lucia", email = "lucia@consulens.test" };
        var dario = new { id = 2, username = "Dario", email = "dario@consulens.test" };
        var esterno = new { id = 3, username = "Esterno", email = "esterno@altro.test" };
        Lines("spaces",
            new { id = "s1", name = "IT & Bugs", color = "#ff0000", archived = false, statuses = new[] { Status("backlog", "open", 0), Status("in sviluppo", "custom", 1), Status("pubblicato", "closed", 2) } },
            new { id = "s2", name = "Supporto clienti", archived = false, statuses = new[] { Status("to do", "open", 0), Status("complete", "closed", 1) } });
        Lines("folders", new { id = "f1", name = "Progetti", hidden = false, archived = false, override_statuses = false, _space = "s1" });
        Lines("lists",
            new { id = "l1", name = "Bugs reporting", archived = false, override_statuses = false, _space = "s1", _folder = "f1" },
            new { id = "l2", name = "DISDETTE", archived = false, override_statuses = true, _space = "s2" });
        Lines("fields", new { id = "c1", name = "Note", type = "short_text", type_config = new { }, _firstList = "l1" });
        Lines("tasks",
            new
            {
                id = "t1", name = "Errore pagamento elena@esempio.it", text_content = "Dettagli", status = Status("in sviluppo", "custom", 1),
                date_created = Ms(3, 2), archived = false, creator = lucia, assignees = new[] { lucia, dario }, priority = new { priority = "urgent" },
                list = new { id = "l1" }, dependencies = Array.Empty<object>(),
            },
            new
            {
                id = "t2", name = "Fix", status = Status("pubblicato", "closed", 2), date_created = Ms(3, 3), date_done = Ms(3, 4), parent = "t1",
                archived = false, creator = dario, assignees = Array.Empty<object>(), list = new { id = "l1" },
                dependencies = new[] { new { task_id = "t2", depends_on = "t1" } },
            },
            new
            {
                id = "d1", name = "Disdetta Elena Neri", text_content = "Cliente elena@esempio.it chiede la disdetta", status = Status("abbonamento concluso", "closed", 3),
                date_created = Ms(4, 1), date_closed = Ms(4, 5), archived = false, creator = lucia, assignees = new[] { lucia }, list = new { id = "l2" },
            },
            new
            {
                id = "d2", name = "Disdetta sconosciuto", status = Status("da elaborare", "open", 0), date_created = Ms(4, 2), archived = false,
                creator = lucia, assignees = Array.Empty<object>(), list = new { id = "l2" },
            });
        Lines("comments",
            new { id = "k1", comment_text = "Lo prendo io", user = lucia, date = Ms(3, 2, 11), _task = "t1" },
            new { id = "k2", comment_text = "Grazie", user = esterno, date = Ms(3, 2, 12), _task = "t1", _parent = "k1" });
    }
}
