using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Customers;

/// <summary>
/// Who opened which customer card or tax profile, and when (REQ-CLI-009, D-025). Append-only:
/// the application SQL user has INSERT and SELECT only (SECURITY.md §4).
/// </summary>
public sealed class AccessLogEntry
{
    public long Id { get; private set; }
    public DateTimeOffset At { get; private set; }
    public Guid StaffUserId { get; private set; }
    public int CustomerId { get; private set; }
    /// <summary>"Header" (card) or "TaxProfile".</summary>
    public string Section { get; private set; } = "";
    public string? CorrelationId { get; private set; }

    private AccessLogEntry() { }

    internal static AccessLogEntry Create(DateTimeOffset at, Guid staffUserId, int customerId, string section, string? correlationId) =>
        new() { At = at, StaffUserId = staffUserId, CustomerId = customerId, Section = section, CorrelationId = correlationId };
}

internal sealed class AccessLogEntryConfiguration : IEntityTypeConfiguration<AccessLogEntry>
{
    public void Configure(EntityTypeBuilder<AccessLogEntry> builder)
    {
        builder.ToTable("AccessLog");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Section).HasMaxLength(30).IsRequired();
        builder.Property(x => x.CorrelationId).HasMaxLength(64);
        builder.HasIndex(x => new { x.CustomerId, x.At });
        builder.HasIndex(x => new { x.StaffUserId, x.At });
    }
}
