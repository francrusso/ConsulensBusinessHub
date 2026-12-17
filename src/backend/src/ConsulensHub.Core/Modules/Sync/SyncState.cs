using ConsulensHub.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Sync;

/// <summary>The systems the Hub keeps itself aligned with until they are switched off (D-159, REQ-SYN-001).</summary>
public static class SyncSystems
{
    public const string ActiveCampaign = "ActiveCampaign";
    public const string ClickUp = "ClickUp";
    public static readonly string[] All = [ActiveCampaign, ClickUp];
}

public enum SyncKind { Incremental, Full }

/// <summary>
/// Where the alignment with one system stands (DATABASE_SCHEMA B.21). The watermark moves only after a successful incremental run, so a
/// failed run is picked up again by the next one without losing changes. The runs themselves are logged in IntegrationRuns.
/// </summary>
public sealed class SyncState : IVersioned
{
    public const int MaxErrorLength = 1000;

    public string System { get; private set; } = "";
    /// <summary>Start of the last successful incremental run: the next one asks for what changed since then (minus an overlap).</summary>
    public DateTimeOffset? Watermark { get; private set; }
    public DateTimeOffset? LastIncrementalAt { get; private set; }
    public DateTimeOffset? LastFullAt { get; private set; }
    public DateTimeOffset? LastSuccessAt { get; private set; }
    public int ConsecutiveFailures { get; private set; }
    /// <summary>Technical message of the last failure: never personal data (SECURITY §18.5).</summary>
    public string? LastError { get; private set; }
    /// <summary>A run asked from the status page, done by the Worker at its next check.</summary>
    public SyncKind? RequestedKind { get; private set; }
    public DateTimeOffset? StaleNotifiedAt { get; private set; }
    public int Version { get; private set; } = 1;

    private SyncState() { }

    internal static SyncState For(string system) => new() { System = system };

    internal void Succeeded(SyncKind kind, DateTimeOffset startedAt, DateTimeOffset now)
    {
        if (kind == SyncKind.Incremental) { Watermark = startedAt; LastIncrementalAt = now; }
        else
        {
            LastFullAt = now;
            // A full run saw everything up to its start: the next incremental run can start from there too.
            if (Watermark is null || Watermark < startedAt) Watermark = startedAt;
        }
        LastSuccessAt = now;
        ConsecutiveFailures = 0;
        LastError = null;
        StaleNotifiedAt = null;
        Version++;
    }

    internal void Failed(string error)
    {
        ConsecutiveFailures++;
        LastError = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
        Version++;
    }

    internal void Request(SyncKind kind)
    {
        // A full run already covers an incremental one.
        RequestedKind = RequestedKind == SyncKind.Full ? SyncKind.Full : kind;
        Version++;
    }

    internal SyncKind? TakeRequest()
    {
        var kind = RequestedKind;
        RequestedKind = null;
        return kind;
    }

    internal void NotifiedStale(DateTimeOffset now) => StaleNotifiedAt = now;
}

internal sealed class SyncStateConfiguration : IEntityTypeConfiguration<SyncState>
{
    public void Configure(EntityTypeBuilder<SyncState> builder)
    {
        builder.ToTable("SyncStates");
        builder.HasKey(x => x.System);
        builder.Property(x => x.System).HasMaxLength(30);
        builder.Property(x => x.LastError).HasMaxLength(SyncState.MaxErrorLength);
        builder.Property(x => x.RequestedKind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Version).IsConcurrencyToken();
    }
}
