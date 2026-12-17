using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Crm.Import;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Sync;

/// <summary>What one run read and wrote: no personal data, only numbers (SECURITY §18.5).</summary>
public sealed class SyncCounts
{
    public int Requests { get; set; }
    public int Read { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Removed { get; set; }
    public SortedDictionary<string, int> Notes { get; } = [];

    internal void Note(string what, int n = 1) => Notes[what] = Notes.GetValueOrDefault(what) + n;

    public string Detail() => string.Join("; ", Notes.Select(n => $"{n.Key}: {n.Value}"));
}

/// <summary>
/// The alignment with ActiveCampaign (D-159, REQ-SYN-002/003): contacts, deals and notes changed since the last run, with the rules of the first
/// import (D-124). The full run (nightly) reads everything, so it also sees edited and deleted notes, deleted contacts and deals, and
/// unsubscriptions. Read only towards AC: only GET requests (IAcReader).
/// </summary>
public sealed class AcSyncService(HubDbContext db, PlatformDbContext platform, CaseService cases, IAcReader ac, AuditTrail audit, TimeProvider clock,
    IOptions<AcImportOptions> importOptions)
{
    private const int Page = 100;
    private const int SaveEvery = 200;
    public const string SourceName = "ActiveCampaign";

    private sealed record DealInfo(long Id, string Title, AcPipelineKind Kind, TaxRegime? Regime, int? TaxYear, string Pipeline, string Stage, string Status,
        long? Owner, long Contact, decimal? Value, DateTimeOffset Created, DateTimeOffset Updated, DateTimeOffset StageEntered);

    private Dictionary<long, string> _acUsers = [];
    private Dictionary<string, Guid> _staff = [];
    private Dictionary<long, string> _pipelines = [];
    private Dictionary<long, string> _stages = [];
    private Dictionary<string, int> _customers = [];
    private List<CaseStage> _caseStages = [];
    private SyncCounts _counts = new();

    public async Task<SyncCounts> RunAsync(SyncKind kind, DateTimeOffset? since, CancellationToken ct)
    {
        if (!ac.IsConfigured) throw new InvalidOperationException("ActiveCampaign non è configurato (Modules:ActiveCampaign:BaseUrl e ApiToken).");
        _counts = new SyncCounts();
        var full = kind == SyncKind.Full || since is null;
        var now = clock.GetUtcNow();
        await LoadLookupsAsync(ct);

        await SyncContactsAsync(full ? null : since, full, now, ct);
        if (full) await SyncUnsubscriptionsAsync(ct);
        var dealContacts = await SyncDealsAsync(full ? null : since, full, now, ct);
        await SyncNotesAsync(full ? null : since, full, dealContacts, now, ct);

        if (_counts.Created + _counts.Updated + _counts.Removed > 0)
        {
            audit.Record(null, "sync.activecampaign", "Sync", now.ToString("O", CultureInfo.InvariantCulture),
                after: new { Kind = full ? "Full" : "Incremental", _counts.Created, _counts.Updated, _counts.Removed });
            await db.SaveChangesAsync(ct);
        }
        return _counts;
    }

    // ---------------------------------------------------------------- lookups

    private async Task LoadLookupsAsync(CancellationToken ct)
    {
        _staff = (await db.Set<StaffUser>().AsNoTracking().Where(s => s.IsActive).Select(s => new { s.Id, s.Email }).ToListAsync(ct))
            .GroupBy(s => s.Email.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        _acUsers = [];
        await foreach (var u in PagesAsync("users", "users", "", ct)) _acUsers[L(u, "id") ?? 0] = (S(u, "email") ?? "").Trim().ToLowerInvariant();
        _pipelines = [];
        await foreach (var p in PagesAsync("dealGroups", "dealGroups", "", ct)) _pipelines[L(p, "id") ?? 0] = S(p, "title") ?? "";
        _stages = [];
        await foreach (var s in PagesAsync("dealStages", "dealStages", "", ct)) _stages[L(s, "id") ?? 0] = S(s, "title") ?? "";
        _customers = (await platform.Customers.Select(c => new { c.CustomerId, c.Email }).ToListAsync(ct))
            .Where(c => !string.IsNullOrWhiteSpace(c.Email))
            .GroupBy(c => c.Email.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Min(c => c.CustomerId));
        _caseStages = await db.Set<CaseStage>().AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(ct);
    }

    private Guid? Staff(long? acUser) =>
        acUser is { } id && _acUsers.TryGetValue(id, out var email) && _staff.TryGetValue(email, out var staff) ? staff : null;

    /// <summary>A pipeline missing from the list (archived) is read by itself, once.</summary>
    private async Task<string> PipelineAsync(long id, CancellationToken ct)
    {
        if (_pipelines.TryGetValue(id, out var title)) return title;
        var json = await GetAsync($"dealGroups/{id}", ct);
        return _pipelines[id] = S(json?["dealGroup"] as JsonObject, "title") ?? "";
    }

    // ---------------------------------------------------------------- contacts

    private async Task SyncContactsAsync(DateTimeOffset? since, bool full, DateTimeOffset now, CancellationToken ct)
    {
        var contacts = await db.Set<CrmContact>().ToListAsync(ct);
        var byAc = contacts.Where(c => c.AcContactId != null).GroupBy(c => c.AcContactId!.Value).ToDictionary(g => g.Key, g => g.First());
        var byEmail = contacts.ToDictionary(c => c.Email);
        var seen = new HashSet<long>();
        var pending = 0;
        var query = since is { } s ? $"filters[updated_after]={Uri.EscapeDataString(AcTime(s))}&orders[udate]=ASC" : "orders[id]=ASC";
        await foreach (var c in PagesAsync("contacts", "contacts", query, ct))
        {
            _counts.Read++;
            if (L(c, "id") is not { } acId) continue;
            seen.Add(acId);
            string email;
            try { email = CrmContact.NormalizeEmail(S(c, "email")); }
            catch (Common.HubException) { _counts.Note("Contatti senza email valida"); continue; }
            int? customerId = _customers.TryGetValue(email, out var cust) ? cust : null;
            var (first, last, phone) = (S(c, "firstName"), S(c, "lastName"), S(c, "phone"));
            var contact = byAc.GetValueOrDefault(acId) ?? byEmail.GetValueOrDefault(email);
            if (contact is null)
            {
                var created = D(c, "cdate");
                contact = CrmContact.Create(email, first, last, phone, created ?? now);
                contact.ImportedFromAc(acId, created);
                contact.LinkCustomer(customerId, now);
                contact.MarkSourceUpdated(D(c, "udate") ?? now);
                db.Set<CrmContact>().Add(contact);
                byAc[acId] = contact;
                byEmail[email] = contact;
                _counts.Created++;
            }
            else
            {
                if (contact.AcContactId is null) contact.ImportedFromAc(acId, D(c, "cdate"));
                var changed = false;
                if (contact.SourceRemovedAt is not null) { contact.MarkSourcePresent(); changed = true; }
                if (contact.FirstName != CrmContact.Clean(first, 100) || contact.LastName != CrmContact.Clean(last, 100) || contact.Phone != CrmContact.Clean(phone, 40))
                {
                    contact.Update(first, last, phone, now);
                    changed = true;
                }
                if (customerId is not null && contact.CustomerId != customerId) { contact.LinkCustomer(customerId, now); changed = true; }
                if (contact.Email != email) _counts.Note("Email cambiate in ActiveCampaign (da aggiornare a mano)");
                contact.MarkSourceUpdated(D(c, "udate") ?? now);
                if (changed) _counts.Updated++;
            }
            if (++pending >= SaveEvery) { await db.SaveChangesAsync(ct); pending = 0; }
        }
        if (full)
            foreach (var gone in byAc.Values.Where(x => x.AcContactId is { } id && !seen.Contains(id) && x.SourceRemovedAt is null))
            {
                gone.MarkSourceRemoved(now);
                _counts.Removed++;
            }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>Unsubscribed from a list in AC: no marketing email from the Hub either (full run only).</summary>
    private async Task SyncUnsubscriptionsAsync(CancellationToken ct)
    {
        var unsubscribed = new Dictionary<long, DateTimeOffset>();
        await foreach (var s in PagesAsync("contactLists", "contactLists", "", ct))
            if (S(s, "status") == "2" && L(s, "contact") is { } contact)
            {
                var at = D(s, "udate") ?? D(s, "sdate") ?? clock.GetUtcNow();
                if (!unsubscribed.TryGetValue(contact, out var known) || at > known) unsubscribed[contact] = at;
            }
        var ids = unsubscribed.Keys.ToList();
        foreach (var chunk in ids.Chunk(1000))
        {
            var list = chunk.Select(x => (long?)x).ToList();
            foreach (var c in await db.Set<CrmContact>().Where(c => c.UnsubscribedAt == null && list.Contains(c.AcContactId)).ToListAsync(ct))
            {
                c.UnsubscribedInAc(unsubscribed[c.AcContactId!.Value]);
                _counts.Updated++;
                _counts.Note("Disiscrizioni");
            }
            await db.SaveChangesAsync(ct);
        }
        db.ChangeTracker.Clear();
    }

    // ---------------------------------------------------------------- deals

    /// <summary>Returns the contact of every deal read, for the notes.</summary>
    private async Task<Dictionary<long, long>> SyncDealsAsync(DateTimeOffset? since, bool full, DateTimeOffset now, CancellationToken ct)
    {
        var contacts = (await db.Set<CrmContact>().AsNoTracking().Where(c => c.AcContactId != null)
            .Select(c => new { c.Id, c.AcContactId, c.CustomerId }).ToListAsync(ct))
            .GroupBy(c => c.AcContactId!.Value).ToDictionary(g => g.Key, g => (HubId: g.First().Id, g.First().CustomerId));
        var dealContacts = new Dictionary<long, long>();
        var seen = new HashSet<long>();
        var pending = 0;
        var filter = since is { } s ? $"filters[updated_after]={Uri.EscapeDataString(AcTime(s))}&" : "";
        // One pass per status, so none is missed whatever the default filter of the list (as the export does).
        foreach (var status in new[] { "0", "1", "2" })
            await foreach (var raw in PagesAsync("deals", "deals", $"{filter}filters[status]={status}&stage_entered_at=1", ct))
            {
                _counts.Read++;
                if (await DealAsync(raw, ct) is not { } d) continue;
                seen.Add(d.Id);
                dealContacts[d.Id] = d.Contact;
                if (d.Kind == AcPipelineKind.Excluded) continue;
                if (!contacts.TryGetValue(d.Contact, out var contact)) { _counts.Note("Offerte di contatti non presenti nel Hub"); continue; }
                if (d.Kind == AcPipelineKind.Regime) await SyncOpportunityAsync(d, contact.HubId, contact.CustomerId, now, ct);
                else await SyncCaseAsync(d, contact.CustomerId, ct);
                if (++pending >= SaveEvery) { await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); pending = 0; }
            }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        if (full)
        {
            foreach (var o in await db.Set<Opportunity>().Where(o => o.AcDealId != null && o.SourceRemovedAt == null).ToListAsync(ct))
                if (!seen.Contains(o.AcDealId!.Value)) { o.MarkSourceRemoved(now); _counts.Removed++; }
            foreach (var c in await db.Set<Case>().Where(c => c.SourceKey != null && c.SourceKey.StartsWith("ac-deal:") && c.SourceRemovedAt == null).ToListAsync(ct))
                if (DealIdOf(c.SourceKey) is { } id && !seen.Contains(id)) { c.MarkSourceRemoved(now); _counts.Removed++; }
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        return dealContacts;
    }

    private async Task<DealInfo?> DealAsync(JsonObject d, CancellationToken ct)
    {
        if (L(d, "id") is not { } id) return null;
        var pipeline = await PipelineAsync(L(d, "group") ?? 0, ct);
        var (kind, regime, year) = AcImportMap.Classify(pipeline);
        var created = D(d, "cdate") ?? DateTimeOffset.UnixEpoch;
        var updated = D(d, "mdate") ?? created;
        return new DealInfo(id, S(d, "title") ?? "", kind, regime, year, pipeline, _stages.GetValueOrDefault(L(d, "stage") ?? 0) ?? "", S(d, "status") ?? "",
            L(d, "owner"), L(d, "contact") ?? 0, AcImportMap.Value(S(d, "value")), created, updated, D(d, "stageEnteredAt") ?? D(d, "stage_entered_at") ?? updated);
    }

    private async Task SyncOpportunityAsync(DealInfo d, long contactHubId, int? customerId, DateTimeOffset now, CancellationToken ct)
    {
        if (AcImportMap.RegimeStage(d.Stage) is not { } stage) { _counts.Note($"Fase sconosciuta: {d.Pipeline} › {d.Stage}"); return; }
        var outcome = AcImportMap.RegimeOutcome(stage, d.Status, d.Updated, now, importOptions.Value.StaleDays);
        var o = await db.Set<Opportunity>().SingleOrDefaultAsync(x => x.AcDealId == d.Id, ct);
        if (o is null)
        {
            var contact = await db.Set<CrmContact>().SingleAsync(c => c.Id == contactHubId, ct);
            o = Opportunity.Open(contact, d.Regime, new LeadSource(LeadChannel.ActiveCampaign, Campaign: d.Pipeline), d.Value, null, d.Created);
            o.Imported(d.Id, outcome.Stage, d.Created, outcome.ClosedAt ?? d.StageEntered, outcome.ClosedAt ?? d.Updated, outcome.ClosedAt, outcome.Reason,
                outcome.LostNote);
            o.Assign(Staff(d.Owner));
            if (outcome.Stage == OpportunityStage.Won && customerId is { } won) o.SetWonCustomer(won);
            o.MarkSourceUpdated(d.Updated);
            db.Set<Opportunity>().Add(o);
            db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Created, null, CrmService.StageLabel(outcome.Stage), null,
                $"Da ActiveCampaign: {d.Pipeline} › {d.Stage}", d.Created));
            await db.SaveChangesAsync(ct);
            _counts.Created++;
        }
        else if (o.SourceUpdatedAt != d.Updated || o.SourceRemovedAt is not null)
        {
            var changed = false;
            if (o.SourceRemovedAt is not null) { o.MarkSourcePresent(); changed = true; }
            if (o.Stage != outcome.Stage || (outcome.Stage == OpportunityStage.Lost && o.LostReason != outcome.Reason))
            {
                var from = CrmService.StageLabel(o.Stage);
                o.MoveTo(outcome.Stage, outcome.Reason, outcome.LostNote, outcome.Stage == OpportunityStage.Won ? customerId : null, null, d.StageEntered);
                db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.StageChanged, from, CrmService.StageLabel(outcome.Stage), null,
                    $"Aggiornata da ActiveCampaign: {d.Pipeline} › {d.Stage}", d.StageEntered));
                changed = true;
            }
            // People by email (REQ-SYN-006): an owner unknown to the Hub leaves the current one.
            if (Staff(d.Owner) is { } owner && owner != o.OwnerStaffUserId)
            {
                o.Assign(owner);
                db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Assigned, null, null, owner, "Da ActiveCampaign", d.Updated));
                changed = true;
            }
            if (o.Value != d.Value) { o.SetDetails(o.TaxRegime ?? d.Regime, d.Value, null); changed = true; }
            if (outcome.Stage == OpportunityStage.Won && customerId is { } wonNow && o.WonCustomerId is null) { o.SetWonCustomer(wonNow); changed = true; }
            o.MarkSourceUpdated(d.Updated);
            if (changed) _counts.Updated++;
        }

        // The activation follows the deal (REQ-SYN-003): opened when the customer is known, then moved with the AC stage.
        if (outcome.ActivationStage is not { } activationStageName || customerId is not { } cid) return;
        // An activation already open stays in its type (moved there by hand if the regime changed); a new one goes to the type of its regime (D-162).
        var typeId = o.ActivationCaseId is { } openCase
            ? await db.Set<Case>().Where(c => c.Id == openCase).Select(c => c.CaseTypeId).SingleAsync(ct)
            : CaseType.ActivationFor(o.TaxRegime ?? d.Regime) ?? CaseType.ActivationId;
        var activationStage = _caseStages.FirstOrDefault(s => s.CaseTypeId == typeId && AcImportMap.SameStage(activationStageName, s.Name));
        if (activationStage is null) { _counts.Note($"Fase di attivazione sconosciuta: {activationStageName}"); return; }
        if (o.ActivationCaseId is { } caseId)
        {
            if (await cases.FollowSourceStageAsync(caseId, activationStage.Id, SourceName, d.StageEntered, ct)) _counts.Updated++;
            return;
        }
        var (newCase, createdNow) = await cases.ImportAsync(typeId, activationStage.Id, AcImportService.ActivationService(o.TaxRegime ?? d.Regime), cid, null,
            CaseSource.Opportunity, $"opportunity:{o.Id}", d.StageEntered, d.StageEntered, ct);
        var tracked = await db.Set<Opportunity>().SingleAsync(x => x.Id == o.Id, ct);
        if (tracked.WonCustomerId is null) tracked.SetWonCustomer(cid);
        tracked.LinkActivation(newCase);
        await db.SaveChangesAsync(ct);
        if (createdNow) { _counts.Created++; _counts.Note("Attivazioni aperte"); }
    }

    private async Task SyncCaseAsync(DealInfo d, int? customerId, CancellationToken ct)
    {
        var key = $"ac-deal:{d.Id}";
        var existing = await db.Set<Case>().AsNoTracking().Where(c => c.SourceKey == key).Select(c => new { c.Id, c.SourceRemovedAt }).SingleOrDefaultAsync(ct);
        // Lost in AC: a case not yet in the Hub is not opened; one already there stays as it is (counted, to look at).
        if (d.Status == "2")
        {
            _counts.Note(existing is null ? "Pratiche perse in ActiveCampaign (non importate)" : "Pratiche perse in ActiveCampaign (lasciate come sono)");
            return;
        }
        var typeId = d.Kind == AcPipelineKind.ServicePlus ? CaseType.ServicePlusId : CaseType.TaxReturnId;
        var stagesOfType = _caseStages.Where(s => s.CaseTypeId == typeId).ToList();
        var hubStage = d.Status == "1" ? stagesOfType.LastOrDefault(s => s.IsFinal) : stagesOfType.FirstOrDefault(s => AcImportMap.SameStage(d.Stage, s.Name));
        if (hubStage is null) { _counts.Note($"Fase sconosciuta: {d.Pipeline} › {d.Stage}"); return; }
        if (existing is not null)
        {
            if (existing.SourceRemovedAt is not null)
            {
                (await db.Set<Case>().SingleAsync(c => c.Id == existing.Id, ct)).MarkSourcePresent();
                _counts.Updated++;
            }
            if (await cases.FollowSourceStageAsync(existing.Id, hubStage.Id, SourceName, d.StageEntered, ct)) _counts.Updated++;
            return;
        }
        if (customerId is not { } cid) { _counts.Note("Pratiche di contatti che non sono clienti della Piattaforma"); return; }
        if (d.Kind == AcPipelineKind.TaxReturn && d.TaxYear is null) { _counts.Note($"Anno non riconosciuto: {d.Pipeline}"); return; }
        var service = d.Kind == AcPipelineKind.ServicePlus ? (string.IsNullOrWhiteSpace(d.Title) ? "Servizio plus" : d.Title.Trim()) : "Dichiarazione dei redditi";
        var (_, createdNow) = await cases.ImportAsync(typeId, hubStage.Id, service, cid, d.Kind == AcPipelineKind.TaxReturn ? d.TaxYear : null,
            CaseSource.ActiveCampaign, key, d.Created, d.StageEntered, ct);
        if (createdNow) _counts.Created++;
    }

    // ---------------------------------------------------------------- notes

    private async Task SyncNotesAsync(DateTimeOffset? since, bool full, Dictionary<long, long> dealContacts, DateTimeOffset now, CancellationToken ct)
    {
        var seen = full ? new HashSet<long>() : null;
        var query = full ? "orders[id]=ASC" : "orders[cdate]=DESC";
        var pending = 0;
        DateTimeOffset? previous = null;
        await foreach (var n in PagesAsync("notes", "notes", query, ct))
        {
            _counts.Read++;
            if (L(n, "id") is not { } id) continue;
            var at = D(n, "cdate") ?? D(n, "mdate") ?? DateTimeOffset.UnixEpoch;
            if (!full)
            {
                // Newest first: stop at the first note older than the window. A list not in that order is left to the nightly run.
                if (previous is { } p && at > p.AddSeconds(1)) { _counts.Note("Note: ordine non rispettato, le nuove arrivano col giro notturno"); break; }
                previous = at;
                if (at < since) break;
            }
            seen?.Add(id);
            if (await SyncNoteAsync(n, id, at, dealContacts, now, ct) && ++pending >= SaveEvery)
            {
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                pending = 0;
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        if (seen is null) return;

        // Deleted in AC: kept in the Hub, out of sight (B.21).
        foreach (var x in await db.Set<CrmNote>().Where(x => x.AcNoteId != null && x.SourceRemovedAt == null).ToListAsync(ct))
            if (!seen.Contains(x.AcNoteId!.Value)) { x.MarkSourceRemoved(now); _counts.Removed++; }
        foreach (var x in await db.Set<CaseNote>().Where(x => x.AcNoteId != null && x.SourceRemovedAt == null).ToListAsync(ct))
            if (!seen.Contains(x.AcNoteId!.Value)) { x.MarkSourceRemoved(now); _counts.Removed++; }
        foreach (var x in await db.Set<CustomerNote>().Where(x => x.Source == NoteSource.ActiveCampaign && x.ExternalId != null && x.SourceRemovedAt == null).ToListAsync(ct))
            if (NoteIdOf(x.ExternalId) is { } nid && !seen.Contains(nid)) { x.MarkSourceRemoved(now); _counts.Removed++; }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>A note new or changed in AC, where the first import would put it (D-124). Returns whether something was written.</summary>
    private async Task<bool> SyncNoteAsync(JsonObject n, long id, DateTimeOffset at, Dictionary<long, long> dealContacts, DateTimeOffset now, CancellationToken ct)
    {
        var body = AcImportMap.NoteText(S(n, "note"));
        if (body.Length > CrmNote.MaxBodyLength) body = body[..CrmNote.MaxBodyLength];
        var reltype = S(n, "reltype");
        var relId = L(n, "relid") ?? 0;

        // Already in the Hub: the text follows AC.
        if (await db.Set<CrmNote>().SingleOrDefaultAsync(x => x.AcNoteId == id, ct) is { } crm) return Follow(crm.Body, body, b => crm.Edit(b, now), crm.SourceRemovedAt, crm.MarkSourcePresent);
        if (await db.Set<CaseNote>().SingleOrDefaultAsync(x => x.AcNoteId == id, ct) is { } cn) return Follow(cn.Body, body, b => cn.Edit(b, now), cn.SourceRemovedAt, cn.MarkSourcePresent);
        var key = $"ac-note:{id}";
        if (await db.Set<CustomerNote>().SingleOrDefaultAsync(x => x.Source == NoteSource.ActiveCampaign && x.ExternalId == key, ct) is { } cust)
            return Follow(cust.Body, body, b => cust.Edit(b, now), cust.SourceRemovedAt, cust.MarkSourcePresent);
        if (body.Length == 0) return false;

        var author = Staff(L(n, "userid") ?? L(n, "user"));
        long contactAcId;
        switch (reltype)
        {
            case "Deal":
                var opp = await db.Set<Opportunity>().AsNoTracking().Where(o => o.AcDealId == relId).Select(o => new { o.Id, o.ContactId }).SingleOrDefaultAsync(ct);
                if (opp is not null)
                {
                    db.Set<CrmNote>().Add(CrmNote.Imported(opp.ContactId, opp.Id, id, author, body, at));
                    _counts.Created++;
                    return true;
                }
                var caseId = await db.Set<Case>().AsNoTracking().Where(c => c.SourceKey == $"ac-deal:{relId}").Select(c => (long?)c.Id).SingleOrDefaultAsync(ct);
                if (caseId is { } cid)
                {
                    db.Set<CaseNote>().Add(CaseNote.Imported(cid, author, id, body, at));
                    _counts.Created++;
                    return true;
                }
                if (!dealContacts.TryGetValue(relId, out contactAcId))
                {
                    var deal = await GetAsync($"deals/{relId}", ct);
                    if (L(deal?["deal"] as JsonObject, "contact") is not { } c) { _counts.Note("Note di offerte non trovate"); return false; }
                    contactAcId = dealContacts[relId] = c;
                }
                break;
            case "Subscriber":
                contactAcId = relId;
                break;
            default:
                _counts.Note($"Note di tipo {reltype}");
                return false;
        }

        var contact = await db.Set<CrmContact>().AsNoTracking().Where(c => c.AcContactId == contactAcId).Select(c => new { c.Id, c.CustomerId }).FirstOrDefaultAsync(ct);
        if (contact is null) { _counts.Note("Note di contatti non presenti nel Hub"); return false; }
        if (contact.CustomerId is { } customerId)
        {
            // Customers' notes, and notes of deals not imported: in the customer's history (D-124).
            db.Set<CustomerNote>().Add(CustomerNote.Imported(customerId, author, key, body, at));
        }
        else if (reltype == "Subscriber") db.Set<CrmNote>().Add(CrmNote.Imported(contact.Id, null, id, author, body, at));
        else { _counts.Note("Note di offerte non importate, di contatti che non sono clienti"); return false; }
        _counts.Created++;
        return true;
    }

    private bool Follow(string current, string body, Action<string> edit, DateTimeOffset? removedAt, Action present)
    {
        var changed = false;
        if (removedAt is not null) { present(); changed = true; }
        if (body.Length > 0 && body != current) { edit(body); changed = true; }
        if (changed) _counts.Updated++;
        return changed;
    }

    // ---------------------------------------------------------------- API

    private async IAsyncEnumerable<JsonObject> PagesAsync(string resource, string key, string query, [EnumeratorCancellation] CancellationToken ct)
    {
        for (var offset = 0; ; offset += Page)
        {
            var json = await GetAsync($"{resource}?{(query.Length > 0 ? query + "&" : "")}limit={Page}&offset={offset}", ct);
            if (json?[key] is not JsonArray page || page.Count == 0) yield break;
            foreach (var item in page)
                if (item is JsonObject o) yield return o;
            if (page.Count < Page) yield break;
        }
    }

    private async Task<JsonNode?> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        _counts.Requests++;
        return await ac.GetAsync(pathAndQuery, ct);
    }

    /// <summary>
    /// AC reads the filter in the account's time zone. The local time is never later than the same instant in UTC west of Greenwich, so at worst
    /// the run reads a few hours more, never less.
    /// </summary>
    private string AcTime(DateTimeOffset at)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(importOptions.Value.AccountTimeZone);
        return TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static long? DealIdOf(string? sourceKey) =>
        sourceKey is not null && long.TryParse(sourceKey["ac-deal:".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static long? NoteIdOf(string? externalId) =>
        externalId is not null && externalId.StartsWith("ac-note:", StringComparison.Ordinal)
        && long.TryParse(externalId["ac-note:".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static string? S(JsonObject? o, string name) => o?[name] is JsonValue v ? v.ToString() is { Length: > 0 } s ? s : null : null;

    private static long? L(JsonObject? o, string name) =>
        long.TryParse(S(o, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static DateTimeOffset? D(JsonObject? o, string name) =>
        DateTimeOffset.TryParse(S(o, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var v) ? v.ToUniversalTime() : null;
}
