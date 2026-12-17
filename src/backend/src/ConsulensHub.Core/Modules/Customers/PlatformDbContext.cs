using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ConsulensHub.Core.Modules.Customers;

/// <summary>Where the Platform customers are read from (D-158).</summary>
/// <param name="Schema"><see cref="PlatformDbContext.ViewsSchema"/>: contract views of the Platform database (ConnectionStrings:Platform);
/// <see cref="PlatformDbContext.Schema"/>: local copy in the Hub database, filled from the Platform API (D-157).</param>
public sealed record PlatformSource(string Schema)
{
    public static readonly PlatformSource LocalCopy = new(PlatformDbContext.Schema);
    public static readonly PlatformSource Views = new(PlatformDbContext.ViewsSchema);
    public bool UsesViews => Schema == PlatformDbContext.ViewsSchema;
}

/*
 * Read-only access to the Platform customers, in one of two places with the same shape (DATABASE_SCHEMA §A), D-158:
 *  - the contract views `hub.*` of the Platform database (db/platform/hub-views.sql), when ConnectionStrings:Platform is set;
 *  - otherwise the local copy in schema `platform` of the Hub database, kept up to date by the Worker from the Platform read API
 *    (D-157, API_SPECIFICATION §2bis, PlatformCopySync).
 * The Hub never writes here (the copy is written only by PlatformCopySync, through HubDbContext).
 */
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options, PlatformSource? source = null) : DbContext(options)
{
    public const string Schema = "platform";
    public const string ViewsSchema = "hub";

    public PlatformSource Source { get; } = source ?? PlatformSource.LocalCopy;

    public IQueryable<PlatformCustomer> Customers => Set<PlatformCustomer>().AsNoTracking();
    public IQueryable<PlatformTaxProfile> TaxProfiles => Set<PlatformTaxProfile>().AsNoTracking();
    public IQueryable<PlatformDelegation> Delegations => Set<PlatformDelegation>().AsNoTracking();
    public IQueryable<PlatformCustomerAdvisor> CustomerAdvisors => Set<PlatformCustomerAdvisor>().AsNoTracking();
    public IQueryable<PlatformAdvisor> Advisors => Set<PlatformAdvisor>().AsNoTracking();
    public IQueryable<PlatformCustomerSearch> CustomerSearch => Set<PlatformCustomerSearch>().AsNoTracking();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, PlatformModelCacheKeyFactory>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var schema = Source.Schema;
        b.Entity<PlatformCustomer>(e =>
        {
            e.ToView("Customers", schema);
            e.HasKey(x => x.CustomerId);
            if (Source.UsesViews)
            {
                // Copy bookkeeping only: the views have no such columns.
                e.Ignore(x => x.Fingerprint);
                e.Ignore(x => x.CopiedAt);
            }
        });
        b.Entity<PlatformTaxProfile>(e => { e.ToView("CustomerTaxProfiles", schema); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformDelegation>(e => { e.ToView("CustomerDelegations", schema); e.HasKey(x => new { x.CustomerId, x.DelegationId }); });
        b.Entity<PlatformCustomerAdvisor>(e => { e.ToView("CustomerAdvisors", schema); e.HasKey(x => x.CustomerId); });
        b.Entity<PlatformAdvisor>(e => { e.ToView("Advisors", schema); e.HasKey(x => x.AdvisorId); });
        b.Entity<PlatformCustomerSearch>(e =>
        {
            e.HasKey(x => x.CustomerId);
            if (Source.UsesViews)
                e.ToView("CustomerSearch", schema);
            else if (Database.IsRelational())
                // The search columns of the same copy (no separate table).
                e.ToSqlQuery($"SELECT CustomerId, FirstName, LastName, BusinessName, Email, Phone, TaxCode, VatNumber FROM [{schema}].[Customers]");
        });
    }

    /// <summary>One model per source: views and copy differ in schema and columns.</summary>
    private sealed class PlatformModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) =>
            (context.GetType(), (context as PlatformDbContext)?.Source.Schema, designTime);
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
