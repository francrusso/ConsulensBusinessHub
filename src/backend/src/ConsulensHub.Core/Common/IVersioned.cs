namespace ConsulensHub.Core.Common;

/// <summary>
/// Optimistic concurrency (docs/API_SPECIFICATION.md): <see cref="Version"/> grows at every change,
/// is exposed as ETag and checked with If-Match. Also a database concurrency token.
/// </summary>
public interface IVersioned
{
    int Version { get; }
}

public static class VersionCheck
{
    /// <summary>Throws 412 when the client edited an older version.</summary>
    public static void Ensure(IVersioned entity, int? expectedVersion)
    {
        if (expectedVersion is null)
            throw new HubException(HubErrorKind.PreconditionRequired, "Versione del dato mancante (If-Match). Ricarica e riprova.");
        if (entity.Version != expectedVersion)
            throw HubException.Stale();
    }
}
