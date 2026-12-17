using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Notes;

public enum TimelineType { Note, Contact }

public sealed record StaffRef(Guid StaffUserId, string Name);

public sealed record TimelineNote(Guid Id, string Body, StaffRef? Author, NoteSource Source, IReadOnlyList<StaffRef> Mentions,
    DateTimeOffset? EditedAt, DateTimeOffset? DeletedAt, int Version);

public sealed record TimelineContact(Guid Id, StaffRef Staff, ContactReason Reason, ContactChannel Channel, ContactOutcome Outcome, string? Notes);

/// <summary>One entry of the customer timeline: exactly one of Note / Contact is set (more types come with D-081 and later phases).</summary>
public sealed record TimelineItem(TimelineType Type, DateTimeOffset At, TimelineNote? Note, TimelineContact? Contact);

public sealed record TimelinePage(IReadOnlyList<TimelineItem> Items, string? NextCursor);

/// <summary>
/// Internal notes with mentions (D-034) and contact logs (REQ-CLI-008) on a customer, plus the timeline that shows them
/// (REQ-CLI-004, composed when read: DATABASE_SCHEMA B.4). Every change is audited in the same transaction.
/// </summary>
public sealed class NotesService(HubDbContext db, PlatformDbContext platform, AuditTrail audit, NotificationService notifications, TimeProvider clock, Sync.SourceGuard guard)
{
    public const string EntityType = "CustomerNote";

    public async Task<CustomerNote> CreateNoteAsync(Guid actorId, int customerId, string body, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var customer = await RequireCustomerAsync(customerId, ct);
        var note = CustomerNote.Create(customerId, actorId, body, clock.GetUtcNow());
        db.CustomerNotes.Add(note);
        var added = note.SetMentions(await ValidMentionsAsync(actorId, mentions, ct));
        audit.Record(actorId, "note.created", EntityType, note.Id, after: note.AuditView());
        await NotifyMentionedAsync(actorId, note, customer, added, ct);
        await db.SaveChangesAsync(ct);
        return note;
    }

    public async Task<CustomerNote> EditNoteAsync(Guid actorId, Guid noteId, int? expectedVersion, string body,
        IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var note = await LoadNoteAsync(noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.Source == NoteSource.ActiveCampaign, false);
        if (note.DeletedAt is not null) throw HubException.Conflict("La nota è stata cancellata.");
        await RequireAuthorOrSuperAdminAsync(actorId, note, ct);
        var before = note.AuditView();
        note.Edit(body, clock.GetUtcNow());
        var added = mentions is null ? [] : note.SetMentions(await ValidMentionsAsync(actorId, mentions, ct));
        audit.Record(actorId, "note.edited", EntityType, note.Id, before, note.AuditView());
        if (added.Count > 0) await NotifyMentionedAsync(actorId, note, await RequireCustomerAsync(note.CustomerId, ct), added, ct);
        await db.SaveChangesAsync(ct);
        return note;
    }

