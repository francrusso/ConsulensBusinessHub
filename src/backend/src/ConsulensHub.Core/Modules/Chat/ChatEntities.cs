using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Chat;

public enum ChatChannelKind { Space, Project, Free, Direct, General }

/// <summary>
/// A chat channel (B.20, REQ-PRJ-301, 302): one per space and per project (created when first needed), free channels (public or private)
/// and direct conversations of 2–9 people. Space and project channels are open to the staff who can see projects (D-146); free private
/// channels and direct conversations only to their members (D-147).
/// </summary>
public sealed class ChatChannel : IVersioned
{
    public const int MaxNameLength = 80;
    public const int MaxDirectMembers = 9;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public ChatChannelKind Kind { get; private set; }
    public string? Name { get; private set; }
    public Guid? SpaceId { get; private set; }
    public long? ProjectId { get; private set; }
    public bool IsPrivate { get; private set; }
    /// <summary>Direct conversations: the sorted member ids, so the same people always reopen the same conversation.</summary>
    public string? DirectKey { get; private set; }
    public Guid? CreatedByStaffUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public DateTimeOffset? LastMessageAt { get; private set; }
    public int Version { get; private set; } = 1;

    private ChatChannel() { }

    /// <summary>Only members read and write: private free channels and direct conversations.</summary>
    public bool MembersOnly => Kind == ChatChannelKind.Direct || IsPrivate;

    /// <summary>The general channel of all Consulens (D-154): one only, everyone with the chat is a member.</summary>
    internal static ChatChannel ForEveryone(DateTimeOffset now) => new() { Kind = ChatChannelKind.General, Name = "Consulens", CreatedAt = now };

    internal static ChatChannel ForSpace(Guid spaceId, DateTimeOffset now) => new() { Kind = ChatChannelKind.Space, SpaceId = spaceId, CreatedAt = now };

    internal static ChatChannel ForProject(Guid spaceId, long projectId, DateTimeOffset now) =>
        new() { Kind = ChatChannelKind.Project, SpaceId = spaceId, ProjectId = projectId, CreatedAt = now };

    internal static ChatChannel Free(string name, bool isPrivate, Guid createdBy, DateTimeOffset now) =>
        new() { Kind = ChatChannelKind.Free, Name = CleanName(name), IsPrivate = isPrivate, CreatedByStaffUserId = createdBy, CreatedAt = now };

    internal static ChatChannel Direct(IReadOnlyCollection<Guid> members, Guid createdBy, DateTimeOffset now) =>
        new() { Kind = ChatChannelKind.Direct, IsPrivate = true, DirectKey = KeyOf(members), CreatedByStaffUserId = createdBy, CreatedAt = now };

    internal static string KeyOf(IEnumerable<Guid> members) => string.Join(',', members.Distinct().Order().Select(m => m.ToString("N")));

    public object AuditView() => new { Kind, Name, SpaceId, ProjectId, IsPrivate, Archived = ArchivedAt != null };

    internal static string CleanName(string? name)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0) throw HubException.Validation("Il nome del canale è obbligatorio.");
        if (n.Length > MaxNameLength) throw HubException.Validation($"Il nome supera i {MaxNameLength} caratteri.");
        return n;
    }

    internal void Rename(string name) { Name = CleanName(name); Version++; }
    internal void SetPrivate(bool value) { IsPrivate = value; Version++; }
    internal void Archive(bool archived, DateTimeOffset now) { ArchivedAt = archived ? ArchivedAt ?? now : null; Version++; }
    internal void Touched(DateTimeOffset now) => LastMessageAt = now;
}

/// <summary>A person in a channel: read position, muted, administrator of a free channel.</summary>
public sealed class ChatMember
{
    public Guid ChannelId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public DateTimeOffset JoinedAt { get; private set; }
    public long? LastReadMessageId { get; private set; }
    public bool Muted { get; private set; }
    public bool IsAdmin { get; private set; }

    private ChatMember() { }

    internal static ChatMember Create(Guid channelId, Guid staffId, bool isAdmin, DateTimeOffset now) =>
        new() { ChannelId = channelId, StaffUserId = staffId, IsAdmin = isAdmin, JoinedAt = now };

    internal void Read(long messageId) { if (LastReadMessageId is null || messageId > LastReadMessageId) LastReadMessageId = messageId; }
    internal void Mute(bool muted) => Muted = muted;
    internal void MakeAdmin(bool admin) => IsAdmin = admin;
}

/// <summary>A message (REQ-PRJ-303). The id orders the messages; a deleted message loses its text and stays as "deleted".</summary>
public sealed class ChatMessage : IVersioned
{
    public const int MaxBodyLength = 10_000;

