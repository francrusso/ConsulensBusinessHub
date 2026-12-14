using System.Net;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.AspNetCore.Authentication;


namespace ConsulensHub.Api.Auth;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app, RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").AllowAnonymous();

        // Starts the Google sign-in. returnUrl must be a path of the Hub (no open redirect).
        auth.MapGet("/login", (string? returnUrl, IConfiguration configuration) =>
        {
            if (!HubAuthentication.IsGoogleConfigured(configuration))
                return Results.Problem(title: "Accesso con Google non configurato su questo ambiente.", statusCode: StatusCodes.Status503ServiceUnavailable);

            var target = $"/auth/complete?returnUrl={WebUtility.UrlEncode(SafeReturnUrl(returnUrl))}";
            return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [HubAuthentication.GoogleScheme]);
        });

        auth.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(HubAuthentication.CookieScheme);
            context.Response.Cookies.Delete(HubAntiforgery.RequestTokenCookie);
            return Results.NoContent();
        });

        // The session cookie is SameSite=Strict, so browsers do not send it on the redirect chain coming back
        // from Google. This page ends that chain; its own refresh is a same-site navigation that carries the cookie.
        app.MapGet("/auth/complete", (string? returnUrl) =>
        {
            var target = WebUtility.HtmlEncode(SafeReturnUrl(returnUrl));
            return Results.Content(
                $"<!doctype html><html lang=\"it\"><head><meta charset=\"utf-8\"><meta http-equiv=\"refresh\" content=\"0;url={target}\"><title>Accesso in corso</title></head>" +
                $"<body><p>Accesso in corso… <a href=\"{target}\">Continua</a></p></body></html>",
                "text/html; charset=utf-8");
        }).AllowAnonymous();

        api.MapGet("/me", async (HttpContext context, StaffDirectory directory) =>
        {
            if (!Guid.TryParse(context.User.FindFirst(HubClaims.StaffId)?.Value, out var staffId))
                return Results.Unauthorized();
            var staff = await directory.FindActiveAsync(staffId, context.RequestAborted);
            if (staff is null)
                return Results.Unauthorized();

            HubAntiforgery.IssueToken(context);
            var permissions = await PermissionFilter.GetPermissionsAsync(context, staff.Id);
            var modules = new ModulesResponse(context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ConsulensHub.Core.Modules.Support.SupportOptions>>().Value.Enabled);
            return Results.Ok(new MeResponse(staff.Id, staff.Email, staff.DisplayName, staff.IsSuperAdmin, permissions.Order().ToList(), modules));
        });
    }

    public static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\")
            ? returnUrl
            : "/";
}

public sealed record MeResponse(Guid Id, string Email, string DisplayName, bool IsSuperAdmin, IReadOnlyList<string> Permissions, ModulesResponse Modules);

/// <summary>Modules turned on in this deploy (D-003): the menu shows only these.</summary>
public sealed record ModulesResponse(bool Support);
