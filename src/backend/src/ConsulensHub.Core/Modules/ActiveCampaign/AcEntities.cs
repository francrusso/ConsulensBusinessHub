using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.ActiveCampaign;

public enum AcCommandKind { UpsertContact, AddTag, RemoveTag, SetField, AddToList, RemoveFromList, AddToAutomation }

/// <summary>
/// One call to ActiveCampaign, queued (B.17, REQ-AUT-006): the Worker sends at most 4 a second, with retries. An UpsertContact always goes before
/// the other commands of the same email. Only the data allowed by SECURITY §14.4 is ever sent.
/// </summary>
public sealed class AcCommand
{
    public const int MaxAttempts = 8;

    public long Id { get; private set; }
    public string Email { get; private set; } = "";
    public AcCommandKind Kind { get; private set; }
    public string? Target { get; private set; }
    public string? Value { get; private set; }
    public bool Marketing { get; private set; }
    public long? RunId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? DoneAt { get; private set; }
    public string? Error { get; private set; }

    internal static AcCommand Create(string email, AcCommandKind kind, string? target, string? value, bool marketing, long? runId, DateTimeOffset now) => new()
    {
        Email = email.Trim().ToLowerInvariant(), Kind = kind, Target = target, Value = value is { Length: > 500 } v ? v[..500] : value, Marketing = marketing,
        RunId = runId, CreatedAt = now, NextAttemptAt = now,
    };

    internal void Done(DateTimeOffset now) { DoneAt = now; Error = null; }

    /// <summary>Waits 30 s, 1, 2, 4… minutes (at most one hour); false when it gives up.</summary>
    internal bool Failed(string error, bool permanent, DateTimeOffset now)
    {
        Attempts++;
        Error = error.Length > 1000 ? error[..1000] : error;
        if (permanent || Attempts >= MaxAttempts) { DoneAt = now; return false; }
        NextAttemptAt = now + TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Attempts - 1)));
        return true;
    }

    public bool GaveUp => DoneAt is not null && Error is not null;
}

/// <summary>Link between an email and its ActiveCampaign contact (B.17).</summary>
public sealed class AcContact
{
    public string Email { get; private set; } = "";
    public long AcContactId { get; private set; }
    public string? LastPushedHash { get; private set; }
    public DateTimeOffset? LastPushedAt { get; private set; }
    public string? LastError { get; private set; }

    internal static AcContact Create(string email, long acId) => new() { Email = email, AcContactId = acId };
    internal void Pushed(long acId, string hash, DateTimeOffset now) { AcContactId = acId; LastPushedHash = hash; LastPushedAt = now; LastError = null; }
}

internal sealed class AcConfiguration : IEntityTypeConfiguration<AcCommand>, IEntityTypeConfiguration<AcContact>
{
    public void Configure(EntityTypeBuilder<AcCommand> e)
    {
        e.ToTable("AcCommands");
        e.HasKey(x => x.Id);
        e.Property(x => x.Email).HasMaxLength(320);
        e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        e.Property(x => x.Target).HasMaxLength(200);
        e.Property(x => x.Value).HasMaxLength(500);
        e.Property(x => x.Error).HasMaxLength(1000);
        e.Ignore(x => x.GaveUp);
        e.HasIndex(x => new { x.DoneAt, x.NextAttemptAt });
        e.HasIndex(x => x.Email);
    }

    public void Configure(EntityTypeBuilder<AcContact> e)
    {
        e.ToTable("AcContacts");
        e.HasKey(x => x.Email);
        e.Property(x => x.Email).HasMaxLength(320);
        e.Property(x => x.LastPushedHash).HasMaxLength(64);
        e.Property(x => x.LastError).HasMaxLength(1000);
    }
}
