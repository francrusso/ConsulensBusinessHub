using System.Globalization;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Commerce;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Automations;

public sealed record AutomationSummary(long Id, string Number, string Name, string? Description, AutomationState State, PauseReason? PausedReason,
    string? Trigger, string? TriggerLabel, int? ActiveVersionNumber, bool DraftDiffers, int RunsLast7Days, int FailedLast7Days, DateTimeOffset UpdatedAt,
    int Version);

public sealed record SimulationView(long Id, DateTimeOffset RunAt, string RunBy, int Days, int Matches, IReadOnlyDictionary<string, int> ActionCounts,
    IReadOnlyList<SimulatedPerson> Sample, IReadOnlyList<string> Warnings, bool IsForDraft, bool Expired);

public sealed record SimulatedPerson(string Label, int? CustomerId, long? ContactId, DateTimeOffset At, IReadOnlyList<string> Actions);

public sealed record AutomationDetail(AutomationSummary Automation, AutomationGraph Draft, IReadOnlyList<GraphProblem> Problems,
    AutomationGraph? Active, SimulationView? LastSimulation, int HourlyLimit, string CreatedBy, string UpdatedBy);

public sealed record VersionView(int Number, DateTimeOffset PublishedAt, string PublishedBy, string Trigger, long SimulationId);

public sealed record RunView(long Id, long AutomationId, string AutomationName, int VersionNumber, RunState State, string? CurrentStep,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? WaitingUntil, string? Error, int? CustomerId, long? ContactId,
    AutomationSubject SubjectType, string SubjectId, string? PersonLabel = null);

public sealed record RunStepView(string StepKey, BlockType BlockKind, string? Label, DateTimeOffset At, StepOutcome Outcome, string? Detail);
public sealed record RunDetail(RunView Run, IReadOnlyList<RunStepView> Steps);
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);

public sealed record CatalogOption(string Value, string Label);
public sealed record AutomationCatalogView(IReadOnlyList<BlockDefinition> Starts, IReadOnlyList<BlockDefinition> Conditions,
    IReadOnlyList<BlockDefinition> Waits, IReadOnlyList<BlockDefinition> Actions, IReadOnlyDictionary<string, IReadOnlyList<CatalogOption>> Options,
    DateTimeOffset? ExternalRefreshedAt, bool ActiveCampaignConfigured, bool CalendlyConfigured);

/// <summary>Tells the catalog whether ActiveCampaign and Calendly are connected, and refreshes their lists (implemented by their modules).</summary>
public interface IExternalCatalogSource
{
    bool ActiveCampaignConfigured { get; }
    bool CalendlyConfigured { get; }
    Task RefreshAsync(CancellationToken ct);
}

