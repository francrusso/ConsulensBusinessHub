using System.Globalization;
using System.Text.Json;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Support.Import;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Crm.Import;

/// <summary>Configuration "Modules:Crm:AcImport" of the ActiveCampaign import (D-124).</summary>
public sealed class AcImportOptions
{
    public const string SectionName = "Modules:Crm:AcImport";

    /// <summary>Time zone of the dates without offset in the contacts CSV (the AC account's; the API dates carry their offset).</summary>
    public string AccountTimeZone { get; set; } = "America/Chicago";

    /// <summary>
    /// Columns of the contacts CSV that count as consent to marketing email when filled. Empty by default: which ones prove a valid
    /// consent is a decision of the data controller, not of the import (SECURITY §13.5).
    /// </summary>
    public string[] ConsentColumns { get; set; } = [];

    /// <summary>Open sales with no change in AC for longer than this are closed as lost, no answer (D-066).</summary>
    public int StaleDays { get; set; } = 90;
}

/// <summary>What the import read, did or would do (dry run), by line of the report.</summary>
public sealed class AcImportReport
{
    public bool DryRun { get; init; }
    public Dictionary<string, int> Counts { get; } = [];
    public SortedDictionary<string, int> Skipped { get; } = [];
    public SortedDictionary<string, int> UnknownOwners { get; } = [];
    public List<string> Problems { get; } = [];

    internal void Add(string key, int n = 1) => Counts[key] = Counts.GetValueOrDefault(key) + n;
    internal void Skip(string reason, int n = 1) => Skipped[reason] = Skipped.GetValueOrDefault(reason) + n;
    internal void Problem(string text)
    {
        if (Problems.Count < 200) Problems.Add(text);
    }
}

