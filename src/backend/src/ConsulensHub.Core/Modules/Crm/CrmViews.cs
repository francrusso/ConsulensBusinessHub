using ConsulensHub.Core.Modules.Cases;

namespace ConsulensHub.Core.Modules.Crm;

public sealed record CrmContactRef(long Id, string Name, string Email, string? Phone, int? CustomerId);

public sealed record LeadSourceView(LeadChannel Channel, string? Campaign, string? AdSet, string? Ad, string? Form);

/// <summary>An opportunity in lists and on the board. <see cref="InactiveDays"/> counts from the last activity (D-066).</summary>
public sealed record OpportunitySummary(long Id, string Number, CrmContactRef Contact, OpportunityStage Stage, LostReason? LostReason, string? LostNote,
    TaxRegime? TaxRegime, LeadSourceView Source, PersonView? Owner, decimal? Value, DateTimeOffset OpenedAt, DateTimeOffset StageEnteredAt,
    DateTimeOffset LastActivityAt, int InactiveDays, DateTimeOffset? ClosedAt, int? WonCustomerId, long? ActivationCaseId, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record CrmContactView(long Id, string Email, string? FirstName, string? LastName, string? Phone, int? CustomerId, string? CustomerName,
    bool MarketingConsent, DateTimeOffset? MarketingConsentAt, string? MarketingConsentSource, DateTimeOffset? UnsubscribedAt, DateTimeOffset CreatedAt, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record OpportunityDetail(OpportunitySummary Opportunity, CrmContactView Contact, IReadOnlyList<OpportunitySummary> OtherOpportunities,
    PersonView? CreatedBy);

public sealed record OpportunityColumn(OpportunityStage Stage, IReadOnlyList<OpportunitySummary> Items, int Total);

public sealed record OpportunityBoard(IReadOnlyList<OpportunityColumn> Columns);

public sealed record OpportunityPage(IReadOnlyList<OpportunitySummary> Items, string? NextCursor);

public sealed record OpportunityEventView(long Id, DateTimeOffset At, OpportunityEventKind Kind, string? FromValue, string? ToValue, PersonView? Staff, string? Detail);

public sealed record OpportunityEventPage(IReadOnlyList<OpportunityEventView> Items, string? NextCursor);

public sealed record CrmNoteView(Guid Id, long ContactId, long? OpportunityId, string Body, PersonView? Author, CrmNoteSource Source,
    IReadOnlyList<PersonView> Mentions, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, int Version)
{
    /// <summary>The system that updates this item while it is aligned (REQ-SYN-005): ActiveCampaign, ClickUp, or null when the Hub edits it.</summary>
    public string? ManagedBy { get; init; }
    public bool ReadOnly => ManagedBy is not null;
}

public sealed record SalesRepView(Guid StaffUserId, string Name, bool IsActive, DateOnly? AwayFrom, DateOnly? AwayTo, int SortOrder, bool AvailableToday);

public sealed record SalesRepInput(Guid StaffUserId, bool IsActive, DateOnly? AwayFrom, DateOnly? AwayTo);

public sealed record CountBy(string Key, string Label, int Count);

public sealed record CrmStats(DateOnly From, DateOnly To, int NewLeads, IReadOnlyList<CountBy> NewBySource, IReadOnlyList<CountBy> NewByCampaign,
    IReadOnlyList<CountBy> NewByOwner, IReadOnlyList<CountBy> WonByOwner, IReadOnlyList<CountBy> LostByOwner, IReadOnlyList<CountBy> LostByReason);

public enum OwnerFilter { Anyone, Me, Person, Unassigned }

public sealed record OpportunityQuery(OwnerFilter Owner = OwnerFilter.Anyone, Guid? PersonId = null, IReadOnlySet<OpportunityStage>? Stages = null,
    TaxRegime? Regime = null, LeadChannel? Channel = null, string? Campaign = null, string? Text = null, DateOnly? OpenedFrom = null, DateOnly? OpenedTo = null);

public sealed record NewOpportunity(string Email, string? FirstName, string? LastName, string? Phone, TaxRegime? TaxRegime, LeadSource Source,
    decimal? Value, Guid? OwnerStaffUserId, string? Note, bool? MarketingConsent = null, string? ConsentSource = null);

public sealed record OpportunityChange(TaxRegime? TaxRegime, bool ClearTaxRegime, decimal? Value, bool ClearValue, LeadSource? Source,
    Guid? OwnerStaffUserId, bool ChangeOwner, OpportunityStage? Stage, LostReason? LostReason, string? LostNote, int? WonCustomerId);
