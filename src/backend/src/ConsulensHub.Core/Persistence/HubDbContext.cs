using ConsulensHub.Core.Modules.Audit;
using ConsulensHub.Core.Modules.Automations;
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

    /// <summary>
    /// Events about rows created in this same save know their id only after the insert (identity): they are saved right after, in the same
    /// transaction where the database supports it, so the change and its event are stored together or not at all (DATABASE_SCHEMA B.17).
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var pending = ChangeTracker.Entries<AutomationEvent>().Where(e => e.State == EntityState.Added && e.Entity.PendingSubject is not null)
            .Select(e => e.Entity).ToList();
        if (pending.Count == 0) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        foreach (var e in pending) Entry(e).State = EntityState.Detached;
        var own = Database.IsRelational() && Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            foreach (var e in pending)
            {
                e.ResolveSubject();
                Set<AutomationEvent>().Add(e);
            }
            saved += await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (own is not null) await own.CommitAsync(cancellationToken);
            return saved;
        }
        finally
        {
            if (own is not null) await own.DisposeAsync();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HubDbContext).Assembly);
    }
}
