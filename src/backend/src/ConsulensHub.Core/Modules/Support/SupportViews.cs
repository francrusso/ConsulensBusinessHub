namespace ConsulensHub.Core.Modules.Support;

public enum ConversationView { Queue, Mine, All }

public sealed record ConversationSummary(
    long Id, ConversationChannel Channel, ConversationStatus Status, string RequesterName, string? RequesterEmail, int? CustomerId,
    bool IdentityVerified, string? Subject, Guid? CategoryId, string? CategoryName, Guid? AssigneeStaffUserId, string? AssigneeName,
    Guid? AssigneeMicroTeamId, string? LastMessagePreview, DateTimeOffset CreatedAt, DateTimeOffset LastActivityAt,
    DateTimeOffset? WaitingSince, DateTimeOffset? FirstResponseAt, int? Rating, Guid? OwnerSessionId, Guid? ContactId, int Version);

public sealed record ConversationPage(IReadOnlyList<ConversationSummary> Items, string? NextCursor);

public sealed record ConversationEventView(DateTimeOffset At, ConversationEventKind Kind, string? FromValue, string? ToValue, string? StaffName);

public sealed record TagView(Guid Id, string Name);

public sealed record ConversationDetail(ConversationSummary Conversation, IReadOnlyList<TagView> Tags, IReadOnlyList<ConversationEventView> Events,
    long? PreviousConversationId, string? RatingComment, DateTimeOffset? AutoCloseAt);

public sealed record SupportMessageView(long Id, long ConversationId, SupportMessageKind Kind, Guid? AuthorStaffUserId, string? AuthorName,
    string Body, DateTimeOffset CreatedAt, IReadOnlyList<Guid> Mentions);

public sealed record MessagePage(IReadOnlyList<SupportMessageView> Items, string? NextCursor);

public sealed record CategoryView(Guid Id, string Name, bool RouteToCustomerMicroTeam, int SortOrder, bool IsActive);

public enum StatusChange { Resolve, Reopen }

/// <summary>A partial change: only the parts present are applied (PATCH).</summary>
public sealed record ConversationChange(StatusChange? Status, AssigneeChange? Assignee, ClassificationChange? Classification, IReadOnlyList<Guid>? TagIds);

public sealed record AssigneeChange(Guid? StaffUserId, Guid? MicroTeamId);

public sealed record ClassificationChange(Guid? CategoryId, string? Subject);
