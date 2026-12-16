using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.ActiveCampaign;
using ConsulensHub.Core.Modules.Calendly;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Api.Integrations;

/// <summary>ActiveCampaign and Calendly (D-125, D-128): webhooks and the calls booked by a person.</summary>
public static class IntegrationEndpoints
{
    public const int MaxWebhookBytes = 64 * 1024;
    public static readonly TimeSpan CalendlyTolerance = TimeSpan.FromMinutes(5);

    public static void MapIntegrationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/calendly-bookings", async (int? customerId, long? contactId, HttpContext http, CalendlyService service, CancellationToken ct) =>
        {
            // The customer page needs customers.read, a sales contact crm.read.
            var needed = customerId is not null ? Permissions.CustomersRead : Permissions.CrmRead;
            if (!(await PermissionFilter.GetPermissionsAsync(http, http.User.StaffId())).Contains(needed))
                throw HubException.Forbidden("Non hai il permesso di vedere queste call.");
            return Results.Ok(await service.ListAsync(customerId, contactId, ct));
        });
    }

    public static void MapPublicIntegrationEndpoints(this IEndpointRouteBuilder app)
    {
        // AC does not sign its webhooks: the secret is in the path (SECURITY §14.5). Unsubscribes and bounces only.
        app.MapPost("/api/public/v1/activecampaign/webhook/{secret}", async (string secret, HttpContext http, IOptions<ActiveCampaignOptions> options,
            AcWebhookService service, CancellationToken ct) =>
        {
            var expected = options.Value.WebhookSecret;
            if (string.IsNullOrWhiteSpace(expected)) return Results.NotFound();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(expected)), Encoding.UTF8.GetBytes(Hash(secret)))) return Results.Unauthorized();
            if (http.Request.ContentLength > MaxWebhookBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            string? type, email, bounce;
            if (http.Request.HasFormContentType)
            {
                var form = await http.Request.ReadFormAsync(ct);
                type = form["type"].ToString(); email = form["contact[email]"].ToString(); bounce = form["bounce[type]"].ToString();
            }
            else
            {
                var body = await ReadAsync(http, ct);
                if (body is null) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    type = Prop(root, "type");
                    email = root.TryGetProperty("contact", out var c) ? Prop(c, "email") : Prop(root, "email");
                    bounce = root.TryGetProperty("bounce", out var b) ? Prop(b, "type") : null;
                }
                catch (JsonException) { return Results.Ok(); }
            }
            await service.ApplyAsync(type, email, bounce, ct);
            return Results.Ok();
        }).AllowAnonymous().DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(MaxWebhookBytes));

        // Calendly-Webhook-Signature: t=<unix seconds>,v1=<hex HMAC-SHA256 of "t.body">, 5 minutes of tolerance.
        app.MapPost("/api/public/v1/calendly/webhook", async (HttpContext http, IOptions<CalendlyOptions> options, CalendlyService service,
            TimeProvider clock, CancellationToken ct) =>
        {
            var key = options.Value.WebhookSigningKey;
            if (string.IsNullOrWhiteSpace(key)) return Results.NotFound();
            var body = await ReadAsync(http, ct);
            if (body is null) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            if (!CalendlySignatureValid(http.Request.Headers["Calendly-Webhook-Signature"].ToString(), body, key, clock.GetUtcNow())) return Results.Unauthorized();
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (Prop(root, "event") is { } name && root.TryGetProperty("payload", out var payload)) await service.ApplyAsync(name, payload, ct);
            }
            catch (JsonException) { }
            return Results.Ok();
        }).AllowAnonymous().DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(MaxWebhookBytes));
    }

    public static bool CalendlySignatureValid(string header, byte[] body, string key, DateTimeOffset now)
    {
        string? t = null, v1 = null;
        foreach (var part in header.Split(',', StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("t=", StringComparison.Ordinal)) t = part[2..];
            else if (part.StartsWith("v1=", StringComparison.Ordinal)) v1 = part[3..];
        }
        if (t is null || v1 is null || !long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)) return false;
        if ((now - DateTimeOffset.FromUnixTimeSeconds(seconds)).Duration() > CalendlyTolerance) return false;
        var signed = Encoding.UTF8.GetBytes(t + ".").Concat(body).ToArray();
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), signed));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(v1.ToLowerInvariant()));
    }

    private static async Task<byte[]?> ReadAsync(HttpContext http, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await http.Request.Body.CopyToAsync(buffer, ct);
        return buffer.Length > MaxWebhookBytes ? null : buffer.ToArray();
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    private static string? Prop(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
