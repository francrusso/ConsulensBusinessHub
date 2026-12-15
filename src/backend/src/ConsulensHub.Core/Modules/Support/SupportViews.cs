namespace ConsulensHub.Core.Modules.Support;

public enum ConversationView { Queue, Mine, All }

public sealed record ConversationSummary(
    long Id, ConversationChannel Channel, ConversationStatus Status, string RequesterName, string? RequesterEmail, int? CustomerId,
    bool IdentityVerified, string? Subject, Guid? CategoryId, string? CategoryName, Guid? AssigneeStaffUserId, string? AssigneeName,
    Guid? AssigneeMicroTeamId, string? LastMessagePreview, DateTimeOffset CreatedAt, DateTimeOffset LastActivityAt,
    DateTimeOffset? WaitingSince, DateTimeOffset? FirstResponseAt, int? Rating, Guid? OwnerSessionId, Guid? ContactId, int Version, SlaView? Sla);

public sealed record ConversationPage(IReadOnlyList<ConversationSummary> Items, string? NextCursor);

public sealed record ConversationEventView(DateTimeOffset At, ConversationEventKind Kind, string? FromValue, string? ToValue, string? StaffName);

public sealed record TagView(Guid Id, string Name, bool IsActive);

public sealed record ConversationDetail(ConversationSummary Conversation, IReadOnlyList<TagView> Tags, IReadOnlyList<ConversationEventView> Events,
    long? PreviousConversationId, string? RatingComment, DateTimeOffset? AutoCloseAt, IReadOnlyList<LinkView> Links, string? MailboxAddress = null);

public sealed record LinkView(Guid Id, LinkTargetType TargetType, string TargetId, string Label, DateTimeOffset CreatedAt, string? CreatedBy);

/// <summary>A record the conversation can be linked to; Linked when it already is.</summary>
public sealed record LinkOption(LinkTargetType TargetType, string TargetId, string Label, bool IsActive, bool Linked);

public sealed record SupportMessageView(long Id, long ConversationId, SupportMessageKind Kind, Guid? AuthorStaffUserId, string? AuthorName,
    string Body, DateTimeOffset CreatedAt, IReadOnlyList<Guid> Mentions, IReadOnlyList<AttachmentView> Attachments, Email.EmailDeliveryView? Email = null);

public sealed record MessagePage(IReadOnlyList<SupportMessageView> Items, string? NextCursor);

public sealed record CategoryView(Guid Id, string Name, bool RouteToCustomerMicroTeam, Guid? DefaultTeamId, int SortOrder, bool IsActive, int Version)
{
    internal static CategoryView From(SupportCategory c) => new(c.Id, c.Name, c.RouteToCustomerMicroTeam, c.DefaultTeamId, c.SortOrder, c.IsActive, c.Version);
}

/// <summary>A partial change of a category; <see cref="ClearDefaultTeam"/> removes the default team.</summary>
public sealed record CategoryChange(string? Name, bool? RouteToCustomerMicroTeam, Guid? DefaultTeamId, bool ClearDefaultTeam, int? SortOrder, bool? IsActive);

public enum StatusChange { Resolve, Reopen }

/// <summary>A partial change: only the parts present are applied (PATCH).</summary>
public sealed record ConversationChange(StatusChange? Status, AssigneeChange? Assignee, ClassificationChange? Classification, IReadOnlyList<Guid>? TagIds);

public sealed record AssigneeChange(Guid? StaffUserId, Guid? MicroTeamId);

public sealed record ClassificationChange(Guid? CategoryId, string? Subject);
