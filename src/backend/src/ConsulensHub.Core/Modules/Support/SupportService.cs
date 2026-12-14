using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using ConsulensHub.Core.Modules.Organization;

namespace ConsulensHub.Core.Modules.Support;

/// <summary>
/// Support for the staff (REQ-SUP-002…005, 017, D-092, D-096): shared queue, taking, replies and internal notes, status.
/// Every change is audited and pushed in real time after saving.
/// </summary>
public sealed class SupportService(HubDbContext db, AuditTrail audit, NotificationService notifications, ISupportRealtime realtime,
    SupportSettingsService settings, TimeProvider clock)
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
            conversation.PreviousConversationId, conversation.RatingComment, conversation.AutoCloseAt);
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
        return new MessagePage(page.Select(m => View(m, names)).ToList(), rows.Count > take ? page[0].Id.ToString() : null);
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
    public async Task<SupportMessageView> PostAsync(Guid me, long id, bool isNote, string body, IReadOnlyCollection<Guid>? mentions, CancellationToken ct)
    {
        var conversation = await LoadAsync(id, ct);
        if (conversation.IsClosed) throw HubException.Conflict("La conversazione è chiusa: per scrivere al cliente apri un nuovo ticket.");
        var mentioned = isNote ? await ValidMentionsAsync(me, mentions, ct) : new HashSet<Guid>();
        if (!isNote && mentions is { Count: > 0 }) throw HubException.Validation("Le menzioni si usano solo nelle note interne.");

        var statusBefore = conversation.Status;
        var message = SupportMessage.Create(id, isNote ? SupportMessageKind.InternalNote : SupportMessageKind.Agent, me, body, null, clock.GetUtcNow());
        message.Mention(mentioned);
        db.Set<SupportMessage>().Add(message);
        if (!isNote)
        {
            conversation.AgentReplied(me, clock.GetUtcNow());
            if (statusBefore != conversation.Status) Event(conversation, ConversationEventKind.StatusChanged, statusBefore.ToString(), conversation.Status.ToString(), me);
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

        var view = View(message, await NamesAsync([me], ct));
        var summary = (await SummariesAsync([conversation], ct))[0];
        await realtime.MessageAddedAsync(summary, view, ct);
        return view;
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

    private static SupportMessageView View(SupportMessage m, IReadOnlyDictionary<Guid, string> names) =>
        new(m.Id, m.ConversationId, m.Kind, m.AuthorStaffUserId, m.AuthorStaffUserId is { } a ? names.GetValueOrDefault(a) : null, m.Body, m.CreatedAt,
            m.Mentions.Select(x => x.StaffUserId).ToList());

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
