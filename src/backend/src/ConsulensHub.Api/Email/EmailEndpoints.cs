using System.Net;
using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Email;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Api.Email;

/// <summary>Email (API_SPECIFICATION "Email (base Fase 6)", REQ-EML-001…004): Gmail 1:1 of each person, bulk email with Brevo.</summary>
public static class EmailEndpoints
{
    public static void MapEmailEndpoints(this RouteGroupBuilder api)
    {
        var gmail = api.MapGroup("/me/gmail").RequirePermission(Permissions.EmailSend);
        gmail.MapGet("", async (DirectEmailService service, ClaimsPrincipal user, CancellationToken ct) => TypedResults.Ok(await service.StatusAsync(user.StaffId(), ct)));
        gmail.MapPost("/connect", async (DirectEmailService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(new ConnectResponse(await service.ConnectUrlAsync(user.StaffId(), GmailCallback(http), ct))));
        gmail.MapPost("/disconnect", async (DirectEmailService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.DisconnectAsync(user.StaffId(), ct)));
        // Return from Google: a page, not JSON; the outcome is shown on the Email page.
        gmail.MapGet("/callback", async (string? state, string? code, string? error, DirectEmailService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                await service.CompleteAsync(user.StaffId(), state, code, error, GmailCallback(http), ct);
                return Results.Redirect("/email?gmail=collegato");
            }
            catch (HubException)
            {
                return Results.Redirect("/email?gmail=errore");
            }
        });

        var direct = api.MapGroup("/direct-emails").RequirePermission(Permissions.EmailSend);
        direct.MapGet("", async (int? customerId, long? contactId, long? opportunityId, DirectEmailService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListAsync(customerId, contactId, opportunityId, ct)));
        direct.MapPost("", async (NewDirectEmail body, DirectEmailService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.SendAsync(user.StaffId(), body, ct))).AddEndpointFilter<IdempotencyFilter>();

        var campaigns = api.MapGroup("/campaigns").RequirePermission(Permissions.CampaignsManage);
        campaigns.MapGet("", async (CampaignService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)));
        campaigns.MapGet("/options", async (CampaignService service, CancellationToken ct) => TypedResults.Ok(await service.OptionsAsync(ct)));
        campaigns.MapPost("", async (CampaignInput body, CampaignService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.CreateAsync(user.StaffId(), body, ct))).AddEndpointFilter<IdempotencyFilter>();
        campaigns.MapGet("/{id:long}", async (long id, CampaignService service, HttpContext http, CancellationToken ct) => Versioned(http, await service.GetAsync(id, ct)));
        campaigns.MapPatch("/{id:long}", async (long id, CampaignInput body, CampaignService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body, ct)));
        campaigns.MapPost("/{id:long}/preview-recipients", async (long id, CampaignService service, CancellationToken ct) =>
            TypedResults.Ok(await service.PreviewAsync(id, ct)));
        campaigns.MapPost("/{id:long}/test", async (long id, TestRequest body, CampaignService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.TestAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.To, ct)));
        campaigns.MapPost("/{id:long}/send", async (long id, SendRequest body, CampaignService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.SendAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.ConfirmRecipientCount, ct)))
            .AddEndpointFilter<IdempotencyFilter>();
        campaigns.MapPost("/{id:long}/cancel", async (long id, CampaignService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.CancelAsync(user.StaffId(), id, ct)));
        campaigns.MapGet("/{id:long}/stats", async (long id, CampaignService service, CancellationToken ct) => TypedResults.Ok(await service.StatsAsync(id, ct)));

        var suppressions = api.MapGroup("/email-suppressions").RequirePermission(Permissions.CampaignsManage);
        suppressions.MapGet("", async (string? q, CampaignService service, CancellationToken ct) => TypedResults.Ok(await service.SuppressionsAsync(q, ct)));
        suppressions.MapPost("", async (SuppressionRequest body, CampaignService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.SuppressAsync(user.StaffId(), body.Email, body.Scope ?? SuppressionScope.All, ct)));
        suppressions.MapDelete("/{email}", async (string email, CampaignService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await service.RemoveSuppressionAsync(user.StaffId(), email, ct);
            return TypedResults.NoContent();
        });
    }

    /// <summary>
    /// Public (SECURITY §13.3): the unsubscribe page (GET shows a button, POST unsubscribes, also one-click from List-Unsubscribe-Post)
    /// and the Brevo webhook (secret in the address, compared in constant time; 16 KB; each event once).
    /// </summary>
    public static void MapPublicEmailEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/u/{token}", (string token, CampaignService service) =>
            service.EmailOfToken(token) is null
                ? Page("Collegamento non valido", "<p>Il collegamento non è valido o è incompleto. Se vuoi non ricevere più le nostre offerte rispondi a una delle email.</p>", 404)
                : Page("Annulla l'iscrizione",
                    "<p>Confermi di non voler più ricevere offerte da Consulens?</p><form method=\"post\"><button type=\"submit\">Sì, annulla l'iscrizione</button></form>"
                    + "<p class=\"note\">Continuerai a ricevere le comunicazioni necessarie sul tuo servizio.</p>"))
            .AllowAnonymous().RequireRateLimiting(Crm.CrmEndpoints.LeadFormLimit);
        app.MapPost("/u/{token}", async (string token, CampaignService service, CancellationToken ct) =>
            await service.UnsubscribeAsync(token, "Link", ct)
                ? Page("Iscrizione annullata", "<p>Fatto: non riceverai più offerte da Consulens.</p>")
                : Page("Collegamento non valido", "<p>Il collegamento non è valido o è incompleto.</p>", 404))
            .AllowAnonymous().DisableAntiforgery().RequireRateLimiting(Crm.CrmEndpoints.LeadFormLimit);

        app.MapPost("/api/public/v1/brevo/webhook/{secret}", async (string secret, HttpContext http, CampaignService service, CancellationToken ct) =>
        {
            if (!service.WebhookAllowed(secret, http.Connection.RemoteIpAddress?.ToString())) return Results.NotFound();
            using var reader = new StreamReader(http.Request.Body);
            var buffer = new char[BrevoWebhookEvent.MaxPayloadLength + 1];
            var read = await reader.ReadBlockAsync(buffer, ct);
            if (read > BrevoWebhookEvent.MaxPayloadLength) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            await service.HandleWebhookAsync(new string(buffer, 0, read), ct);
            return Results.Ok();
        }).AllowAnonymous().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(BrevoWebhookEvent.MaxPayloadLength));
    }

    private static IResult Page(string title, string body, int status = 200) => Results.Content(
        "<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
        + $"<meta name=\"robots\" content=\"noindex\"><title>{WebUtility.HtmlEncode(title)} · Consulens</title><style>"
        + "body{margin:0;font-family:Arial,Helvetica,sans-serif;background:#f4f7fb;color:#1d2b3e}main{max-width:460px;margin:12vh auto;background:#fff;"
        + "border:1px solid #dfe6ef;border-radius:14px;padding:32px}h1{font-size:22px;margin:0 0 16px}button{background:#2f6fdf;color:#fff;border:0;"
        + "border-radius:9px;padding:12px 18px;font-size:15px;cursor:pointer}.note{color:#6b7c93;font-size:13px}</style></head>"
        + $"<body><main><h1>{WebUtility.HtmlEncode(title)}</h1>{body}</main></body></html>", "text/html; charset=utf-8", statusCode: status);

    private static CampaignView Versioned(HttpContext http, CampaignView view)
    {
        http.Response.Headers.ETag = Versioning.ETagOf(view.Version);
        return view;
    }

    /// <summary>Address Google returns to (Modules:Email:GmailRedirectUri, or this site's own): it must be among the client's redirect URIs.</summary>
    private static string GmailCallback(HttpContext http)
    {
        var configured = http.RequestServices.GetRequiredService<IOptions<EmailOptions>>().Value.GmailRedirectUri;
        return string.IsNullOrWhiteSpace(configured) ? $"{http.Request.Scheme}://{http.Request.Host}/api/v1/me/gmail/callback" : configured;
    }
}

public sealed record ConnectResponse(string Url);
public sealed record TestRequest(IReadOnlyList<string>? To);
public sealed record SendRequest(int? ConfirmRecipientCount);
public sealed record SuppressionRequest(string? Email, SuppressionScope? Scope);
