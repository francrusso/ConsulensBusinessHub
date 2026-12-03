using ConsulensHub.Core.Common;
using Microsoft.Net.Http.Headers;

namespace ConsulensHub.Api.Infrastructure;

/// <summary>ETag / If-Match from <see cref="IVersioned.Version"/> (docs/API_SPECIFICATION.md, "Concorrenza").</summary>
public static class Versioning
{
    public static string ETagOf(int version) => $"\"{version}\"";

    /// <summary>The version the client edited, or null when If-Match is missing or unreadable (→ 428).</summary>
    public static int? IfMatchVersion(this HttpRequest request)
    {
        var raw = request.Headers[HeaderNames.IfMatch].ToString().Trim();
        if (raw.StartsWith("W/", StringComparison.Ordinal)) raw = raw[2..];
        raw = raw.Trim('"');
        return int.TryParse(raw, out var version) ? version : null;
    }

    public static void SetETag(this HttpResponse response, IVersioned entity) =>
        response.Headers[HeaderNames.ETag] = ETagOf(entity.Version);
}
