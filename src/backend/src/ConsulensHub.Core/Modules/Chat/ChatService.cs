using System.Text.RegularExpressions;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Core.Modules.Chat;

public sealed class ChatOptions
{
    public const string SectionName = "Modules:Chat";
    /// <summary>Exceptional reading of direct conversations (D-147): off until OI-37 is closed.</summary>
    public bool AuditEnabled { get; set; }
}

/// <summary>Delivery of chat events in real time. The API sends them through SignalR; elsewhere nothing is sent.</summary>
public interface IChatRealtime
{
    /// <param name="recipients">Who receives it: the members of a members-only channel; null for an open channel (every connected colleague).</param>
    Task SendAsync(string eventName, object payload, IReadOnlyCollection<Guid>? recipients, CancellationToken ct);
}

internal sealed class NoChatRealtime : IChatRealtime
{
    public Task SendAsync(string eventName, object payload, IReadOnlyCollection<Guid>? recipients, CancellationToken ct) => Task.CompletedTask;
}

public sealed record ChatPerson(Guid StaffUserId, string Name);
public sealed record ChatChannelView(Guid Id, ChatChannelKind Kind, string Name, Guid? SpaceId, long? ProjectId, bool IsPrivate, bool IsMember,
    bool IsAdmin, bool Muted, int Unread, bool Mentioned, DateTimeOffset? LastMessageAt, bool Archived, IReadOnlyList<ChatPerson> Members, int Version);
public sealed record ChatReactionView(string Emoji, int Count, bool Mine);
public sealed record ChatAttachmentRef(Guid Id, string FileName, long SizeBytes, string ScanStatus);
public sealed record ChatMessageView(long Id, Guid ChannelId, long? ParentMessageId, ChatPerson Author, string Body, IReadOnlyList<Guid> Mentions,
    bool MentionsChannel, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool Deleted, long? TaskId, int ReplyCount, DateTimeOffset? LastReplyAt,
    IReadOnlyList<ChatReactionView> Reactions, IReadOnlyList<ChatAttachmentRef> Attachments, bool Pinned, int Version);
public sealed record ChatMessagePage(IReadOnlyList<ChatMessageView> Items, bool HasMore);
public sealed record ChatSearchHit(ChatMessageView Message, string ChannelName);
public sealed record NewChatMessage(string? Body, long? ParentMessageId, IReadOnlyList<Guid>? AttachmentIds);

