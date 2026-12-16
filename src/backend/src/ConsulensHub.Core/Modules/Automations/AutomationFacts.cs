using System.Text.Json;
using ConsulensHub.Core.Modules.Calendly;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Commerce;
using ConsulensHub.Core.Modules.Crm;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Automations;

/// <summary>
/// What an automation knows about the person it runs for, read when needed (conditions use the current values, not those of the event).
/// The person is a customer of the Platform, a CRM contact, or both (same email).
/// </summary>
public sealed class SubjectFacts
{
    public AutomationSubject SubjectType { get; init; }
    public string SubjectId { get; init; } = "";
    public int? CustomerId { get; set; }
    public long? ContactId { get; set; }
    public string? Email { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Phone { get; set; }
    public bool MarketingConsent { get; set; }
    public long? OpportunityId { get; set; }
    public OpportunityStage? OpportunityStage { get; set; }
    public TaxRegime? TaxRegime { get; set; }
    public LeadChannel? Channel { get; set; }
    public Guid? OwnerStaffUserId { get; set; }
    public long? CaseId { get; set; }
    public long? TaskId { get; set; }
    public long? ProjectId { get; set; }
    public Guid? CaseTypeId { get; set; }
    public Guid? CaseStageId { get; set; }
    public Guid? MicroTeamId { get; set; }
    public bool SubscriptionActive { get; set; }
    public DateTimeOffset? NextPaymentDate { get; set; }
    public DateTimeOffset? CallStart { get; set; }
    public bool Exists { get; set; } = true;

    public bool IsCustomer => CustomerId is not null;
}

public sealed class AutomationFactsLoader(HubDbContext db, PlatformDbContext platform, CaseService cases)
{
    public async Task<SubjectFacts> LoadAsync(AutomationSubject type, string subjectId, int? customerId, long? contactId, CancellationToken ct)
    {
        var f = new SubjectFacts { SubjectType = type, SubjectId = subjectId, CustomerId = customerId, ContactId = contactId };
        long.TryParse(subjectId, out var id);
        switch (type)
        {
            case AutomationSubject.Opportunity:
                if (await db.Set<Opportunity>().AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, ct) is { } o) Opportunity(f, o);
                else f.Exists = false;
                break;
            case AutomationSubject.Case:
                if (await db.Set<Case>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is { } c)
                { f.CaseId = c.Id; f.CaseTypeId = c.CaseTypeId; f.CaseStageId = c.StageId; f.CustomerId = c.CustomerId; f.MicroTeamId = c.MicroTeamId; }
                else f.Exists = false;
                break;
            case AutomationSubject.Task:
                if (await db.Set<WorkTask>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct) is { } t)
                {
                    f.CustomerId ??= t.CustomerId;
                    f.TaskId = t.Id;
                    f.ProjectId = t.ProjectId;
                    if (t.OpportunityId is { } oid && await db.Set<Opportunity>().AsNoTracking().SingleOrDefaultAsync(o => o.Id == oid, ct) is { } to) Opportunity(f, to);
                    if (t.CaseId is { } cid && await db.Set<Case>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == cid, ct) is { } tc)
                    { f.CaseId = tc.Id; f.CaseTypeId = tc.CaseTypeId; f.CaseStageId = tc.StageId; f.CustomerId ??= tc.CustomerId; }
                }
                else f.Exists = false;
                break;
            case AutomationSubject.Order:
                if (await db.Set<WooOrder>().AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, ct) is { } order)
                { f.CustomerId ??= order.CustomerId; f.Email = order.Email; }
                else f.Exists = false;
                break;
            case AutomationSubject.Subscription:
                if (await db.Set<WooSubscription>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) is { } s)
                { f.CustomerId ??= s.CustomerId; f.Email = s.Email; f.NextPaymentDate = s.NextPaymentDate; }
                else f.Exists = false;
                break;
            case AutomationSubject.CalendlyBooking:
                if (await db.Set<CalendlyBooking>().AsNoTracking().SingleOrDefaultAsync(b => b.Id == id, ct) is { } b)
                { f.CustomerId ??= b.CustomerId; f.ContactId ??= b.ContactId; f.Email = b.InviteeEmail; f.CallStart = b.StartAt; }
                else f.Exists = false;
                break;
            case AutomationSubject.Customer:
                f.CustomerId ??= int.TryParse(subjectId, out var cust) ? cust : null;
                break;
            case AutomationSubject.Contact:
                f.ContactId ??= id;
                break;
        }

        if (f.CustomerId is { } customer && await platform.Customers.AsNoTracking().Where(c => c.CustomerId == customer)
                .Select(c => new { c.Email, c.FirstName, c.LastName, c.Phone }).SingleOrDefaultAsync(ct) is { } pc)
        {
            f.Email ??= pc.Email.Trim().ToLowerInvariant();
            f.FirstName ??= pc.FirstName; f.LastName ??= pc.LastName; f.Phone ??= pc.Phone;
            f.MicroTeamId ??= await cases.MicroTeamOfCustomerAsync(customer, ct);
        }
        var contact = f.ContactId is { } cid2 ? await db.Set<CrmContact>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == cid2, ct)
            : f.Email is { Length: > 0 } email ? await db.Set<CrmContact>().AsNoTracking().SingleOrDefaultAsync(c => c.Email == email, ct) : null;
        if (contact is not null)
        {
            f.ContactId = contact.Id; f.Email ??= contact.Email; f.FirstName ??= contact.FirstName; f.LastName ??= contact.LastName;
            f.Phone ??= contact.Phone; f.MarketingConsent = contact.MarketingConsent && contact.UnsubscribedAt is null; f.CustomerId ??= contact.CustomerId;
            if (f.OpportunityId is null && await db.Set<Opportunity>().AsNoTracking().Where(o => o.ContactId == contact.Id)
                    .OrderBy(o => o.Stage == Crm.OpportunityStage.Won || o.Stage == Crm.OpportunityStage.Lost ? 1 : 0).ThenByDescending(o => o.OpenedAt)
                    .FirstOrDefaultAsync(ct) is { } latest)
                Opportunity(f, latest);
        }
        if (f.Email is { Length: > 0 } e2 || f.CustomerId is not null)
        {
            var subs = db.Set<WooSubscription>().AsNoTracking().Where(s => s.Status == "active"
                && (f.CustomerId != null && s.CustomerId == f.CustomerId || f.Email != null && s.Email == f.Email));
            f.SubscriptionActive = await subs.AnyAsync(ct);
            f.NextPaymentDate ??= await subs.OrderBy(s => s.NextPaymentDate).Select(s => s.NextPaymentDate).FirstOrDefaultAsync(ct);
        }
        return f;
    }

    private static void Opportunity(SubjectFacts f, Opportunity o)
    {
        f.OpportunityId = o.Id; f.OpportunityStage = o.Stage; f.TaxRegime = o.TaxRegime; f.Channel = o.SourceChannel; f.OwnerStaffUserId = o.OwnerStaffUserId;
        f.ContactId ??= o.ContactId; f.CustomerId ??= o.WonCustomerId;
    }
}

