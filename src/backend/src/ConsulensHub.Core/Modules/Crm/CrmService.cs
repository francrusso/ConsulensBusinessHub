using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Automations;
using System.Diagnostics;
using System.Globalization;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Settings;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Crm;

/// <summary>
/// Sales (REQ-CRM-001…009, DATABASE_SCHEMA B.13): leads and opportunities with fixed stages, round-robin assignment (D-064), notes with
/// mentions, the inactivity rules (D-066), the link to the Platform customer with the same email, base statistics. Every change is
/// audited in the same transaction.
/// </summary>
public sealed class CrmService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, NotificationService notifications, CaseService cases,
    TimeProvider clock, AcOutbox acOutbox, Sync.SourceGuard guard)
{
    public const string EntityType = "Opportunity";
    internal const string RoundRobinKey = "Crm:RoundRobin:LastStaffUserId";
    internal const string WarnDaysKey = "Crm:Inactivity:WarnDays";
    internal const string CloseDaysKey = "Crm:Inactivity:CloseDays";
    public const int DefaultWarnDays = 30;
    public const int DefaultCloseDays = 90;
    /// <summary>Closed opportunities shown on the board: the last 30 days, the rest is in the list.</summary>
    private static readonly TimeSpan BoardClosedWindow = TimeSpan.FromDays(30);
    private static readonly TimeZoneInfo Office = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    // ---------------------------------------------------------------- creation

    /// <summary>
    /// A new opportunity (REQ-CRM-001, 003, 004). The contact is reused when the email exists; without an owner the round robin picks one.
    /// <paramref name="me"/> is null for the website form.
    /// </summary>
    public async Task<OpportunityDetail> CreateAsync(Guid? me, NewOpportunity input, CancellationToken ct)
    {
        var created = await OpenAsync(me, input, ct);
        await db.SaveChangesAsync(ct);
        await NotifyOwnerAsync(me, created, ct);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(created, ct);
    }

    internal async Task<Opportunity> OpenAsync(Guid? me, NewOpportunity input, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var email = CrmContact.NormalizeEmail(input.Email);
        var contact = await db.Set<CrmContact>().SingleOrDefaultAsync(c => c.Email == email, ct);
        if (contact is null)
        {
            contact = CrmContact.Create(email, input.FirstName, input.LastName, input.Phone, now);
            contact.LinkCustomer(await CustomerOfEmailAsync(email, ct), now);
            db.Set<CrmContact>().Add(contact);
            await db.SaveChangesAsync(ct); // the contact id is needed by the opportunity
        }
        else contact.Complete(input.FirstName, input.LastName, input.Phone, now);
        if (input.MarketingConsent is { } consent) contact.SetConsent(consent, input.ConsentSource, now);

        var owner = input.OwnerStaffUserId;
        if (owner is { } chosen) await RequireActiveStaffAsync(chosen, ct);
        else owner = await NextOwnerAsync(ct);

        var o = Opportunity.Open(contact, input.TaxRegime, input.Source, input.Value, me, now);
        o.Assign(owner);
        db.Set<Opportunity>().Add(o);
        db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Created, null, StageLabel(OpportunityStage.ToContact), me, ChannelLabel(input.Source.Channel), now));
        if (owner is { } assigned)
            db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Assigned, null, await NameOfAsync(assigned, ct), me,
                input.OwnerStaffUserId is null ? "Assegnazione a turno" : null, now));
        audit.Record(me, "opportunity.created", EntityType, $"{email}:{now.UtcTicks}", after: o.AuditView());
        db.RaiseLater(AutomationEventKinds.LeadCreated, AutomationSubject.Opportunity, () => o.Id, contact.CustomerId, contact.Id == 0 ? null : contact.Id,
            new Dictionary<string, object?>
            {
                ["channel"] = input.Source.Channel.ToString(), ["campaign"] = input.Source.Campaign, ["taxRegime"] = input.TaxRegime?.ToString(),
                ["email"] = email, ["marketingConsent"] = contact.MarketingConsent,
            }, now, () => contact.Id);
        // The lead reaches ActiveCampaign too (REQ-AUT-007): contact data only, no list or automation.
        if (acOutbox.IsConfigured && acOutbox.Options.SyncLeads)
            acOutbox.Upsert(email, contact.FirstName, contact.LastName, contact.Phone, false, null);
        await db.SaveChangesAsync(ct); // the note needs the opportunity id
        if (!string.IsNullOrWhiteSpace(input.Note))
            db.Set<CrmNote>().Add(CrmNote.Create(contact.Id, o.Id, me, input.Note, me is null ? CrmNoteSource.WebsiteForm : CrmNoteSource.Hub, now));
        return o;
    }

    /// <summary>The next available salesperson after the last one assigned (D-064); null when nobody is available.</summary>
    internal async Task<Guid?> NextOwnerAsync(CancellationToken ct)
    {
        var today = Today();
        var reps = await (from r in db.Set<CrmSalesRep>()
                          join s in db.StaffUsers on r.StaffUserId equals s.Id
                          where r.IsActive && s.IsActive && s.LeftAt == null
                          orderby r.SortOrder
                          select r).ToListAsync(ct);
        var available = reps.Where(r => !r.IsAwayOn(today)).Select(r => r.StaffUserId).ToList();
        if (available.Count == 0) return null;
        var setting = await db.Set<AppSetting>().SingleOrDefaultAsync(s => s.Key == RoundRobinKey, ct);
        var lastIndex = setting is not null && Guid.TryParse(setting.Value, out var last) ? reps.FindIndex(r => r.StaffUserId == last) : -1;
        // The first available after the last one in the configured order, wrapping around.
        var next = reps.Skip(lastIndex + 1).Concat(reps.Take(lastIndex + 1)).Select(r => r.StaffUserId).First(available.Contains);
        var now = clock.GetUtcNow();
        if (setting is null) db.Set<AppSetting>().Add(AppSetting.Create(RoundRobinKey, next.ToString(), null, now));
        else setting.Set(next.ToString(), null, now);
        return next;
    }

    // ---------------------------------------------------------------- reading

    public async Task<OpportunityBoard> BoardAsync(Guid me, OpportunityQuery f, CancellationToken ct)
    {
        var since = clock.GetUtcNow() - BoardClosedWindow;
        var q = Filtered(me, f with { Stages = null }).Where(o => o.ClosedAt == null || o.ClosedAt >= since);
        var rows = await q.OrderByDescending(o => o.LastActivityAt).Take(2000).ToListAsync(ct);
        var items = await SummariesAsync(rows, ct);
        var columns = Enum.GetValues<OpportunityStage>().Select(stage =>
        {
            var inStage = items.Where(i => i.Stage == stage).ToList();
            return new OpportunityColumn(stage, inStage.Take(200).ToList(), inStage.Count);
        }).ToList();
        return new OpportunityBoard(columns);
    }

    public async Task<OpportunityPage> ListAsync(Guid me, OpportunityQuery f, string? cursor, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, 200);
        var offset = int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var rows = await Filtered(me, f).OrderByDescending(x => x.OpenedAt).ThenByDescending(x => x.Id).Skip(offset).Take(take + 1).ToListAsync(ct);
        var items = await SummariesAsync(rows.Take(take).ToList(), ct);
        return new OpportunityPage(items, rows.Count > take ? (offset + take).ToString(CultureInfo.InvariantCulture) : null);
    }

    /// <summary>Detail; when the contact is a customer, opening it goes in the access log like the customer page (SECURITY §13.2).</summary>
    public async Task<OpportunityDetail> GetAsync(Guid me, long id, CancellationToken ct)
    {
        var o = await db.Set<Opportunity>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw HubException.NotFound("Opportunità");
        var detail = await DetailAsync(o, ct);
        if (detail.Contact.CustomerId is { } customerId)
        {
            db.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), me, customerId, EntityType, Activity.Current?.TraceId.ToString(), id.ToString(CultureInfo.InvariantCulture)));
            await db.SaveChangesAsync(ct);
        }
        return detail;
    }

    public async Task<OpportunityEventPage> EventsAsync(long id, string? cursor, int limit, CancellationToken ct)
    {
        if (!await db.Set<Opportunity>().AnyAsync(o => o.Id == id, ct)) throw HubException.NotFound("Opportunità");
        var take = Math.Clamp(limit, 1, 200);
        var q = db.Set<OpportunityEvent>().AsNoTracking().Where(e => e.OpportunityId == id);
        if (long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var before)) q = q.Where(e => e.Id < before);
        var rows = await q.OrderByDescending(e => e.Id).Take(take + 1).ToListAsync(ct);
        var people = await PeopleAsync(rows.Where(r => r.StaffUserId is not null).Select(r => r.StaffUserId!.Value), ct);
        var items = rows.Take(take).Select(e => new OpportunityEventView(e.Id, e.At, e.Kind, e.FromValue, e.ToValue,
            e.StaffUserId is { } s ? people.GetValueOrDefault(s) : null, e.Detail)).ToList();
        return new OpportunityEventPage(items, rows.Count > take ? items[^1].Id.ToString(CultureInfo.InvariantCulture) : null);
    }

    // ---------------------------------------------------------------- changes

    public async Task<OpportunityDetail> UpdateAsync(Guid me, long id, int? expectedVersion, OpportunityChange change, CancellationToken ct)
    {
        var o = await db.Set<Opportunity>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw HubException.NotFound("Opportunità");
        VersionCheck.Ensure(o, expectedVersion);
        guard.EnsureEditable(o.AcDealId != null, false);
        var before = o.AuditView();
        var now = clock.GetUtcNow();
        if (change.TaxRegime is not null || change.ClearTaxRegime || change.Value is not null || change.ClearValue || change.Source is not null)
            o.SetDetails(change.ClearTaxRegime ? null : change.TaxRegime ?? o.TaxRegime, change.ClearValue ? null : change.Value ?? o.Value, change.Source);
        if (change.ChangeOwner && change.OwnerStaffUserId != o.OwnerStaffUserId)
        {
            if (change.OwnerStaffUserId is { } owner) await RequireActiveStaffAsync(owner, ct);
            var from = o.OwnerStaffUserId is { } a ? await NameOfAsync(a, ct) : null;
            o.Assign(change.OwnerStaffUserId);
            db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Assigned, from,
                change.OwnerStaffUserId is { } b ? await NameOfAsync(b, ct) : "Nessuno", me, null, now));
            await NotifyOwnerAsync(me, o, ct);
        }
        if (change.Stage is { } stage && (stage != o.Stage || stage == OpportunityStage.Lost && change.LostReason != o.LostReason))
        {
            if (change.WonCustomerId is { } customerId && !await platform.Customers.AnyAsync(c => c.CustomerId == customerId, ct))
                throw HubException.Validation("Cliente non trovato.");
            // D-162: the activation goes to the board of the regime, so a sale is won only with one.
            if (stage == OpportunityStage.Won && CaseType.ActivationFor(o.TaxRegime) is null)
                throw HubException.Validation("Indica il regime (forfettario, semplificato o ordinario) prima di segnare la vendita come vinta.");
            var fromStage = o.Stage;
            var wonCustomer = stage == OpportunityStage.Won
                ? change.WonCustomerId ?? (await db.Set<CrmContact>().Where(c => c.Id == o.ContactId).Select(c => c.CustomerId).SingleAsync(ct))
                : null;
            o.MoveTo(stage, change.LostReason, change.LostNote, wonCustomer, null, now);
            var kind = stage switch
            {
                OpportunityStage.Won => OpportunityEventKind.Won,
                OpportunityStage.Lost => OpportunityEventKind.Lost,
                _ when fromStage is OpportunityStage.Won or OpportunityStage.Lost => OpportunityEventKind.Reopened,
                _ => OpportunityEventKind.StageChanged,
            };
            db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, kind, StageLabel(fromStage), StageLabel(stage), me,
                stage == OpportunityStage.Lost ? LostReasonLabel(change.LostReason!.Value) + (o.LostNote is { } n ? $": {n}" : "") : null, now));
            await RaiseStageChangedAsync(o, fromStage, now, ct);
        }
        audit.Record(me, "opportunity.updated", EntityType, o.Id, before, o.AuditView());
        await db.SaveChangesAsync(ct);
        await OpenActivationAsync(me, o, ct);
        return await DetailAsync(o, ct);
    }

    public async Task<CrmContactView> UpdateContactAsync(Guid me, long id, int? expectedVersion, string? firstName, string? lastName, string? phone,
        bool? marketingConsent, string? consentSource, CancellationToken ct)
    {
        var c = await db.Set<CrmContact>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw HubException.NotFound("Contatto");
        VersionCheck.Ensure(c, expectedVersion);
        // Name and phone come from AC while it is aligned; the consent to the Hub's marketing stays the Hub's.
        if (CrmContact.Clean(firstName ?? c.FirstName, 100) != c.FirstName || CrmContact.Clean(lastName ?? c.LastName, 100) != c.LastName
            || CrmContact.Clean(phone ?? c.Phone, 40) != c.Phone)
            guard.EnsureEditable(c.AcContactId != null, false);
        var before = c.AuditView();
        var now = clock.GetUtcNow();
        c.Update(firstName ?? c.FirstName, lastName ?? c.LastName, phone ?? c.Phone, now);
        if (marketingConsent is { } consent) c.SetConsent(consent, consentSource ?? "Registrato a mano nel Hub", now);
        audit.Record(me, "crm_contact.updated", "CrmContact", c.Id, before, c.AuditView());
        await db.SaveChangesAsync(ct);
        return await ContactViewAsync(c, ct);
    }

    // ---------------------------------------------------------------- notes

    public async Task<IReadOnlyList<CrmNoteView>> NotesAsync(long contactId, CancellationToken ct)
    {
        if (!await db.Set<CrmContact>().AnyAsync(c => c.Id == contactId, ct)) throw HubException.NotFound("Contatto");
        var notes = await db.Set<CrmNote>().AsNoTracking().Include(n => n.Mentions).Where(n => n.ContactId == contactId && n.DeletedAt == null)
            .OrderByDescending(n => n.CreatedAt).Take(500).ToListAsync(ct);
        var people = await PeopleAsync(notes.Where(n => n.AuthorStaffUserId is not null).Select(n => n.AuthorStaffUserId!.Value)
            .Concat(notes.SelectMany(n => n.Mentions.Select(m => m.StaffUserId))), ct);
        return notes.Select(n => NoteView(n, people)).ToList();
    }

    /// <summary>A note is activity (D-066): it restarts the inactivity clock of its opportunity, or of all the open ones of the contact.</summary>
    public async Task<CrmNoteView> AddNoteAsync(Guid me, long contactId, long? opportunityId, string body, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        if (!await db.Set<CrmContact>().AnyAsync(c => c.Id == contactId, ct)) throw HubException.NotFound("Contatto");
        if (opportunityId is { } oid && !await db.Set<Opportunity>().AnyAsync(o => o.Id == oid && o.ContactId == contactId, ct))
            throw HubException.Validation("L'opportunità non è di questo contatto.");
        var now = clock.GetUtcNow();
        var note = CrmNote.Create(contactId, opportunityId, me, body, CrmNoteSource.Hub, now);
        db.Set<CrmNote>().Add(note);
        var added = note.SetMentions(await ValidMentionsAsync(me, mentions, ct));
        foreach (var o in await db.Set<Opportunity>().Where(o => o.ContactId == contactId && (opportunityId == null ? o.ClosedAt == null : o.Id == opportunityId)).ToListAsync(ct))
            o.Touched(now);
        audit.Record(me, "crm_note.created", "CrmNote", note.Id, after: note.AuditView());
        await NotifyMentionedAsync(me, note, added, ct);
        await db.SaveChangesAsync(ct);
        return NoteView(note, await PeopleAsync(note.Mentions.Select(m => m.StaffUserId).Append(me), ct));
    }

    public async Task<CrmNoteView> EditNoteAsync(Guid me, Guid noteId, int? expectedVersion, string body, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var note = await LoadNoteAsync(noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.AcNoteId != null, false);
        await RequireAuthorOrSuperAdminAsync(me, note, ct);
        var before = note.AuditView();
        note.Edit(body, clock.GetUtcNow());
        var added = mentions is null ? [] : note.SetMentions(await ValidMentionsAsync(me, mentions, ct));
        audit.Record(me, "crm_note.edited", "CrmNote", note.Id, before, note.AuditView());
        await NotifyMentionedAsync(me, note, added, ct);
        await db.SaveChangesAsync(ct);
        return NoteView(note, await PeopleAsync(note.Mentions.Select(m => m.StaffUserId).Concat(note.AuthorStaffUserId is { } a ? [a] : []), ct));
    }

    public async Task DeleteNoteAsync(Guid me, Guid noteId, int? expectedVersion, CancellationToken ct)
    {
        var note = await LoadNoteAsync(noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.AcNoteId != null, false);
        await RequireAuthorOrSuperAdminAsync(me, note, ct);
        var before = note.AuditView();
        note.Delete(clock.GetUtcNow());
        audit.Record(me, "crm_note.deleted", "CrmNote", note.Id, before, note.AuditView());
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- configuration and statistics

    public async Task<IReadOnlyList<SalesRepView>> SalesRepsAsync(CancellationToken ct)
    {
        var today = Today();
        var rows = await (from r in db.Set<CrmSalesRep>().AsNoTracking()
                          join s in db.StaffUsers.AsNoTracking() on r.StaffUserId equals s.Id
                          orderby r.SortOrder
                          select new { r, s.DisplayName, s.IsActive, s.LeftAt }).ToListAsync(ct);
        return rows.Select(x => new SalesRepView(x.r.StaffUserId, x.DisplayName, x.r.IsActive, x.r.AwayFrom, x.r.AwayTo, x.r.SortOrder,
            x.r.IsActive && x.IsActive && x.LeftAt == null && !x.r.IsAwayOn(today))).ToList();
    }

    /// <summary>Replaces the list of salespeople in the order of the round robin (Super Administrator, D-064).</summary>
    public async Task<IReadOnlyList<SalesRepView>> SetSalesRepsAsync(Guid me, IReadOnlyList<SalesRepInput> input, CancellationToken ct)
    {
        await RequireSuperAdminAsync(me, ct);
        if (input.Count > 50) throw HubException.Validation("Al massimo 50 commerciali.");
        if (input.Select(i => i.StaffUserId).Distinct().Count() != input.Count) throw HubException.Validation("Una persona compare due volte.");
        var ids = input.Select(i => i.StaffUserId).ToList();
        if (await db.StaffUsers.CountAsync(s => ids.Contains(s.Id), ct) != ids.Count) throw HubException.Validation("Una delle persone non esiste.");
        var current = await db.Set<CrmSalesRep>().ToListAsync(ct);
        var before = current.OrderBy(r => r.SortOrder).Select(r => new { r.StaffUserId, r.IsActive, r.AwayFrom, r.AwayTo }).ToList();
        db.Set<CrmSalesRep>().RemoveRange(current);
        await db.SaveChangesAsync(ct);
        db.Set<CrmSalesRep>().AddRange(input.Select((i, n) => CrmSalesRep.Create(i.StaffUserId, i.IsActive, i.AwayFrom, i.AwayTo, n + 1)));
        audit.Record(me, "crm.sales_reps_set", "CrmSalesReps", "all", before, input);
        await db.SaveChangesAsync(ct);
        return await SalesRepsAsync(ct);
    }

    /// <summary>Base statistics (REQ-CRM-009): new leads by source, campaign and owner; won and lost by owner, lost by reason.</summary>
    public async Task<CrmStats> StatsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber > 366) throw HubException.Validation("Periodo non valido (al massimo un anno).");
        var start = Start(from);
        var end = Start(to.AddDays(1));
        var opened = await db.Set<Opportunity>().AsNoTracking().Where(o => o.OpenedAt >= start && o.OpenedAt < end && o.SourceChannel != LeadChannel.ActiveCampaign)
            .Select(o => new { o.SourceChannel, o.SourceCampaign, o.OwnerStaffUserId }).ToListAsync(ct);
        var closed = await db.Set<Opportunity>().AsNoTracking().Where(o => o.ClosedAt >= start && o.ClosedAt < end)
            .Select(o => new { o.Stage, o.OwnerStaffUserId, o.LostReason }).ToListAsync(ct);
        var people = await PeopleAsync(opened.Select(o => o.OwnerStaffUserId).Concat(closed.Select(c => c.OwnerStaffUserId)).Where(x => x is not null).Select(x => x!.Value), ct);
        string Owner(Guid? id) => id is { } g ? people.GetValueOrDefault(g)?.Name ?? "—" : "Non assegnate";
        static List<CountBy> Count<T>(IEnumerable<T> rows, Func<T, string> key, Func<T, string> label) =>
            rows.GroupBy(key).Select(g => new CountBy(g.Key, label(g.First()), g.Count())).OrderByDescending(c => c.Count).ToList();
        return new CrmStats(from, to, opened.Count,
            Count(opened, o => o.SourceChannel.ToString(), o => ChannelLabel(o.SourceChannel)),
            Count(opened.Where(o => o.SourceCampaign is not null), o => o.SourceCampaign!, o => o.SourceCampaign!).Take(20).ToList(),
            Count(opened, o => o.OwnerStaffUserId?.ToString() ?? "none", o => Owner(o.OwnerStaffUserId)),
            Count(closed.Where(c => c.Stage == OpportunityStage.Won), c => c.OwnerStaffUserId?.ToString() ?? "none", c => Owner(c.OwnerStaffUserId)),
            Count(closed.Where(c => c.Stage == OpportunityStage.Lost), c => c.OwnerStaffUserId?.ToString() ?? "none", c => Owner(c.OwnerStaffUserId)),
            Count(closed.Where(c => c.Stage == OpportunityStage.Lost && c.LostReason is not null), c => c.LostReason!.Value.ToString(), c => LostReasonLabel(c.LostReason!.Value)));
    }

    // ---------------------------------------------------------------- background (Worker)

    /// <summary>D-066: a warning to the owner after 30 days without activity, closing as "lost – no answer" after 90. Returns (warned, closed).</summary>
    public async Task<(int Warned, int Closed)> ApplyInactivityAsync(CancellationToken ct)
    {
        var (warnDays, closeDays) = await InactivityDaysAsync(ct);
        var acAligned = guard.Manages(Sync.SyncSystems.ActiveCampaign);
        var now = clock.GetUtcNow();
        var closeBefore = now.AddDays(-closeDays);
        var warnBefore = now.AddDays(-warnDays);
        var stale = await db.Set<Opportunity>().Include(o => o.Contact)
            .Where(o => (o.Stage == OpportunityStage.ToContact || o.Stage == OpportunityStage.InContact) && o.LastActivityAt < warnBefore)
            // Sales that follow ActiveCampaign close there (D-159).
            .Where(o => o.AcDealId == null || !acAligned)
            .OrderBy(o => o.LastActivityAt).Take(500).ToListAsync(ct);
        int warned = 0, closed = 0;
        foreach (var o in stale)
        {
            if (o.LastActivityAt < closeBefore)
            {
                var before = o.AuditView();
                var from = o.Stage;
                o.MoveTo(OpportunityStage.Lost, LostReason.NoAnswer, $"Chiusa automaticamente dopo {closeDays} giorni senza attività", null, null, now);
                db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.AutoClosed, StageLabel(from), StageLabel(OpportunityStage.Lost), null,
                    $"Nessuna attività da {closeDays} giorni (D-066)", now));
                audit.Record(null, "opportunity.auto_closed", EntityType, o.Id, before, o.AuditView());
                await RaiseStageChangedAsync(o, from, now, ct);
                closed++;
            }
            else if (o.InactivityWarnedAt is null)
            {
                o.Warned(now);
                db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.InactivityWarning, null, null, null,
                    $"Nessuna attività da {warnDays} giorni", now));
                if (o.OwnerStaffUserId is { } owner)
                    await notifications.NotifyAsync(owner, NotificationKind.LeadInactive, $"{o.Number} · {o.Contact?.DisplayName} senza attività da {warnDays} giorni",
                        $"Senza nuove attività sarà chiusa come persa dopo {closeDays} giorni.", $"/vendite/{o.Id}", o.Contact?.CustomerId, null,
                        $"lead-inactive:{o.Id}:{o.LastActivityAt.UtcTicks}", ct);
                warned++;
            }
        }
        await db.SaveChangesAsync(ct);
        return (warned, closed);
    }

    /// <summary>Contacts whose email is now (or no longer) a Platform customer (REQ-CRM-007). Returns how many changed.</summary>
    public async Task<int> MatchCustomersAsync(CancellationToken ct)
    {
        var contacts = await db.Set<CrmContact>().ToListAsync(ct);
        if (contacts.Count == 0) return 0;
        var customers = (await platform.Customers.AsNoTracking().Select(c => new { c.CustomerId, c.Email }).ToListAsync(ct))
            .Where(c => !string.IsNullOrWhiteSpace(c.Email))
            .GroupBy(c => c.Email.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Min(c => c.CustomerId));
        var now = clock.GetUtcNow();
        var changed = 0;
        foreach (var c in contacts)
        {
            int? match = customers.TryGetValue(c.Email, out var id) ? id : null;
            if (match == c.CustomerId) continue;
            c.LinkCustomer(match, now);
            changed++;
        }
        await db.SaveChangesAsync(ct);
        // Sales won before the person became a customer: now the activation can start (REQ-ATV-002).
        var waiting = await (from o in db.Set<Opportunity>()
                             join c in db.Set<CrmContact>() on o.ContactId equals c.Id
                             // Imported sales get their activation from the import itself, at the stage they had in AC (D-124).
                             where o.Stage == OpportunityStage.Won && o.ActivationCaseId == null && c.CustomerId != null && o.AcDealId == null
                                   && (o.TaxRegime == TaxRegime.Forfettario || o.TaxRegime == TaxRegime.Semplificato || o.TaxRegime == TaxRegime.Ordinario)
                             select o).Take(200).ToListAsync(ct);
        foreach (var o in waiting) await OpenActivationAsync(null, o, ct);
        return changed;
    }

    /// <summary>
    /// A subscription bought with the email of an open sale (REQ-CRM-006, D-129): the most recent open opportunity of that contact is won, with the
    /// order and the customer, and its activation starts. Nothing happens without an open sale. Returns the opportunity won, if any.
    /// </summary>
    internal async Task<long?> WinFromPurchaseAsync(string email, int? customerId, long? orderId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var acAligned = guard.Manages(Sync.SyncSystems.ActiveCampaign);
        var o = await (from x in db.Set<Opportunity>()
                       join c in db.Set<CrmContact>() on x.ContactId equals c.Id
                       where c.Email == email && (x.Stage == OpportunityStage.ToContact || x.Stage == OpportunityStage.InContact)
                             && (x.AcDealId == null || !acAligned)
                       orderby x.OpenedAt descending
                       select x).FirstOrDefaultAsync(ct);
        if (o is null) return null;
        var before = o.AuditView();
        var from = o.Stage;
        var now = clock.GetUtcNow();
        o.MoveTo(OpportunityStage.Won, null, null, customerId, orderId is { } id && id <= int.MaxValue ? (int)id : null, now);
        db.Set<OpportunityEvent>().Add(OpportunityEvent.For(o, OpportunityEventKind.Won, StageLabel(from), StageLabel(OpportunityStage.Won), null,
            orderId is { } n ? $"Abbonamento acquistato (ordine WooCommerce {n})" : "Abbonamento acquistato", now));
        audit.Record(null, "opportunity.won_by_purchase", EntityType, o.Id, before, o.AuditView());
        await RaiseStageChangedAsync(o, from, now, ct);
        await db.SaveChangesAsync(ct);
        await OpenActivationAsync(null, o, ct);
        return o.Id;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Automations can start from a change of stage (REQ-AUT-003): from, to, regime and the reason of a loss.</summary>
    private async Task RaiseStageChangedAsync(Opportunity o, OpportunityStage from, DateTimeOffset now, CancellationToken ct)
    {
        var contact = await db.Set<CrmContact>().Where(c => c.Id == o.ContactId).Select(c => new { c.CustomerId, c.Email }).SingleAsync(ct);
        db.Raise(AutomationEventKinds.OpportunityStageChanged, AutomationSubject.Opportunity, o.Id, o.WonCustomerId ?? contact.CustomerId, o.ContactId,
            new Dictionary<string, object?>
            {
                ["from"] = from.ToString(), ["to"] = o.Stage.ToString(), ["lostReason"] = o.LostReason?.ToString(), ["taxRegime"] = o.TaxRegime?.ToString(),
                ["channel"] = o.SourceChannel.ToString(), ["campaign"] = o.SourceCampaign, ["email"] = contact.Email,
            }, now);
    }

    /// <summary>A won sale with a customer opens its activation once (REQ-ATV-002); without a customer it waits for the email match.</summary>
    private async Task OpenActivationAsync(Guid? me, Opportunity o, CancellationToken ct)
    {
        if (o.Stage != OpportunityStage.Won || o.ActivationCaseId is not null) return;
        // Won by a purchase without a regime (D-162): the activation opens when the regime is set.
        if (CaseType.ActivationFor(o.TaxRegime) is not { } typeId) return;
        var customerId = o.WonCustomerId ?? await db.Set<CrmContact>().Where(c => c.Id == o.ContactId).Select(c => c.CustomerId).SingleAsync(ct);
        if (customerId is not { } id) return;
        var caseId = await cases.OpenActivationAsync(id, o.Id, typeId, me, ct);
        if (o.WonCustomerId is null) o.SetWonCustomer(id);
        o.LinkActivation(caseId);
        audit.Record(me, "opportunity.activation_opened", EntityType, o.Id, after: new { CaseId = caseId, CustomerId = id });
        await db.SaveChangesAsync(ct);
    }

    private IQueryable<Opportunity> Filtered(Guid me, OpportunityQuery f)
    {
        var q = db.Set<Opportunity>().AsNoTracking().Include(o => o.Contact).AsQueryable();
        q = f.Owner switch
        {
            OwnerFilter.Me => q.Where(o => o.OwnerStaffUserId == me),
            OwnerFilter.Person => q.Where(o => o.OwnerStaffUserId == f.PersonId),
            OwnerFilter.Unassigned => q.Where(o => o.OwnerStaffUserId == null),
            _ => q,
        };
        if (f.Stages is { Count: > 0 } stages) q = q.Where(o => stages.Contains(o.Stage));
        if (f.Regime is { } regime) q = q.Where(o => o.TaxRegime == regime);
        if (f.Channel is { } channel) q = q.Where(o => o.SourceChannel == channel);
        if (!string.IsNullOrWhiteSpace(f.Campaign)) q = q.Where(o => o.SourceCampaign == f.Campaign);
        if (f.OpenedFrom is { } from) { var start = Start(from); q = q.Where(o => o.OpenedAt >= start); }
        if (f.OpenedTo is { } to) { var end = Start(to.AddDays(1)); q = q.Where(o => o.OpenedAt < end); }
        if (!string.IsNullOrWhiteSpace(f.Text))
        {
            var text = f.Text.Trim().ToLowerInvariant();
            var number = text.StartsWith("op-", StringComparison.Ordinal) && long.TryParse(text[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (long?)null;
            q = q.Where(o => o.Id == number || o.Contact!.Email.Contains(text) || (o.Contact.FirstName + " " + o.Contact.LastName).ToLower().Contains(text)
                             || (o.Contact.Phone != null && o.Contact.Phone.Contains(text)));
        }
        return q;
    }

    internal async Task<List<OpportunitySummary>> SummariesAsync(IReadOnlyList<Opportunity> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var contactIds = rows.Select(r => r.ContactId).Distinct().ToList();
        var contacts = await db.Set<CrmContact>().AsNoTracking().Where(c => contactIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var people = await PeopleAsync(rows.Where(r => r.OwnerStaffUserId is not null).Select(r => r.OwnerStaffUserId!.Value), ct);
        var now = clock.GetUtcNow();
        return rows.Select(o =>
        {
            var c = contacts[o.ContactId];
            return new OpportunitySummary(o.Id, o.Number, new CrmContactRef(c.Id, c.DisplayName, c.Email, c.Phone, c.CustomerId), o.Stage, o.LostReason, o.LostNote,
                o.TaxRegime, new LeadSourceView(o.SourceChannel, o.SourceCampaign, o.SourceAdSet, o.SourceAd, o.SourceForm),
                o.OwnerStaffUserId is { } a ? people.GetValueOrDefault(a) : null, o.Value, o.OpenedAt, o.StageEnteredAt, o.LastActivityAt,
                o.IsOpen ? Math.Max(0, (int)(now - o.LastActivityAt).TotalDays) : 0, o.ClosedAt, o.WonCustomerId, o.ActivationCaseId, o.Version)
            { ManagedBy = guard.ManagedBy(o.AcDealId != null, false) };
        }).ToList();
    }

    private async Task<OpportunityDetail> DetailAsync(Opportunity o, CancellationToken ct)
    {
        var summary = (await SummariesAsync([o], ct))[0];
        var contact = await db.Set<CrmContact>().AsNoTracking().SingleAsync(c => c.Id == o.ContactId, ct);
        var others = await db.Set<Opportunity>().AsNoTracking().Where(x => x.ContactId == o.ContactId && x.Id != o.Id).OrderByDescending(x => x.OpenedAt).Take(50).ToListAsync(ct);
        var createdBy = o.CreatedByStaffUserId is { } by ? (await PeopleAsync([by], ct)).GetValueOrDefault(by) : null;
        return new OpportunityDetail(summary, await ContactViewAsync(contact, ct), await SummariesAsync(others, ct), createdBy);
    }

    private async Task<CrmContactView> ContactViewAsync(CrmContact c, CancellationToken ct)
    {
        string? customerName = null;
        if (c.CustomerId is { } id && await platform.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.CustomerId == id, ct) is { } customer)
            customerName = !string.IsNullOrWhiteSpace(customer.BusinessName) ? customer.BusinessName : $"{customer.FirstName} {customer.LastName}".Trim();
        return new CrmContactView(c.Id, c.Email, c.FirstName, c.LastName, c.Phone, c.CustomerId, customerName, c.MarketingConsent, c.MarketingConsentAt,
            c.MarketingConsentSource, c.UnsubscribedAt, c.CreatedAt, c.Version) { ManagedBy = guard.ManagedBy(c.AcContactId != null, false) };
    }

    private async Task<int?> CustomerOfEmailAsync(string email, CancellationToken ct) =>
        await platform.Customers.AsNoTracking().Where(c => c.Email == email).OrderBy(c => c.CustomerId).Select(c => (int?)c.CustomerId).FirstOrDefaultAsync(ct);

    private async Task NotifyOwnerAsync(Guid? me, Opportunity o, CancellationToken ct)
    {
        if (o.OwnerStaffUserId is not { } owner || owner == me) return;
        var contact = o.Contact ?? await db.Set<CrmContact>().AsNoTracking().SingleAsync(c => c.Id == o.ContactId, ct);
        await notifications.NotifyAsync(owner, NotificationKind.LeadAssigned, $"Nuovo lead assegnato: {contact.DisplayName}",
            $"{o.Number} · {ChannelLabel(o.SourceChannel)}{(o.SourceCampaign is { } c ? $" · {c}" : "")}", $"/vendite/{o.Id}", contact.CustomerId, me,
            $"lead-assigned:{o.Id}:{owner}", ct);
    }

    private async Task NotifyMentionedAsync(Guid me, CrmNote note, IReadOnlyList<Guid> mentioned, CancellationToken ct)
    {
        if (mentioned.Count == 0) return;
        var author = await NameOfAsync(me, ct) ?? "Una persona del personale";
        var link = note.OpportunityId is { } oid ? $"/vendite/{oid}"
            : await db.Set<Opportunity>().Where(o => o.ContactId == note.ContactId).OrderByDescending(o => o.OpenedAt).Select(o => (long?)o.Id).FirstOrDefaultAsync(ct) is { } last
                ? $"/vendite/{last}" : "/vendite";
        foreach (var person in mentioned)
            await notifications.NotifyAsync(person, NotificationKind.Mention, $"{author} ti ha menzionato in una nota di vendita", note.Body, link, null, me,
                $"crm-mention:{note.Id}:{person}", ct);
    }

    private async Task<(int Warn, int Close)> InactivityDaysAsync(CancellationToken ct)
    {
        var settings = await db.Set<AppSetting>().AsNoTracking().Where(s => s.Key == WarnDaysKey || s.Key == CloseDaysKey).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        int Read(string key, int fallback) => settings.TryGetValue(key, out var v) && int.TryParse(v, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : fallback;
        return (Read(WarnDaysKey, DefaultWarnDays), Read(CloseDaysKey, DefaultCloseDays));
    }

    private async Task<Dictionary<Guid, PersonView>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.StaffUsers.AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new PersonView(s.Id, s.DisplayName), ct);
    }

    private async Task<string?> NameOfAsync(Guid id, CancellationToken ct) =>
        await db.StaffUsers.AsNoTracking().Where(s => s.Id == id).Select(s => s.DisplayName).SingleOrDefaultAsync(ct);

    private async Task<CrmNote> LoadNoteAsync(Guid id, CancellationToken ct) =>
        await db.Set<CrmNote>().Include(n => n.Mentions).SingleOrDefaultAsync(n => n.Id == id && n.DeletedAt == null, ct) ?? throw HubException.NotFound("Nota");

    private async Task RequireActiveStaffAsync(Guid id, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == id && s.IsActive && s.LeftAt == null, ct))
            throw HubException.Validation("Il commerciale deve essere una persona attiva del personale.");
    }

    private async Task RequireSuperAdminAsync(Guid me, CancellationToken ct)
    {
        if (!await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct))
            throw HubException.Forbidden("Solo un Super Amministratore configura i commerciali.");
    }

    private async Task RequireAuthorOrSuperAdminAsync(Guid me, CrmNote note, CancellationToken ct)
    {
        if (note.AuthorStaffUserId == me || await db.StaffUsers.AnyAsync(s => s.Id == me && s.IsActive && s.IsSuperAdmin, ct)) return;
        throw HubException.Forbidden("Solo l'autore o un Super Amministratore può modificare o cancellare la nota.");
    }

    private async Task<IReadOnlySet<Guid>> ValidMentionsAsync(Guid me, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var ids = (mentions ?? []).Where(id => id != me).ToHashSet();
        if (ids.Count == 0) return ids;
        if (ids.Count > 20) throw HubException.Validation("Si possono menzionare al massimo 20 persone in una nota.");
        var active = await db.StaffUsers.Where(s => ids.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        if (active.Count != ids.Count) throw HubException.Validation("Si possono menzionare solo persone attive del personale.");
        return ids;
    }

    private CrmNoteView NoteView(CrmNote n, IReadOnlyDictionary<Guid, PersonView> people) =>
        new(n.Id, n.ContactId, n.OpportunityId, n.Body, n.AuthorStaffUserId is { } a ? people.GetValueOrDefault(a) : null, n.Source,
            n.Mentions.Select(m => people.GetValueOrDefault(m.StaffUserId)).Where(p => p is not null).Select(p => p!).OrderBy(p => p.Name).ToList(),
            n.CreatedAt, n.EditedAt, n.Version) { ManagedBy = guard.ManagedBy(n.AcNoteId != null, false) };

    private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Office).DateTime);

    private static DateTimeOffset Start(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, Office.GetUtcOffset(local));
    }

    public static string StageLabel(OpportunityStage s) => s switch
    {
        OpportunityStage.ToContact => "Da contattare",
        OpportunityStage.InContact => "In contatto",
        OpportunityStage.Won => "Vinta",
        _ => "Persa",
    };

    public static string LostReasonLabel(LostReason r) => r switch
    {
        LostReason.NoAnswer => "Nessuna risposta",
        LostReason.NotInterested => "Non interessato",
        LostReason.Price => "Prezzo",
        LostReason.Competitor => "Scelto un concorrente",
        LostReason.Duplicate => "Doppione",
        _ => "Altro",
    };

    public static string ChannelLabel(LeadChannel c) => c switch
    {
        LeadChannel.MetaAds => "Meta (Facebook/Instagram)",
        LeadChannel.WebsiteForm => "Modulo del sito",
        LeadChannel.Manual => "Inserito a mano",
        LeadChannel.Partner => "Partner",
        LeadChannel.ActiveCampaign => "Importato da ActiveCampaign",
        _ => "Altro",
    };
}
