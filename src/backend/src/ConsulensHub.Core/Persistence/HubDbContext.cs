using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Customers;
using ConsulensHub.Core.Modules.Notes;
using ConsulensHub.Core.Modules.Notifications;
using ConsulensHub.Core.Modules.Search;
using ConsulensHub.Core.Modules.Idempotency;
using ConsulensHub.Core.Modules.Organization;
using ConsulensHub.Core.Modules.PlatformSync;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Core.Persistence;

/// <summary>
/// Database of the Business Hub (ConsulensHub). Holds only data the Hub is the source of
/// (staff, organization, notes, notifications, audit): see docs/DATABASE_SCHEMA.md §B.
/// </summary>
public sealed class HubDbContext(DbContextOptions<HubDbContext> options) : DbContext(options)
{
    public DbSet<StaffUser> StaffUsers => Set<StaffUser>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<MicroTeam> MicroTeams => Set<MicroTeam>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();
    public DbSet<AccessLogEntry> AccessLog => Set<AccessLogEntry>();
    public DbSet<CustomerNote> CustomerNotes => Set<CustomerNote>();
    public DbSet<CustomerContactLog> CustomerContactLogs => Set<CustomerContactLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<SearchIndexEntry> SearchIndex => Set<SearchIndexEntry>();
    public DbSet<PlatformSyncMessage> PlatformSyncOutbox => Set<PlatformSyncMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HubDbContext).Assembly);
    }
}
