using System.Text.Json;

namespace ConsulensHub.Core.Modules.Automations;

/// <summary>The values that exist now, to check a drawing against (catalog). Dependent lists keyed by "caseStages:{caseTypeId}".</summary>
public sealed record CatalogValues(IReadOnlyDictionary<string, IReadOnlySet<string>> Lists)
{
    public bool Has(string options, string value) => Lists.TryGetValue(options, out var set) && set.Contains(value);
    public bool Knows(string options) => Lists.ContainsKey(options);
}

/// <summary>
/// Checks a drawing before it is saved as active (REQ-AUT-001, SECURITY §14.2): one start, every block reachable and connected, no loop inside
/// the automation, required settings filled and existing. Problems are per block, so the editor can mark them.
/// </summary>
public static class AutomationValidator
{
    public const int MaxNodes = 60;

    public static IReadOnlyList<GraphProblem> Validate(AutomationGraph g, CatalogValues values)
    {
        var problems = new List<GraphProblem>();
        if (g.Nodes.Count > MaxNodes) problems.Add(new(null, $"Al massimo {MaxNodes} blocchi."));
        if (g.Nodes.Select(n => n.Id).Distinct().Count() != g.Nodes.Count) problems.Add(new(null, "Due blocchi hanno lo stesso identificativo."));
        var starts = g.Nodes.Where(n => n.Type == BlockType.Start).ToList();
        if (starts.Count != 1) { problems.Add(new(null, "Serve un solo blocco di inizio.")); return problems; }
        var ids = g.Nodes.Select(n => n.Id).ToHashSet();
        foreach (var e in g.Edges)
            if (!ids.Contains(e.From) || !ids.Contains(e.To)) problems.Add(new(null, "Una freccia collega un blocco che non esiste."));
        foreach (var group in g.Edges.GroupBy(e => (e.From, e.Port)).Where(x => x.Count() > 1))
            problems.Add(new(group.Key.From, "Da un'uscita può partire una sola freccia."));

        foreach (var n in g.Nodes)
        {
            var def = AutomationCatalog.Definition(n);
            if (n.Type != BlockType.End && def is null) { problems.Add(new(n.Id, "Scegli cosa deve fare questo blocco.")); continue; }
            foreach (var port in RequiredPorts(n))
                if (g.Edges.All(e => e.From != n.Id || e.Port != port))
                    problems.Add(new(n.Id, port switch
                    {
                        Ports.Yes => "Collega l'uscita \"sì\".",
                        Ports.No => "Collega l'uscita \"no\" (anche a un blocco Fine).",
                        Ports.Timeout => "Collega l'uscita \"tempo scaduto\".",
                        _ => "Collega il blocco successivo (anche un blocco Fine).",
                    }));
            if (def is not null) problems.AddRange(CheckFields(n, def, values));
            if (n.Type == BlockType.Wait && n.Str("mode") == "duration" && (n.Int("days") ?? 0) == 0 && (n.Int("hours") ?? 0) == 0)
                problems.Add(new(n.Id, "Indica quanto aspettare."));
            if (n.Type == BlockType.Action && n.Str("action") == "moveOpportunity" && n.Str("stage") == "Lost" && n.Str("lostReason") is null)
                problems.Add(new(n.Id, "Indica il motivo della perdita."));
        }

        // Every block reachable from the start, and no way back to a block already passed.
        var reached = new HashSet<string>();
        var start = starts[0];
        if (HasCycle(g, start.Id, reached, [])) problems.Add(new(null, "Il percorso torna su un blocco già passato: le ripetizioni non sono ammesse."));
        foreach (var n in g.Nodes.Where(n => !reached.Contains(n.Id))) problems.Add(new(n.Id, "Questo blocco non è collegato al percorso."));

        var startDef = AutomationCatalog.Definition(start);
        foreach (var n in g.Nodes.Where(n => n.Type == BlockType.Action))
            if (AutomationCatalog.Definition(n) is { Subjects: { } subjects } && startDef is not null
                && !subjects.Contains(SubjectOf(start.Str("event")!)) && start.Str("event") != AutomationEventKinds.ManualStart)
                problems.Add(new(n.Id, "Questa azione non si può usare con questo inizio."));
        return problems;
    }

