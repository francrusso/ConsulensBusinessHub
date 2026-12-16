using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Commerce;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Api.Commerce;

/// <summary>Orders and subscriptions from WooCommerce (D-129, REQ-AUT-009): customer page and webhook.</summary>
public static class CommerceEndpoints
{
    public const int MaxWebhookBytes = 256 * 1024;

    public static void MapCommerceEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customers/{id:int}/commerce", async (int id, CommerceSyncService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ForCustomerAsync(id, ct)))
            .RequirePermission(Permissions.CustomersRead);
    }

    /// <summary>
    /// Signed with HMAC-SHA256 of the body (X-WC-Webhook-Signature). The body only says which object changed: the Hub reads it again from the API.
    /// The ping WooCommerce sends when the webhook is created has no topic and gets 200.
    /// </summary>
    public static void MapPublicCommerceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/public/v1/woocommerce/webhook", async (HttpContext http, IOptions<CommerceOptions> options, CommerceSyncService service,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            var secret = options.Value.WooWebhookSecret;
            if (string.IsNullOrWhiteSpace(secret)) return Results.NotFound();
            using var buffer = new MemoryStream();
            await http.Request.Body.CopyToAsync(buffer, ct);
            if (buffer.Length > MaxWebhookBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var body = buffer.ToArray();
            var topic = http.Request.Headers["X-WC-Webhook-Topic"].ToString();
            if (topic.Length == 0) return Results.Ok();
            var expected = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
            var given = http.Request.Headers["X-WC-Webhook-Signature"].ToString();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(given))) return Results.Unauthorized();
            long id;
            try
            {
                using var doc = JsonDocument.Parse(body);
                id = doc.RootElement.TryGetProperty("id", out var v) && v.TryGetInt64(out var n) ? n : 0;
            }
            catch (JsonException) { return Results.Ok(); }
            if (id <= 0) return Results.Ok();
            try { await service.RefreshAsync(topic, id, ct); }
            catch (HttpRequestException ex)
            {
                // The periodic refresh will catch up: WooCommerce must not keep retrying because its own API was slow.
                logs.CreateLogger("Commerce").LogWarning(ex, "WooCommerce webhook {Topic} {Id}: object not read, left to the periodic refresh", topic, id);
            }
            return Results.Ok();
        }).AllowAnonymous().DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaxWebhookBytes));
    }
}
