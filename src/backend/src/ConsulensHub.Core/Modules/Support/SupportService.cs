using Microsoft.Extensions.DependencyInjection;
using ConsulensHub.Core.Common;
using System.Diagnostics;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Support.Email;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>
/// Support for the staff (REQ-SUP-002…005, 017, D-092, D-096): shared queue, taking, replies and internal notes, status.
/// Every change is audited and pushed in real time after saving.
/// </summary>
public sealed class SupportService(HubDbContext db, AuditTrail audit, NotificationService notifications, ISupportRealtime realtime,
    SupportSettingsService settings, AttachmentService attachments, OutboundEmailService emails, TimeProvider clock, IServiceProvider services,
    PlatformDbContext? platform = null)
{
    private const int PreviewLength = 140;

    public async Task<ConversationPage> ListAsync(Guid me, ConversationView view, ConversationStatus? status, ConversationChannel? channel,
        string? q, string? cursor, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, 100);
        var query = db.Set<SupportConversation>().AsNoTracking();
        query = view switch
        {
            ConversationView.Queue => query.Where(c => c.Status == ConversationStatus.New),
            ConversationView.Mine => query.Where(c => c.AssigneeStaffUserId == me && c.Status != ConversationStatus.Closed),
            _ => query,
        };
        if (status is not null) query = query.Where(c => c.Status == status);
        if (channel is not null) query = query.Where(c => c.Channel == channel);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            query = long.TryParse(text.TrimStart('#'), out var number)
                ? query.Where(c => c.Id == number)
                : query.Where(c => c.RequesterName.Contains(text) || (c.RequesterEmail != null && c.RequesterEmail.Contains(text))
                    || (c.Subject != null && c.Subject.Contains(text)));
        }

        // The queue is served oldest first (who has waited longest); the other views newest first.
        List<SupportConversation> rows;
        if (view == ConversationView.Queue)
        {
            rows = await query.OrderBy(c => c.Id).Take(200).ToListAsync(ct);
            return new ConversationPage(await SummariesAsync(rows, ct), null);
        }
        if (long.TryParse(cursor, out var before)) query = query.Where(c => c.Id < before);
        rows = await query.OrderByDescending(c => c.Id).Take(take + 1).ToListAsync(ct);
        var page = rows.Take(take).ToList();
        return new ConversationPage(await SummariesAsync(page, ct), rows.Count > take ? page[^1].Id.ToString() : null);
    }

    public async Task<IReadOnlyList<ConversationSummary>> ListForCustomerAsync(int customerId, CancellationToken ct)
    {
        var rows = await db.Set<SupportConversation>().AsNoTracking().Where(c => c.CustomerId == customerId)
            .OrderByDescending(c => c.Id).Take(100).ToListAsync(ct);
        return await SummariesAsync(rows, ct);
    }

    public async Task<ConversationDetail> GetAsync(long id, CancellationToken ct)
    {
        var conversation = await db.Set<SupportConversation>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct)
                           ?? throw HubException.NotFound("Conversazione");
        var tags = await (from t in db.Set<SupportConversationTag>()
                          join tag in db.Set<SupportTag>() on t.TagId equals tag.Id
                          where t.ConversationId == id
                          orderby tag.Name
                          select new TagView(tag.Id, tag.Name, tag.IsActive)).ToListAsync(ct);
        var events = await db.Set<SupportConversationEvent>().AsNoTracking().Where(e => e.ConversationId == id).OrderBy(e => e.Id).ToListAsync(ct);
        var names = await NamesAsync(events.Select(e => e.StaffUserId), ct);
        return new ConversationDetail((await SummariesAsync([conversation], ct))[0], tags,
            events.Select(e => new ConversationEventView(e.At, e.Kind, e.FromValue, e.ToValue, e.StaffUserId is { } s ? names.GetValueOrDefault(s) : null)).ToList(),
            conversation.PreviousConversationId, conversation.RatingComment, conversation.AutoCloseAt, await LinksAsync(id, ct),
            conversation.MailboxId is { } mailboxId ? await db.Set<SupportMailbox>().Where(m => m.Id == mailboxId).Select(m => m.Address).SingleOrDefaultAsync(ct) : null);
    }

    // ---------- Links (REQ-SUP-008, D-110) ----------

    /// <summary>Types that can be linked today: those with a source. Subscription and order wait for D-081; cases from Phase 3 (REQ-PRA-010).</summary>
    public static readonly IReadOnlySet<LinkTargetType> AvailableLinkTypes = new HashSet<LinkTargetType> { LinkTargetType.Delegation, LinkTargetType.Case };

    /// <summary>Cases need the Platform views too: resolved only when a case is linked.</summary>
    private Cases.CaseService CaseService() => services.GetRequiredService<Cases.CaseService>();

    /// <summary>
    /// The delegations of the customer linked to the conversation. They are tax data: reading them is recorded in the access log
    /// (REQ-CLI-009) as for the tax profile.
    /// </summary>
    public async Task<IReadOnlyList<LinkOption>> LinkOptionsAsync(Guid me, long id, LinkTargetType type, CancellationToken ct)
    {
        var conversation = await db.Set<SupportConversation>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct)
                           ?? throw HubException.NotFound("Conversazione");
        EnsureLinkable(type);
        if (conversation.CustomerId is not { } customerId) return [];
        var linked = (await db.Set<SupportConversationLink>().AsNoTracking().Where(l => l.ConversationId == id && l.TargetType == type)
            .Select(l => l.TargetId).ToListAsync(ct)).ToHashSet();
        if (type == LinkTargetType.Case)
            return (await CaseService().LinkCandidatesAsync(customerId, ct))
                .Select(c => new LinkOption(type, c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Label, c.IsOpen,
                    linked.Contains(c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ToList();
        var delegations = await Platform().Delegations.Where(d => d.CustomerId == customerId).ToListAsync(ct);
        db.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), me, customerId, "Delegations", Activity.Current?.TraceId.ToString()));
        await db.SaveChangesAsync(ct);
        return delegations.OrderByDescending(d => d.IsActive).ThenByDescending(d => d.EndDate)
            .Select(d => new LinkOption(type, d.DelegationId.ToString(), DelegationLabel(d), d.IsActive, linked.Contains(d.DelegationId.ToString())))
            .ToList();
    }

    public async Task<LinkView> AddLinkAsync(Guid me, long id, LinkTargetType type, string? targetId, CancellationToken ct)
    {
        var conversation = await LoadAsync(id, ct);
        EnsureLinkable(type);
        var what = type == LinkTargetType.Case ? "pratiche" : "deleghe";
        if (conversation.CustomerId is not { } customerId)
            throw HubException.Validation($"La conversazione non è collegata a un cliente: non ci sono {what} da collegare.");
        string key, label;
        if (type == LinkTargetType.Case)
        {
            if (!long.TryParse(targetId, out var caseId)) throw HubException.Validation("Pratica non valida.");
            label = await CaseService().LinkLabelAsync(caseId, customerId, ct) ?? throw HubException.Validation("La pratica non esiste o non è di questo cliente.");
            key = caseId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            if (!int.TryParse(targetId, out var delegationId)) throw HubException.Validation("Delega non valida.");
            var delegation = await Platform().Delegations.SingleOrDefaultAsync(d => d.CustomerId == customerId && d.DelegationId == delegationId, ct)
                             ?? throw HubException.Validation("La delega non esiste o non è di questo cliente.");
            key = delegationId.ToString();
            label = DelegationLabel(delegation);
        }
        var already = type == LinkTargetType.Case ? "La pratica è già collegata." : "La delega è già collegata.";
        if (await db.Set<SupportConversationLink>().AnyAsync(l => l.ConversationId == id && l.TargetType == type && l.TargetId == key, ct))
            throw HubException.Conflict(already);
        if (await db.Set<SupportConversationLink>().CountAsync(l => l.ConversationId == id, ct) >= 20)
            throw HubException.Validation("Al massimo 20 collegamenti per conversazione.");

        var link = SupportConversationLink.Create(id, type, key, label, me, clock.GetUtcNow());
        db.Set<SupportConversationLink>().Add(link);
        if (type == LinkTargetType.Case) CaseService().RecordTicketLink(long.Parse(key, System.Globalization.CultureInfo.InvariantCulture), id, true, me);
        Event(conversation, ConversationEventKind.LinkAdded, null, link.Label, me);
        audit.Record(me, "support.link_added", "SupportConversation", id, after: new { link.TargetType, link.TargetId, link.Label });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw HubException.Conflict(already);
        }
        await ChangedAsync(conversation, ct);
        return (await LinksAsync(id, ct)).Single(l => l.Id == link.Id);
    }

    public async Task RemoveLinkAsync(Guid me, long id, Guid linkId, CancellationToken ct)
    {
        var conversation = await LoadAsync(id, ct);
        var link = await db.Set<SupportConversationLink>().SingleOrDefaultAsync(l => l.Id == linkId && l.ConversationId == id, ct)
                   ?? throw HubException.NotFound("Collegamento");
        db.Set<SupportConversationLink>().Remove(link);
        if (link.TargetType == LinkTargetType.Case && long.TryParse(link.TargetId, out var linkedCase))
            CaseService().RecordTicketLink(linkedCase, id, false, me);
        Event(conversation, ConversationEventKind.LinkRemoved, link.Label, null, me);
        audit.Record(me, "support.link_removed", "SupportConversation", id, new { link.TargetType, link.TargetId, link.Label });
        await db.SaveChangesAsync(ct);
        await ChangedAsync(conversation, ct);
    }

    private async Task<IReadOnlyList<LinkView>> LinksAsync(long id, CancellationToken ct)
    {
        var links = await db.Set<SupportConversationLink>().AsNoTracking().Where(l => l.ConversationId == id).OrderBy(l => l.CreatedAt).ToListAsync(ct);
        var names = await NamesAsync(links.Select(l => (Guid?)l.CreatedByStaffUserId), ct);
        return links.Select(l => new LinkView(l.Id, l.TargetType, l.TargetId, l.Label, l.CreatedAt, names.GetValueOrDefault(l.CreatedByStaffUserId))).ToList();
    }

    private static void EnsureLinkable(LinkTargetType type)
    {
        if (!AvailableLinkTypes.Contains(type))
            throw HubException.Validation("Questo tipo di collegamento non è ancora disponibile: oggi si possono collegare deleghe e pratiche.");
    }

    private PlatformDbContext Platform() =>
        platform ?? throw HubException.Unavailable("I dati dei clienti non sono ancora collegati: manca la connessione alle viste della Piattaforma.");

    /// <summary>"Delega Cassetto fiscale · Attiva · 01/01/2026–31/12/2029".</summary>
    public static string DelegationLabel(PlatformDelegation d)
    {
        var parts = new List<string> { string.IsNullOrWhiteSpace(d.DelegationType) ? "Delega" : $"Delega {d.DelegationType.Trim()}" };
        var status = !string.IsNullOrWhiteSpace(d.StatusDescription) ? d.StatusDescription.Trim() : d.Status?.Trim();
        if (!string.IsNullOrEmpty(status)) parts.Add(status);
        parts.Add($"{d.StartDate:dd/MM/yyyy}–{d.EndDate:dd/MM/yyyy}");
        return string.Join(" · ", parts);
    }

    public async Task<MessagePage> GetMessagesAsync(long conversationId, string? cursor, int limit, CancellationToken ct)
    {
        if (!await db.Set<SupportConversation>().AnyAsync(c => c.Id == conversationId, ct)) throw HubException.NotFound("Conversazione");
        var take = Math.Clamp(limit, 1, 200);
        var query = db.Set<SupportMessage>().AsNoTracking().Include(m => m.Mentions).Where(m => m.ConversationId == conversationId && m.DeletedAt == null);
        if (long.TryParse(cursor, out var before)) query = query.Where(m => m.Id < before);
        var rows = await query.OrderByDescending(m => m.Id).Take(take + 1).ToListAsync(ct);
        var page = rows.Take(take).OrderBy(m => m.Id).ToList();
        var names = await NamesAsync(page.Select(m => m.AuthorStaffUserId), ct);
        var files = await attachments.ForMessagesAsync(page.Select(m => m.Id).ToList(), ct);
        var sent = await emails.StatesAsync(page.Select(m => m.Id).ToList(), ct);
        return new MessagePage(page.Select(m => View(m, names, files[m.Id].ToList()) with { Email = sent.GetValueOrDefault(m.Id) }).ToList(),
            rows.Count > take ? page[0].Id.ToString() : null);
    }

    public async Task<ConversationSummary> TakeAsync(Guid me, long id, bool force, CancellationToken ct)
    {
        var conversation = await LoadAsync(id, ct);
        var before = conversation.AssigneeStaffUserId;
        try
        {
            conversation.Take(me, force);
        }
        catch (HubException e) when (e.Kind == HubErrorKind.Conflict && before is { } other)
        {
            var name = (await NamesAsync([other], ct)).GetValueOrDefault(other) ?? "un collega";
            throw HubException.Conflict($"La conversazione è già stata presa in carico da {name}.");
        }
        if (before != me)
        {
            Event(conversation, ConversationEventKind.Assigned, before?.ToString(), me.ToString(), me);
            audit.Record(me, force && before is not null ? "support.taken_over" : "support.taken", "SupportConversation", id,
                new { AssigneeStaffUserId = before }, new { AssigneeStaffUserId = me });
        }
        await db.SaveChangesAsync(ct);
        return await ChangedAsync(conversation, ct);
    }

    /// <summary>A reply to the customer or an internal note (with mentions). A reply makes the conversation wait for the customer.</summary>
    public async Task<SupportMessageView> PostAsync(Guid me, long id, bool isNote, string body, IReadOnlyCollection<Guid>? mentions,
        IReadOnlyCollection<Guid>? attachmentIds, CancellationToken ct)
    {
        var conversation = await LoadAsync(id, ct);
        if (conversation.IsClosed) throw HubException.Conflict("La conversazione è chiusa: per scrivere al cliente apri un nuovo ticket.");
        var mentioned = isNote ? await ValidMentionsAsync(me, mentions, ct) : new HashSet<Guid>();
        if (!isNote && mentions is { Count: > 0 }) throw HubException.Validation("Le menzioni si usano solo nelle note interne.");

        var files = await attachments.TakeForMessageAsync(me.ToString(), attachmentIds, ct);
        var statusBefore = conversation.Status;
        var message = SupportMessage.Create(id, isNote ? SupportMessageKind.InternalNote : SupportMessageKind.Agent, me, body, null, clock.GetUtcNow(), files.Count > 0);
        message.Mention(mentioned);
        db.Set<SupportMessage>().Add(message);
        if (files.Count > 0)
        {
            await db.SaveChangesAsync(ct); // the message id is needed to tie the files
            AttachmentService.Attach(files, message);
        }
        if (!isNote)
        {
            conversation.AgentReplied(me, clock.GetUtcNow());
            if (statusBefore != conversation.Status) Event(conversation, ConversationEventKind.StatusChanged, statusBefore.ToString(), conversation.Status.ToString(), me);
            await emails.QueueAsync(conversation, message, ct); // ticket: by email now; chat: by email if not read within 2 minutes (D-093)
        }
        audit.Record(me, isNote ? "support.note_added" : "support.replied", "SupportConversation", id);

        if (mentioned.Count > 0)
        {
            var author = (await NamesAsync([me], ct)).GetValueOrDefault(me) ?? "Una persona del personale";
            foreach (var recipient in mentioned)
                await notifications.NotifyAsync(recipient, NotificationKind.Mention, $"{author} ti ha menzionato nella conversazione #{id}",
                    message.Body, $"/assistenza/{id}", conversation.CustomerId, me, null, ct);
        }
        await db.SaveChangesAsync(ct);

        var view = View(message, await NamesAsync([me], ct), files.Select(AttachmentView.Of).ToList())
            with { Email = (await emails.StatesAsync([message.Id], ct)).GetValueOrDefault(message.Id) };
        var summary = (await SummariesAsync([conversation], ct))[0];
        await realtime.MessageAddedAsync(summary, view, ct);
        return view;
    }

    /// <summary>
    /// A ticket written by the staff to a customer or contact (REQ-SUP-001), sent at once by email from the chosen mailbox
    /// (or the default one). The writer takes it; the customer's answers come back to the same ticket.
    /// </summary>
    public async Task<ConversationSummary> CreateEmailTicketAsync(Guid me, Guid? mailboxId, string? toEmail, string? toName, string? subject,
        string body, IReadOnlyCollection<Guid>? attachmentIds, CancellationToken ct)
    {
        var mailbox = await db.Set<SupportMailbox>()
            .Where(m => m.IsActive && m.RefreshTokenProtected != null && (mailboxId == null ? m.IsDefault : m.Id == mailboxId))
            .SingleOrDefaultAsync(ct) ?? throw HubException.Validation("Nessuna casella email attiva e autorizzata da cui scrivere.");
        var email = WidgetService.NormalizeEmail(toEmail) ?? throw HubException.Validation("Indirizzo email del destinatario non valido.");
        var name = (toName ?? "").Trim();
        if (name.Length > 200) throw HubException.Validation("Il nome supera i 200 caratteri.");
        if (name.Length == 0) name = email.Split('@')[0];
        var title = (subject ?? "").Trim();
        if (title.Length == 0) throw HubException.Validation("Scrivi l'oggetto.");

        var now = clock.GetUtcNow();
        var customerId = await CustomerByEmailAsync(email, ct);
        var contact = await db.Set<SupportContact>().SingleOrDefaultAsync(c => c.Email == email, ct);
        if (contact is null)
        {
            contact = SupportContact.Create(email, name, ContactSource.Email, now);
            db.Set<SupportContact>().Add(contact);
        }
        contact.Update(contact.Name.Length > 0 ? contact.Name : name, customerId ?? contact.CustomerId);
        var files = await attachments.TakeForMessageAsync(me.ToString(), attachmentIds, ct);
        SupportMessage.Validate(body, files.Count > 0);

        var conversation = SupportConversation.Open(ConversationChannel.Email, name, email, customerId ?? contact.CustomerId, contact.Id, false, null, null, now);
        conversation.UseMailbox(mailbox.Id);
        conversation.Classify(null, title);
        db.Set<SupportConversation>().Add(conversation);
        await db.SaveChangesAsync(ct); // the id is needed by messages and events
        Event(conversation, ConversationEventKind.Created, null, ConversationChannel.Email.ToString(), me);

        var message = SupportMessage.Create(conversation.Id, SupportMessageKind.Agent, me, body, null, now, files.Count > 0);
        db.Set<SupportMessage>().Add(message);
        if (files.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            AttachmentService.Attach(files, message);
        }
        conversation.AgentReplied(me, now);
        Event(conversation, ConversationEventKind.StatusChanged, ConversationStatus.New.ToString(), conversation.Status.ToString(), me);
        await emails.QueueAsync(conversation, message, ct);
        audit.Record(me, "support.ticket_created", "SupportConversation", conversation.Id, null, new { conversation.Channel, mailbox.Address });
        await db.SaveChangesAsync(ct);

        var summary = (await SummariesAsync([conversation], ct))[0];
        await realtime.MessageAddedAsync(summary, View(message, await NamesAsync([me], ct), files.Select(AttachmentView.Of).ToList()), ct);
        return summary;
    }

    private async Task<int?> CustomerByEmailAsync(string email, CancellationToken ct)
    {
        if (platform is null) return null;
        var matches = await platform.Customers.Where(c => c.Email == email).Select(c => c.CustomerId).Take(2).ToListAsync(ct);
        return matches.Count == 1 ? matches[0] : null;
    }

    public async Task<ConversationSummary> UpdateAsync(Guid me, long id, int? expectedVersion, ConversationChange change, CancellationToken ct)
    {
        var conversation = await LoadAsync(id, ct);
        VersionCheck.Ensure(conversation, expectedVersion);
        var before = conversation.AuditView();

        if (change.Status is { } status)
        {
            var from = conversation.Status;
            if (status == StatusChange.Resolve) conversation.Resolve(clock.GetUtcNow(), (await settings.ConfigAsync(ct)).AutoCloseDays);
            else conversation.Reopen();
            if (from != conversation.Status) Event(conversation, ConversationEventKind.StatusChanged, from.ToString(), conversation.Status.ToString(), me);
        }
        if (change.Assignee is { } assignee)
        {
            if (assignee.StaffUserId is { } staffId && !await db.StaffUsers.AnyAsync(s => s.Id == staffId && s.IsActive, ct))
                throw HubException.Validation("Si può assegnare solo a una persona attiva del personale.");
            if (assignee.MicroTeamId is { } microId && !await db.MicroTeams.AnyAsync(m => m.Id == microId && m.IsActive, ct))
                throw HubException.Validation("Il micro team non esiste o è disattivato.");
            var from = conversation.AssigneeStaffUserId;
            conversation.Assign(assignee.StaffUserId, assignee.MicroTeamId);
            Event(conversation, ConversationEventKind.Assigned, from?.ToString(), assignee.StaffUserId?.ToString() ?? assignee.MicroTeamId?.ToString(), me);
        }
        if (change.Classification is { } classification)
        {
            if (classification.CategoryId is { } categoryId && !await db.Set<SupportCategory>().AnyAsync(c => c.Id == categoryId && c.IsActive, ct))
                throw HubException.Validation("Categoria non valida.");
            var from = conversation.CategoryId;
            conversation.Classify(classification.CategoryId, classification.Subject);
            if (from != classification.CategoryId)
                Event(conversation, ConversationEventKind.CategoryChanged, from?.ToString(), classification.CategoryId?.ToString(), me);
        }
        if (change.TagIds is { } tagIds) await SetTagsAsync(conversation, tagIds.ToHashSet(), me, ct);

        audit.Record(me, "support.updated", "SupportConversation", id, before, conversation.AuditView());
        await db.SaveChangesAsync(ct);
        return await ChangedAsync(conversation, ct);
    }

    public async Task<IReadOnlyList<CategoryView>> ListCategoriesAsync(CancellationToken ct) =>
        await db.Set<SupportCategory>().AsNoTracking().OrderBy(c => c.SortOrder)
            .Select(c => new CategoryView(c.Id, c.Name, c.RouteToCustomerMicroTeam, c.DefaultTeamId, c.SortOrder, c.IsActive, c.Version)).ToListAsync(ct);

    public async Task<CategoryView> CreateCategoryAsync(Guid me, string name, bool routeToCustomerMicroTeam, Guid? defaultTeamId, CancellationToken ct)
    {
        await EnsureTeamAsync(defaultTeamId, ct);
        var order = await db.Set<SupportCategory>().MaxAsync(c => (int?)c.SortOrder, ct) ?? 0;
        var category = SupportCategory.Create(name, routeToCustomerMicroTeam, defaultTeamId, order + 1);
        if (await db.Set<SupportCategory>().AnyAsync(c => c.Name == category.Name, ct)) throw HubException.Conflict("Esiste già una categoria con questo nome.");
        db.Set<SupportCategory>().Add(category);
        audit.Record(me, "support.category_created", "SupportCategory", category.Id, after: category.AuditView());
        await SaveAsync(ct);
        return CategoryView.From(category);
    }

    public async Task<CategoryView> UpdateCategoryAsync(Guid me, Guid id, int? expectedVersion, CategoryChange change, CancellationToken ct)
    {
        var category = await db.Set<SupportCategory>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Categoria");
        VersionCheck.Ensure(category, expectedVersion);
        await EnsureTeamAsync(change.DefaultTeamId, ct);
        var before = category.AuditView();
        category.Update(change.Name, change.RouteToCustomerMicroTeam, change.DefaultTeamId, change.ClearDefaultTeam, change.SortOrder, change.IsActive);
        if (await db.Set<SupportCategory>().AnyAsync(c => c.Id != id && c.Name == category.Name, ct)) throw HubException.Conflict("Esiste già una categoria con questo nome.");
        audit.Record(me, "support.category_updated", "SupportCategory", id, before, category.AuditView());
        await SaveAsync(ct);
        return CategoryView.From(category);
    }

    public async Task<IReadOnlyList<TagView>> ListTagsAsync(bool includeInactive, CancellationToken ct) =>
        await db.Set<SupportTag>().AsNoTracking().Where(t => includeInactive || t.IsActive).OrderBy(t => t.Name)
            .Select(t => new TagView(t.Id, t.Name, t.IsActive)).ToListAsync(ct);

    public async Task<TagView> UpdateTagAsync(Guid me, Guid id, string? name, bool? isActive, CancellationToken ct)
    {
        var tag = await db.Set<SupportTag>().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw HubException.NotFound("Tag");
        var before = new { tag.Name, tag.IsActive };
        tag.Update(name, isActive);
        if (await db.Set<SupportTag>().AnyAsync(t => t.Id != id && t.Name == tag.Name, ct)) throw HubException.Conflict("Esiste già un tag con questo nome.");
        audit.Record(me, "support.tag_updated", "SupportTag", id, before, new { tag.Name, tag.IsActive });
        await SaveAsync(ct);
        return new TagView(tag.Id, tag.Name, tag.IsActive);
    }

    public async Task<TagView> CreateTagAsync(Guid me, string name, CancellationToken ct)
    {
        var tag = SupportTag.Create(name);
        if (await db.Set<SupportTag>().AnyAsync(t => t.Name == tag.Name, ct)) throw HubException.Conflict("Esiste già un tag con questo nome.");
        db.Set<SupportTag>().Add(tag);
        audit.Record(me, "support.tag_created", "SupportTag", tag.Id, after: new { tag.Name });
        await db.SaveChangesAsync(ct);
        return new TagView(tag.Id, tag.Name, tag.IsActive);
    }

    /// <summary>Worker: closes the conversations resolved more than the configured days ago with no customer message since (D-096).</summary>
    public async Task<int> CloseResolvedAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.Set<SupportConversation>()
            .Where(c => c.Status == ConversationStatus.Resolved && c.AutoCloseAt != null && c.AutoCloseAt <= now).Take(200).ToListAsync(ct);
        foreach (var conversation in due)
        {
            conversation.Close(now);
            Event(conversation, ConversationEventKind.StatusChanged, nameof(ConversationStatus.Resolved), nameof(ConversationStatus.Closed), null);
        }
        if (due.Count > 0) await db.SaveChangesAsync(ct);
        return due.Count;
    }

    /// <summary>
    /// Worker: alerts when a target is passed (D-036). Ticket → the Marketing and Support team; fiscal question → the micro team
    /// the conversation is assigned to (the support team if none). Chat has no alert: it is highlighted in the queue.
    /// Each person is told once per wait (the key holds the start of the wait).
    /// </summary>
    public async Task<int> AlertSlaBreachesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var config = await settings.ConfigAsync(ct);
        var waiting = await db.Set<SupportConversation>().AsNoTracking()
            .Where(c => (c.Status == ConversationStatus.New || c.Status == ConversationStatus.Assigned) && c.AwaitingReplySince != null)
            .OrderBy(c => c.AwaitingReplySince).Take(500).ToListAsync(ct);
        if (waiting.Count == 0) return 0;
        var fiscal = await FiscalCategoriesAsync(ct);
        var breached = waiting.Select(c => (Conversation: c, Sla: SupportSla.Evaluate(c, c.CategoryId is { } id && fiscal.Contains(id), config, now)))
            .Where(x => x.Sla is { Kind: not SlaKind.Chat, State: SlaState.Breached }).ToList();
        if (breached.Count == 0) return 0;

        var supportTeam = await db.Teams.AsNoTracking().Where(t => t.IsActive && t.Kind == TeamKind.MarketingSupport)
            .SelectMany(t => t.Memberships.Where(m => m.ToDate == null).Select(m => m.StaffUserId)).Distinct().ToListAsync(ct);
        var microIds = breached.Select(x => x.Conversation.AssigneeMicroTeamId).OfType<Guid>().ToHashSet();
        var microMembers = microIds.Count == 0 ? []
            : (await db.MicroTeams.AsNoTracking().Include(t => t.Members).Where(t => microIds.Contains(t.Id)).ToListAsync(ct))
                .ToDictionary(t => t.Id, t => t.Members.Where(m => m.ToDate == null).Select(m => m.StaffUserId).ToList());
        var active = (await db.StaffUsers.AsNoTracking().Where(s => s.IsActive).Select(s => s.Id).ToListAsync(ct)).ToHashSet();

        var sent = 0;
        foreach (var (c, sla) in breached)
        {
            var recipients = sla!.Kind == SlaKind.Fiscal && c.AssigneeMicroTeamId is { } micro && microMembers.TryGetValue(micro, out var members) && members.Count > 0
                ? members : supportTeam;
            var what = sla.Kind == SlaKind.Fiscal ? "domanda fiscale" : "ticket";
            foreach (var recipient in recipients.Where(active.Contains).Distinct())
            {
                if (await notifications.NotifyAsync(recipient, NotificationKind.SupportSlaBreached,
                    $"Tempo di risposta superato: {what} #{c.Id} di {c.RequesterName}",
                    $"Il cliente attende da {Minutes(sla.ElapsedMinutes)} lavorativi (obiettivo {Minutes(sla.TargetMinutes)}).",
                    $"/assistenza/{c.Id}", c.CustomerId, null, $"sla:{c.Id}:{c.AwaitingReplySince!.Value.ToUnixTimeSeconds()}:{recipient:N}", ct)) sent++;
            }
        }
        if (sent > 0) await db.SaveChangesAsync(ct);
        return sent;

        static string Minutes(int m) => m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} h" : $"{m / 60} h {m % 60} min";
    }

    private async Task<HashSet<Guid>> FiscalCategoriesAsync(CancellationToken ct) =>
        (await db.Set<SupportCategory>().AsNoTracking().Where(c => c.RouteToCustomerMicroTeam).Select(c => c.Id).ToListAsync(ct)).ToHashSet();

    private async Task EnsureTeamAsync(Guid? teamId, CancellationToken ct)
    {
        if (teamId is { } id && !await db.Teams.AnyAsync(t => t.Id == id && t.IsActive, ct))
            throw HubException.Validation("Il team predefinito non esiste o è disattivato.");
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw HubException.Stale();
        }
    }

    private async Task SetTagsAsync(SupportConversation conversation, IReadOnlySet<Guid> tagIds, Guid me, CancellationToken ct)
    {
        if (tagIds.Count > 20) throw HubException.Validation("Al massimo 20 tag per conversazione.");
        var valid = await db.Set<SupportTag>().Where(t => tagIds.Contains(t.Id) && t.IsActive).Select(t => t.Id).ToListAsync(ct);
        if (valid.Count != tagIds.Count) throw HubException.Validation("Tag non valido.");
        var current = await db.Set<SupportConversationTag>().Where(t => t.ConversationId == conversation.Id).ToListAsync(ct);
        if (current.Select(t => t.TagId).ToHashSet().SetEquals(tagIds)) return;
        db.Set<SupportConversationTag>().RemoveRange(current.Where(t => !tagIds.Contains(t.TagId)));
        foreach (var tagId in tagIds.Except(current.Select(t => t.TagId))) db.Set<SupportConversationTag>().Add(new SupportConversationTag(conversation.Id, tagId));
        Event(conversation, ConversationEventKind.TagsChanged, null, string.Join(",", tagIds.Order()), me);
    }

    private async Task<SupportConversation> LoadAsync(long id, CancellationToken ct) =>
        await db.Set<SupportConversation>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Conversazione");

    private void Event(SupportConversation conversation, ConversationEventKind kind, string? from, string? to, Guid? staffId) =>
        db.Set<SupportConversationEvent>().Add(SupportConversationEvent.Create(conversation.Id, kind, from, to, staffId, clock.GetUtcNow()));

    private async Task<ConversationSummary> ChangedAsync(SupportConversation conversation, CancellationToken ct)
    {
        var summary = (await SummariesAsync([conversation], ct))[0];
        await realtime.ConversationChangedAsync(summary, ct);
        return summary;
    }

    private async Task<IReadOnlySet<Guid>> ValidMentionsAsync(Guid me, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var ids = (mentions ?? []).Where(id => id != me).ToHashSet();
        if (ids.Count == 0) return ids;
        if (ids.Count > 20) throw HubException.Validation("Si possono menzionare al massimo 20 persone in una nota.");
        var active = await db.StaffUsers.CountAsync(s => ids.Contains(s.Id) && s.IsActive, ct);
        if (active != ids.Count) throw HubException.Validation("Si possono menzionare solo persone attive del personale.");
        return ids;
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var set = ids.OfType<Guid>().ToHashSet();
        return set.Count == 0 ? [] : await db.StaffUsers.Where(s => set.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
    }

    private static SupportMessageView View(SupportMessage m, IReadOnlyDictionary<Guid, string> names, IReadOnlyList<AttachmentView> files) =>
        new(m.Id, m.ConversationId, m.Kind, m.AuthorStaffUserId, m.AuthorStaffUserId is { } a ? names.GetValueOrDefault(a) : null, m.Body, m.CreatedAt,
            m.Mentions.Select(x => x.StaffUserId).ToList(), files);

    /// <summary>Summaries with names and the last message visible to the customer (internal notes are not previews).</summary>
    internal async Task<IReadOnlyList<ConversationSummary>> SummariesAsync(IReadOnlyList<SupportConversation> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(r => r.Id).ToList();
        var categoryIds = rows.Select(r => r.CategoryId).OfType<Guid>().ToHashSet();
        var categories = categoryIds.Count == 0 ? []
            : await db.Set<SupportCategory>().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => new { c.Name, c.RouteToCustomerMicroTeam }, ct);
        var config = await settings.ConfigAsync(ct);
        var now = clock.GetUtcNow();
        var names = await NamesAsync(rows.Select(r => r.AssigneeStaffUserId), ct);
        var lastIds = await db.Set<SupportMessage>()
            .Where(m => ids.Contains(m.ConversationId) && m.Kind != SupportMessageKind.InternalNote && m.DeletedAt == null)
            .GroupBy(m => m.ConversationId).Select(g => g.Max(m => m.Id)).ToListAsync(ct);
        var previews = await db.Set<SupportMessage>().Where(m => lastIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.ConversationId, m => m.Body, ct);

        return rows.Select(c =>
        {
            var last = new[] { c.CreatedAt, c.LastCustomerMessageAt ?? c.CreatedAt, c.LastAgentMessageAt ?? c.CreatedAt }.Max();
            var waiting = c.Status is ConversationStatus.New or ConversationStatus.Assigned ? c.LastCustomerMessageAt ?? c.CreatedAt : (DateTimeOffset?)null;
            var preview = previews.GetValueOrDefault(c.Id);
            if (preview?.Length > PreviewLength) preview = preview[..PreviewLength] + "…";
            return new ConversationSummary(c.Id, c.Channel, c.Status, c.RequesterName, c.RequesterEmail, c.CustomerId, c.IdentityVerified, c.Subject,
                c.CategoryId, c.CategoryId is { } cat ? categories.GetValueOrDefault(cat)?.Name : null, c.AssigneeStaffUserId,
                c.AssigneeStaffUserId is { } a ? names.GetValueOrDefault(a) : null, c.AssigneeMicroTeamId, preview, c.CreatedAt, last, waiting,
                c.FirstResponseAt, c.Rating, c.OwnerSessionId, c.ContactId, c.Version,
                SupportSla.Evaluate(c, c.CategoryId is { } fc && categories.GetValueOrDefault(fc)?.RouteToCustomerMicroTeam == true, config, now));
        }).ToList();
    }
}