/// <summary>Start filters and conditions (REQ-AUT-003, 004). Null: cannot be verified here (an ActiveCampaign tag during a simulation).</summary>
public static class AutomationRules
{
    public static bool StartMatches(AutomationNode start, AutomationEvent e, long automationId)
    {
        if (start.Str("event") != e.Kind) return false;
        var v = e.Values();
        // A manual start is for the automation it was asked for, not for every automation with that start.
        if (e.Kind == AutomationEventKinds.ManualStart) return Str(v, "automationId") == automationId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool In(string field, string payloadKey) =>
            start.List(field) is not { Count: > 0 } wanted || (Str(v, payloadKey) is { } got && wanted.Contains(got, StringComparer.OrdinalIgnoreCase));
        return e.Kind switch
        {
            AutomationEventKinds.LeadCreated => In("channels", "channel") && In("taxRegimes", "taxRegime")
                && (start.Str("campaignContains") is not { Length: > 0 } part || (Str(v, "campaign") ?? "").Contains(part, StringComparison.OrdinalIgnoreCase)),
            AutomationEventKinds.OpportunityStageChanged => In("toStages", "to") && In("taxRegimes", "taxRegime") && In("lostReasons", "lostReason"),
            AutomationEventKinds.CaseCreated => SameId(start.Str("caseTypeId"), Str(v, "caseTypeId")),
            AutomationEventKinds.CaseStageChanged => SameId(start.Str("caseTypeId"), Str(v, "caseTypeId")) && In("stageIds", "stageId"),
            AutomationEventKinds.TaskCompleted => start.Str("titleContains") is not { Length: > 0 } t
                || (Str(v, "title") ?? "").Contains(t, StringComparison.OrdinalIgnoreCase),
            AutomationEventKinds.OrderPaid => start.List("productIds") is not { Count: > 0 } products
                || Ids(v, "productIds").Concat(Ids(v, "variationIds")).Any(p => products.Contains(p)),
            AutomationEventKinds.SubscriptionRenewalDue or AutomationEventKinds.SubscriptionRenewalFailed or AutomationEventKinds.SubscriptionExpired
                or AutomationEventKinds.SubscriptionCancelled => In("productIds", "productId"),
            AutomationEventKinds.CallBooked or AutomationEventKinds.CallCanceled or AutomationEventKinds.CallNoShow => In("eventTypes", "eventTypeUri"),
            AutomationEventKinds.TaskStatusChanged => In("projectIds", "projectId")
                && (start.Str("toStatus") is not { Length: > 0 } st || string.Equals(Str(v, "status")?.Trim(), st.Trim(), StringComparison.OrdinalIgnoreCase)),
            AutomationEventKinds.TaskPriorityChanged => In("projectIds", "projectId") && In("priorities", "priority"),
            _ when AutomationEventKinds.IsProjectTask(e.Kind) => In("projectIds", "projectId"),
            _ => true,
        };
    }

