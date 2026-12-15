using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Support;

public enum SupportMessageKind { Customer, Agent, InternalNote, System }

/// <summary>
/// A message in a conversation. <see cref="SupportMessageKind.InternalNote"/> never leaves the Hub: not in the widget,
/// not in emails (D-034, SECURITY §11.5). Plain text only.
/// </summary>
public sealed class SupportMessage
{
    public const int MaxBodyLength = 20_000;
    private readonly List<SupportMessageMention> _mentions = [];

    public long Id { get; private set; }
    public long ConversationId { get; private set; }
    public SupportMessageKind Kind { get; private set; }
    public Guid? AuthorStaffUserId { get; private set; }
    public string Body { get; private set; } = "";
    /// <summary>Set by the widget: the same send repeated (bad network) does not create a second message.</summary>
    public string? ClientMessageId { get; private set; }
    public string? EmailMessageId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public SupportSource Source { get; private set; }
    public string? ExternalId { get; private set; }
    public IReadOnlyCollection<SupportMessageMention> Mentions => _mentions;

    private SupportMessage() { }

    public static bool IsVisibleToCustomer(SupportMessageKind kind) => kind != SupportMessageKind.InternalNote;

    internal static SupportMessage Create(long conversationId, SupportMessageKind kind, Guid? authorId, string body, string? clientMessageId,
        DateTimeOffset now, bool hasAttachments = false) => new()
    {
        ConversationId = conversationId,
        Kind = kind,
        AuthorStaffUserId = authorId,
        Body = Validate(body, hasAttachments),
        ClientMessageId = string.IsNullOrWhiteSpace(clientMessageId) ? null : clientMessageId.Trim()[..Math.Min(64, clientMessageId.Trim().Length)],
        CreatedAt = now,
        Source = SupportSource.Hub,
    };

    /// <summary>A message of the Tidio history (D-112), with its original time. Too long texts are cut, never refused.</summary>
    internal static SupportMessage Imported(long conversationId, SupportMessageKind kind, Guid? authorId, string body, DateTimeOffset at, string externalId)
    {
        var text = (body ?? "").Trim();
        if (text.Length > MaxBodyLength) text = text[..(MaxBodyLength - 20)] + "\n[testo troncato]";
        return new SupportMessage
        {
            ConversationId = conversationId, Kind = kind, AuthorStaffUserId = authorId, Body = text, CreatedAt = at,
            Source = SupportSource.Tidio, ExternalId = externalId,
        };
    }

    internal void Mention(IEnumerable<Guid> staffIds)
    {
        foreach (var id in staffIds.Distinct()) _mentions.Add(new SupportMessageMention(Id, id));
    }

    /// <summary>A message may be only files (D-094): then the text can be empty.</summary>
    internal static string Validate(string body, bool hasAttachments)
    {
        var text = (body ?? "").Trim();
        if (text.Length == 0 && !hasAttachments) throw HubException.Validation("Il messaggio è vuoto.");
        if (text.Length > MaxBodyLength) throw HubException.Validation($"Il messaggio supera i {MaxBodyLength} caratteri.");
        return text;
    }
}

public sealed class SupportMessageMention(long messageId, Guid staffUserId)
{
    public long MessageId { get; private set; } = messageId;
    public Guid StaffUserId { get; private set; } = staffUserId;
}

internal sealed class SupportMessageConfiguration : IEntityTypeConfiguration<SupportMessage>
{
    public void Configure(EntityTypeBuilder<SupportMessage> builder)
    {
        builder.ToTable("SupportMessages");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Body).HasMaxLength(SupportMessage.MaxBodyLength).IsRequired();
        builder.Property(x => x.ClientMessageId).HasMaxLength(64);
        builder.Property(x => x.EmailMessageId).HasMaxLength(300);
        builder.Property(x => x.ExternalId).HasMaxLength(100);
        builder.HasIndex(x => new { x.ConversationId, x.Id });
        builder.HasIndex(x => new { x.ConversationId, x.ClientMessageId }).IsUnique().HasFilter("[ClientMessageId] IS NOT NULL");
        builder.HasOne<SupportConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.AuthorStaffUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Mentions).WithOne().HasForeignKey(m => m.MessageId);
        builder.Navigation(x => x.Mentions).HasField("_mentions");
    }
}

internal sealed class SupportMessageMentionConfiguration : IEntityTypeConfiguration<SupportMessageMention>
{
    public void Configure(EntityTypeBuilder<SupportMessageMention> builder)
    {
        builder.ToTable("SupportMessageMentions");
        builder.HasKey(x => new { x.MessageId, x.StaffUserId });
        builder.HasOne<Organization.StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
