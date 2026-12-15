using System.Text;
using System.Text.Json;
using ConsulensHub.Core.Modules.Cases;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Api.Cases;

/// <summary>
/// The Hub API for the Platform (API_SPECIFICATION §7, SECURITY §12): events of the tax return process. Never used by the browser:
/// no cookie, no antiforgery; a dedicated Bearer key checked against its SHA-256 hash, and (optionally) the caller's address.
/// </summary>
public static class PlatformEventEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapPlatformEventEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/platform/v1").AllowAnonymous();

        platform.MapPost("/events", async (HttpContext http, IOptions<PlatformInboundOptions> options, CaseService cases, CancellationToken ct) =>
        {
            var o = options.Value;
            if (!o.IsAllowedAddress(http.Connection.RemoteIpAddress))
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Indirizzo non autorizzato");
            var header = http.Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal) || !o.IsValidKey(header["Bearer ".Length..].Trim()))
            {
                http.Response.Headers.WWWAuthenticate = "Bearer";
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Chiave non valida");
            }

            // Read at most 16 KB + 1 byte: a larger body is refused without reading the rest.
            var buffer = new byte[PlatformInboundEvent.MaxPayloadBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = await http.Request.Body.ReadAsync(buffer.AsMemory(total), ct)) > 0) total += read;
            if (total > PlatformInboundEvent.MaxPayloadBytes)
                return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Evento troppo grande (massimo 16 KB)");
            var payload = Encoding.UTF8.GetString(buffer, 0, total);

            PlatformEventRequest? body;
            try { body = JsonSerializer.Deserialize<PlatformEventRequest>(payload, Json); }
            catch (JsonException) { body = null; }
            if (body is not { EventId: { } eventId } || eventId == Guid.Empty || string.IsNullOrWhiteSpace(body.Kind) || body.CustomerId is not { } customerId)
                return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Dati non validi",
                    detail: "Servono eventId (UUID), kind e customerId.");

            var result = await cases.ApplyPlatformEventAsync(eventId, body.Kind.Trim(), customerId, body.TaxYear, body.OccurredAt ?? DateTimeOffset.UtcNow, payload, ct);
            return result.Outcome == InboundOutcome.Rejected
                ? Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Evento rifiutato", detail: result.Detail)
                : Results.Json(new { outcome = result.Outcome.ToString(), caseId = result.CaseId }, statusCode: StatusCodes.Status202Accepted);
        }).DisableAntiforgery();
    }
}

public sealed record PlatformEventRequest(Guid? EventId, string? Kind, int? CustomerId, int? TaxYear, DateTimeOffset? OccurredAt, JsonElement? Data);
