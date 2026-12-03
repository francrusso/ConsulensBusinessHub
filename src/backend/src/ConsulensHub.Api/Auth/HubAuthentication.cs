using System.Security.Claims;
using ConsulensHub.Core.Modules.Organization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace ConsulensHub.Api.Auth;

/// <summary>
/// Staff sign-in with Google Workspace (D-023) and session cookie (docs/SECURITY.md §2, D-084):
/// backend-for-frontend, no tokens in the browser.
/// </summary>
public static class HubAuthentication
{
    public const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string GoogleScheme = "Google";

    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromHours(8);
    private static readonly TimeSpan ActiveCheckCache = TimeSpan.FromMinutes(1);

    public static bool IsGoogleConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientId"]) &&
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientSecret"]);

    public static IServiceCollection AddHubAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddMemoryCache();

        var auth = services.AddAuthentication(CookieScheme);
        auth.AddCookie(CookieScheme, options =>
        {
            // "__Host-" prefix requires HTTPS: used outside development.
            options.Cookie.Name = environment.IsDevelopment() ? "hub.session" : "__Host-hub.session";
            options.Cookie.HttpOnly = true;
            options.Cookie.Path = "/";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = IdleTimeout;
            options.SlidingExpiration = true;
            // The SPA handles navigation: API answers 401/403 instead of redirecting.
            options.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            options.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            options.Events.OnValidatePrincipal = ValidateSessionAsync;
        });

        if (IsGoogleConfigured(configuration))
        {
            auth.AddOpenIdConnect(GoogleScheme, options =>
            {
                options.Authority = "https://accounts.google.com";
                options.ClientId = configuration["Authentication:Google:ClientId"];
                options.ClientSecret = configuration["Authentication:Google:ClientSecret"];
                options.CallbackPath = "/signin-google";
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("email");
                options.Scope.Add("profile");
                options.MapInboundClaims = false;
                options.SaveTokens = false;
                options.SignInScheme = CookieScheme;
                options.Events.OnRedirectToIdentityProvider = ctx =>
                {
                    ctx.ProtocolMessage.Prompt = "select_account";
                    var domain = configuration.GetSection("StaffAccess:AllowedDomains").Get<string[]>()?.FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(domain)) ctx.ProtocolMessage.SetParameter("hd", domain); // hint only: enforced in StaffDirectory
                    return Task.CompletedTask;
                };
                options.Events.OnTokenValidated = OnGoogleTokenValidatedAsync;
                options.Events.OnRemoteFailure = ctx =>
                {
                    ctx.Response.Redirect("/login?error=failed");
                    ctx.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }

        services.AddAuthorization();
        return services;
    }

    /// <summary>Google confirmed the identity: the Hub decides whether this person may enter.</summary>
    private static async Task OnGoogleTokenValidatedAsync(TokenValidatedContext ctx)
    {
        var principal = ctx.Principal!;
        var identity = new GoogleIdentity(
            Subject: principal.FindFirstValue("sub") ?? "",
            Email: principal.FindFirstValue("email") ?? "",
            EmailVerified: string.Equals(principal.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase),
            HostedDomain: principal.FindFirstValue("hd"),
            DisplayName: principal.FindFirstValue("name") ?? principal.FindFirstValue("email") ?? "");

        if (string.IsNullOrEmpty(identity.Subject) || string.IsNullOrEmpty(identity.Email))
        {
            ctx.Response.Redirect("/login?error=failed");
            ctx.HandleResponse();
            return;
        }

        var directory = ctx.HttpContext.RequestServices.GetRequiredService<StaffDirectory>();
        var decision = await directory.SignInAsync(identity, ctx.HttpContext.RequestAborted);
        if (decision.Outcome != SignInOutcome.Allowed)
        {
            ctx.Response.Redirect($"/login?error={ErrorCode(decision.Outcome)}");
            ctx.HandleResponse();
            return;
        }

        var clock = ctx.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
        ctx.Principal = CreatePrincipal(decision.Staff!, clock.GetUtcNow());
    }

    public static ClaimsPrincipal CreatePrincipal(StaffUser staff, DateTimeOffset signedInAt) =>
        new(new ClaimsIdentity(
        [
            new Claim(HubClaims.StaffId, staff.Id.ToString()),
            new Claim(HubClaims.Email, staff.Email),
            new Claim(HubClaims.DisplayName, staff.DisplayName),
            new Claim(HubClaims.SignedInAt, signedInAt.ToUnixTimeSeconds().ToString()),
        ], CookieScheme, HubClaims.DisplayName, null));

    /// <summary>Every request: session not older than 8 hours, staff member still active (checked at most once a minute).</summary>
    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext ctx)
    {
        var services = ctx.HttpContext.RequestServices;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var principal = ctx.Principal;

        if (!long.TryParse(principal?.FindFirstValue(HubClaims.SignedInAt), out var signedIn) ||
            now - DateTimeOffset.FromUnixTimeSeconds(signedIn) > AbsoluteTimeout ||
            !Guid.TryParse(principal?.FindFirstValue(HubClaims.StaffId), out var staffId))
        {
            await RejectAsync(ctx);
            return;
        }

        var cache = services.GetRequiredService<IMemoryCache>();
        var active = await cache.GetOrCreateAsync($"staff-active:{staffId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = ActiveCheckCache;
            if (services.GetService<ConsulensHub.Core.Persistence.HubDbContext>() is null) return false;
            var directory = services.GetRequiredService<StaffDirectory>();
            return await directory.FindActiveAsync(staffId, ctx.HttpContext.RequestAborted) is not null;
        });
        if (!active) await RejectAsync(ctx);
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext ctx)
    {
        ctx.RejectPrincipal();
        await ctx.HttpContext.SignOutAsync(CookieScheme);
    }

    private static string ErrorCode(SignInOutcome outcome) => outcome switch
    {
        SignInOutcome.DomainNotAllowed => "domain",
        SignInOutcome.EmailNotVerified => "unverified",
        SignInOutcome.NotEnabled => "not-enabled",
        SignInOutcome.Disabled => "disabled",
        SignInOutcome.AccountMismatch => "account-mismatch",
        _ => "failed",
    };
}
