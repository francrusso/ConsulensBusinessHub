using System.Threading.RateLimiting;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Support;
using Microsoft.AspNetCore.RateLimiting;

namespace ConsulensHub.Api.Support;

/// <summary>
/// The support widget API (API_SPECIFICATION §4). Not the staff session: the widget sends its own bearer token, so there is
/// no cookie to forge (no anti-CSRF) and nothing works across sites. Limits per IP address (SECURITY §11.3).
/// </summary>
public static class WidgetEndpoints
{
    public const string SessionLimit = "widget-sessions";
    public const string MessageLimit = "widget-messages";
    public const string UploadLimit = "widget-uploads";
    private const string SessionItem = "widget-session";

    public static IServiceCollection AddWidgetRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(SessionLimit, http => RateLimitPartition.GetFixedWindowLimiter(Ip(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10) }));
            options.AddPolicy(MessageLimit, http => RateLimitPartition.GetFixedWindowLimiter(Ip(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(10) }));
            options.AddPolicy(UploadLimit, http => RateLimitPartition.GetFixedWindowLimiter(Ip(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(10) }));
        });

    public static void MapWidgetEndpoints(this IEndpointRouteBuilder app)
    {
        var widget = app.MapGroup("/api/support/v1/widget").AllowAnonymous();

        widget.MapGet("/status", async (WidgetService service, CancellationToken ct) => TypedResults.Ok(await service.StatusAsync(ct)));

        widget.MapPost("/sessions/visitor", async (VisitorSessionRequest body, WidgetService service, CancellationToken ct) =>
                TypedResults.Ok(await service.StartVisitorSessionAsync(body.Name, body.Email, body.Consent, body.ConsentTextVersion, body.Website, ct)))
            .RequireRateLimiting(SessionLimit);

        var own = widget.MapGroup("").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var header = http.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..].Trim() : null;
            var session = await http.RequestServices.GetRequiredService<WidgetService>().AuthenticateAsync(token, http.RequestAborted);
            if (session is null) return Results.Problem(title: "Sessione della chat scaduta: riapri la chat.", statusCode: StatusCodes.Status401Unauthorized);
            http.Items[SessionItem] = session;
            return await next(context);
        });

        own.MapGet("/conversations", async (HttpContext http, WidgetService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListConversationsAsync(Session(http), ct)));

        own.MapGet("/conversations/{id:long}/messages", async (long id, HttpContext http, WidgetService service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetMessagesAsync(Session(http), id, ct)));

        own.MapPost("/conversations", async (WidgetMessageRequest body, HttpContext http, WidgetService service, CancellationToken ct) =>
            TypedResults.Ok(await service.PostAsync(Session(http), null, body.Body ?? "", body.ClientMessageId, body.AttachmentIds, ct))).RequireRateLimiting(MessageLimit);

        own.MapPost("/conversations/{id:long}/messages", async (long id, WidgetMessageRequest body, HttpContext http, WidgetService service,
            CancellationToken ct) =>
            TypedResults.Ok(await service.PostAsync(Session(http), id, body.Body ?? "", body.ClientMessageId, body.AttachmentIds, ct))).RequireRateLimiting(MessageLimit);

        own.MapPost("/attachments", async (HttpContext http, WidgetService service, CancellationToken ct) =>
        {
            var file = await AttachmentHttp.FileOfAsync(http.Request, ct);
            await using var content = file.OpenReadStream();
            return TypedResults.Ok(await service.UploadAsync(Session(http), file.FileName, file.ContentType, content, ct));
        }).RequireRateLimiting(UploadLimit).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(AttachmentHttp.RequestLimit));
        own.MapGet("/attachments/{id:guid}", async (Guid id, bool? preview, HttpContext http, WidgetService service, CancellationToken ct) =>
            AttachmentHttp.Send(http, await service.OpenAttachmentAsync(Session(http), id, ct), preview == true));

        own.MapPost("/conversations/{id:long}/rating", async (long id, RatingRequest body, HttpContext http, WidgetService service, CancellationToken ct) =>
        {
            await service.RateAsync(Session(http), id, body.Score, body.Comment, ct);
            return TypedResults.NoContent();
        });

        // The chat is open and shows these messages (D-093): sent only while the chat is visible.
        own.MapPost("/conversations/{id:long}/read", async (long id, ReadRequest body, HttpContext http, WidgetService service, CancellationToken ct) =>
        {
            await service.MarkReadAsync(Session(http), id, body.MessageId, ct);
            return TypedResults.NoContent();
        });
    }

    private static SupportWidgetSession Session(HttpContext http) =>
        http.Items[SessionItem] as SupportWidgetSession ?? throw new InvalidOperationException("Widget session missing.");

    private static string Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

public sealed record VisitorSessionRequest(string? Name, string? Email, bool Consent, string? ConsentTextVersion, string? Website);
public sealed record WidgetMessageRequest(string? Body, string? ClientMessageId, IReadOnlyCollection<Guid>? AttachmentIds);
public sealed record RatingRequest(int Score, string? Comment);
public sealed record ReadRequest(long MessageId);