/// <summary>
/// One-off import from ActiveCampaign (D-121, D-124, REQ-CRM-008), run by hand with the Worker: the contacts from the CSV export of the
/// AC site, the rest from the files of tools/ac_export.py. Idempotent (AcContactId, AcDealId, SourceKey, AcNoteId, ExternalId): running it
/// again only adds what is missing, and opens the activations of customers matched in the meantime. A dry run reads and counts only.
/// </summary>
public sealed class AcImportService(HubDbContext db, PlatformDbContext platform, CaseService cases, AuditTrail audit, TimeProvider clock,
    IOptions<AcImportOptions> options)
{
    private const int Batch = 1000;

    private sealed record Deal(long Id, string Title, AcPipelineKind Kind, TaxRegime? Regime, int? TaxYear, string Pipeline, string Stage,
        string Status, long? Owner, long Contact, decimal? Value, DateTimeOffset Created, DateTimeOffset Updated, DateTimeOffset StageEntered);

    private sealed record ContactInfo(long HubId, int? CustomerId);

    private sealed record Activation(long OpportunityId, int CustomerId, string Stage, DateTimeOffset OpenedAt, DateTimeOffset StageAt);

    private sealed record CaseToOpen(long DealId, Guid TypeId, Guid StageId, string Service, int CustomerId, int? TaxYear, DateTimeOffset OpenedAt,
        DateTimeOffset StageAt);

    public async Task<AcImportReport> ImportAsync(string exportFolder, string contactsCsv, bool dryRun, CancellationToken ct)
    {
        if (!Directory.Exists(exportFolder)) throw HubException.Validation($"Cartella non trovata: {exportFolder}");
        if (!File.Exists(contactsCsv)) throw HubException.Validation($"File dei contatti non trovato: {contactsCsv}");
        var report = new AcImportReport { DryRun = dryRun };
        var now = clock.GetUtcNow();

        var staffByEmail = (await db.Set<StaffUser>().AsNoTracking().Select(s => new { s.Id, s.Email }).ToListAsync(ct))
            .GroupBy(s => s.Email.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        var acUsers = ReadJsonl(exportFolder, "users").ToDictionary(u => Long(u, "id"), u => (Str(u, "email") ?? "").Trim().ToLowerInvariant());
        Guid? Staff(long? acUser) => acUser is { } id && acUsers.TryGetValue(id, out var email) && staffByEmail.TryGetValue(email, out var staff) ? staff : null;

        var contacts = await ImportContactsAsync(contactsCsv, exportFolder, dryRun, report, now, ct);
        var deals = ReadDeals(exportFolder, report);
        var dealTargets = await ImportDealsAsync(deals, contacts, Staff, acUsers, dryRun, report, now, ct);
        await ImportNotesAsync(exportFolder, deals, dealTargets, contacts, Staff, dryRun, report, ct);

        if (!dryRun)
        {
            audit.Record(null, "crm.ac_import", "ActiveCampaignImport", now.ToString("O", CultureInfo.InvariantCulture), after: report.Counts);
            await db.SaveChangesAsync(ct);
        }
        return report;
    }

    // ---------------------------------------------------------------- contacts

    private async Task<Dictionary<long, ContactInfo>> ImportContactsAsync(string csvPath, string folder, bool dryRun, AcImportReport report,
        DateTimeOffset now, CancellationToken ct)
    {
        var records = TidioChatCsv.ReadRecords(await File.ReadAllTextAsync(csvPath, ct));
        if (records.Count == 0) throw HubException.Validation("Il CSV dei contatti è vuoto.");
        var header = records[0].Select(h => h.Trim()).ToList();
        int Col(string name) => header.FindIndex(h => string.Equals(h.TrimStart('*').Trim(), name, StringComparison.OrdinalIgnoreCase));
        var (cId, cEmail, cFirst, cLast, cPhone, cCreated) = (Col("ID"), Col("Email"), Col("Nome"), Col("Cognome"), Col("Numero di telefono"), Col("Data creazione"));
        if (cId < 0 || cEmail < 0) throw HubException.Validation("Il CSV dei contatti non ha le colonne ID ed Email dell'esportazione ActiveCampaign.");
        var consentCols = options.Value.ConsentColumns.Select(c => (Name: c, Index: Col(c.TrimStart('*').Trim()))).ToList();
        foreach (var missing in consentCols.Where(c => c.Index < 0)) report.Problem($"Colonna del consenso non trovata nel CSV: {missing.Name}");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.AccountTimeZone);

        var unsubscribed = ReadJsonl(folder, "list-subscriptions").Where(s => Str(s, "status") == "2")
            .GroupBy(s => Long(s, "contact")).ToDictionary(g => g.Key, g => g.Select(s => Date(s, "udate") ?? Date(s, "sdate")).Max() ?? now);
        report.Add("Iscrizioni alle liste rimbalzate (solo contate)",
            ReadJsonl(folder, "list-subscriptions").Count(s => Str(s, "status") == "3"));

        var customers = await CustomersByEmailAsync(ct);
        var existing = await db.Set<CrmContact>().ToListAsync(ct);
        var byAc = existing.Where(c => c.AcContactId != null).ToDictionary(c => c.AcContactId!.Value);
        var byEmail = existing.ToDictionary(c => c.Email);
        var result = new Dictionary<long, ContactInfo>();
        var created = new List<(long AcId, CrmContact Contact)>();

        for (var i = 1; i < records.Count; i++)
        {
            var r = records[i];
            string? Get(int col) => col >= 0 && col < r.Length && !string.IsNullOrWhiteSpace(r[col]) ? r[col].Trim() : null;
            if (r.Length == 1 && string.IsNullOrWhiteSpace(r[0])) continue;
            report.Add("Contatti letti");
            if (!long.TryParse(Get(cId), out var acId)) { report.Skip("Contatti senza ID"); continue; }
            string email;
            try { email = CrmContact.NormalizeEmail(Get(cEmail)); }
            catch (HubException) { report.Skip("Contatti senza email valida"); continue; }
            int? customerId = customers.TryGetValue(email, out var cust) ? cust : null;
            var createdAt = Local(Get(cCreated), zone);

            var contact = byAc.GetValueOrDefault(acId) ?? byEmail.GetValueOrDefault(email);
            if (contact is null)
            {
                report.Add(dryRun ? "Contatti da creare" : "Contatti creati");
                if (customerId is not null) report.Add("Contatti che sono clienti della Piattaforma");
                if (!dryRun)
                {
                    contact = CrmContact.Create(email, Get(cFirst), Get(cLast), Get(cPhone), createdAt ?? now);
                    contact.ImportedFromAc(acId, createdAt);
                    contact.LinkCustomer(customerId, now);
                    db.Set<CrmContact>().Add(contact);
                    byEmail[email] = contact;
                    byAc[acId] = contact;
                    created.Add((acId, contact));
                }
            }
            else
            {
                report.Add("Contatti già nel Hub");
                if (!dryRun)
                {
                    if (contact.AcContactId is null) contact.ImportedFromAc(acId, createdAt);
                    contact.Complete(Get(cFirst), Get(cLast), Get(cPhone), now);
                    if (customerId != contact.CustomerId && customerId is not null) contact.LinkCustomer(customerId, now);
                }
            }

            var isUnsubscribed = unsubscribed.TryGetValue(acId, out var unsubscribedAt);
            if (isUnsubscribed) report.Add("Contatti disiscritti (niente email di marketing)");
            else if (consentCols.FirstOrDefault(c => Get(c.Index) is not null) is { Name: not null } consent)
            {
                report.Add("Contatti con consenso marketing");
                if (!dryRun && contact is not null) contact!.SetConsent(true, $"ActiveCampaign: {consent.Name}", createdAt ?? now);
            }
            if (!dryRun && isUnsubscribed && contact is not null && contact.UnsubscribedAt is null) contact.UnsubscribedInAc(unsubscribedAt);

            result[acId] = new ContactInfo(contact?.Id ?? 0, customerId ?? contact?.CustomerId);
            if (!dryRun && created.Count >= Batch) await SaveContactsAsync(created, result, ct);
        }
        if (!dryRun) await SaveContactsAsync(created, result, ct);
        return result;
    }

    private async Task SaveContactsAsync(List<(long AcId, CrmContact Contact)> created, Dictionary<long, ContactInfo> result, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        foreach (var (acId, c) in created) result[acId] = new ContactInfo(c.Id, c.CustomerId);
        created.Clear();
    }

    // ---------------------------------------------------------------- deals

    private List<Deal> ReadDeals(string folder, AcImportReport report)
    {
        var pipelines = ReadJsonl(folder, "pipelines").ToDictionary(p => Long(p, "id"), p => Str(p, "title") ?? "");
        var stages = ReadJsonl(folder, "stages").ToDictionary(s => Long(s, "id"), s => Str(s, "title") ?? "");
        var deals = new List<Deal>();
        foreach (var d in ReadJsonl(folder, "deals"))
        {
            report.Add("Offerte lette");
            var pipeline = pipelines.GetValueOrDefault(Long(d, "pipeline")) ?? "";
            var (kind, regime, year) = AcImportMap.Classify(pipeline);
            var created = Date(d, "cdate") ?? DateTimeOffset.UnixEpoch;
            var updated = Date(d, "mdate") ?? created;
            deals.Add(new Deal(Long(d, "id"), Str(d, "title") ?? "", kind, regime, year, pipeline, stages.GetValueOrDefault(Long(d, "stage")) ?? "",
                Str(d, "status") ?? "", NullableLong(d, "owner"), Long(d, "contact"), AcImportMap.Value(Str(d, "value")), created, updated,
                Date(d, "stageEnteredAt") ?? updated));
        }
        return deals;
    }

    /// <summary>Returns where each deal went: "opp:{id}", "case:{id}", or null (not imported).</summary>
    private async Task<Dictionary<long, string?>> ImportDealsAsync(List<Deal> deals, Dictionary<long, ContactInfo> contacts, Func<long?, Guid?> staff,
        Dictionary<long, string> acUsers, bool dryRun, AcImportReport report, DateTimeOffset now, CancellationToken ct)
    {
        var targets = new Dictionary<long, string?>();
        var existingOpps = await db.Set<Opportunity>().AsNoTracking().Where(o => o.AcDealId != null)
            .Select(o => new { o.Id, o.AcDealId, o.ActivationCaseId }).ToDictionaryAsync(o => o.AcDealId!.Value, ct);
        var existingCases = (await db.Set<Case>().AsNoTracking().Where(c => c.SourceKey != null && c.SourceKey.StartsWith("ac-deal:"))
            .Select(c => new { c.Id, c.SourceKey }).ToListAsync(ct)).ToDictionary(c => long.Parse(c.SourceKey!["ac-deal:".Length..], CultureInfo.InvariantCulture), c => c.Id);
        var caseStages = await db.Set<CaseStage>().AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var contactEntities = dryRun ? [] : await db.Set<CrmContact>().ToDictionaryAsync(c => c.Id, ct);
        var activations = new List<Activation>();
        var casesToOpen = new List<CaseToOpen>();
        var newOpps = new List<(long DealId, Opportunity Opp, Activation? Activation)>();
        var stale = now.AddDays(-options.Value.StaleDays);

        foreach (var d in deals)
        {
            targets[d.Id] = null;
            if (d.Kind == AcPipelineKind.Excluded) { report.Skip($"Pipeline esclusa: {d.Pipeline}"); continue; }
            if (!contacts.TryGetValue(d.Contact, out var contact)) { report.Skip("Offerte di contatti non presenti nel CSV"); continue; }
            if (d.Owner is { } owner && staff(owner) is null && owner != 0)
                report.UnknownOwners[acUsers.GetValueOrDefault(owner) is { Length: > 0 } e ? e : $"utente AC {owner}"] =
                    report.UnknownOwners.GetValueOrDefault(acUsers.GetValueOrDefault(owner) is { Length: > 0 } e2 ? e2 : $"utente AC {owner}") + 1;

            if (d.Kind == AcPipelineKind.Regime)
            {
                if (AcImportMap.RegimeStage(d.Stage) is not { } stage) { report.Skip($"Fase sconosciuta: {d.Pipeline} › {d.Stage}"); continue; }
                if (existingOpps.TryGetValue(d.Id, out var known))
                {
                    targets[d.Id] = $"opp:{known.Id}";
                    report.Add("Opportunità già importate");
                    // A customer matched since the last run: its activation can start now.
                    if (known.ActivationCaseId is null && d.Status != "2" && stage.ActivationStage is { } st && contact.CustomerId is { } cid)
                        activations.Add(new Activation(known.Id, cid, st, d.StageEntered, d.StageEntered));
                    continue;
                }

                OpportunityStage target;
                LostReason? reason = null;
                string? lostNote = null;
                DateTimeOffset? closedAt = null;
                string? activationStage = null;
                if (stage.OpenStage is { } open)
                {
                    if (d.Status == "1") { target = OpportunityStage.Won; closedAt = d.Updated; }
                    else if (d.Status == "2")
                    {
                        (target, reason, lostNote, closedAt) = (OpportunityStage.Lost, LostReason.Other, "Chiusa come persa in ActiveCampaign.", d.Updated);
                    }
                    else if (d.Updated < stale)
                    {
                        (target, reason, lostNote, closedAt) = (OpportunityStage.Lost, LostReason.NoAnswer,
                            $"Chiusa all'import: nessun movimento in ActiveCampaign da oltre {options.Value.StaleDays} giorni (D-066).", now);
                        report.Add("Opportunità chiuse all'import perché ferme");
                    }
                    else target = open;
                }
                else
                {
                    // After the purchase it is a sale even when AC marked it lost: paid, the activation did not go on (D-124).
                    target = OpportunityStage.Won;
                    closedAt = d.Updated;
                    if (d.Status == "2") report.Add("Vendite pagate senza attivazione proseguita");
                    else activationStage = stage.ActivationStage;
                }
                report.Add(target switch
                {
                    OpportunityStage.Won => "Opportunità vinte", OpportunityStage.Lost => "Opportunità perse", _ => "Opportunità aperte",
                });
                if (activationStage is not null)
                    report.Add(contact.CustomerId is null ? "Attivazioni in attesa del cliente (email non trovata nella Piattaforma)" : "Attivazioni da aprire");
                if (dryRun) { targets[d.Id] = "opp:0"; continue; }

                var entity = contactEntities[contact.HubId];
                var o = Opportunity.Open(entity, d.Regime, SourceOf(d), d.Value, null, d.Created);
                o.Imported(d.Id, target, d.Created, closedAt ?? d.StageEntered, closedAt ?? d.Updated, closedAt, reason, lostNote);
                o.Assign(staff(d.Owner));
                if (target == OpportunityStage.Won && contact.CustomerId is { } won) o.SetWonCustomer(won);
                db.Set<Opportunity>().Add(o);
                db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Created, null, CrmService.StageLabel(target), null,
                    $"Importata da ActiveCampaign: {d.Pipeline} › {d.Stage}", d.Created));
                newOpps.Add((d.Id, o, activationStage is not null && contact.CustomerId is { } c2
                    ? new Activation(0, c2, activationStage, d.StageEntered, d.StageEntered) : null));
                if (newOpps.Count >= Batch) await SaveOpportunitiesAsync(newOpps, activations, targets, ct);
                continue;
            }

            // Servizi plus and Dichiarazione: cases of the customer (D-124).
            if (d.Status == "2") { report.Skip("Pratiche perse in ActiveCampaign (non importate)"); continue; }
            if (contact.CustomerId is not { } customerId) { report.Skip("Pratiche di contatti che non sono clienti della Piattaforma"); continue; }
            var typeId = d.Kind == AcPipelineKind.ServicePlus ? CaseType.ServicePlusId : CaseType.TaxReturnId;
            var stagesOfType = caseStages.Where(s => s.CaseTypeId == typeId).ToList();
            var hubStage = d.Status == "1" ? stagesOfType.LastOrDefault(s => s.IsFinal) : stagesOfType.FirstOrDefault(s => AcImportMap.SameStage(d.Stage, s.Name));
            if (hubStage is null) { report.Skip($"Fase sconosciuta: {d.Pipeline} › {d.Stage}"); continue; }
            if (d.Kind == AcPipelineKind.TaxReturn && d.TaxYear is null) { report.Skip($"Anno non riconosciuto: {d.Pipeline}"); continue; }
            if (existingCases.TryGetValue(d.Id, out var caseId))
            {
                targets[d.Id] = $"case:{caseId}";
                report.Add("Pratiche già importate");
                continue;
            }
            report.Add(d.Kind == AcPipelineKind.ServicePlus ? "Pratiche servizio plus" : "Pratiche dichiarazione");
            targets[d.Id] = "case:0";
            casesToOpen.Add(new CaseToOpen(d.Id, typeId, hubStage.Id,
                d.Kind == AcPipelineKind.ServicePlus ? (string.IsNullOrWhiteSpace(d.Title) ? "Servizio plus" : d.Title.Trim()) : "Dichiarazione dei redditi",
                customerId, d.Kind == AcPipelineKind.TaxReturn ? d.TaxYear : null, d.Created, d.StageEntered));
        }
        if (dryRun) return targets;
        await SaveOpportunitiesAsync(newOpps, activations, targets, ct);
        db.ChangeTracker.Clear();

        var activationStages = caseStages.Where(s => s.CaseTypeId == CaseType.ActivationId).ToList();
        var done = 0;
        foreach (var a in activations)
        {
            var stage = activationStages.First(s => AcImportMap.SameStage(a.Stage, s.Name));
            var (caseId, createdNow) = await cases.ImportAsync(CaseType.ActivationId, stage.Id, "Attivazione cliente", a.CustomerId, null,
                CaseSource.Opportunity, $"opportunity:{a.OpportunityId}", a.OpenedAt, a.StageAt, ct);
            var o = await db.Set<Opportunity>().SingleAsync(x => x.Id == a.OpportunityId, ct);
            if (o.WonCustomerId is null) o.SetWonCustomer(a.CustomerId);
            o.LinkActivation(caseId);
            await db.SaveChangesAsync(ct);
            report.Add("Attivazioni aperte", createdNow ? 1 : 0);
            if (++done % 200 == 0) db.ChangeTracker.Clear();
        }
        foreach (var c in casesToOpen)
        {
            var (caseId, _) = await cases.ImportAsync(c.TypeId, c.StageId, c.Service, c.CustomerId, c.TaxYear, CaseSource.ActiveCampaign,
                $"ac-deal:{c.DealId}", c.OpenedAt, c.StageAt, ct);
            targets[c.DealId] = $"case:{caseId}";
            if (++done % 200 == 0) db.ChangeTracker.Clear();
        }
        db.ChangeTracker.Clear();
        return targets;
    }

    private async Task SaveOpportunitiesAsync(List<(long DealId, Opportunity Opp, Activation? Activation)> created, List<Activation> activations,
        Dictionary<long, string?> targets, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        foreach (var (dealId, o, a) in created)
        {
            targets[dealId] = $"opp:{o.Id}";
            if (a is not null) activations.Add(a with { OpportunityId = o.Id });
        }
        created.Clear();
    }

    // ---------------------------------------------------------------- notes

    private async Task ImportNotesAsync(string folder, List<Deal> deals, Dictionary<long, string?> targets, Dictionary<long, ContactInfo> contacts,
        Func<long?, Guid?> staff, bool dryRun, AcImportReport report, CancellationToken ct)
    {
        var dealContact = deals.ToDictionary(d => d.Id, d => d.Contact);
        var crmNotes = (await db.Set<CrmNote>().AsNoTracking().Where(n => n.AcNoteId != null).Select(n => n.AcNoteId!.Value).ToListAsync(ct)).ToHashSet();
        var caseNotes = (await db.Set<CaseNote>().AsNoTracking().Where(n => n.AcNoteId != null).Select(n => n.AcNoteId!.Value).ToListAsync(ct)).ToHashSet();
        var customerNotes = (await db.Set<CustomerNote>().AsNoTracking().Where(n => n.Source == NoteSource.ActiveCampaign && n.ExternalId != null)
            .Select(n => n.ExternalId!).ToListAsync(ct)).ToHashSet();
        var pending = 0;

        foreach (var n in ReadJsonl(folder, "notes"))
        {
            report.Add("Note lette");
            var id = Long(n, "id");
            var body = AcImportMap.NoteText(Str(n, "note"));
            if (body.Length == 0) { report.Skip("Note vuote"); continue; }
            var at = Date(n, "cdate") ?? Date(n, "mdate") ?? DateTimeOffset.UnixEpoch;
            var author = staff(NullableLong(n, "user"));
            var relId = Long(n, "relid");
            ContactInfo? contact = null;
            string? target = null;
            switch (Str(n, "reltype"))
            {
                case "Deal":
                    target = targets.GetValueOrDefault(relId);
                    if (dealContact.TryGetValue(relId, out var c)) contacts.TryGetValue(c, out contact);
                    else { report.Skip("Note di offerte non esportate"); continue; }
                    break;
                case "Subscriber":
                    if (!contacts.TryGetValue(relId, out contact)) { report.Skip("Note di contatti non presenti nel CSV"); continue; }
                    break;
                default:
                    report.Skip($"Note di tipo {Str(n, "reltype")}");
                    continue;
            }

            if (target is not null && target.StartsWith("opp:", StringComparison.Ordinal))
            {
                if (crmNotes.Contains(id)) { report.Add("Note già importate"); continue; }
                report.Add("Note sulle opportunità");
                if (!dryRun) db.Set<CrmNote>().Add(CrmNote.Imported(contact!.HubId, long.Parse(target[4..], CultureInfo.InvariantCulture), id, author, body, at));
            }
            else if (target is not null && target.StartsWith("case:", StringComparison.Ordinal))
            {
                if (caseNotes.Contains(id)) { report.Add("Note già importate"); continue; }
                report.Add("Note sulle pratiche");
                if (!dryRun) db.Set<CaseNote>().Add(CaseNote.Imported(long.Parse(target[5..], CultureInfo.InvariantCulture), author, id, body, at));
            }
            else if (contact?.CustomerId is { } customerId)
            {
                // Customers' notes, and notes of deals not imported (excluded pipelines): in the customer's history (D-124).
                var key = $"ac-note:{id}";
                if (customerNotes.Contains(key)) { report.Add("Note già importate"); continue; }
                report.Add("Note nella scheda cliente");
                if (!dryRun) db.Set<CustomerNote>().Add(CustomerNote.Imported(customerId, author, key, body, at));
            }
            else if (Str(n, "reltype") == "Subscriber")
            {
                if (crmNotes.Contains(id)) { report.Add("Note già importate"); continue; }
                report.Add("Note sui contatti");
                if (!dryRun) db.Set<CrmNote>().Add(CrmNote.Imported(contact!.HubId, null, id, author, body, at));
            }
            else
            {
                report.Skip("Note di offerte non importate, di contatti che non sono clienti");
                continue;
            }
            if (!dryRun && ++pending >= Batch)
            {
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                pending = 0;
            }
        }
        if (!dryRun)
        {
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }

    // ---------------------------------------------------------------- helpers

    private static LeadSource SourceOf(Deal d) => new(LeadChannel.ActiveCampaign, Campaign: d.Pipeline);

    private async Task<Dictionary<string, int>> CustomersByEmailAsync(CancellationToken ct) =>
        (await platform.Customers.Select(c => new { c.CustomerId, c.Email }).ToListAsync(ct))
            .Where(c => !string.IsNullOrWhiteSpace(c.Email))
            .GroupBy(c => c.Email.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Min(c => c.CustomerId));

    private static IEnumerable<JsonElement> ReadJsonl(string folder, string name)
    {
        var path = Path.Combine(folder, name + ".jsonl");
        if (!File.Exists(path)) throw HubException.Validation($"Manca {name}.jsonl in {folder}: rilancia tools/ac_export.py.");
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            yield return doc.RootElement.Clone();
        }
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        _ => null,
    } : null;

    private static long? NullableLong(JsonElement e, string name) =>
        long.TryParse(Str(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static long Long(JsonElement e, string name) => NullableLong(e, name) ?? 0;

    private static DateTimeOffset? Date(JsonElement e, string name) =>
        DateTimeOffset.TryParse(Str(e, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var v) ? v.ToUniversalTime() : null;

    private static DateTimeOffset? Local(string? text, TimeZoneInfo zone)
    {
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return null;
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
