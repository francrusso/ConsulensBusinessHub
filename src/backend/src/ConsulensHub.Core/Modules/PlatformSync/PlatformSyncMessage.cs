using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.PlatformSync;

public enum PlatformSyncStatus { Pending, Sent, Failed }

/// <summary>
/// Outbox towards the Platform API (D-022, D-079, D-083): written in the same transaction as the change,
/// sent later by the Worker with retries. Revocations have priority. Delivery is added with the Platform API.
/// </summary>
public sealed class PlatformSyncMessage
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Kind { get; private set; } = "";
    public string PayloadJson { get; private set; } = "";
    /// <summary>Sent as Idempotency-Key to the Platform: retries never apply a change twice.</summary>
    public string IdempotencyKey { get; private set; } = "";
    /// <summary>0 = normal, 1 = priority (revocation of access).</summary>
    public int Priority { get; private set; }
    public PlatformSyncStatus Status { get; private set; } = PlatformSyncStatus.Pending;
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private PlatformSyncMessage() { }

    public static PlatformSyncMessage Create(string kind, object payload, string idempotencyKey, bool priority, DateTimeOffset now) => new()
    {
        Kind = kind,
        PayloadJson = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        IdempotencyKey = idempotencyKey,
        Priority = priority ? 1 : 0,
        NextAttemptAt = now,
        CreatedAt = now,
    };
}

internal sealed class PlatformSyncMessageConfiguration : IEntityTypeConfiguration<PlatformSyncMessage>
{
    public void Configure(EntityTypeBuilder<PlatformSyncMessage> builder)
    {
        builder.ToTable("PlatformSyncOutbox");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(100).IsRequired();
        builder.Property(x => x.IdempotencyKey).HasMaxLength(200).IsRequired();
        builder.HasIndex(x => x.IdempotencyKey).IsUnique();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => new { x.Status, x.Priority, x.NextAttemptAt });
    }
}
