using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Integration;

/// <summary>
/// One run of an import or synchronization (DATABASE_SCHEMA B.8): what was read, written and skipped, and why. Lets an administrator see
/// whether a periodic job works without reading the server logs.
/// </summary>
public sealed class IntegrationRun
{
    public const int MaxDetailLength = 4000;

    public long Id { get; private set; }
    public string Job { get; private set; } = "";
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public int Read { get; private set; }
    public int Written { get; private set; }
    public int Skipped { get; private set; }
    public string? Error { get; private set; }
    public string? Detail { get; private set; }

    private IntegrationRun() { }

    public static IntegrationRun Start(string job, DateTimeOffset now) => new() { Job = job, StartedAt = now };

    public void Finish(int read, int written, int skipped, string? detail, string? error, DateTimeOffset now)
    {
        Read = read;
        Written = written;
        Skipped = skipped;
        Detail = Cut(detail, MaxDetailLength);
        Error = Cut(error, 1000);
        EndedAt = now;
    }

    private static string? Cut(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}

internal sealed class IntegrationRunConfiguration : IEntityTypeConfiguration<IntegrationRun>
{
    public void Configure(EntityTypeBuilder<IntegrationRun> builder)
    {
        builder.ToTable("IntegrationRuns");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Job).HasMaxLength(60).IsRequired();
        builder.Property(x => x.Detail).HasMaxLength(IntegrationRun.MaxDetailLength);
        builder.Property(x => x.Error).HasMaxLength(1000);
        builder.HasIndex(x => new { x.Job, x.StartedAt });
    }
}
