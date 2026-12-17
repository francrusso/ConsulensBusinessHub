using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Modules.Sync;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ConsulensHub.Tests.Sync;

/// <summary>The alignment with ClickUp (D-159, REQ-SYN-004): changed tasks, comments, cancellations and deletions. Fictitious data.</summary>
public sealed class ClickUpSyncTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private readonly HubApiFactory _factory = new(supportEnabled: false);

    public ClickUpSyncTests() => _factory.Clock.SetUtcNow(Now);

    public void Dispose() => _factory.Dispose();

    private static string Ms(DateTimeOffset at) => at.ToUnixTimeMilliseconds().ToString();
    private static object Status(string name, string type, int order) => new { status = name, type, orderindex = order, color = "#888888" };

    [Fact]
    public async Task Tasks_comments_and_cancellations_follow_ClickUp()
    {
        await _factory.WithHubAsync(db => db.Database.EnsureCreatedAsync());
        var lead = await _factory.AddStaffAsync("lucia@consulens.test", displayName: "Lucia Bianchi");
        var dev = await _factory.AddStaffAsync("dario@consulens.test", isSuperAdmin: true, displayName: "Dario Verdi");
        await _factory.SeedPlatformAsync(p => p.Add(new PlatformCustomer { CustomerId = 701, WordPressId = 9701, FirstName = "Elena", LastName = "Neri", Email = "elena@esempio.it" }));
        var lucia = new { id = 1, username = "Lucia", email = "lucia@consulens.test" };
        var dario = new { id = 2, username = "Dario", email = "dario@consulens.test" };
        var created = Ms(Now.AddDays(-5));

        object Task1(string name, string status, object assignee, string updated) => new
        {
            id = "t1", name, text_content = "Dettagli elena@esempio.it", status = Status(status, status == "pubblicato" ? "closed" : "custom", 1),
            date_created = created, date_updated = updated, archived = false, creator = lucia, assignees = new[] { assignee }, priority = new { priority = "high" },
            list = new { id = "l1" }, dependencies = Array.Empty<object>(),
        };
        var task2 = new
        {
            id = "t2", name = "Fix", status = Status("backlog", "open", 0), date_created = created, date_updated = created, parent = "t1", archived = false,
            creator = dario, assignees = Array.Empty<object>(), list = new { id = "l1" }, dependencies = Array.Empty<object>(),
        };
        object Cancellation(string status, string updated) => new
        {
            id = "d1", name = "Disdetta elena@esempio.it", status = Status(status, "custom", 1), date_created = created, date_updated = updated,
            archived = false, creator = lucia, assignees = new[] { lucia }, list = new { id = "l2" },
        };
        var listTasks = new Dictionary<string, object[]>
        {
            ["l1"] = [Task1("Errore pagamento", "in sviluppo", lucia, created), task2],
            ["l2"] = [Cancellation("da elaborare", created)],
        };
        object[] changed = [];
        var comments = new Dictionary<string, object[]>
        {
            ["t1"] = [new { id = "k1", comment_text = "Lo prendo io", user = lucia, date = created }, new { id = "k2", comment_text = "Grazie", user = dario, date = created }],
        };

        var cu = _factory.ClickUpReader;
        object? Archived(IReadOnlyDictionary<string, string> q, object active) => q.GetValueOrDefault("archived") == "true" ? Empty(q) : active;
        object Empty(IReadOnlyDictionary<string, string> q) => new { spaces = Array.Empty<object>(), folders = Array.Empty<object>(), lists = Array.Empty<object>(), tasks = Array.Empty<object>() };
        cu.Routes["team/900/space"] = _ => new
        {
            spaces = new object[]
            {
                new { id = "s1", name = "IT & Bugs", archived = false, statuses = new[] { Status("backlog", "open", 0), Status("in sviluppo", "custom", 1), Status("pubblicato", "closed", 2) } },
                new { id = "s2", name = "Supporto clienti", archived = false, statuses = new[] { Status("da elaborare", "open", 0), Status("disdetta rifiutata", "closed", 1) } },
            },
        };
        cu.Routes["space/s1/folder"] = q => Archived(q, new { folders = new[] { new { id = "f1", name = "Progetti", hidden = false, archived = false, override_statuses = false } } });
        cu.Routes["folder/f1/list"] = q => Archived(q, new { lists = new[] { new { id = "l1", name = "Bugs reporting", archived = false, override_statuses = false } } });
        cu.Routes["space/s1/list"] = Empty;
        cu.Routes["space/s2/folder"] = Empty;
        cu.Routes["space/s2/list"] = q => Archived(q, new { lists = new[] { new { id = "l2", name = "Disdette", archived = false, override_statuses = false } } });
        cu.Routes["list/l1/task"] = q => Archived(q, new { tasks = listTasks["l1"], last_page = true });
        cu.Routes["list/l2/task"] = q => Archived(q, new { tasks = listTasks["l2"], last_page = true });
        cu.Routes["team/900/task"] = _ => new { tasks = changed, last_page = true };
        cu.Routes["list/l1/field"] = _ => new { fields = Array.Empty<object>() };
        cu.Routes["list/l2/field"] = _ => new { fields = Array.Empty<object>() };
        foreach (var t in new[] { "t1", "t2", "d1" }) cu.Routes[$"task/{t}/comment"] = _ => new { comments = comments.GetValueOrDefault(t, []) };

        // First, full run: the same as the first import.
        var first = await RunAsync(SyncKind.Full, null);
        Assert.True(first.Created >= 3);
        var t1Id = await _factory.WithHubAsync(db => db.Set<WorkTask>().Where(t => t.ClickUpId == "t1").Select(t => t.Id).SingleAsync());
        Assert.Equal(CaseType.CancellationStageToProcess, await _factory.WithHubAsync(db => db.Set<Case>().Select(c => c.StageId).SingleAsync()));

        // ClickUp changes: the task is done and reassigned, a comment is edited, one deleted, one added; the cancellation is refused.
        var later = Ms(Now.AddMinutes(30));
        _factory.Clock.SetUtcNow(Now.AddHours(1));
        changed = [Task1("Errore pagamento carta", "pubblicato", dario, later), Cancellation("disdetta rifiutata", later)];
        comments["t1"] = [new { id = "k1", comment_text = "Lo prendo io, domani", user = lucia, date = created }, new { id = "k3", comment_text = "Fatto", user = dario, date = later }];
        var again = await RunAsync(SyncKind.Incremental, Now);
        Assert.True(again.Updated >= 2);
        Assert.Contains(cu.Calls, c => c.StartsWith("team/900/task?date_updated_gt=", StringComparison.Ordinal));
        await _factory.WithHubAsync(async db =>
        {
            var t1 = await db.Set<WorkTask>().AsNoTracking().SingleAsync(t => t.Id == t1Id);
            Assert.Equal(("Errore pagamento carta", WorkTaskStatus.Done, dev.Id), (t1.Title, t1.Status, t1.AssigneeStaffUserId));
            Assert.NotNull(t1.CompletedAt);
            var notes = await db.Set<WorkTaskComment>().AsNoTracking().Where(c => c.TaskId == t1Id).ToDictionaryAsync(c => c.ClickUpId!);
            Assert.Equal("Lo prendo io, domani", notes["k1"].Body);
            Assert.NotNull(notes["k2"].SourceRemovedAt);
            Assert.Equal(dev.Id, notes["k3"].AuthorStaffUserId);
            Assert.Equal(CaseType.CancellationStageRefused, (await db.Set<Case>().SingleAsync()).StageId);
            return true;
        });

        // The nightly full run: the subtask deleted in ClickUp goes to the trash; the rest is unchanged.
        listTasks["l1"] = [changed[0]];
        listTasks["l2"] = [changed[1]];
        var night = await RunAsync(SyncKind.Full, null);
        Assert.Equal(1, night.Removed);
        await _factory.WithHubAsync(async db =>
        {
            Assert.NotNull((await db.Set<WorkTask>().SingleAsync(t => t.ClickUpId == "t2")).DeletedAt);
            Assert.Null((await db.Set<WorkTask>().SingleAsync(t => t.ClickUpId == "t1")).DeletedAt);
            return true;
        });
        var quiet = await RunAsync(SyncKind.Full, null);
        Assert.Equal((0, 0, 0), (quiet.Created, quiet.Updated, quiet.Removed));
        Assert.Equal(lead.Id, await _factory.WithHubAsync(db => db.Set<WorkTaskComment>().Where(c => c.ClickUpId == "k1").Select(c => c.AuthorStaffUserId!.Value).SingleAsync()));
    }

    private async Task<SyncCounts> RunAsync(SyncKind kind, DateTimeOffset? since)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ClickUpSyncService>().RunAsync(kind, since, default);
    }
}
