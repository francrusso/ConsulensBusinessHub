using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Audit;

/// <summary>
/// One line of the audit log (D-025, docs/SECURITY.md §4): append-only. The application has no code
/// that updates or deletes entries, and in the database its SQL user has only INSERT and SELECT.
/// </summary>
public sealed class AuditEntry
{
    public long Id { get; private set; }
    public DateTimeOffset At { get; private set; }
    /// <summary>Staff member who acted; null for system actions (first login bootstrap, background jobs).</summary>
    public Guid? StaffUserId { get; private set; }
    public string Action { get; private set; } = "";
    public string EntityType { get; private set; } = "";
    public string EntityId { get; private set; } = "";
    public string? BeforeJson { get; private set; }
    public string? AfterJson { get; private set; }
    public string? CorrelationId { get; private set; }

    private AuditEntry() { }

    internal static AuditEntry Create(DateTimeOffset at, Guid? staffUserId, string action, string entityType, string entityId,
        string? beforeJson, string? afterJson, string? correlationId) => new()
    {
        At = at,
        StaffUserId = staffUserId,
        Action = action,
        EntityType = entityType,
        EntityId = entityId,
        BeforeJson = beforeJson,
        AfterJson = afterJson,
        CorrelationId = correlationId,
    };
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditLog");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Action).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EntityType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EntityId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CorrelationId).HasMaxLength(100);
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.At });
        builder.HasIndex(x => x.At);
    }
}
