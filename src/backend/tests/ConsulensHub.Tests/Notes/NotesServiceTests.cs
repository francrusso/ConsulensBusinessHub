using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace ConsulensHub.Tests.Notes;

/// <summary>Notes, mentions, contacts and timeline; fictitious data only.</summary>
public sealed class NotesServiceTests
{
    private readonly HubDbContext _db = new(new DbContextOptionsBuilder<HubDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly PlatformDbContext _platform = new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly NotesService _notes;
    private readonly NotificationService _notifications;
    private readonly StaffUser _author = StaffUser.Create("autore@consulens.test", "Anna Rossi", isSuperAdmin: false);
    private readonly StaffUser _other = StaffUser.Create("altro@consulens.test", "Marco Conti", isSuperAdmin: false);
    private readonly StaffUser _admin = StaffUser.Create("admin@consulens.test", "Sara Admin", isSuperAdmin: true);
    private readonly StaffUser _inactive = StaffUser.Create("inattivo@consulens.test", "Luca Verdi", isSuperAdmin: false);
    private const int Customer = 101;

    public NotesServiceTests()
    {
        _inactive.Deactivate(_clock.GetUtcNow());
        _db.StaffUsers.AddRange(_author, _other, _admin, _inactive);
        _db.SaveChanges();
        _platform.Add(new PlatformCustomer { CustomerId = Customer, FirstName = "Giulia", LastName = "Bianchi", Email = "giulia@esempio.it" });
        _platform.SeedAsync().GetAwaiter().GetResult();
        _notifications = new NotificationService(_db, _clock);
        _notes = new NotesService(_db, _platform, new AuditTrail(_db, _clock), _notifications, _clock,
            new ConsulensHub.Core.Modules.Sync.SourceGuard(new StaticOptions<ConsulensHub.Core.Modules.Sync.SyncOptions>(new())));
    }

    private static async Task<HubErrorKind> Refused(Func<Task> action) => (await Assert.ThrowsAsync<HubException>(action)).Kind;

    [Fact]
    public async Task Mention_notifies_once_and_not_the_author()
    {
        var note = await _notes.CreateNoteAsync(_author.Id, Customer, "  Chiamare per il rinnovo  ", [_other.Id, _author.Id], default);

        Assert.Equal("Chiamare per il rinnovo", note.Body);
        var n = await _db.Notifications.SingleAsync();
        Assert.Equal((_other.Id, NotificationKind.Mention, "/clienti/101"), (n.RecipientStaffUserId, n.Kind, n.LinkUrl));
        Assert.Contains("Giulia Bianchi", n.Title);
        Assert.Equal("note.created", (await _db.AuditLog.SingleAsync()).Action);

        // Editing keeps the same mention: no second notification. A new mention is notified.
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _notes.EditNoteAsync(_author.Id, note.Id, note.Version, "Chiamato", [_other.Id, _admin.Id], default);
        Assert.Equal(2, await _db.Notifications.CountAsync());
        Assert.Equal(1, await _db.Notifications.CountAsync(x => x.RecipientStaffUserId == _admin.Id));
    }

    [Fact]
    public async Task Invalid_notes_and_mentions_are_refused()
    {
        Assert.Equal(HubErrorKind.Validation, await Refused(() => _notes.CreateNoteAsync(_author.Id, Customer, "   ", null, default)));
        Assert.Equal(HubErrorKind.Validation, await Refused(() => _notes.CreateNoteAsync(_author.Id, Customer, new string('x', 10_001), null, default)));
        Assert.Equal(HubErrorKind.Validation, await Refused(() => _notes.CreateNoteAsync(_author.Id, Customer, "Ciao", [_inactive.Id], default)));
        Assert.Equal(HubErrorKind.NotFound, await Refused(() => _notes.CreateNoteAsync(_author.Id, 999, "Ciao", null, default)));
        Assert.Empty(await _db.CustomerNotes.ToListAsync());
    }

    [Fact]
    public async Task Only_author_or_super_admin_change_a_note_and_only_super_admin_restores()
    {
        var note = await _notes.CreateNoteAsync(_author.Id, Customer, "Nota", null, default);

        Assert.Equal(HubErrorKind.Forbidden, await Refused(() => _notes.EditNoteAsync(_other.Id, note.Id, note.Version, "X", null, default)));
        Assert.Equal(HubErrorKind.Forbidden, await Refused(() => _notes.DeleteNoteAsync(_other.Id, note.Id, note.Version, default)));
        Assert.Equal(HubErrorKind.PreconditionRequired, await Refused(() => _notes.EditNoteAsync(_author.Id, note.Id, null, "X", null, default)));
        Assert.Equal(HubErrorKind.PreconditionFailed, await Refused(() => _notes.EditNoteAsync(_author.Id, note.Id, note.Version + 5, "X", null, default)));

        await _notes.EditNoteAsync(_admin.Id, note.Id, note.Version, "Corretta dall'amministratore", null, default);
        await _notes.DeleteNoteAsync(_author.Id, note.Id, note.Version, default);
        Assert.NotNull(note.DeletedAt);
        Assert.Equal(HubErrorKind.Conflict, await Refused(() => _notes.EditNoteAsync(_author.Id, note.Id, note.Version, "X", null, default)));

        Assert.Equal(HubErrorKind.Forbidden, await Refused(() => _notes.RestoreNoteAsync(_author.Id, note.Id, note.Version, default)));
        await _notes.RestoreNoteAsync(_admin.Id, note.Id, note.Version, default);
        Assert.Null(note.DeletedAt);
        Assert.Equal(["note.created", "note.edited", "note.deleted", "note.restored"],
            await _db.AuditLog.OrderBy(a => a.Id).Select(a => a.Action).ToListAsync());
    }

    [Fact]
    public async Task Timeline_merges_notes_and_contacts_newest_first_with_cursor()
    {
        await _notes.CreateNoteAsync(_author.Id, Customer, "Prima nota", null, default);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _notes.LogContactAsync(_other.Id, Customer, ContactReason.FailedRenewal, ContactChannel.Phone, ContactOutcome.NoAnswer, null, default);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var deleted = await _notes.CreateNoteAsync(_author.Id, Customer, "Cancellata", null, default);
        await _notes.DeleteNoteAsync(_author.Id, deleted.Id, deleted.Version, default);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _notes.CreateNoteAsync(_author.Id, Customer, "Ultima nota", null, default);

        var first = await _notes.GetTimelineAsync(_author.Id, Customer, null, includeDeleted: true, null, 2, default);
        Assert.Equal(["Ultima nota", "contact"], first.Items.Select(i => i.Note?.Body ?? "contact"));
        Assert.NotNull(first.NextCursor);

        var second = await _notes.GetTimelineAsync(_author.Id, Customer, null, false, DateTimeOffset.Parse(first.NextCursor!), 2, default);
        Assert.Equal(["Prima nota"], second.Items.Select(i => i.Note!.Body));
        Assert.Null(second.NextCursor);

        var onlyContacts = await _notes.GetTimelineAsync(_author.Id, Customer, new HashSet<TimelineType> { TimelineType.Contact }, false, null, 10, default);
        Assert.Equal(TimelineType.Contact, Assert.Single(onlyContacts.Items).Type);

        var adminView = await _notes.GetTimelineAsync(_admin.Id, Customer, new HashSet<TimelineType> { TimelineType.Note }, true, null, 10, default);
        Assert.Contains(adminView.Items, i => i.Note!.DeletedAt is not null);
    }

    [Fact]
    public async Task Notifications_are_private_and_can_be_marked_read()
    {
        await _notes.CreateNoteAsync(_author.Id, Customer, "Per Marco", [_other.Id], default);
        var id = (await _db.Notifications.SingleAsync()).Id;

        Assert.Equal(HubErrorKind.NotFound, await Refused(() => _notifications.MarkReadAsync(_author.Id, id, default)));
        Assert.Empty((await _notifications.ListAsync(_author.Id, NotificationFilter.All, null, 10, default)).Items);

        var page = await _notifications.ListAsync(_other.Id, NotificationFilter.Unread, null, 10, default);
        Assert.Equal(1, page.UnreadCount);
        await _notifications.MarkAllReadAsync(_other.Id, default);
        Assert.Equal(0, await _notifications.UnreadCountAsync(_other.Id, default));
        Assert.Single((await _notifications.ListAsync(_other.Id, NotificationFilter.Mentions, null, 10, default)).Items);
    }
}
