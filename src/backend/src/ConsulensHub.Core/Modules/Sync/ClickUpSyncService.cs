using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConsulensHub.Core.Modules.Projects;

namespace ConsulensHub.Core.Modules.Sync;

/// <summary>
/// The alignment with ClickUp (D-159, REQ-SYN-004): reads spaces, folders and lists every run, the tasks changed since the last run (all of them in
/// the full, nightly run) with their comments, and hands them to the same rules as the first import (ClickUpImportService), which here also brings
/// changes and, in the full run, removals. Read only: only GET requests (IClickUpReader).
/// </summary>
public sealed class ClickUpSyncService(IClickUpReader clickUp, ClickUpImportService import)
{
    private SyncCounts _counts = new();

    public async Task<SyncCounts> RunAsync(SyncKind kind, DateTimeOffset? since, CancellationToken ct)
    {
        if (!clickUp.IsConfigured) throw new InvalidOperationException("ClickUp non è configurato (Modules:ClickUp:ApiToken e TeamId).");
        _counts = new SyncCounts();
        var full = kind == SyncKind.Full || since is null;

        // Structure, every run: a handful of requests, and the statuses of the lists are needed for every task.
        var spaces = new List<JsonElement>();
        var folders = new List<JsonElement>();
        var lists = new List<JsonElement>();
        foreach (var space in await ArrayAsync($"team/{clickUp.TeamId}/space?archived=false", "spaces", ct))
        {
            var spaceId = Id(space);
            spaces.Add(Element(space));
            foreach (var folder in await BothAsync($"space/{spaceId}/folder", "folders", ct))
            {
                var folderId = Id(folder);
                folder.Remove("lists");
                folders.Add(Element(folder, ("_space", spaceId)));
                foreach (var list in await BothAsync($"folder/{folderId}/list", "lists", ct)) lists.Add(Element(list, ("_space", spaceId), ("_folder", folderId)));
            }
            foreach (var list in await BothAsync($"space/{spaceId}/list", "lists", ct)) lists.Add(Element(list, ("_space", spaceId), ("_folder", null)));
        }

        // Tasks: the changed ones from the whole workspace, or every task of every list (archived too) in the full run.
        var tasks = new Dictionary<string, JsonElement>();
        const string TaskOptions = "include_closed=true&subtasks=true&include_markdown_description=true";
        if (full)
        {
            foreach (var list in lists)
                foreach (var archived in new[] { "false", "true" })
                    await foreach (var t in TaskPagesAsync($"list/{Str(list, "id")}/task?archived={archived}&{TaskOptions}", ct)) tasks.TryAdd(Id(t), Element(t));
        }
        else
        {
            var ms = since!.Value.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            await foreach (var t in TaskPagesAsync($"team/{clickUp.TeamId}/task?date_updated_gt={ms}&order_by=updated&{TaskOptions}", ct)) tasks.TryAdd(Id(t), Element(t));
        }
        _counts.Read += tasks.Count;

        // Comments of every task read, with their replies: complete per task, so a missing one was deleted.
        var comments = new List<JsonElement>();
        foreach (var taskId in tasks.Keys) comments.AddRange(await CommentsAsync(taskId, ct));

        // Custom fields: only in the full run (they change rarely).
        var fields = new List<JsonElement>();
        if (full)
        {
            var seen = new HashSet<string>();
            foreach (var list in lists)
                foreach (var f in await ArrayAsync($"list/{Str(list, "id")}/field", "fields", ct))
                    if (seen.Add(Id(f))) fields.Add(Element(f, ("_firstList", Str(list, "id"))));
        }

        var report = await import.ApplyAsync(new ClickUpData(spaces, folders, lists, [.. tasks.Values], comments, fields, 0, Complete: full), dryRun: false,
            follow: true, ct);
        foreach (var (key, n) in report.Counts)
        {
            if (key.Contains("aggiornat", StringComparison.OrdinalIgnoreCase)) _counts.Updated += n;
            else if (key.Contains("cestino", StringComparison.OrdinalIgnoreCase) || key.Contains("rimoss", StringComparison.OrdinalIgnoreCase)) _counts.Removed += n;
            else if (key.Contains("creat", StringComparison.OrdinalIgnoreCase) || key.Contains("importati", StringComparison.OrdinalIgnoreCase)) _counts.Created += n;
            else continue;
            _counts.Note(key, n);
        }
        foreach (var (key, n) in report.Skipped) _counts.Note(key, n);
        foreach (var (who, n) in report.UnknownPeople) _counts.Note("Persone di ClickUp senza utente nel Hub", n);
        return _counts;
    }

    private async Task<List<JsonElement>> CommentsAsync(string taskId, CancellationToken ct)
    {
        var result = new List<JsonElement>();
        var seen = new HashSet<string>();
        var query = "";
        while (true)
        {
            var batch = await ArrayAsync($"task/{taskId}/comment{query}", "comments", ct);
            var fresh = batch.Where(c => seen.Add(Id(c))).ToList();
            foreach (var c in fresh)
            {
                result.Add(Element(c, ("_task", taskId), ("_parent", null)));
                if (int.TryParse(Str(c, "reply_count"), out var replies) && replies > 0)
                    foreach (var r in await ArrayAsync($"comment/{Id(c)}/reply", "comments", ct))
                        result.Add(Element(r, ("_task", taskId), ("_parent", Id(c))));
            }
            if (batch.Count < 25 || fresh.Count == 0) return result;
            var oldest = batch[^1];
            query = $"?start={Uri.EscapeDataString(Str(oldest, "date") ?? "")}&start_id={Uri.EscapeDataString(Id(oldest))}";
        }
    }

    private async IAsyncEnumerable<JsonObject> TaskPagesAsync(string pathAndQuery, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        for (var page = 0; page < 1000; page++)
        {
            _counts.Requests++;
            var json = await clickUp.GetAsync($"{pathAndQuery}&page={page}", ct);
            if (json?["tasks"] is not JsonArray items || items.Count == 0) yield break;
            foreach (var item in items)
                if (item is JsonObject o) yield return o;
            if (json["last_page"] is JsonValue last && last.TryGetValue<bool>(out var isLast) && isLast) yield break;
            if (items.Count < 100) yield break;
        }
    }

    /// <summary>Active and archived items of a container, each id once (as the export does).</summary>
    private async Task<List<JsonObject>> BothAsync(string path, string key, CancellationToken ct)
    {
        var all = new Dictionary<string, JsonObject>();
        foreach (var archived in new[] { "false", "true" })
            foreach (var item in await ArrayAsync($"{path}?archived={archived}", key, ct)) all.TryAdd(Id(item), item);
        return [.. all.Values];
    }

    private async Task<List<JsonObject>> ArrayAsync(string pathAndQuery, string key, CancellationToken ct)
    {
        _counts.Requests++;
        var json = await clickUp.GetAsync(pathAndQuery, ct);
        return json?[key] is JsonArray items ? items.OfType<JsonObject>().ToList() : [];
    }

    private static JsonElement Element(JsonObject item, params (string Name, string? Value)[] extra)
    {
        var copy = (JsonObject)item.DeepClone();
        foreach (var (name, value) in extra) copy[name] = value;
        return JsonSerializer.SerializeToElement(copy);
    }

    private static string Id(JsonObject o) => Str(o, "id") ?? "";

    private static string? Str(JsonObject o, string name) => o[name] is JsonValue v ? v.ToString() : null;

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        _ => null,
    } : null;
}
