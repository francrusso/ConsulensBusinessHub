namespace ConsulensHub.Core.Modules.Cases;

public sealed record PersonView(Guid StaffUserId, string Name);

public sealed record CustomerRefView(int CustomerId, string Name, string? Email);

public sealed record MicroTeamRefView(Guid Id, string Name);

public sealed record StageView(Guid Id, string Name, int SortOrder, bool IsFinal, bool WaitingOnCustomer, string? PlatformStep, bool IsActive);

public sealed record CaseTypeView(Guid Id, string Code, string Name, bool IsActive, IReadOnlyList<StageView> Stages, int Version);

public enum CaseSlaKind { Start, Stuck }

public enum CaseSlaState { Ok, Warning, Breached }

/// <summary>Working days against the target (D-036): measured and shown, never blocking.</summary>
public sealed record CaseSlaView(CaseSlaKind Kind, int ElapsedDays, int TargetDays, CaseSlaState State);

public sealed record CaseSummary(long Id, string Number, Guid CaseTypeId, string TypeName, Guid StageId, string StageName, string ServiceName,
    CustomerRefView Customer, MicroTeamRefView? MicroTeam, PersonView? Responsible, int? TaxYear, CaseSource Source, DateTimeOffset OpenedAt,
    DateTimeOffset StageEnteredAt, DateTimeOffset? StartedAt, DateTimeOffset? ClosedAt, CaseSlaView? Sla, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record CaseLinkView(Guid Id, long ConversationId, string Label);

public sealed record CaseDetail(CaseSummary Case, IReadOnlyList<StageView> Stages, int? OrderId, int? OrderLineId, PersonView? CreatedBy,
    IReadOnlyList<CaseLinkView> Conversations, CaseSubscriptionView? Subscription = null);

/// <summary>The WooCommerce subscription of a cancellation (REQ-PRJ-108): status, plan and dates only.</summary>
public sealed record CaseSubscriptionView(long Id, string? PlanName, string Status, DateTimeOffset? StartDate, DateTimeOffset? NextPaymentDate,
    DateTimeOffset? EndDate);

public sealed record BoardColumn(StageView Stage, IReadOnlyList<CaseSummary> Cases);

public sealed record CaseBoard(CaseTypeView Type, IReadOnlyList<BoardColumn> Columns);

public sealed record CasePage(IReadOnlyList<CaseSummary> Items, string? NextCursor);

public sealed record CaseEventView(long Id, DateTimeOffset At, CaseEventKind Kind, string? FromValue, string? ToValue, PersonView? Staff, string? Detail);

public sealed record CaseEventPage(IReadOnlyList<CaseEventView> Items, string? NextCursor);

public sealed record CaseNoteView(Guid Id, string Body, PersonView? Author, CaseNoteSource Source, IReadOnlyList<PersonView> Mentions,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record CaseProductView(Guid Id, int WooProductId, int? WooVariationId, Guid CaseTypeId, string ServiceName, bool IsActive, int Version);

public sealed record StageInput(Guid? Id, string Name, bool IsFinal, bool WaitingOnCustomer, string? PlatformStep, bool IsActive = true);

public enum CaseStatusFilter { Open, Closed, All }

public enum CaseSort { Opened, StageEntered, Customer }

public sealed record CaseQuery(Guid? TypeId = null, Guid? StageId = null, CaseStatusFilter Status = CaseStatusFilter.Open, Guid? MicroTeamId = null,
    Guid? ResponsibleId = null, bool Mine = false, int? CustomerId = null, string? Service = null, string? Text = null, bool LateOnly = false,
    CaseSort Sort = CaseSort.Opened);

/// <summary>Outcome of an event from the Platform (API §7).</summary>
public sealed record InboundResult(InboundOutcome Outcome, long? CaseId, string? Detail);