    public static bool? Condition(AutomationNode n, SubjectFacts f, Func<string, bool?>? hasAcTag = null) => n.Str("condition") switch
    {
        "isCustomer" => f.IsCustomer,
        "marketingConsent" => f.MarketingConsent,
        "taxRegime" => f.TaxRegime is { } r && n.List("values").Contains(r.ToString()),
        "microTeam" => f.MicroTeamId is { } m && n.List("values").Any(x => SameId(x, m.ToString())),
        "channel" => f.Channel is { } c && n.List("values").Contains(c.ToString()),
        "opportunityStage" => f.OpportunityStage is { } s && n.List("values").Contains(s.ToString()),
        "caseStage" => f.CaseStageId is { } cs && SameId(n.Str("caseTypeId"), f.CaseTypeId?.ToString()) && n.List("values").Any(x => SameId(x, cs.ToString())),
        "subscriptionActive" => f.SubscriptionActive,
        "acTag" => hasAcTag is null ? null : hasAcTag(n.Str("tagId") ?? ""),
        _ => false,
    };

    private static string? Str(IReadOnlyDictionary<string, JsonElement> v, string key) =>
        v.TryGetValue(key, out var x) ? x.ValueKind switch { JsonValueKind.String => x.GetString(), JsonValueKind.Null => null, _ => x.GetRawText() } : null;

    private static IEnumerable<string> Ids(IReadOnlyDictionary<string, JsonElement> v, string key) =>
        v.TryGetValue(key, out var x) && x.ValueKind == JsonValueKind.Array ? x.EnumerateArray().Select(i => i.GetRawText()) : [];

    private static bool SameId(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
