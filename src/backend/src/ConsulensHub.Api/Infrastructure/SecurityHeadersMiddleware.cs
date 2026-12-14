namespace ConsulensHub.Api.Infrastructure;

/// <summary>Security headers required by docs/SECURITY.md §6.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, Microsoft.Extensions.Options.IOptions<ConsulensHub.Core.Modules.Support.SupportOptions> support)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        // Only the widget page may be shown inside other pages, and only the configured ones (SECURITY §11.3).
        var isWidget = context.Request.Path.Value?.StartsWith("/widget", StringComparison.Ordinal) == true; // /widget.html
        var ancestors = isWidget && support.Value.Enabled && support.Value.WidgetAllowedOrigins.Length > 0
            ? string.Join(' ', support.Value.WidgetAllowedOrigins)
            : "'none'";
        if (ancestors == "'none'") headers["X-Frame-Options"] = "DENY";
        headers["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; " +
            $"connect-src 'self' wss:; frame-ancestors {ancestors}; base-uri 'self'; form-action 'self'";
        return next(context);
    }
}
