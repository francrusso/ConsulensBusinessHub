using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Modules.Customers;

/*
 * Read-only access to the local copy of the Platform customers (schema `platform` of the Hub database, D-155, D-157), kept up to date
 * by the Worker from the Platform read API (API_SPECIFICATION §2bis, PlatformCopySync). Same shape as the former contract views `hub.*`
 * (DATABASE_SCHEMA §A), so the services read as before. The Hub never writes here: only PlatformCopySync, through HubDbContext.
 */
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public const string Schema = "platform";

    public IQueryable<PlatformCustomer> Customers => Set<PlatformCustomer>().AsNoTracking();
    public IQueryable<PlatformTaxProfile> TaxProfiles => Set<PlatformTaxProfile>().AsNoTracking();
    public IQueryable<PlatformDelegation> Delegations => Set<PlatformDelegation>().AsNoTracking();
    public IQueryable<PlatformCustomerAdvisor> CustomerAdvisors => Set<PlatformCustomerAdvisor>().AsNoTracking();
    public IQueryable<PlatformAdvisor> Advisors => Set<PlatformAdvisor>().AsNoTracking();
    public IQueryable<PlatformCustomerSearch> CustomerSearch => Set<PlatformCustomerSearch>().AsNoTracking();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PlatformCustomer>(e => { e.ToView("Customers", Schema); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformTaxProfile>(e => { e.ToView("CustomerTaxProfiles", Schema); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformDelegation>(e => { e.ToView("CustomerDelegations", Schema); e.HasKey(x => new { x.CustomerId, x.DelegationId }); });
        b.Entity<PlatformCustomerAdvisor>(e => { e.ToView("CustomerAdvisors", Schema); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformAdvisor>(e => { e.ToView("Advisors", Schema); e.HasKey(x => x.AdvisorId); });
        // The search columns of the same copy (no separate table).
        b.Entity<PlatformCustomerSearch>(e =>
        {
            e.HasKey(x => x.CustomerId);
            if (Database.IsRelational())
                e.ToSqlQuery($"SELECT CustomerId, FirstName, LastName, BusinessName, Email, Phone, TaxCode, VatNumber FROM [{Schema}].[Customers]");
        });
    }

    /// <summary>The copy is read-only here: a write would be a bug.</summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess) => throw new InvalidOperationException("La copia dei clienti della Piattaforma è in sola lettura.");
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default) =>
        throw new InvalidOperationException("La copia dei clienti della Piattaforma è in sola lettura.");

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
    /// <summary>Platform fingerprint of the data whose detail (tax profile, delegations) is in the copy; null = detail still to read.</summary>
    public string? Fingerprint { get; set; }
    public DateTimeOffset CopiedAt { get; set; }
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
