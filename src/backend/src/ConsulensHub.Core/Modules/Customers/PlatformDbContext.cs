using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Customers;

/*
 * Read-only access to the Platform contract views `hub.*` (D-079, DATABASE_SCHEMA §A, db/platform/hub-views.sql).
 * The Hub never writes here and never reads dbo tables: the SQL user only has SELECT on schema `hub`.
 */
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public IQueryable<PlatformCustomer> Customers => Set<PlatformCustomer>().AsNoTracking();
    public IQueryable<PlatformTaxProfile> TaxProfiles => Set<PlatformTaxProfile>().AsNoTracking();
    public IQueryable<PlatformDelegation> Delegations => Set<PlatformDelegation>().AsNoTracking();
    public IQueryable<PlatformCustomerAdvisor> CustomerAdvisors => Set<PlatformCustomerAdvisor>().AsNoTracking();
    public IQueryable<PlatformAdvisor> Advisors => Set<PlatformAdvisor>().AsNoTracking();
    public IQueryable<PlatformCustomerSearch> CustomerSearch => Set<PlatformCustomerSearch>().AsNoTracking();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PlatformCustomer>(e => { e.ToView("Customers", "hub"); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformTaxProfile>(e => { e.ToView("CustomerTaxProfiles", "hub"); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformDelegation>(e => { e.ToView("CustomerDelegations", "hub"); e.HasKey(x => new { x.CustomerId, x.DelegationId }); });
        b.Entity<PlatformCustomerAdvisor>(e => { e.ToView("CustomerAdvisors", "hub"); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformAdvisor>(e => { e.ToView("Advisors", "hub"); e.HasKey(x => x.AdvisorId); });
        b.Entity<PlatformCustomerSearch>(e => { e.ToView("CustomerSearch", "hub"); e.HasKey(x => x.CustomerId); });
    }

    /// <summary>The views are read-only: a write would be a bug.</summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess) => throw new InvalidOperationException("Le viste della Piattaforma sono in sola lettura.");
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default) =>
        throw new InvalidOperationException("Le viste della Piattaforma sono in sola lettura.");

    /// <summary>For test data only (InMemory): bypasses the read-only guard.</summary>
    internal Task<int> SeedAsync(CancellationToken ct = default) => base.SaveChangesAsync(true, ct);
}

public sealed class PlatformCustomer
{
    public int CustomerId { get; set; }
    public int WordPressId { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? BusinessName { get; set; }
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string? VatNumber { get; set; }
    public string? TaxCode { get; set; }
    public bool IsDisabled { get; set; }
    public DateTime? AcquiredAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
}

public sealed class PlatformTaxProfile
{
    public int CustomerId { get; set; }
    public string? TaxRegimeCode { get; set; }
    public string? AccountingRegime { get; set; }
    public string? LegalForm { get; set; }
    public DateTime? ActivityStartDate { get; set; }
    public string? PensionFund { get; set; }
    public string? VatRegime { get; set; }
    public string? PrimaryAtecoCode { get; set; }
    public string? PrimaryAtecoDescription { get; set; }
}

public sealed class PlatformDelegation
{
    public int CustomerId { get; set; }
    public int DelegationId { get; set; }
    public string? DelegationType { get; set; }
    public string? Status { get; set; }
    public string? StatusDescription { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public bool IsActive { get; set; }
}

public sealed class PlatformCustomerAdvisor
{
    public int CustomerId { get; set; }
    public int AdvisorId { get; set; }
    public DateTime AssignedAt { get; set; }
}

public sealed class PlatformAdvisor
{
    public int AdvisorId { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Email { get; set; } = "";
    public bool IsMainAdvisor { get; set; }
}

public sealed class PlatformCustomerSearch
{
    public int CustomerId { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? BusinessName { get; set; }
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string? TaxCode { get; set; }
    public string? VatNumber { get; set; }
}
