using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConsulensHub.Core.Modules.Automations;

/// <summary>
/// What the editor draws (REQ-AUT-001): blocks and the arrows between them. Stored as JSON on the draft and, frozen, on each published version.
/// Block types: start (one), condition (arrows "yes"/"no"), wait (arrow "next", plus "timeout" when it waits for an event), action, end.
/// </summary>
public sealed record AutomationGraph(IReadOnlyList<AutomationNode> Nodes, IReadOnlyList<AutomationEdge> Edges)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public static AutomationGraph Empty { get; } = new([new AutomationNode("start", BlockType.Start, new Dictionary<string, JsonElement>(), 80, 80)], []);

    public static AutomationGraph Parse(string json) => JsonSerializer.Deserialize<AutomationGraph>(json, Json) ?? Empty;
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Same drawing, same hash: the activation needs a simulation of exactly this drawing (SECURITY §14.2). Positions do not count.</summary>
    public string Hash()
    {
        var logical = new
        {
            Nodes = Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Select(n => new { n.Id, n.Type, Config = n.Config.OrderBy(c => c.Key, StringComparer.Ordinal).ToList() }),
            Edges = Edges.OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.Port, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal),
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(logical, Json))));
    }

    public AutomationNode StartNode => Nodes.Single(n => n.Type == BlockType.Start);
    public AutomationNode? Next(string from, string port = Ports.Next) =>
        Edges.FirstOrDefault(e => e.From == from && e.Port == port) is { } e ? Nodes.FirstOrDefault(n => n.Id == e.To) : null;
}

public enum BlockType { Start, Condition, Wait, Action, End }

public static class Ports
{
    public const string Next = "next";
    public const string Yes = "yes";
    public const string No = "no";
    public const string Timeout = "timeout";
}

public sealed record AutomationNode(string Id, BlockType Type, IReadOnlyDictionary<string, JsonElement> Config, double X = 0, double Y = 0)
{
    public string? Str(string key) => Config.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    public int? Int(string key) => Config.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
    public bool? Bool(string key) => Config.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    public IReadOnlyList<string> List(string key) =>
        Config.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()).ToList()
            : [];
}

public sealed record AutomationEdge(string From, string To, string Port = Ports.Next);

/// <summary>A problem of one block, shown next to it in the editor.</summary>
public sealed record GraphProblem(string? NodeId, string Message);
