using Microsoft.AspNetCore.Antiforgery;

namespace ConsulensHub.Api.Auth;

/// <summary>
/// CSRF protection for the SPA (docs/API_SPECIFICATION.md): the token is given in a readable cookie
/// and must be sent back in the X-XSRF-TOKEN header on every request that changes data.
/// </summary>
public static class HubAntiforgery
{
    public const string HeaderName = "X-XSRF-TOKEN";
    public const string RequestTokenCookie = "XSRF-TOKEN";

    public static IServiceCollection AddHubAntiforgery(this IServiceCollection services, IHostEnvironment environment) =>
        services.AddAntiforgery(options =>
        {
            options.HeaderName = HeaderName;
            options.Cookie.Name = environment.IsDevelopment() ? "hub.af" : "__Host-hub.af";
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });

    /// <summary>Issues a fresh request token for the current user.</summary>
    public static void IssueToken(HttpContext context)
    {
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append(RequestTokenCookie, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false, // read by the SPA
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/",
        });
    }

    /// <summary>Rejects /api requests that change data without a valid token.</summary>
    public static IApplicationBuilder UseHubAntiforgery(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            var changesData = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
            // The widget, Platform and public APIs never use the staff cookie: nothing to forge there.
            var ownToken = context.Request.Path.StartsWithSegments("/api/support/v1/widget") || context.Request.Path.StartsWithSegments("/api/platform/v1")
                           || context.Request.Path.StartsWithSegments("/api/public/v1"); // no staff cookie is read there
            if (changesData && !ownToken && context.Request.Path.StartsWithSegments("/api"))
            {
                var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    await Results.Problem(
                        title: "Richiesta non valida: token di sicurezza mancante o scaduto. Ricarica la pagina.",
                        statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
                    return;
                }
            }
            await next(context);
        });
}
