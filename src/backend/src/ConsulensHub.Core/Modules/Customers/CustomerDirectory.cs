using System.Diagnostics;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Customers;

public enum CustomerFilter { All, Active, Disabled, Unassigned }

public sealed record CustomerListItem(int CustomerId, string FirstName, string LastName, string? BusinessName, string Email,
    string? Phone, string? VatNumber, bool IsDisabled, DateTime? AcquiredAt, string? AdvisorName);

public sealed record CustomerPage(IReadOnlyList<CustomerListItem> Items, string? NextCursor);

public sealed record CustomerSummary(int Total, int Active, int Disabled, int Unassigned);

public sealed record PersonRef(Guid StaffUserId, string Name);

public sealed record CustomerMicroTeam(Guid Id, string Name, PersonRef Advisor, IReadOnlyList<PersonRef> TaxAnalysts);

public sealed record CustomerAdvisor(int AdvisorId, string Name, string Email, DateTime AssignedAt);

public sealed record CustomerHeader(int CustomerId, int WordPressId, string FirstName, string LastName, string? BusinessName,
    string Email, string? Phone, string? VatNumber, string? TaxCode, bool IsDisabled, DateTime? AcquiredAt, DateTime? LastLoginAt,
    CustomerAdvisor? Advisor, CustomerMicroTeam? MicroTeam);

public sealed record CustomerDelegation(int DelegationId, string? Type, string? Status, string? StatusDescription,
    DateTime StartDate, DateTime EndDate, bool IsActive);

public sealed record CustomerTaxProfile(int CustomerId, string? AccountingRegime, string? AccountingRegimeLabel, string? LegalForm,
    string? LegalFormLabel, string? TaxRegimeCode, DateTime? ActivityStartDate, string? PensionFund, string? VatRegime,
    string? PrimaryAtecoCode, string? PrimaryAtecoDescription, bool HasActiveDelegation, IReadOnlyList<CustomerDelegation> Delegations);

/// <summary>
/// Customers as the Platform sees them (D-079): read from the `hub.*` views at every request, never copied.
/// Opening a card or a tax profile is recorded in the access log (REQ-CLI-009).
/// </summary>
public sealed class CustomerDirectory(PlatformDbContext platform, HubDbContext hub, TimeProvider clock)
{
    public const int MaxPageSize = 100;

    public async Task<CustomerPage> ListAsync(string? query, CustomerFilter filter, int? cursor, int limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit, 1, MaxPageSize);
        var q = platform.Customers;
        foreach (var term in (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5))
        {
            var t = term;
            q = q.Where(c => c.FirstName.Contains(t) || c.LastName.Contains(t) || (c.BusinessName != null && c.BusinessName.Contains(t))
                || c.Email.Contains(t) || (c.VatNumber != null && c.VatNumber.Contains(t)) || (c.TaxCode != null && c.TaxCode.Contains(t))
                || (c.Phone != null && c.Phone.Contains(t)));
        }
        q = filter switch
        {
            CustomerFilter.Active => q.Where(c => !c.IsDisabled),
            CustomerFilter.Disabled => q.Where(c => c.IsDisabled),
            CustomerFilter.Unassigned => q.Where(c => !platform.CustomerAdvisors.Any(a => a.CustomerId == c.CustomerId)),
            _ => q,
        };
        if (cursor is { } before) q = q.Where(c => c.CustomerId < before);

        // Newest customers first; the cursor is the last id of the previous page.
        var rows = await q.OrderByDescending(c => c.CustomerId).Take(take + 1).ToListAsync(ct);
        var page = rows.Take(take).ToList();
        var ids = page.Select(c => c.CustomerId).ToList();
        var advisors = await AdvisorNamesAsync(ids, ct);