    public long Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public long? ParentMessageId { get; private set; }
    public Guid AuthorStaffUserId { get; private set; }
    public string Body { get; private set; } = "";
    /// <summary>Mentioned people (ids), comma separated; "@canale" is MentionsChannel.</summary>
    public string? Mentions { get; private set; }
    public bool MentionsChannel { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public long? TaskId { get; private set; }
    public int ReplyCount { get; private set; }
    public DateTimeOffset? LastReplyAt { get; private set; }
    public int Version { get; private set; } = 1;

    private ChatMessage() { }

    internal static ChatMessage Create(Guid channelId, long? parentId, Guid author, string body, IReadOnlyCollection<Guid> mentions, bool mentionsChannel,
        DateTimeOffset now)
    {
        var m = new ChatMessage { ChannelId = channelId, ParentMessageId = parentId, AuthorStaffUserId = author, CreatedAt = now };
        m.SetBody(body, mentions, mentionsChannel);
        return m;
    }

    public IReadOnlyList<Guid> MentionIds => string.IsNullOrEmpty(Mentions) ? [] : Mentions.Split(',').Select(Guid.Parse).ToList();

    internal static string CleanBody(string? body)
    {
        var b = body?.Trim() ?? "";
        if (b.Length > MaxBodyLength) throw HubException.Validation($"Il messaggio supera i {MaxBodyLength} caratteri.");
        return b;
    }

    private void SetBody(string body, IReadOnlyCollection<Guid> mentions, bool mentionsChannel)
    {
        Body = CleanBody(body);
        Mentions = mentions.Count == 0 ? null : string.Join(',', mentions.Distinct());
        MentionsChannel = mentionsChannel;
    }

    internal void Edit(string body, IReadOnlyCollection<Guid> mentions, bool mentionsChannel, DateTimeOffset now)
    {
        if (DeletedAt is not null) throw HubException.Conflict("Il messaggio è stato cancellato.");
        SetBody(body, mentions, mentionsChannel);
        EditedAt = now;
        Version++;
    }

    internal void Delete(DateTimeOffset now)
    {
        Body = "";
        Mentions = null;
        MentionsChannel = false;
        DeletedAt ??= now;
        Version++;
    }

    internal void ReplyAdded(DateTimeOffset now) { ReplyCount++; LastReplyAt = now; }
    internal void LinkTask(long taskId) { TaskId = taskId; Version++; }
}

public sealed class ChatReaction
{
    public const int MaxEmojiLength = 16;

    public long MessageId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public string Emoji { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }

    private ChatReaction() { }

    internal static ChatReaction Create(long messageId, Guid staffId, string emoji, DateTimeOffset now) =>
        new() { MessageId = messageId, StaffUserId = staffId, Emoji = emoji, CreatedAt = now };
}

public sealed class ChatPin
{
    public const int MaxPerChannel = 50;

    public Guid ChannelId { get; private set; }
    public long MessageId { get; private set; }
    public Guid PinnedByStaffUserId { get; private set; }
    public DateTimeOffset PinnedAt { get; private set; }

    private ChatPin() { }

    internal static ChatPin Create(Guid channelId, long messageId, Guid by, DateTimeOffset now) =>
        new() { ChannelId = channelId, MessageId = messageId, PinnedByStaffUserId = by, PinnedAt = now };
}

/// <summary>An exceptional reading of a direct conversation (D-147): valid for an hour, never membership.</summary>
public sealed class ChatAuditGrant
{
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(60);

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid ChannelId { get; private set; }
    public Guid StaffUserId { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTimeOffset GrantedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }

    private ChatAuditGrant() { }

    internal static ChatAuditGrant Create(Guid channelId, Guid staffId, string reason, DateTimeOffset now) =>
        new() { ChannelId = channelId, StaffUserId = staffId, Reason = reason, GrantedAt = now, ExpiresAt = now + Duration };
}

internal sealed class ChatModel : IEntityTypeConfiguration<ChatChannel>, IEntityTypeConfiguration<ChatMember>, IEntityTypeConfiguration<ChatMessage>,
    IEntityTypeConfiguration<ChatReaction>, IEntityTypeConfiguration<ChatPin>, IEntityTypeConfiguration<ChatAuditGrant>
{
    public void Configure(EntityTypeBuilder<ChatChannel> builder)
    {
        builder.ToTable("ChatChannels");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Name).HasMaxLength(ChatChannel.MaxNameLength);
        builder.Property(x => x.DirectKey).HasMaxLength(9 * 33);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => x.SpaceId).IsUnique().HasFilter("[Kind] = 'Space'");
        builder.HasIndex(x => x.ProjectId).IsUnique().HasFilter("[ProjectId] IS NOT NULL");
        builder.HasIndex(x => x.DirectKey).IsUnique().HasFilter("[DirectKey] IS NOT NULL");
        builder.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ChatMember> builder)
    {
        builder.ToTable("ChatMembers");
        builder.HasKey(x => new { x.ChannelId, x.StaffUserId });
        builder.HasIndex(x => x.StaffUserId);
        builder.HasOne<ChatChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("ChatMessages");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Body).HasMaxLength(ChatMessage.MaxBodyLength);
        builder.Property(x => x.Mentions).HasMaxLength(4000);
        builder.Property(x => x.Version).IsConcurrencyToken();
        builder.HasIndex(x => new { x.ChannelId, x.Id });
        builder.HasIndex(x => new { x.ParentMessageId, x.Id });
        builder.HasOne<ChatChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.AuthorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ChatMessage>().WithMany().HasForeignKey(x => x.ParentMessageId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ChatReaction> builder)
    {
        builder.ToTable("ChatReactions");
        builder.HasKey(x => new { x.MessageId, x.StaffUserId, x.Emoji });
        builder.Property(x => x.Emoji).HasMaxLength(ChatReaction.MaxEmojiLength);
        builder.HasOne<ChatMessage>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<ChatPin> builder)
    {
        builder.ToTable("ChatPins");
        builder.HasKey(x => new { x.ChannelId, x.MessageId });
        builder.HasOne<ChatChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatMessage>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ChatAuditGrant> builder)
    {
        builder.ToTable("ChatAuditGrants");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.HasIndex(x => new { x.StaffUserId, x.ChannelId });
        builder.HasOne<ChatChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
    }
}