/// <summary>
/// The internal chat (B.20, REQ-PRJ-301…306). Rules kept here, never only in the client:
/// - private free channels and direct conversations are read and written only by their members, Super Administrators included (SECURITY §17.1);
/// - space channels are listed for the space's members (everyone when the space has none); project channels once joined or for the project's
///   owner; both are open to every colleague who can see projects, like the projects themselves;
/// - the exceptional reading of a direct conversation needs chat.audit, a reason and lasts an hour (D-147).
/// </summary>
public sealed partial class ChatService(HubDbContext db, AuditTrail audit, NotificationService notifications, IChatRealtime realtime,
    IOptions<ChatOptions> options, TimeProvider clock)
{
    public const int MaxMessagesPerMinute = 30;
    public const int ChannelMentionLimit = 20;
    public const int MinAuditReason = 20;

    [GeneratedRegex(@"<@([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})>")]
    private static partial Regex MentionPattern();

    [GeneratedRegex(@"(^|\s)@canale\b", RegexOptions.IgnoreCase)]
    private static partial Regex ChannelMentionPattern();

    // ---------------------------------------------------------------- channels

    public async Task<IReadOnlyList<ChatChannelView>> MyChannelsAsync(Guid me, CancellationToken ct)
    {
        await EnsureSpaceChannelsAsync(me, ct);
        var memberships = await db.Set<ChatMember>().AsNoTracking().Where(m => m.StaffUserId == me).ToListAsync(ct);
        var ids = memberships.Select(m => m.ChannelId).ToList();
        var channels = await db.Set<ChatChannel>().AsNoTracking().Where(c => ids.Contains(c.Id) && c.ArchivedAt == null).ToListAsync(ct);
        return (await ViewsAsync(me, channels, memberships, ct)).OrderByDescending(c => c.LastMessageAt ?? DateTimeOffset.MinValue).ToList();
    }

    public async Task<int> UnreadTotalAsync(Guid me, CancellationToken ct) =>
        (await MyChannelsAsync(me, ct)).Where(c => !c.Muted || c.Mentioned).Sum(c => c.Unread);

    /// <summary>Public channels one can enter: free public channels, space and project channels not yet joined.</summary>
    public async Task<IReadOnlyList<ChatChannelView>> BrowseAsync(Guid me, CancellationToken ct)
    {
        var joined = await db.Set<ChatMember>().Where(m => m.StaffUserId == me).Select(m => m.ChannelId).ToListAsync(ct);
        var channels = await db.Set<ChatChannel>().AsNoTracking()
            .Where(c => c.ArchivedAt == null && !joined.Contains(c.Id) && c.Kind != ChatChannelKind.Direct && !c.IsPrivate).ToListAsync(ct);
        return (await ViewsAsync(me, channels, [], ct)).OrderBy(c => c.Name).ToList();
    }

    public async Task<ChatChannelView> ChannelAsync(Guid me, Guid id, CancellationToken ct)
    {
        var channel = await ReadableAsync(me, id, ct);
        var member = await db.Set<ChatMember>().AsNoTracking().SingleOrDefaultAsync(m => m.ChannelId == id && m.StaffUserId == me, ct);
        return (await ViewsAsync(me, [channel], member is null ? [] : [member], ct))[0];
    }

    /// <summary>The channel of a project, created when first asked for; asking joins it (REQ-PRJ-301).</summary>
    public async Task<ChatChannelView> ProjectChannelAsync(Guid me, long projectId, CancellationToken ct)
    {
        var project = await db.Set<Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, ct) ?? throw HubException.NotFound("Progetto");
        var channel = await db.Set<ChatChannel>().SingleOrDefaultAsync(c => c.ProjectId == projectId, ct);
        if (channel is null)
        {
            channel = ChatChannel.ForProject(project.SpaceId, projectId, clock.GetUtcNow());
            db.Set<ChatChannel>().Add(channel);
        }
        await JoinAsync(me, channel, ct);
        return await ChannelAsync(me, channel.Id, ct);
    }

    public async Task<ChatChannelView> CreateFreeAsync(Guid me, string name, bool isPrivate, IReadOnlyList<Guid>? memberIds, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var channel = ChatChannel.Free(name, isPrivate, me, now);
        db.Set<ChatChannel>().Add(channel);
        db.Set<ChatMember>().Add(ChatMember.Create(channel.Id, me, true, now));
        foreach (var id in await ActiveStaffAsync((memberIds ?? []).Where(x => x != me), ct))
            db.Set<ChatMember>().Add(ChatMember.Create(channel.Id, id, false, now));
        audit.Record(me, "chat.channel_created", "ChatChannel", channel.Id, null, channel.AuditView());
        await db.SaveChangesAsync(ct);
        return await ChannelAsync(me, channel.Id, ct);
    }

    /// <summary>A direct conversation with 1–8 colleagues: the same people always reopen the same conversation (REQ-PRJ-302).</summary>
    public async Task<ChatChannelView> DirectAsync(Guid me, IReadOnlyList<Guid> others, CancellationToken ct)
    {
        var people = (await ActiveStaffAsync(others.Where(x => x != me), ct)).ToList();
        if (people.Count == 0) throw HubException.Validation("Scegli almeno un collega.");
        if (people.Count + 1 > ChatChannel.MaxDirectMembers) throw HubException.Validation($"Al massimo {ChatChannel.MaxDirectMembers} persone in una conversazione.");
        var all = people.Append(me).ToList();
        var key = ChatChannel.KeyOf(all);
        var channel = await db.Set<ChatChannel>().AsNoTracking().SingleOrDefaultAsync(c => c.DirectKey == key, ct);
        if (channel is null)
        {
            var now = clock.GetUtcNow();
            channel = ChatChannel.Direct(all, me, now);
            db.Set<ChatChannel>().Add(channel);
            foreach (var id in all) db.Set<ChatMember>().Add(ChatMember.Create(channel.Id, id, false, now));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                // Two colleagues opened the same conversation at the same moment: use the one that was saved.
                db.ChangeTracker.Clear();
                channel = await db.Set<ChatChannel>().AsNoTracking().SingleAsync(c => c.DirectKey == key, ct);
            }
        }
        return await ChannelAsync(me, channel.Id, ct);
    }

    public async Task<ChatChannelView> UpdateAsync(Guid me, Guid id, int version, string? name, bool? isPrivate, bool? archived, CancellationToken ct)
    {
        var channel = await db.Set<ChatChannel>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Canale");
        if (channel.Kind != ChatChannelKind.Free) throw HubException.Validation("Si modificano solo i canali liberi.");
        await RequireAdminAsync(me, id, ct);
        VersionCheck.Ensure(channel, version);
        var before = channel.AuditView();
        if (name is not null) channel.Rename(name);
        if (isPrivate is { } p && p != channel.IsPrivate) channel.SetPrivate(p);
        if (archived is { } a) channel.Archive(a, clock.GetUtcNow());
        audit.Record(me, "chat.channel_updated", "ChatChannel", id, before, channel.AuditView());
        await db.SaveChangesAsync(ct);
        await realtime.SendAsync("channelUpdated", new { channelId = id }, await RecipientsAsync(channel, ct), ct);
        return await ChannelAsync(me, id, ct);
    }

    /// <summary>Entering a channel: open channels by oneself; private free channels and group conversations by invitation of a member.</summary>
    public async Task<ChatChannelView> AddMemberAsync(Guid me, Guid id, Guid staffId, CancellationToken ct)
    {
        var channel = await db.Set<ChatChannel>().SingleOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null, ct) ?? throw HubException.NotFound("Canale");
        if (staffId == me && !channel.MembersOnly)
        {
            await JoinAsync(me, channel, ct);
            return await ChannelAsync(me, id, ct);
        }
        await RequireMemberAsync(me, channel, ct);
        if (channel.Kind == ChatChannelKind.Direct)
            throw HubException.Validation("Per aggiungere qualcuno a una conversazione diretta se ne apre una nuova con tutte le persone.");
        if (!(await ActiveStaffAsync([staffId], ct)).Any()) throw HubException.NotFound("Collega");
        if (!await db.Set<ChatMember>().AnyAsync(m => m.ChannelId == id && m.StaffUserId == staffId, ct))
        {
            db.Set<ChatMember>().Add(ChatMember.Create(id, staffId, false, clock.GetUtcNow()));
            audit.Record(me, "chat.member_added", "ChatChannel", id, null, new { staffId });
            await db.SaveChangesAsync(ct);
            await realtime.SendAsync("channelUpdated", new { channelId = id }, [staffId], ct);
        }
        return await ChannelAsync(me, id, ct);
    }

    public async Task RemoveMemberAsync(Guid me, Guid id, Guid staffId, CancellationToken ct)
    {
        var channel = await db.Set<ChatChannel>().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Canale");
        if (channel.Kind == ChatChannelKind.Direct) throw HubException.Validation("Da una conversazione diretta non si esce.");
        if (channel.Kind == ChatChannelKind.General) throw HubException.Validation("Il canale Consulens è di tutti: si può silenziare, non lasciare.");
        if (staffId != me) await RequireAdminAsync(me, id, ct);
        var member = await db.Set<ChatMember>().SingleOrDefaultAsync(m => m.ChannelId == id && m.StaffUserId == staffId, ct);
        if (member is null) return;
        db.Set<ChatMember>().Remove(member);
        audit.Record(me, staffId == me ? "chat.member_left" : "chat.member_removed", "ChatChannel", id, new { staffId }, null);
        await db.SaveChangesAsync(ct);
        await realtime.SendAsync("channelUpdated", new { channelId = id }, [staffId], ct);
    }

    public async Task MarkReadAsync(Guid me, Guid id, long messageId, CancellationToken ct)
    {
        var channel = await ReadableAsync(me, id, ct);
        var member = await JoinAsync(me, channel, ct, save: false);
        member.Read(messageId);
        await db.SaveChangesAsync(ct);
        await realtime.SendAsync("read", new { channelId = id, messageId }, [me], ct);
    }

    public async Task MuteAsync(Guid me, Guid id, bool muted, CancellationToken ct)
    {
        var channel = await ReadableAsync(me, id, ct);
        var member = await JoinAsync(me, channel, ct, save: false);
        member.Mute(muted);
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- messages

    public async Task<ChatMessagePage> MessagesAsync(Guid me, Guid channelId, long? before, long? after, long? thread, int limit, CancellationToken ct)
    {
        await ReadableAsync(me, channelId, ct);
        return await PageAsync(me, channelId, before, after, thread, limit, ct);
    }

    private async Task<ChatMessagePage> PageAsync(Guid me, Guid channelId, long? before, long? after, long? thread, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, 100);
        var q = db.Set<ChatMessage>().AsNoTracking().Where(m => m.ChannelId == channelId);
        q = thread is { } t ? q.Where(m => m.Id == t || m.ParentMessageId == t) : q.Where(m => m.ParentMessageId == null);
        List<ChatMessage> rows;
        if (after is { } a)
            rows = await q.Where(m => m.Id > a).OrderBy(m => m.Id).Take(take + 1).ToListAsync(ct);
        else
        {
            if (before is { } b) q = q.Where(m => m.Id < b);
            rows = await q.OrderByDescending(m => m.Id).Take(take + 1).ToListAsync(ct);
            rows.Reverse();
            var more = rows.Count > take;
            if (more) rows.RemoveAt(0);
            return new ChatMessagePage(await MessageViewsAsync(me, rows, ct), more);
        }
        var hasMore = rows.Count > take;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        return new ChatMessagePage(await MessageViewsAsync(me, rows, ct), hasMore);
    }

    public async Task<ChatMessageView> PostAsync(Guid me, Guid channelId, NewChatMessage input, CancellationToken ct)
    {
        var channel = await ReadableAsync(me, channelId, ct);
        if (channel.ArchivedAt is not null) throw HubException.Conflict("Il canale è archiviato.");
        if (channel.ProjectId is { } pid && await db.Set<Project>().AnyAsync(p => p.Id == pid && p.Status == ProjectState.Archived, ct))
            throw HubException.Conflict("Il progetto è archiviato: il suo canale è di sola lettura.");
        var now = clock.GetUtcNow();
        if (await db.Set<ChatMessage>().CountAsync(m => m.AuthorStaffUserId == me && m.CreatedAt > now.AddMinutes(-1), ct) >= MaxMessagesPerMinute)
            throw HubException.Validation("Troppi messaggi in poco tempo: riprova tra un minuto.");
        var body = ChatMessage.CleanBody(input.Body);
        var attachmentIds = (input.AttachmentIds ?? []).Distinct().ToList();
        if (body.Length == 0 && attachmentIds.Count == 0) throw HubException.Validation("Il messaggio è vuoto.");

        ChatMessage? parent = null;
        if (input.ParentMessageId is { } parentId)
        {
            parent = await db.Set<ChatMessage>().SingleOrDefaultAsync(m => m.Id == parentId && m.ChannelId == channelId, ct)
                ?? throw HubException.NotFound("Messaggio");
            if (parent.ParentMessageId is not null) throw HubException.Validation("Si risponde al messaggio principale del filo.");
        }
        var (mentions, mentionsChannel) = await MentionsAsync(me, channel, body, ct);
        var attachments = attachmentIds.Count == 0 ? [] : await db.Set<WorkAttachment>()
            .Where(x => attachmentIds.Contains(x.Id) && x.OwnerType == WorkAttachmentOwner.ChatMessage && x.OwnerId == null && x.UploadedByStaffUserId == me && x.DeletedAt == null)
            .ToListAsync(ct);
        if (attachments.Count != attachmentIds.Count) throw HubException.Validation("Uno degli allegati non è valido.");

        var member = await JoinAsync(me, channel, ct, save: false);
        var message = ChatMessage.Create(channelId, parent?.Id, me, body, mentions, mentionsChannel, now);
        db.Set<ChatMessage>().Add(message);
        await db.SaveChangesAsync(ct);
        foreach (var a in attachments) a.TieTo(message.Id);
        parent?.ReplyAdded(now);
        member.Read(message.Id);
        var tracked = await db.Set<ChatChannel>().SingleAsync(c => c.Id == channelId, ct);
        tracked.Touched(now);
        await db.SaveChangesAsync(ct);

        var view = (await MessageViewsAsync(me, [message], ct))[0];
        await realtime.SendAsync("message", view, await RecipientsAsync(channel, ct), ct);
        await NotifyAsync(me, channel, message, parent, ct);
        return view;
    }

    public async Task<ChatMessageView> EditAsync(Guid me, long id, int version, string? body, CancellationToken ct)
    {
        var message = await OwnMessageAsync(me, id, ct);
        VersionCheck.Ensure(message, version);
        var channel = await ReadableAsync(me, message.ChannelId, ct);
        var clean = ChatMessage.CleanBody(body);
        if (clean.Length == 0) throw HubException.Validation("Il messaggio è vuoto: per toglierlo cancellalo.");
        var (mentions, mentionsChannel) = await MentionsAsync(me, channel, clean, ct);
        message.Edit(clean, mentions, mentionsChannel, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        var view = (await MessageViewsAsync(me, [message], ct))[0];
        await realtime.SendAsync("messageUpdated", view, await RecipientsAsync(channel, ct), ct);
        return view;
    }

    public async Task DeleteAsync(Guid me, long id, int version, CancellationToken ct)
    {
        var message = await OwnMessageAsync(me, id, ct);
        VersionCheck.Ensure(message, version);
        var channel = await ReadableAsync(me, message.ChannelId, ct);
        message.Delete(clock.GetUtcNow());
        foreach (var a in await db.Set<WorkAttachment>().Where(x => x.OwnerType == WorkAttachmentOwner.ChatMessage && x.OwnerId == id).ToListAsync(ct))
            a.Delete(me, clock.GetUtcNow());
        db.Set<ChatPin>().RemoveRange(await db.Set<ChatPin>().Where(p => p.MessageId == id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        await realtime.SendAsync("messageDeleted", new { channelId = channel.Id, messageId = id }, await RecipientsAsync(channel, ct), ct);
    }

    public async Task<ChatMessageView> ReactAsync(Guid me, long id, string emoji, bool on, CancellationToken ct)
    {
        var e = emoji.Trim();
        if (e.Length is 0 or > ChatReaction.MaxEmojiLength) throw HubException.Validation("Reazione non valida.");
        var message = await db.Set<ChatMessage>().SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw HubException.NotFound("Messaggio");
        var channel = await ReadableAsync(me, message.ChannelId, ct);
        if (message.DeletedAt is not null) throw HubException.Conflict("Il messaggio è stato cancellato.");
        var existing = await db.Set<ChatReaction>().SingleOrDefaultAsync(r => r.MessageId == id && r.StaffUserId == me && r.Emoji == e, ct);
        if (on && existing is null) db.Set<ChatReaction>().Add(ChatReaction.Create(id, me, e, clock.GetUtcNow()));
        if (!on && existing is not null) db.Set<ChatReaction>().Remove(existing);
        await db.SaveChangesAsync(ct);
        var view = (await MessageViewsAsync(me, [message], ct))[0];
        await realtime.SendAsync("reaction", new { channelId = channel.Id, messageId = id }, await RecipientsAsync(channel, ct), ct);
        return view;
    }

    public async Task<IReadOnlyList<ChatMessageView>> PinsAsync(Guid me, Guid channelId, CancellationToken ct)
    {
        await ReadableAsync(me, channelId, ct);
        var ids = await db.Set<ChatPin>().Where(p => p.ChannelId == channelId).OrderByDescending(p => p.PinnedAt).Select(p => p.MessageId).ToListAsync(ct);
        var rows = await db.Set<ChatMessage>().AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        return await MessageViewsAsync(me, ids.Select(i => rows.Single(r => r.Id == i)).ToList(), ct);
    }

    public async Task PinAsync(Guid me, Guid channelId, long messageId, bool on, CancellationToken ct)
    {
        var channel = await ReadableAsync(me, channelId, ct);
        var message = await db.Set<ChatMessage>().AsNoTracking().SingleOrDefaultAsync(m => m.Id == messageId && m.ChannelId == channelId, ct)
            ?? throw HubException.NotFound("Messaggio");
        var pin = await db.Set<ChatPin>().SingleOrDefaultAsync(p => p.ChannelId == channelId && p.MessageId == messageId, ct);
        if (on && pin is null)
        {
            if (message.DeletedAt is not null) throw HubException.Conflict("Il messaggio è stato cancellato.");
            if (await db.Set<ChatPin>().CountAsync(p => p.ChannelId == channelId, ct) >= ChatPin.MaxPerChannel)
                throw HubException.Validation($"Al massimo {ChatPin.MaxPerChannel} messaggi fissati per canale.");
            db.Set<ChatPin>().Add(ChatPin.Create(channelId, messageId, me, clock.GetUtcNow()));
        }
        if (!on && pin is not null) db.Set<ChatPin>().Remove(pin);
        await db.SaveChangesAsync(ct);
        await realtime.SendAsync("channelUpdated", new { channelId }, await RecipientsAsync(channel, ct), ct);
    }

    /// <summary>"Trasforma in attività" (REQ-PRJ-305): the task links back to the message and the thread shows the task.</summary>
    public async Task<long> ToTaskAsync(Guid me, long messageId, string? title, long? projectId, Guid? assignee, WorkTaskService tasks, CancellationToken ct)
    {
        var message = await db.Set<ChatMessage>().SingleOrDefaultAsync(m => m.Id == messageId, ct) ?? throw HubException.NotFound("Messaggio");
        var channel = await ReadableAsync(me, message.ChannelId, ct);
        if (message.DeletedAt is not null) throw HubException.Conflict("Il messaggio è stato cancellato.");
        if (message.TaskId is { } existing) return existing;
        var text = await PlainAsync(message.Body, ct);
        var t = string.IsNullOrWhiteSpace(title) ? FirstLine(text) : title.Trim();
        var description = $"{text}\n\nDalla chat: /chat/{channel.Id}?messaggio={message.Id}";
        var detail = await tasks.CreateAsync(me, new NewTask(t, description, null, null, assignee ?? me, null, null, null, null, null,
            ProjectId: projectId ?? channel.ProjectId), ct);
        message.LinkTask(detail.Task.Id);
        await db.SaveChangesAsync(ct);
        await realtime.SendAsync("messageUpdated", (await MessageViewsAsync(me, [message], ct))[0], await RecipientsAsync(channel, ct), ct);
        return detail.Task.Id;
    }

    /// <summary>Search only in the channels one is a member of (SECURITY §17.1).</summary>
    public async Task<IReadOnlyList<ChatSearchHit>> SearchAsync(Guid me, string q, CancellationToken ct)
    {
        var term = q.Trim();
        if (term.Length < 2) return [];
        var mine = await db.Set<ChatMember>().Where(m => m.StaffUserId == me).Select(m => m.ChannelId).ToListAsync(ct);
        var rows = await db.Set<ChatMessage>().AsNoTracking()
            .Where(m => mine.Contains(m.ChannelId) && m.DeletedAt == null && m.Body.Contains(term))
            .OrderByDescending(m => m.Id).Take(50).ToListAsync(ct);
        var views = await MessageViewsAsync(me, rows, ct);
        var channelIds = rows.Select(r => r.ChannelId).Distinct().ToList();
        var channels = await db.Set<ChatChannel>().AsNoTracking().Where(c => channelIds.Contains(c.Id)).ToListAsync(ct);
        var memberships = await db.Set<ChatMember>().AsNoTracking().Where(m => m.StaffUserId == me && channelIds.Contains(m.ChannelId)).ToListAsync(ct);
        var names = (await ViewsAsync(me, channels, memberships, ct)).ToDictionary(c => c.Id, c => c.Name);
        return views.Select(v => new ChatSearchHit(v, names[v.ChannelId])).ToList();
    }

    /// <summary>Downloading a chat attachment: only who can read its channel (SECURITY §17.4).</summary>
    public async Task EnsureAttachmentReadableAsync(Guid me, Guid attachmentId, CancellationToken ct)
    {
        var messageId = await db.Set<WorkAttachment>().AsNoTracking()
            .Where(a => a.Id == attachmentId && a.OwnerType == WorkAttachmentOwner.ChatMessage && a.OwnerId != null && a.DeletedAt == null)
            .Select(a => a.OwnerId).SingleOrDefaultAsync(ct) ?? throw HubException.NotFound("Allegato");
        var channelId = await db.Set<ChatMessage>().Where(m => m.Id == messageId).Select(m => m.ChannelId).SingleAsync(ct);
        try { await ReadableAsync(me, channelId, ct); }
        catch (HubException) { throw HubException.NotFound("Allegato"); }
    }

    // ---------------------------------------------------------------- exceptional reading (D-147)

    public async Task<ChatChannelView> AuditOpenAsync(Guid me, Guid channelId, string? reason, string? correlationId, CancellationToken ct)
    {
        if (!options.Value.AuditEnabled) throw HubException.Unavailable("L'accesso eccezionale ai messaggi diretti non è attivo (OI-37).");
        var r = reason?.Trim() ?? "";
        if (r.Length < MinAuditReason) throw HubException.Validation($"Scrivi il motivo (almeno {MinAuditReason} caratteri).");
        if (r.Length > 1000) throw HubException.Validation("Il motivo supera i 1000 caratteri.");
        var channel = await db.Set<ChatChannel>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == channelId, ct) ?? throw HubException.NotFound("Conversazione");
        if (!channel.MembersOnly) throw HubException.Validation("Il canale è aperto: non serve l'accesso eccezionale.");
        var now = clock.GetUtcNow();
        db.Set<ChatAuditGrant>().Add(ChatAuditGrant.Create(channelId, me, r, now));
        db.AccessLog.Add(AccessLogEntry.Create(now, me, null, "ChatAudit", correlationId, channelId.ToString("N")));
        audit.Record(me, "chat.audit_opened", "ChatChannel", channelId, null, new { reason = r });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync(me, [channel], [], ct))[0];
    }

    public async Task<ChatMessagePage> AuditMessagesAsync(Guid me, Guid channelId, long? before, CancellationToken ct)
    {
        if (!options.Value.AuditEnabled) throw HubException.Unavailable("L'accesso eccezionale ai messaggi diretti non è attivo (OI-37).");
        var now = clock.GetUtcNow();
        if (!await db.Set<ChatAuditGrant>().AnyAsync(g => g.StaffUserId == me && g.ChannelId == channelId && g.ExpiresAt > now, ct))
            throw HubException.Forbidden("Apri la conversazione con il motivo: l'accesso dura 60 minuti.");
        return await PageAsync(me, channelId, before, null, null, 100, ct);
    }

    // ---------------------------------------------------------------- rules

    /// <summary>The channel, if one may read it: members-only channels only for members (no exception, not even Super Administrators).</summary>
    private async Task<ChatChannel> ReadableAsync(Guid me, Guid id, CancellationToken ct)
    {
        var channel = await db.Set<ChatChannel>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw HubException.NotFound("Canale");
        if (channel.MembersOnly && !await db.Set<ChatMember>().AnyAsync(m => m.ChannelId == id && m.StaffUserId == me, ct))
            throw HubException.NotFound("Canale"); // not even its existence is revealed
        return channel;
    }

    private async Task RequireMemberAsync(Guid me, ChatChannel channel, CancellationToken ct)
    {
        if (!await db.Set<ChatMember>().AnyAsync(m => m.ChannelId == channel.Id && m.StaffUserId == me, ct))
            throw channel.MembersOnly ? HubException.NotFound("Canale") : HubException.Forbidden("Entra nel canale per farlo.");
    }

    private async Task RequireAdminAsync(Guid me, Guid id, CancellationToken ct)
    {
        var member = await db.Set<ChatMember>().AsNoTracking().SingleOrDefaultAsync(m => m.ChannelId == id && m.StaffUserId == me, ct);
        if (member is null) throw HubException.NotFound("Canale");
        if (!member.IsAdmin) throw HubException.Forbidden("Solo gli amministratori del canale possono farlo.");
    }

    private async Task<ChatMember> JoinAsync(Guid me, ChatChannel channel, CancellationToken ct, bool save = true)
    {
        var member = await db.Set<ChatMember>().SingleOrDefaultAsync(m => m.ChannelId == channel.Id && m.StaffUserId == me, ct);
        if (member is not null) return member;
        if (channel.MembersOnly) throw HubException.NotFound("Canale");
        member = ChatMember.Create(channel.Id, me, false, clock.GetUtcNow());
        // Joining does not make the history unread.
        var last = await db.Set<ChatMessage>().Where(m => m.ChannelId == channel.Id).MaxAsync(m => (long?)m.Id, ct);
        if (last is { } l) member.Read(l);
        db.Set<ChatMember>().Add(member);
        if (save) await db.SaveChangesAsync(ct);
        return member;
    }

    /// <summary>Space channels exist for every active space and list the space's members (everyone when the space has none).</summary>
    private async Task EnsureSpaceChannelsAsync(Guid me, CancellationToken ct)
    {
        await EnsureGeneralChannelAsync(me, ct);
        var spaces = await db.Set<Space>().AsNoTracking().Where(s => !s.IsArchived)
            .Select(s => new { s.Id, Mine = !s.Members.Any() || s.Members.Any(m => m.StaffUserId == me) }).ToListAsync(ct);
        var existing = await db.Set<ChatChannel>().Where(c => c.Kind == ChatChannelKind.Space).Select(c => new { c.Id, c.SpaceId }).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var changed = false;
        foreach (var s in spaces.Where(s => existing.All(e => e.SpaceId != s.Id)))
        {
            var channel = ChatChannel.ForSpace(s.Id, now);
            db.Set<ChatChannel>().Add(channel);
            existing.Add(new { channel.Id, SpaceId = (Guid?)s.Id });
            changed = true;
        }
        if (changed)
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { db.ChangeTracker.Clear(); } // created by a colleague at the same time
            existing = await db.Set<ChatChannel>().Where(c => c.Kind == ChatChannelKind.Space).Select(c => new { c.Id, c.SpaceId }).ToListAsync(ct);
        }
        var joined = await db.Set<ChatMember>().Where(m => m.StaffUserId == me).Select(m => m.ChannelId).ToListAsync(ct);
        var toJoin = existing.Where(e => spaces.Any(s => s.Mine && s.Id == e.SpaceId) && !joined.Contains(e.Id)).ToList();
        // Owners of active projects see their project's channel.
        var owned = await db.Set<ChatChannel>().Where(c => c.Kind == ChatChannelKind.Project && !joined.Contains(c.Id)
            && db.Set<Project>().Any(p => p.Id == c.ProjectId && p.OwnerStaffUserId == me && p.Status != ProjectState.Archived))
            .Select(c => new { c.Id, c.SpaceId }).ToListAsync(ct);
        if (toJoin.Count + owned.Count == 0) return;
        foreach (var c in toJoin.Concat(owned))
        {
            var channel = await db.Set<ChatChannel>().AsNoTracking().SingleAsync(x => x.Id == c.Id, ct);
            await JoinAsync(me, channel, ct, save: false);
        }
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { db.ChangeTracker.Clear(); }
    }

    /// <summary>
    /// The general channel of all Consulens (D-154): created when first needed, every active colleague with the chat joins it;
    /// Super Administrators are its administrators (so they may write @canale to everyone).
    /// </summary>
    private async Task EnsureGeneralChannelAsync(Guid me, CancellationToken ct)
    {
        var general = await db.Set<ChatChannel>().AsNoTracking().Where(c => c.Kind == ChatChannelKind.General).OrderBy(c => c.CreatedAt).FirstOrDefaultAsync(ct);
        if (general is null)
        {
            general = ChatChannel.ForEveryone(clock.GetUtcNow());
            db.Set<ChatChannel>().Add(general);
            await db.SaveChangesAsync(ct);
            db.Entry(general).State = EntityState.Detached;
            // Two colleagues opening the chat at the same time: everyone uses the oldest.
            general = await db.Set<ChatChannel>().AsNoTracking().Where(c => c.Kind == ChatChannelKind.General).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).FirstAsync(ct);
        }
        if (await db.Set<ChatMember>().AnyAsync(m => m.ChannelId == general.Id && m.StaffUserId == me, ct)) return;
        var member = await JoinAsync(me, general, ct, save: false);
        if (await db.Set<StaffUser>().AnyAsync(s => s.Id == me && s.IsSuperAdmin, ct)) member.MakeAdmin(true);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { db.ChangeTracker.Clear(); }
    }

    private async Task<IReadOnlyList<Guid>?> RecipientsAsync(ChatChannel channel, CancellationToken ct) =>
        channel.MembersOnly ? await db.Set<ChatMember>().Where(m => m.ChannelId == channel.Id).Select(m => m.StaffUserId).ToListAsync(ct) : null;

    private async Task<IEnumerable<Guid>> ActiveStaffAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Set<StaffUser>().Where(s => list.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(ct);
    }

    private async Task<(IReadOnlyList<Guid>, bool)> MentionsAsync(Guid me, ChatChannel channel, string body, CancellationToken ct)
    {
        var ids = MentionPattern().Matches(body).Select(m => Guid.Parse(m.Groups[1].Value)).Distinct().ToList();
        var valid = (await ActiveStaffAsync(ids, ct)).ToList();
        if (channel.MembersOnly)
        {
            var members = await db.Set<ChatMember>().Where(m => m.ChannelId == channel.Id).Select(m => m.StaffUserId).ToListAsync(ct);
            valid = valid.Where(members.Contains).ToList(); // nobody is told about a private conversation they are not in
        }
        var all = ChannelMentionPattern().IsMatch(body);
        if (all)
        {
            var count = await db.Set<ChatMember>().CountAsync(m => m.ChannelId == channel.Id, ct);
            if (count > ChannelMentionLimit && !await db.Set<ChatMember>().AnyAsync(m => m.ChannelId == channel.Id && m.StaffUserId == me && m.IsAdmin, ct))
                throw HubException.Forbidden($"@canale nei canali con più di {ChannelMentionLimit} membri lo usano solo gli amministratori del canale.");
        }
        return (valid, all);
    }

    /// <summary>Mentions and direct messages notify, unless the channel is muted (a mention always notifies).</summary>
    private async Task NotifyAsync(Guid me, ChatChannel channel, ChatMessage message, ChatMessage? parent, CancellationToken ct)
    {
        var members = await db.Set<ChatMember>().AsNoTracking().Where(m => m.ChannelId == channel.Id && m.StaffUserId != me).ToListAsync(ct);
        var author = await db.Set<StaffUser>().Where(s => s.Id == me).Select(s => s.DisplayName).SingleAsync(ct);
        var name = (await ViewsAsync(me, [channel], [], ct))[0].Name;
        var preview = Preview(await PlainAsync(message.Body, ct));
        var link = $"/chat/{channel.Id}?messaggio={message.Id}";
        var targets = new HashSet<Guid>(message.MentionIds.Where(id => id != me));
        if (message.MentionsChannel) foreach (var m in members) targets.Add(m.StaffUserId);
        if (channel.Kind == ChatChannelKind.Direct) foreach (var m in members.Where(m => !m.Muted)) targets.Add(m.StaffUserId);
        if (parent is not null && parent.AuthorStaffUserId != me) targets.Add(parent.AuthorStaffUserId); // replies in one's thread
        var mentioned = new HashSet<Guid>(message.MentionIds);
        foreach (var t in targets)
        {
            var muted = members.FirstOrDefault(m => m.StaffUserId == t)?.Muted ?? false;
            if (muted && !mentioned.Contains(t)) continue;
            var title = channel.Kind == ChatChannelKind.Direct ? $"Messaggio da {author}" : mentioned.Contains(t) ? $"{author} ti ha menzionato in {name}" : $"{author} in {name}";
            await notifications.NotifyAsync(t, NotificationKind.ChatMessage, title, preview, link, null, me, $"chat:{message.Id}:{t}", ct);
        }
        if (targets.Count > 0) await db.SaveChangesAsync(ct);
    }

    private async Task<ChatMessage> OwnMessageAsync(Guid me, long id, CancellationToken ct)
    {
        var message = await db.Set<ChatMessage>().SingleOrDefaultAsync(m => m.Id == id, ct) ?? throw HubException.NotFound("Messaggio");
        await ReadableAsync(me, message.ChannelId, ct);
        if (message.AuthorStaffUserId != me) throw HubException.Forbidden("Si modificano e si cancellano solo i propri messaggi.");
        return message;
    }

    /// <summary>The text with mentions as names, for previews, notifications and tasks.</summary>
    private async Task<string> PlainAsync(string body, CancellationToken ct)
    {
        var ids = MentionPattern().Matches(body).Select(m => Guid.Parse(m.Groups[1].Value)).Distinct().ToList();
        if (ids.Count == 0) return body;
        var names = await db.Set<StaffUser>().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        return MentionPattern().Replace(body, m => "@" + (names.TryGetValue(Guid.Parse(m.Groups[1].Value), out var n) ? n : "collega"));
    }

    private static string Preview(string text) => text.Length <= 140 ? text : text[..140] + "…";

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "Attività dalla chat";
        return line.Length <= 200 ? line : line[..197] + "…";
    }

    // ---------------------------------------------------------------- views

    private async Task<IReadOnlyList<ChatChannelView>> ViewsAsync(Guid me, IReadOnlyList<ChatChannel> channels, IReadOnlyList<ChatMember> mine, CancellationToken ct)
    {
        if (channels.Count == 0) return [];
        var ids = channels.Select(c => c.Id).ToList();
        var spaceIds = channels.Where(c => c.SpaceId != null).Select(c => c.SpaceId!.Value).Distinct().ToList();
        var projectIds = channels.Where(c => c.ProjectId != null).Select(c => c.ProjectId!.Value).Distinct().ToList();
        var spaces = await db.Set<Space>().AsNoTracking().Where(s => spaceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var projects = await db.Set<Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => new { p.Name, p.Status }, ct);
        var membersOnly = channels.Where(c => c.Kind is ChatChannelKind.Direct or ChatChannelKind.Free).Select(c => c.Id).ToList();
        var people = await db.Set<ChatMember>().AsNoTracking().Where(m => membersOnly.Contains(m.ChannelId))
            .Join(db.Set<StaffUser>(), m => m.StaffUserId, s => s.Id, (m, s) => new { m.ChannelId, s.Id, s.DisplayName }).ToListAsync(ct);
        var reads = mine.ToDictionary(m => m.ChannelId);
        var unread = new Dictionary<Guid, (int Count, bool Mentioned)>();
        foreach (var m in mine.Where(m => ids.Contains(m.ChannelId)))
        {
            var last = m.LastReadMessageId ?? 0;
            var rows = await db.Set<ChatMessage>().AsNoTracking()
                .Where(x => x.ChannelId == m.ChannelId && x.Id > last && x.AuthorStaffUserId != me && x.DeletedAt == null && x.ParentMessageId == null)
                .Select(x => new { x.Mentions, x.MentionsChannel }).Take(100).ToListAsync(ct);
            var key = me.ToString();
            unread[m.ChannelId] = (rows.Count, rows.Any(r => r.MentionsChannel || (r.Mentions != null && r.Mentions.Contains(key))));
        }
        return channels.Select(c =>
        {
            var members = people.Where(p => p.ChannelId == c.Id).Select(p => new ChatPerson(p.Id, p.DisplayName)).OrderBy(p => p.Name).ToList();
            var name = c.Kind switch
            {
                ChatChannelKind.General => c.Name ?? "Consulens",
                ChatChannelKind.Space => spaces.GetValueOrDefault(c.SpaceId!.Value) ?? "Spazio",
                ChatChannelKind.Project => projects.TryGetValue(c.ProjectId!.Value, out var p) ? p.Name : "Progetto",
                ChatChannelKind.Direct => string.Join(", ", members.Where(x => x.StaffUserId != me).Select(x => x.Name)) is { Length: > 0 } n ? n : "Solo tu",
                _ => c.Name ?? "Canale",
            };
            var archived = c.ArchivedAt != null || (c.ProjectId is { } pid && projects.TryGetValue(pid, out var pr) && pr.Status == ProjectState.Archived);
            reads.TryGetValue(c.Id, out var me_);
            var (count, mentioned) = unread.GetValueOrDefault(c.Id);
            return new ChatChannelView(c.Id, c.Kind, name, c.SpaceId, c.ProjectId, c.IsPrivate, me_ is not null, me_?.IsAdmin ?? false, me_?.Muted ?? false,
                count, mentioned, c.LastMessageAt, archived, c.Kind == ChatChannelKind.Direct || c.IsPrivate || c.Kind == ChatChannelKind.Free ? members : [], c.Version);
        }).ToList();
    }

    private async Task<IReadOnlyList<ChatMessageView>> MessageViewsAsync(Guid me, IReadOnlyList<ChatMessage> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(r => r.Id).ToList();
        var authorIds = rows.Select(r => r.AuthorStaffUserId).Distinct().ToList();
        var authors = await db.Set<StaffUser>().AsNoTracking().Where(s => authorIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        var reactions = await db.Set<ChatReaction>().AsNoTracking().Where(r => ids.Contains(r.MessageId)).ToListAsync(ct);
        var files = await db.Set<WorkAttachment>().AsNoTracking()
            .Where(a => a.OwnerType == WorkAttachmentOwner.ChatMessage && a.OwnerId != null && ids.Contains(a.OwnerId.Value) && a.DeletedAt == null).ToListAsync(ct);
        var channelIds = rows.Select(r => r.ChannelId).Distinct().ToList();
        var pins = await db.Set<ChatPin>().AsNoTracking().Where(p => channelIds.Contains(p.ChannelId) && ids.Contains(p.MessageId)).Select(p => p.MessageId).ToListAsync(ct);
        return rows.Select(r => new ChatMessageView(r.Id, r.ChannelId, r.ParentMessageId, new ChatPerson(r.AuthorStaffUserId, authors.GetValueOrDefault(r.AuthorStaffUserId) ?? "—"),
            r.Body, r.MentionIds, r.MentionsChannel, r.CreatedAt, r.EditedAt, r.DeletedAt != null, r.TaskId, r.ReplyCount, r.LastReplyAt,
            reactions.Where(x => x.MessageId == r.Id).GroupBy(x => x.Emoji).Select(g => new ChatReactionView(g.Key, g.Count(), g.Any(x => x.StaffUserId == me)))
                .OrderByDescending(x => x.Count).ToList(),
            files.Where(f => f.OwnerId == r.Id).Select(f => new ChatAttachmentRef(f.Id, f.FileName, f.SizeBytes, f.ScanStatus.ToString())).ToList(),
            pins.Contains(r.Id), r.Version)).ToList();
    }
}
