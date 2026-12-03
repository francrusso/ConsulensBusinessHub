using ConsulensHub.Core.Modules.Organization;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Persistence;

/// <summary>
/// Database of the Business Hub (ConsulensHub). Holds only data the Hub is the source of
/// (staff, organization, notes, notifications, audit): see docs/DATABASE_SCHEMA.md §B.
/// </summary>
public sealed class HubDbContext(DbContextOptions<HubDbContext> options) : DbContext(options)
{
    public DbSet<StaffUser> StaffUsers => Set<StaffUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HubDbContext).Assembly);
    }
}
