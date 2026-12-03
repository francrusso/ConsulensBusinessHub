namespace ConsulensHub.Api.Infrastructure;

/// <summary>Security headers required by docs/SECURITY.md §6.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["X-Frame-Options"] = "DENY";
        headers["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; " +
            "connect-src 'self' wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        return next(context);
    }
}