    public async Task DeleteNoteAsync(Guid actorId, Guid noteId, int? expectedVersion, CancellationToken ct)
    {
        var note = await LoadNoteAsync(noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.Source == NoteSource.ActiveCampaign, false);
        if (note.DeletedAt is not null) return;
        await RequireAuthorOrSuperAdminAsync(actorId, note, ct);
        var before = note.AuditView();
        note.Delete(actorId, clock.GetUtcNow());
        audit.Record(actorId, "note.deleted", EntityType, note.Id, before, note.AuditView());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Only a Super Administrator recovers a deleted note (D-078).</summary>
    public async Task<CustomerNote> RestoreNoteAsync(Guid actorId, Guid noteId, int? expectedVersion, CancellationToken ct)
    {
        if (!await IsSuperAdminAsync(actorId, ct)) throw HubException.Forbidden("Solo un Super Amministratore può recuperare una nota cancellata.");
        var note = await LoadNoteAsync(noteId, ct);
        VersionCheck.Ensure(note, expectedVersion);
        guard.EnsureEditable(note.Source == NoteSource.ActiveCampaign, false);
        if (note.DeletedAt is null) return note;
        var before = note.AuditView();
        note.Restore();
        audit.Record(actorId, "note.restored", EntityType, note.Id, before, note.AuditView());
        await db.SaveChangesAsync(ct);
        return note;
    }

    public async Task<CustomerContactLog> LogContactAsync(Guid actorId, int customerId, ContactReason reason, ContactChannel channel,
        ContactOutcome outcome, string? notes, CancellationToken ct)
    {
        await RequireCustomerAsync(customerId, ct);
        var log = CustomerContactLog.Create(customerId, actorId, reason, channel, outcome, notes, clock.GetUtcNow());
        db.CustomerContactLogs.Add(log);
        audit.Record(actorId, "contact.logged", "CustomerContactLog", log.Id, after: new { customerId, reason, channel, outcome, notes = log.Notes });
        await db.SaveChangesAsync(ct);
        return log;
    }

    /// <summary>Newest first. Cursor = time of the last item seen (items strictly older come next).</summary>
    public async Task<TimelinePage> GetTimelineAsync(Guid actorId, int customerId, IReadOnlySet<TimelineType>? types, bool includeDeleted,
        DateTimeOffset? before, int limit, CancellationToken ct)
    {
        await RequireCustomerAsync(customerId, ct);
        var take = Math.Clamp(limit, 1, 100);
        IReadOnlySet<TimelineType> wanted = types is { Count: > 0 } ? types : new HashSet<TimelineType> { TimelineType.Note, TimelineType.Contact };
        if (includeDeleted && !await IsSuperAdminAsync(actorId, ct)) includeDeleted = false;

        var items = new List<TimelineItem>();
        var notes = new List<CustomerNote>();
        var contacts = new List<CustomerContactLog>();
        if (wanted.Contains(TimelineType.Note))
        {
            var q = db.CustomerNotes.AsNoTracking().Include(n => n.Mentions).Where(n => n.CustomerId == customerId);
            if (!includeDeleted) q = q.Where(n => n.DeletedAt == null);
            if (before is { } b) q = q.Where(n => n.CreatedAt < b);
            notes = await q.OrderByDescending(n => n.CreatedAt).Take(take + 1).ToListAsync(ct);
        }
        if (wanted.Contains(TimelineType.Contact))
        {
            var q = db.CustomerContactLogs.AsNoTracking().Where(c => c.CustomerId == customerId);
            if (before is { } b) q = q.Where(c => c.CreatedAt < b);
            contacts = await q.OrderByDescending(c => c.CreatedAt).Take(take + 1).ToListAsync(ct);
        }

        var staffIds = notes.Where(n => n.AuthorStaffUserId is not null).Select(n => n.AuthorStaffUserId!.Value)
            .Concat(notes.SelectMany(n => n.Mentions.Select(m => m.StaffUserId)))
            .Concat(contacts.Select(c => c.StaffUserId)).Distinct().ToList();
        var names = await db.StaffUsers.AsNoTracking().Where(s => staffIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        StaffRef Ref(Guid id) => new(id, names.GetValueOrDefault(id, "—"));

        items.AddRange(notes.Select(n => new TimelineItem(TimelineType.Note, n.CreatedAt,
            new TimelineNote(n.Id, n.Body, n.AuthorStaffUserId is { } a ? Ref(a) : null, n.Source,
                n.Mentions.Select(m => Ref(m.StaffUserId)).OrderBy(r => r.Name).ToList(), n.EditedAt, n.DeletedAt, n.Version), null)));
        items.AddRange(contacts.Select(c => new TimelineItem(TimelineType.Contact, c.CreatedAt, null,
            new TimelineContact(c.Id, Ref(c.StaffUserId), c.Reason, c.Channel, c.Outcome, c.Notes))));

        var ordered = items.OrderByDescending(i => i.At).ToList();
        var page = ordered.Take(take).ToList();
        return new TimelinePage(page, ordered.Count > take ? page[^1].At.UtcDateTime.ToString("O") : null);
    }

    private async Task<PlatformCustomer> RequireCustomerAsync(int customerId, CancellationToken ct) =>
        await platform.Customers.SingleOrDefaultAsync(c => c.CustomerId == customerId, ct) ?? throw HubException.NotFound("Cliente");

    private async Task<CustomerNote> LoadNoteAsync(Guid id, CancellationToken ct) =>
        await db.CustomerNotes.Include(n => n.Mentions).SingleOrDefaultAsync(n => n.Id == id, ct) ?? throw HubException.NotFound("Nota");

    private Task<bool> IsSuperAdminAsync(Guid actorId, CancellationToken ct) =>
        db.StaffUsers.AnyAsync(s => s.Id == actorId && s.IsActive && s.IsSuperAdmin, ct);

    private async Task RequireAuthorOrSuperAdminAsync(Guid actorId, CustomerNote note, CancellationToken ct)
    {
        if (note.AuthorStaffUserId == actorId || await IsSuperAdminAsync(actorId, ct)) return;
        throw HubException.Forbidden("Solo l'autore o un Super Amministratore può modificare o cancellare la nota.");
    }

    /// <summary>Only active staff can be mentioned; mentioning yourself has no effect.</summary>
    private async Task<IReadOnlySet<Guid>> ValidMentionsAsync(Guid actorId, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var ids = (mentions ?? []).Where(id => id != actorId).ToHashSet();
        if (ids.Count == 0) return ids;
        if (ids.Count > 20) throw HubException.Validation("Si possono menzionare al massimo 20 persone in una nota.");
        var active = await db.StaffUsers.Where(s => ids.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        if (active.Count != ids.Count) throw HubException.Validation("Si possono menzionare solo persone attive del personale.");
        return ids;
    }

    private async Task NotifyMentionedAsync(Guid actorId, CustomerNote note, PlatformCustomer customer, IReadOnlyList<Guid> mentioned, CancellationToken ct)
    {
        if (mentioned.Count == 0) return;
        var author = await db.StaffUsers.Where(s => s.Id == actorId).Select(s => s.DisplayName).SingleOrDefaultAsync(ct) ?? "Una persona del personale";
        var customerName = $"{customer.FirstName} {customer.LastName}".Trim();
        foreach (var recipient in mentioned)
        {
            await notifications.NotifyAsync(recipient, NotificationKind.Mention, $"{author} ti ha menzionato in una nota su {customerName}",
                note.Body, $"/clienti/{note.CustomerId}", note.CustomerId, actorId, $"mention:{note.Id}:{recipient}", ct);
        }
    }
}
