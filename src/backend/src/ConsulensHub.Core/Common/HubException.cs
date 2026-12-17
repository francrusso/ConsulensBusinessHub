namespace ConsulensHub.Core.Common;

public enum HubErrorKind
{
    NotFound,
    Validation,
    Conflict,
    Forbidden,
    PreconditionFailed,
    PreconditionRequired,
    Unavailable,
    /// <summary>The thing existed but is no longer available (an attachment blocked by the antivirus).</summary>
    Gone,
}

/// <summary>
/// A business rule refused the operation. The API turns it into an RFC 9457 problem
/// (404, 422, 409, 403, 412, 428, 503, 410). Messages are in Italian: they are shown to the user.
/// </summary>
public sealed class HubException(HubErrorKind kind, string message) : Exception(message)
{
    public HubErrorKind Kind { get; } = kind;
    /// <summary>Extra detail for the client (the problems of an automation drawing, by block).</summary>
    public object? Details { get; init; }
    /// <summary>A stable code the client can test ("source_managed").</summary>
    public string? Code { get; init; }

    public static HubException NotFound(string what) => new(HubErrorKind.NotFound, $"{what} non trovato.");
    public static HubException Validation(string message) => new(HubErrorKind.Validation, message);
    public static HubException Conflict(string message) => new(HubErrorKind.Conflict, message);
    public static HubException Forbidden(string message) => new(HubErrorKind.Forbidden, message);
    public static HubException Unavailable(string message) => new(HubErrorKind.Unavailable, message);
    public static HubException Gone(string message) => new(HubErrorKind.Gone, message);
    /// <summary>The item comes from a system still aligned (REQ-SYN-005): it changes there, not in the Hub.</summary>
    public static HubException SourceManaged(string system) =>
        new(HubErrorKind.Conflict, $"Questo dato arriva da {system}: si modifica lì.") { Code = "source_managed" };
    public static HubException Stale() => new(HubErrorKind.PreconditionFailed,
        "Il dato è stato modificato da un'altra persona. Ricarica e riprova.");
}