/// <summary>Automations: drafts, catalog, simulation, activation and their history (REQ-AUT-001…003, 010…012; API "Automazioni").</summary>
public sealed class AutomationService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, TimeProvider clock, AutomationFactsLoader facts,
    IEnumerable<IExternalCatalogSource> external)
{
    public const string EntityType = "Automation";
    public const int MaxSimulationDays = 90;
    public static readonly TimeSpan SimulationValidity = TimeSpan.FromHours(24);
    /// <summary>Above this many people sent to ActiveCampaign in the period, the simulation says so plainly.</summary>
    public const int LargeExternalWarning = 500;
    private const int SampleSize = 50;

    private IExternalCatalogSource? External => external.FirstOrDefault();

    // ---------------------------------------------------------------- list and detail

    public async Task<IReadOnlyList<AutomationSummary>> ListAsync(AutomationState? state, string? q, CancellationToken ct)
    {
        var query = db.Set<Automation>().AsNoTracking();
        query = state is { } s ? query.Where(a => a.State == s) : query.Where(a => a.State != AutomationState.Archived);
        if (q?.Trim() is { Length: > 0 } text) query = query.Where(a => a.Name.Contains(text));
        var list = await query.OrderBy(a => a.Name).Take(500).ToListAsync(ct);
        return await SummariesAsync(list, ct);
    }

    public async Task<AutomationDetail> GetAsync(long id, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct, tracking: false);
        return await DetailAsync(a, ct);
    }

    public async Task<AutomationDetail> CreateAsync(Guid me, string name, string? description, CancellationToken ct)
    {
        var a = Automation.Create(name, description, me, clock.GetUtcNow());
        db.Set<Automation>().Add(a);
        await db.SaveChangesAsync(ct);
        audit.Record(me, "automation.created", EntityType, a.Id, after: a.AuditView());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a, ct);
    }

    /// <summary>
    /// Saves the draft. A drawing that cannot be read is refused; one that is incomplete is saved with its problems, so a half-drawn automation is
    /// not lost: it cannot be simulated or activated until the problems are fixed.
    /// </summary>
    public async Task<AutomationDetail> UpdateAsync(Guid me, long id, int? expectedVersion, string? name, string? description, AutomationGraph? graph,
        int? hourlyLimit, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct);
        VersionCheck.Ensure(a, expectedVersion);
        if (graph is not null)
        {
            if (graph.Nodes.Count > AutomationValidator.MaxNodes)
                throw HubException.Validation($"Al massimo {AutomationValidator.MaxNodes} blocchi.");
            if (graph.Nodes.Any(n => string.IsNullOrWhiteSpace(n.Id) || n.Id.Length > 60) || graph.Nodes.Count(n => n.Type == BlockType.Start) != 1)
                throw HubException.Validation("Il disegno non è valido: serve un solo blocco di inizio e ogni blocco ha un identificativo.");
        }
        var before = a.AuditView();
        a.Edit(name, description, graph, hourlyLimit, me, clock.GetUtcNow());
        audit.Record(me, "automation.updated", EntityType, a.Id, before, a.AuditView());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a, ct);
    }

    // ---------------------------------------------------------------- catalog

    public async Task<AutomationCatalogView> CatalogAsync(CancellationToken ct)
    {
        var options = await OptionsAsync(ct);
        var refreshed = await db.Set<ExternalCatalogItem>().MaxAsync(x => (DateTimeOffset?)x.RefreshedAt, ct);
        return new(AutomationCatalog.Starts, AutomationCatalog.Conditions, AutomationCatalog.Waits, AutomationCatalog.Actions, options, refreshed,
            External?.ActiveCampaignConfigured ?? false, External?.CalendlyConfigured ?? false);
    }

    public async Task<AutomationCatalogView> RefreshCatalogAsync(CancellationToken ct)
    {
        if (External is { } source && (source.ActiveCampaignConfigured || source.CalendlyConfigured)) await source.RefreshAsync(ct);
        return await CatalogAsync(ct);
    }

    public async Task<CatalogValues> CatalogValuesAsync(CancellationToken ct) =>
        new((await OptionsAsync(ct)).ToDictionary(x => x.Key, x => (IReadOnlySet<string>)x.Value.Select(o => o.Value).ToHashSet(StringComparer.OrdinalIgnoreCase)));

    private async Task<Dictionary<string, IReadOnlyList<CatalogOption>>> OptionsAsync(CancellationToken ct)
    {
        var o = new Dictionary<string, IReadOnlyList<CatalogOption>>
        {
            [AutomationCatalog.Options.Channels] = Enum.GetValues<LeadChannel>().Select(c => new CatalogOption(c.ToString(), CrmService.ChannelLabel(c))).ToList(),
            [AutomationCatalog.Options.TaxRegimes] = Enum.GetValues<TaxRegime>().Select(r => new CatalogOption(r.ToString(), RegimeLabel(r))).ToList(),
            [AutomationCatalog.Options.OpportunityStages] = Enum.GetValues<OpportunityStage>().Select(s => new CatalogOption(s.ToString(), CrmService.StageLabel(s))).ToList(),
            [AutomationCatalog.Options.LostReasons] = Enum.GetValues<LostReason>().Select(r => new CatalogOption(r.ToString(), CrmService.LostReasonLabel(r))).ToList(),
            [AutomationCatalog.Options.Purposes] = AutomationCatalog.Purposes.Select(x => new CatalogOption(x.Key, x.Value)).ToList(),
            [AutomationCatalog.Options.Assignees] = AutomationCatalog.Assignees.Select(x => new CatalogOption(x.Key, x.Value)).ToList(),
            [AutomationCatalog.Options.DateFields] = AutomationCatalog.DateFields.Select(x => new CatalogOption(x.Key, x.Value)).ToList(),
            [AutomationCatalog.Options.EventKinds] = AutomationCatalog.Starts.Where(s => s.Key != AutomationEventKinds.ManualStart)
                .Select(s => new CatalogOption(s.Key, s.Label)).ToList(),
        };
        o[AutomationCatalog.Options.Priorities] = Enum.GetValues<TaskPriority>().Where(p => p != TaskPriority.None)
            .Select(p => new CatalogOption(p.ToString(), WorkTaskService.PriorityLabel(p))).ToList();
        o[AutomationCatalog.Options.Projects] = (await db.Set<Project>().AsNoTracking().Where(p => p.Status != ProjectState.Archived).OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name }).ToListAsync(ct)).Select(p => new CatalogOption(p.Id.ToString(CultureInfo.InvariantCulture), p.Name)).ToList();
        o[AutomationCatalog.Options.TaskTemplates] = (await db.Set<WorkTemplate>().AsNoTracking().Where(t => t.Kind == TemplateKind.Task && !t.IsArchived)
            .OrderBy(t => t.Name).Select(t => new { t.Id, t.Name }).ToListAsync(ct)).Select(t => new CatalogOption(t.Id.ToString(), t.Name)).ToList();
        var types = await db.Set<CaseType>().AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Name).Select(t => new { t.Id, t.Name }).ToListAsync(ct);
        o[AutomationCatalog.Options.CaseTypes] = types.Select(t => new CatalogOption(t.Id.ToString(), t.Name)).ToList();
        var stages = await db.Set<CaseStage>().AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).Select(s => new { s.Id, s.CaseTypeId, s.Name }).ToListAsync(ct);
        foreach (var t in types)
            o[AutomationCatalog.Options.CaseStages.Replace("{caseTypeId}", t.Id.ToString(), StringComparison.Ordinal)] =
                stages.Where(s => s.CaseTypeId == t.Id).Select(s => new CatalogOption(s.Id.ToString(), s.Name)).ToList();
        o[AutomationCatalog.Options.Staff] = (await db.Set<StaffUser>().AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.DisplayName)
            .Select(s => new { s.Id, s.DisplayName }).ToListAsync(ct)).Select(s => new CatalogOption(s.Id.ToString(), s.DisplayName)).ToList();
        o[AutomationCatalog.Options.MicroTeams] = (await db.Set<MicroTeam>().AsNoTracking().Where(m => m.IsActive).OrderBy(m => m.Name)
            .Select(m => new { m.Id, m.Name }).ToListAsync(ct)).Select(m => new CatalogOption(m.Id.ToString(), m.Name)).ToList();
        var products = await db.Set<WooOrderItem>().AsNoTracking().GroupBy(i => i.ProductId)
            .Select(g => new { Id = g.Key, Name = g.Max(i => i.Name) }).ToListAsync(ct);
        o[AutomationCatalog.Options.Products] = products.OrderBy(p => p.Name).Select(p => new CatalogOption(p.Id.ToString(CultureInfo.InvariantCulture), p.Name)).ToList();

        var externalItems = await db.Set<ExternalCatalogItem>().AsNoTracking().ToListAsync(ct);
        void Add(string key, ExternalCatalogKind kind, bool configured)
        {
            if (!configured) return; // not connected: the editor says so and the validator does not check the value
            o[key] = externalItems.Where(x => x.Kind == kind).OrderBy(x => x.Name).Select(x => new CatalogOption(x.ExternalId, x.Name)).ToList();
        }
        var ac = External?.ActiveCampaignConfigured ?? false;
        Add(AutomationCatalog.Options.AcTags, ExternalCatalogKind.AcTag, ac);
        Add(AutomationCatalog.Options.AcLists, ExternalCatalogKind.AcList, ac);
        Add(AutomationCatalog.Options.AcFields, ExternalCatalogKind.AcField, ac);
        Add(AutomationCatalog.Options.AcAutomations, ExternalCatalogKind.AcAutomation, ac);
        Add(AutomationCatalog.Options.CalendlyEventTypes, ExternalCatalogKind.CalendlyEventType, External?.CalendlyConfigured ?? false);
        return o;
    }

    public static string RegimeLabel(TaxRegime r) => r switch
    {
        TaxRegime.Forfettario => "Forfettario",
        TaxRegime.Semplificato => "Semplificato",
        TaxRegime.Ordinario => "Ordinario",
        _ => "Altro",
    };

    // ---------------------------------------------------------------- simulation

    /// <summary>
    /// Replays the draft on the events of the last days (REQ-AUT-010), with today's data of each person: nothing is executed or sent. Waits are
    /// passed through; an ActiveCampaign tag cannot be checked here and is counted as a warning.
    /// </summary>
    public async Task<SimulationView> SimulateAsync(Guid me, long id, int days, CancellationToken ct)
    {
        if (days is < 1 or > MaxSimulationDays) throw HubException.Validation($"Il periodo va da 1 a {MaxSimulationDays} giorni.");
        var a = await RequireAsync(id, ct);
        if (a.State == AutomationState.Archived) throw HubException.Conflict("L'automazione è archiviata.");
        var graph = AutomationGraph.Parse(a.DraftGraph);
        await RequireValidAsync(graph, ct);
        var now = clock.GetUtcNow();
        var from = now.AddDays(-days);
        var start = graph.StartNode;
        var kind = start.Str("event")!;
        var warnings = new List<string>();
        var counts = new Dictionary<string, int>();
        var sample = new List<SimulatedPerson>();
        var people = new HashSet<string>();
        var unverifiable = 0;
        var skippedNoConsent = 0;
        var externalPeople = new HashSet<string>();
        var events = kind == AutomationEventKinds.ManualStart ? [] : await db.Set<AutomationEvent>().AsNoTracking()
            .Where(e => e.Kind == kind && e.OccurredAt >= from && e.OccurredAt <= now).OrderBy(e => e.Id).Take(20_000).ToListAsync(ct);
        if (events.Count == 20_000) warnings.Add("Il periodo ha più di 20.000 eventi: la simulazione ne considera i primi 20.000.");
        var perHour = new Dictionary<DateTimeOffset, int>();
        foreach (var e in events)
        {
            if (!AutomationRules.StartMatches(start, e, a.Id)) continue;
            var f = await facts.LoadAsync(e.SubjectType, e.SubjectId, e.CustomerId, e.ContactId, ct);
            var key = f.CustomerId is { } c ? $"c{c}" : f.ContactId is { } k ? $"k{k}" : f.Email ?? $"s{e.SubjectId}";
            people.Add(key);
            var hour = new DateTimeOffset(e.OccurredAt.Year, e.OccurredAt.Month, e.OccurredAt.Day, e.OccurredAt.Hour, 0, 0, TimeSpan.Zero);
            perHour[hour] = perHour.GetValueOrDefault(hour) + 1;
            var actions = new List<string>();
            var node = graph.Next(start.Id);
            for (var guard = 0; node is not null && guard <= graph.Nodes.Count; guard++)
            {
                switch (node.Type)
                {
                    case BlockType.Condition:
                        var result = AutomationRules.Condition(node, f);
                        if (result is null) { unverifiable++; result = true; }
                        node = graph.Next(node.Id, result.Value ? Ports.Yes : Ports.No);
                        continue;
                    case BlockType.Wait:
                        node = graph.Next(node.Id);
                        continue;
                    case BlockType.Action:
                        var def = AutomationCatalog.Definition(node)!;
                        if (def.External && node.Str("purpose") == "Marketing" && !f.MarketingConsent)
                        {
                            skippedNoConsent++;
                            actions.Add($"{def.Label} (saltata: senza consenso)");
                        }
                        else
                        {
                            counts[def.Label] = counts.GetValueOrDefault(def.Label) + 1;
                            actions.Add(def.Label);
                            if (def.External) externalPeople.Add(key);
                        }
                        node = graph.Next(node.Id);
                        continue;
                    default:
                        node = null;
                        continue;
                }
            }
            if (sample.Count < SampleSize)
                sample.Add(new(Label(f), f.CustomerId, f.ContactId, e.OccurredAt, actions));
        }

        if (kind == AutomationEventKinds.ManualStart) warnings.Add("Si avvia a mano: la simulazione non ha eventi da riapplicare.");
        else if (events.Count == 0) warnings.Add($"Nessun evento \"{AutomationCatalog.Definition(start)?.Label}\" negli ultimi {days} giorni: la simulazione non dice quanti ne arriveranno.");
        if (externalPeople.Count >= LargeExternalWarning)
            warnings.Add($"Agirebbe in ActiveCampaign su {externalPeople.Count:N0} persone.".Replace(",", ".", StringComparison.Ordinal));
        if (perHour.Count > 0 && perHour.Values.Max() > a.HourlyLimit)
            warnings.Add($"In almeno un'ora ci sarebbero state {perHour.Values.Max()} esecuzioni, oltre la soglia di {a.HourlyLimit}: l'automazione si sarebbe sospesa da sola.");
        if (unverifiable > 0) warnings.Add($"{unverifiable} controlli sui tag di ActiveCampaign non si possono verificare in simulazione: sono stati considerati \"sì\".");
        if (skippedNoConsent > 0) warnings.Add($"{skippedNoConsent} azioni di marketing verrebbero saltate perché la persona non ha il consenso.");
        warnings.Add("La simulazione usa i dati di oggi delle persone, non quelli del momento dell'evento.");

        var sim = AutomationSimulation.Create(a.Id, a.DraftHash, me, now, from, people.Count, JsonSerializer.Serialize(counts, AutomationGraph.Json),
            JsonSerializer.Serialize(sample, AutomationGraph.Json), JsonSerializer.Serialize(warnings, AutomationGraph.Json));
        db.Set<AutomationSimulation>().Add(sim);
        await db.SaveChangesAsync(ct);
        audit.Record(me, "automation.simulated", EntityType, a.Id, after: new { sim.Id, days, sim.Matches, counts });
        await db.SaveChangesAsync(ct);
        return await SimulationViewAsync(sim, a, ct);
    }

    private static string Label(SubjectFacts f) =>
        string.Join(' ', new[] { f.FirstName, f.LastName }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } name ? name
        : f.Email ?? (f.CustomerId is { } c ? $"Cliente {c}" : "Persona senza nome");

    // ---------------------------------------------------------------- activation and state

    public async Task<AutomationDetail> ActivateAsync(Guid me, long id, int? expectedVersion, long simulationId, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct);
        VersionCheck.Ensure(a, expectedVersion);
        if (a.State == AutomationState.Archived) throw HubException.Conflict("L'automazione è archiviata.");
        var graph = AutomationGraph.Parse(a.DraftGraph);
        await RequireValidAsync(graph, ct);
        var sim = await db.Set<AutomationSimulation>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == simulationId && s.AutomationId == id, ct)
                  ?? throw HubException.Conflict("Prima di attivarla, simula l'automazione.");
        var now = clock.GetUtcNow();
        if (sim.GraphHash != a.DraftHash) throw HubException.Conflict("Il disegno è cambiato dopo la simulazione: simulala di nuovo.");
        if (now - sim.RunAt > SimulationValidity) throw HubException.Conflict("La simulazione ha più di 24 ore: simulala di nuovo.");
        var number = (await db.Set<AutomationVersion>().Where(v => v.AutomationId == id).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;
        var trigger = graph.StartNode.Str("event")!;
        var before = a.AuditView();
        db.Set<AutomationVersion>().Add(AutomationVersion.Create(a, number, trigger, sim.Id, me, now));
        a.Publish(number, trigger, me, now);
        audit.Record(me, "automation.activated", EntityType, a.Id, before, new { a.State, Version = number, SimulationId = sim.Id, sim.Matches, Graph = a.DraftGraph });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a, ct);
    }

    public async Task<AutomationDetail> PauseAsync(Guid me, long id, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct);
        if (a.State != AutomationState.Active) throw HubException.Conflict("Si sospende solo un'automazione attiva.");
        a.Pause(PauseReason.Manual, me, clock.GetUtcNow());
        audit.Record(me, "automation.paused", EntityType, a.Id, after: new { a.State, a.PausedReason });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a, ct);
    }

    public async Task<AutomationDetail> ResumeAsync(Guid me, long id, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct);
        a.Resume(me, clock.GetUtcNow());
        audit.Record(me, "automation.resumed", EntityType, a.Id, after: new { a.State });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a, ct);
    }

    /// <summary>Archiving cancels the runs still waiting: nothing of this automation will happen any more.</summary>
    public async Task<AutomationDetail> ArchiveAsync(Guid me, long id, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct);
        if (a.State == AutomationState.Archived) return await DetailAsync(a, ct);
        var now = clock.GetUtcNow();
        a.Archive(me, now);
        var open = await db.Set<AutomationRun>().Where(r => r.AutomationId == id && (r.State == RunState.Waiting || r.State == RunState.Running)).ToListAsync(ct);
        foreach (var r in open) r.Cancel(now);
        audit.Record(me, "automation.archived", EntityType, a.Id, after: new { a.State, CancelledRuns = open.Count });
        await db.SaveChangesAsync(ct);
        return await DetailAsync(a, ct);
    }

    // ---------------------------------------------------------------- manual start

    /// <summary>Starts an automation whose start is "Avvio manuale" for one person (REQ-AUT-003). The run is created by the Worker.</summary>
    public async Task StartManualAsync(Guid me, long id, int? customerId, long? contactId, CancellationToken ct)
    {
        var a = await RequireAsync(id, ct, tracking: false);
        if (a.State != AutomationState.Active) throw HubException.Conflict("L'automazione non è attiva.");
        if (a.ActiveTrigger != AutomationEventKinds.ManualStart) throw HubException.Conflict("Questa automazione non si avvia a mano.");
        if ((customerId is null) == (contactId is null)) throw HubException.Validation("Indica il cliente oppure il contatto.");
        if (contactId is { } k && !await db.Set<CrmContact>().AnyAsync(c => c.Id == k, ct)) throw HubException.NotFound("Contatto");
        var now = clock.GetUtcNow();
        db.Raise(AutomationEventKinds.ManualStart, customerId is not null ? AutomationSubject.Customer : AutomationSubject.Contact,
            (object?)customerId ?? contactId!, customerId, contactId, new Dictionary<string, object?> { ["automationId"] = id, ["startedBy"] = me }, now);
        audit.Record(me, "automation.started_manually", EntityType, id, after: new { customerId, contactId });
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- history

    public async Task<IReadOnlyList<VersionView>> VersionsAsync(long id, CancellationToken ct)
    {
        await RequireAsync(id, ct, tracking: false);
        var versions = await db.Set<AutomationVersion>().AsNoTracking().Where(v => v.AutomationId == id).OrderByDescending(v => v.Number).ToListAsync(ct);
        var names = await NamesAsync(versions.Select(v => v.PublishedByStaffUserId), ct);
        return versions.Select(v => new VersionView(v.Number, v.PublishedAt, names.GetValueOrDefault(v.PublishedByStaffUserId, "—"), v.Trigger, v.SimulationId)).ToList();
    }

    public async Task<Page<RunView>> RunsAsync(long id, RunState? state, string? cursor, CancellationToken ct)
    {
        await RequireAsync(id, ct, tracking: false);
        var q = db.Set<AutomationRun>().AsNoTracking().Where(r => r.AutomationId == id);
        if (state is { } s) q = q.Where(r => r.State == s);
        if (long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var before)) q = q.Where(r => r.Id < before);
        var runs = await q.OrderByDescending(r => r.Id).Take(51).ToListAsync(ct);
        var page = runs.Take(50).ToList();
        return new(await RunViewsAsync(page, ct), runs.Count > 50 ? page[^1].Id.ToString(CultureInfo.InvariantCulture) : null);
    }

    public async Task<IReadOnlyList<RunView>> RunsForPersonAsync(int? customerId, long? contactId, long? opportunityId, CancellationToken ct)
    {
        var q = db.Set<AutomationRun>().AsNoTracking();
        if (opportunityId is { } o)
        {
            var oid = o.ToString(CultureInfo.InvariantCulture);
            var contact = await db.Set<Opportunity>().Where(x => x.Id == o).Select(x => (long?)x.ContactId).SingleOrDefaultAsync(ct);
            q = q.Where(r => r.SubjectType == AutomationSubject.Opportunity && r.SubjectId == oid || contact != null && r.ContactId == contact);
        }
        else if (customerId is { } c) q = q.Where(r => r.CustomerId == c);
        else if (contactId is { } k) q = q.Where(r => r.ContactId == k);
        else throw HubException.Validation("Indica il cliente, il contatto o l'opportunità.");
        return await RunViewsAsync(await q.OrderByDescending(r => r.Id).Take(100).ToListAsync(ct), ct);
    }

    public async Task<RunDetail> RunAsync(long runId, CancellationToken ct)
    {
        var run = await db.Set<AutomationRun>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == runId, ct) ?? throw HubException.NotFound("Esecuzione");
        var steps = await db.Set<AutomationRunStep>().AsNoTracking().Where(s => s.RunId == runId).OrderBy(s => s.Id).ToListAsync(ct);
        var graphJson = await db.Set<AutomationVersion>().AsNoTracking().Where(v => v.AutomationId == run.AutomationId && v.Number == run.VersionNumber)
            .Select(v => v.Graph).SingleOrDefaultAsync(ct);
        var graph = graphJson is null ? null : AutomationGraph.Parse(graphJson);
        string? LabelOf(string key) => graph?.Nodes.FirstOrDefault(n => n.Id == key) is { } n
            ? n.Type == BlockType.End ? "Fine" : AutomationCatalog.Definition(n)?.Label : null;
        return new((await RunViewsAsync([run], ct))[0], steps.Select(s => new RunStepView(s.StepKey, s.BlockKind, LabelOf(s.StepKey), s.At, s.Outcome, s.Detail)).ToList());
    }

    public async Task<RunDetail> CancelRunAsync(Guid me, long runId, CancellationToken ct)
    {
        var run = await db.Set<AutomationRun>().SingleOrDefaultAsync(r => r.Id == runId, ct) ?? throw HubException.NotFound("Esecuzione");
        if (run.State is not (RunState.Waiting or RunState.Running)) throw HubException.Conflict("L'esecuzione è già finita.");
        run.Cancel(clock.GetUtcNow());
        audit.Record(me, "automation.run_cancelled", EntityType, run.AutomationId, after: new { RunId = run.Id });
        await db.SaveChangesAsync(ct);
        return await RunAsync(runId, ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task RequireValidAsync(AutomationGraph graph, CancellationToken ct)
    {
        var problems = AutomationValidator.Validate(graph, await CatalogValuesAsync(ct));
        if (problems.Count > 0)
            throw new HubException(HubErrorKind.Validation, "Il disegno ha dei problemi da sistemare prima di continuare.") { Details = problems };
    }

    private async Task<Automation> RequireAsync(long id, CancellationToken ct, bool tracking = true)
    {
        var q = tracking ? db.Set<Automation>() : db.Set<Automation>().AsNoTracking();
        return await q.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw HubException.NotFound("Automazione");
    }

    private async Task<AutomationDetail> DetailAsync(Automation a, CancellationToken ct)
    {
        var draft = AutomationGraph.Parse(a.DraftGraph);
        var problems = AutomationValidator.Validate(draft, await CatalogValuesAsync(ct));
        AutomationGraph? active = null;
        if (a.ActiveVersionNumber is { } n)
            active = AutomationGraph.Parse(await db.Set<AutomationVersion>().AsNoTracking().Where(v => v.AutomationId == a.Id && v.Number == n)
                .Select(v => v.Graph).SingleAsync(ct));
        var sim = await db.Set<AutomationSimulation>().AsNoTracking().Where(s => s.AutomationId == a.Id).OrderByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        var names = await NamesAsync([a.CreatedByStaffUserId, a.UpdatedByStaffUserId], ct);
        return new((await SummariesAsync([a], ct))[0], draft, problems, active, sim is null ? null : await SimulationViewAsync(sim, a, ct), a.HourlyLimit,
            names.GetValueOrDefault(a.CreatedByStaffUserId, "—"), names.GetValueOrDefault(a.UpdatedByStaffUserId, "—"));
    }

    private async Task<SimulationView> SimulationViewAsync(AutomationSimulation s, Automation a, CancellationToken ct)
    {
        var names = await NamesAsync([s.RunByStaffUserId], ct);
        return new(s.Id, s.RunAt, names.GetValueOrDefault(s.RunByStaffUserId, "—"), (int)Math.Round((s.PeriodTo - s.PeriodFrom).TotalDays), s.Matches,
            JsonSerializer.Deserialize<Dictionary<string, int>>(s.ActionCounts, AutomationGraph.Json) ?? [],
            JsonSerializer.Deserialize<List<SimulatedPerson>>(s.Sample, AutomationGraph.Json) ?? [],
            JsonSerializer.Deserialize<List<string>>(s.Warnings, AutomationGraph.Json) ?? [],
            s.GraphHash == a.DraftHash, clock.GetUtcNow() - s.RunAt > SimulationValidity);
    }

    private async Task<IReadOnlyList<AutomationSummary>> SummariesAsync(IReadOnlyList<Automation> list, CancellationToken ct)
    {
        var ids = list.Select(a => a.Id).ToList();
        var since = clock.GetUtcNow().AddDays(-7);
        var stats = await db.Set<AutomationRun>().AsNoTracking().Where(r => ids.Contains(r.AutomationId) && r.StartedAt >= since)
            .GroupBy(r => r.AutomationId).Select(g => new { g.Key, Runs = g.Count(), Failed = g.Count(r => r.State == RunState.Failed) }).ToListAsync(ct);
        return list.Select(a =>
        {
            var st = stats.FirstOrDefault(x => x.Key == a.Id);
            var trigger = a.ActiveTrigger ?? AutomationGraph.Parse(a.DraftGraph).StartNode.Str("event");
            return new AutomationSummary(a.Id, a.Number, a.Name, a.Description, a.State, a.PausedReason, trigger,
                AutomationCatalog.Starts.FirstOrDefault(s => s.Key == trigger)?.Label, a.ActiveVersionNumber, a.DraftDiffers, st?.Runs ?? 0, st?.Failed ?? 0,
                a.UpdatedAt, a.Version);
        }).ToList();
    }

    private async Task<IReadOnlyList<RunView>> RunViewsAsync(IReadOnlyList<AutomationRun> runs, CancellationToken ct)
    {
        var ids = runs.Select(r => r.AutomationId).Distinct().ToList();
        var names = await db.Set<Automation>().AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        // Who the run is about: the Platform customer, otherwise the sales contact (name or email).
        var customerIds = runs.Where(r => r.CustomerId != null).Select(r => r.CustomerId!.Value).Distinct().ToList();
        var customers = customerIds.Count == 0 ? [] : await platform.Customers.AsNoTracking().Where(c => customerIds.Contains(c.CustomerId))
            .Select(c => new { c.CustomerId, c.FirstName, c.LastName, c.BusinessName }).ToDictionaryAsync(c => c.CustomerId,
                c => string.IsNullOrWhiteSpace($"{c.FirstName} {c.LastName}") ? c.BusinessName ?? "" : $"{c.FirstName} {c.LastName}".Trim(), ct);
        var contactIds = runs.Where(r => r.CustomerId == null && r.ContactId != null).Select(r => r.ContactId!.Value).Distinct().ToList();
        var contacts = contactIds.Count == 0 ? [] : await db.Set<CrmContact>().AsNoTracking().Where(c => contactIds.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.LastName, c.Email }).ToDictionaryAsync(c => c.Id,
                c => string.IsNullOrWhiteSpace($"{c.FirstName} {c.LastName}") ? c.Email : $"{c.FirstName} {c.LastName}".Trim(), ct);
        string? Person(AutomationRun r) => r.CustomerId is { } cu && customers.TryGetValue(cu, out var n) && n.Length > 0 ? n
            : r.ContactId is { } co && contacts.TryGetValue(co, out var m) ? m : null;
        return runs.Select(r => new RunView(r.Id, r.AutomationId, names.GetValueOrDefault(r.AutomationId, "—"), r.VersionNumber, r.State, r.CurrentStepKey,
            r.StartedAt, r.FinishedAt, r.WaitingUntil, r.Error, r.CustomerId, r.ContactId, r.SubjectType, r.SubjectId, Person(r))).ToList();
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Set<StaffUser>().AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
    }
}