    /// <summary>What the automation is about for each start (the event's subject).</summary>
    public static AutomationSubject SubjectOf(string eventKind) => eventKind switch
    {
        AutomationEventKinds.LeadCreated or AutomationEventKinds.OpportunityStageChanged => AutomationSubject.Opportunity,
        AutomationEventKinds.CaseCreated or AutomationEventKinds.CaseStageChanged => AutomationSubject.Case,
        AutomationEventKinds.TaskCompleted => AutomationSubject.Task,
        _ when AutomationEventKinds.IsProjectTask(eventKind) => AutomationSubject.Task,
        AutomationEventKinds.OrderPaid => AutomationSubject.Order,
        AutomationEventKinds.CallBooked or AutomationEventKinds.CallCanceled or AutomationEventKinds.CallNoShow => AutomationSubject.CalendlyBooking,
        AutomationEventKinds.ManualStart => AutomationSubject.Customer,
        _ => AutomationSubject.Subscription,
    };

    private static IEnumerable<string> RequiredPorts(AutomationNode n) => n.Type switch
    {
        BlockType.Condition => [Ports.Yes, Ports.No],
        BlockType.Wait when n.Str("mode") == "event" => [Ports.Next, Ports.Timeout],
        BlockType.End => [],
        _ => [Ports.Next],
    };

    private static IEnumerable<GraphProblem> CheckFields(AutomationNode n, BlockDefinition def, CatalogValues values)
    {
        foreach (var f in def.Fields)
        {
            var present = n.Config.TryGetValue(f.Key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
                          && !(v.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetString()))
                          && !(v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 0);
            if (!present)
            {
                if (f.Required) yield return new(n.Id, $"Compila \"{f.Label}\".");
                continue;
            }
            if (f.Kind == FieldKind.Number)
            {
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var number)) { yield return new(n.Id, $"\"{f.Label}\" deve essere un numero intero."); continue; }
                if (f.Min is { } min && number < min || f.Max is { } max && number > max) yield return new(n.Id, $"\"{f.Label}\" è fuori dai limiti.");
                continue;
            }
            if (f.Kind is FieldKind.Text or FieldKind.TextArea)
            {
                if (v.ValueKind != JsonValueKind.String) yield return new(n.Id, $"\"{f.Label}\" deve essere un testo.");
                else if (v.GetString()!.Length > (f.Kind == FieldKind.Text ? 300 : 4000)) yield return new(n.Id, $"\"{f.Label}\" è troppo lungo.");
                continue;
            }
            if (f.Options is null) continue;
            var list = f.Options.Replace("{caseTypeId}", n.Str("caseTypeId") ?? "", StringComparison.Ordinal);
            if (!values.Knows(list)) continue; // a list not available now (e.g. ActiveCampaign not configured) is checked again at run time
            var chosen = f.Kind == FieldKind.MultiSelect ? n.List(f.Key) : [n.Str(f.Key) ?? v.GetRawText()];
            foreach (var c in chosen.Where(c => !values.Has(list, c)))
                yield return new(n.Id, $"\"{f.Label}\": il valore scelto non esiste più ({c}).");
        }
    }

    private static bool HasCycle(AutomationGraph g, string id, HashSet<string> reached, HashSet<string> path)
    {
        if (path.Contains(id)) return true;
        if (!reached.Add(id)) return false;
        path.Add(id);
        var cycle = g.Edges.Where(e => e.From == id).Any(e => HasCycle(g, e.To, reached, path));
        path.Remove(id);
        return cycle;
    }
}
