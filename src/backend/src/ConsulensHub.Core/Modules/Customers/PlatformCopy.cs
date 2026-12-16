using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Customers;

/*
 * Tables of the local copy of the Platform customers (schema `platform`, D-157), written only by PlatformCopySync through HubDbContext
 * and read by the services through PlatformDbContext. Only the fields of the contract (API_SPECIFICATION §2bis): data minimisation.
 */
internal sealed class PlatformCustomerCopyConfiguration : IEntityTypeConfiguration<PlatformCustomer>
{
    public void Configure(EntityTypeBuilder<PlatformCustomer> b)
    {
        b.ToTable("Customers", PlatformDbContext.Schema);
        b.HasKey(x => x.CustomerId);
        b.Property(x => x.CustomerId).ValueGeneratedNever();
        b.Property(x => x.FirstName).HasMaxLength(200);
        b.Property(x => x.LastName).HasMaxLength(200);
        b.Property(x => x.BusinessName).HasMaxLength(300);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.Phone).HasMaxLength(50);
        b.Property(x => x.VatNumber).HasMaxLength(30);
        b.Property(x => x.TaxCode).HasMaxLength(30);
        b.Property(x => x.Fingerprint).HasMaxLength(100);
        b.HasIndex(x => x.Email);
        b.HasIndex(x => x.WordPressId);
    }
}

internal sealed class PlatformTaxProfileCopyConfiguration : IEntityTypeConfiguration<PlatformTaxProfile>
{
    public void Configure(EntityTypeBuilder<PlatformTaxProfile> b)
    {
        b.ToTable("CustomerTaxProfiles", PlatformDbContext.Schema);
        b.HasKey(x => x.CustomerId);
        b.Property(x => x.CustomerId).ValueGeneratedNever();
        b.Property(x => x.TaxRegimeCode).HasMaxLength(50);
        b.Property(x => x.AccountingRegime).HasMaxLength(100);
        b.Property(x => x.LegalForm).HasMaxLength(100);
        b.Property(x => x.PensionFund).HasMaxLength(200);
        b.Property(x => x.VatRegime).HasMaxLength(100);
        b.Property(x => x.PrimaryAtecoCode).HasMaxLength(20);
        b.Property(x => x.PrimaryAtecoDescription).HasMaxLength(500);
        b.HasOne<PlatformCustomer>().WithOne().HasForeignKey<PlatformTaxProfile>(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PlatformDelegationCopyConfiguration : IEntityTypeConfiguration<PlatformDelegation>
{
    public void Configure(EntityTypeBuilder<PlatformDelegation> b)
    {
        b.ToTable("CustomerDelegations", PlatformDbContext.Schema);
        b.HasKey(x => new { x.CustomerId, x.DelegationId });
        b.Property(x => x.DelegationType).HasMaxLength(100);
        b.Property(x => x.Status).HasMaxLength(50);
        b.Property(x => x.StatusDescription).HasMaxLength(300);
        b.HasOne<PlatformCustomer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PlatformCustomerAdvisorCopyConfiguration : IEntityTypeConfiguration<PlatformCustomerAdvisor>
{
    public void Configure(EntityTypeBuilder<PlatformCustomerAdvisor> b)
    {
        b.ToTable("CustomerAdvisors", PlatformDbContext.Schema);
        b.HasKey(x => x.CustomerId);
        b.Property(x => x.CustomerId).ValueGeneratedNever();
        b.HasIndex(x => x.AdvisorId);
        b.HasOne<PlatformCustomer>().WithOne().HasForeignKey<PlatformCustomerAdvisor>(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PlatformAdvisorCopyConfiguration : IEntityTypeConfiguration<PlatformAdvisor>
{
    public void Configure(EntityTypeBuilder<PlatformAdvisor> b)
    {
        b.ToTable("Advisors", PlatformDbContext.Schema);
        b.HasKey(x => x.AdvisorId);
        b.Property(x => x.AdvisorId).ValueGeneratedNever();
        b.Property(x => x.FirstName).HasMaxLength(200);
        b.Property(x => x.LastName).HasMaxLength(200);
        b.Property(x => x.Email).HasMaxLength(256);
    }
}
