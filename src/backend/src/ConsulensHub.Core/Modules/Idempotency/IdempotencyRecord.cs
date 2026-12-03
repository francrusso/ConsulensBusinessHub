using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Idempotency;

/// <summary>
/// Response stored for an <c>Idempotency-Key</c> (docs/API_SPECIFICATION.md): repeating the same POST
/// with the same key within 24 hours returns the stored response instead of acting twice.
/// </summary>
public sealed class IdempotencyRecord
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public Guid StaffUserId { get; private set; }
    public Guid Key { get; private set; }
    /// <summary>Method and path, e.g. "POST /api/v1/staff": a key cannot be reused for another request.</summary>
    public string Request { get; private set; } = "";
    public int StatusCode { get; private set; }
    public string? ResponseJson { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private IdempotencyRecord() { }

    public static IdempotencyRecord Create(Guid staffUserId, Guid key, string request, int statusCode, string? responseJson, DateTimeOffset now) =>
        new() { StaffUserId = staffUserId, Key = key, Request = request, StatusCode = statusCode, ResponseJson = responseJson, CreatedAt = now };

    public bool IsExpired(DateTimeOffset now) => now - CreatedAt > Lifetime;
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("IdempotencyRecords");
        builder.HasKey(x => new { x.StaffUserId, x.Key });
        builder.Property(x => x.Request).HasMaxLength(300).IsRequired();
        builder.HasIndex(x => x.CreatedAt);
    }
}