        var items = page.Select(c => new CustomerListItem(c.CustomerId, c.FirstName, c.LastName, c.BusinessName, c.Email, c.Phone,
            c.VatNumber, c.IsDisabled, c.AcquiredAt, advisors.GetValueOrDefault(c.CustomerId))).ToList();
        return new CustomerPage(items, rows.Count > take ? page[^1].CustomerId.ToString() : null);
    }

    public async Task<CustomerSummary> GetSummaryAsync(CancellationToken ct)
    {
        var total = await platform.Customers.CountAsync(ct);
        var disabled = await platform.Customers.CountAsync(c => c.IsDisabled, ct);
        var unassigned = await platform.Customers.CountAsync(c => !platform.CustomerAdvisors.Any(a => a.CustomerId == c.CustomerId), ct);
        return new CustomerSummary(total, total - disabled, disabled, unassigned);
    }

    public async Task<CustomerHeader> GetHeaderAsync(Guid actorId, int customerId, CancellationToken ct)
    {
        var c = await platform.Customers.SingleOrDefaultAsync(x => x.CustomerId == customerId, ct) ?? throw HubException.NotFound("Cliente");

        CustomerAdvisor? advisor = null;
        CustomerMicroTeam? microTeam = null;
        var assignment = await platform.CustomerAdvisors.SingleOrDefaultAsync(a => a.CustomerId == customerId, ct);
        if (assignment is not null)
        {
            var a = await platform.Advisors.SingleOrDefaultAsync(x => x.AdvisorId == assignment.AdvisorId, ct);
            advisor = new CustomerAdvisor(assignment.AdvisorId, a is null ? $"Commercialista {assignment.AdvisorId}" : $"{a.FirstName} {a.LastName}".Trim(),
                a?.Email ?? "", assignment.AssignedAt);
            microTeam = await MicroTeamOfAsync(assignment.AdvisorId, ct);
        }

        await RecordAccessAsync(actorId, customerId, "Header", ct);
        return new CustomerHeader(c.CustomerId, c.WordPressId, c.FirstName, c.LastName, c.BusinessName, c.Email, c.Phone, c.VatNumber,
            c.TaxCode, c.IsDisabled, c.AcquiredAt, c.LastLoginAt, advisor, microTeam);
    }

    public async Task<CustomerTaxProfile> GetTaxProfileAsync(Guid actorId, int customerId, CancellationToken ct)
    {
        if (!await platform.Customers.AnyAsync(x => x.CustomerId == customerId, ct)) throw HubException.NotFound("Cliente");
        var p = await platform.TaxProfiles.SingleOrDefaultAsync(x => x.CustomerId == customerId, ct);
        var delegations = (await platform.Delegations.Where(d => d.CustomerId == customerId).ToListAsync(ct))
            .OrderByDescending(d => d.IsActive).ThenByDescending(d => d.EndDate)
            .Select(d => new CustomerDelegation(d.DelegationId, d.DelegationType, d.Status, d.StatusDescription, d.StartDate, d.EndDate, d.IsActive))
            .ToList();

        await RecordAccessAsync(actorId, customerId, "TaxProfile", ct);
        return new CustomerTaxProfile(customerId, p?.AccountingRegime, AccountingRegimeLabel(p?.AccountingRegime), p?.LegalForm,
            LegalFormLabel(p?.LegalForm), p?.TaxRegimeCode, p?.ActivityStartDate, p?.PensionFund, p?.VatRegime,
            p?.PrimaryAtecoCode, p?.PrimaryAtecoDescription, delegations.Any(d => d.IsActive), delegations);
    }

    /// <summary>Codes of the Platform (Code/Constants.cs).</summary>
    public static string? AccountingRegimeLabel(string? code) => code?.Trim().ToUpperInvariant() switch
    {
        "FF" => "Forfettario",
        "OR" => "Ordinario",
        "SP" => "Semplificato",
        null or "" => null,
        var other => other,
    };

    public static string? LegalFormLabel(string? code) => code?.Trim().ToUpperInvariant() switch
    {
        "DI" => "Ditta individuale",
        "SP" => "Società di persone",
        "SC" => "Società di capitali",
        "AA" => "Altro",
        null or "" => null,
        var other => other,
    };

    private async Task<Dictionary<int, string>> AdvisorNamesAsync(List<int> customerIds, CancellationToken ct)
    {
        if (customerIds.Count == 0) return [];
        var assignments = await platform.CustomerAdvisors.Where(a => customerIds.Contains(a.CustomerId)).ToListAsync(ct);
        var advisorIds = assignments.Select(a => a.AdvisorId).Distinct().ToList();
        var advisors = await platform.Advisors.Where(a => advisorIds.Contains(a.AdvisorId)).ToDictionaryAsync(a => a.AdvisorId, ct);
        return assignments.ToDictionary(a => a.CustomerId,
            a => advisors.TryGetValue(a.AdvisorId, out var adv) ? $"{adv.FirstName} {adv.LastName}".Trim() : $"Commercialista {a.AdvisorId}");
    }

    /// <summary>The micro team is the Hub's (D-020): the active one led by this Platform commercialista.</summary>
    private async Task<CustomerMicroTeam?> MicroTeamOfAsync(int advisorPlatformUserId, CancellationToken ct)
    {
        var team = await hub.MicroTeams.AsNoTracking().Include(t => t.Members)
            .SingleOrDefaultAsync(t => t.IsActive && t.AdvisorPlatformUserId == advisorPlatformUserId, ct);
        if (team is null) return null;
        var ids = team.CurrentTaxAnalystIds.Append(team.AdvisorStaffUserId).ToList();
        var names = await hub.StaffUsers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DisplayName, ct);
        PersonRef Ref(Guid id) => new(id, names.GetValueOrDefault(id, "—"));
        return new CustomerMicroTeam(team.Id, team.Name, Ref(team.AdvisorStaffUserId),
            team.CurrentTaxAnalystIds.Select(Ref).OrderBy(p => p.Name).ToList());
    }

    private async Task RecordAccessAsync(Guid actorId, int customerId, string section, CancellationToken ct)
    {
        hub.AccessLog.Add(AccessLogEntry.Create(clock.GetUtcNow(), actorId, customerId, section, Activity.Current?.TraceId.ToString()));
        await hub.SaveChangesAsync(ct);
    }
}
