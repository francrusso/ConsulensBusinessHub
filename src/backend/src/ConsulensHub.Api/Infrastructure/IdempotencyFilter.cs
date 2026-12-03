using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Idempotency;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ConsulensHub.Api.Infrastructure;

/// <summary>
/// <c>Idempotency-Key</c> on POST that create (docs/API_SPECIFICATION.md): the same key from the same person
/// within 24 hours gets the stored response back, without repeating the operation.
/// </summary>
public sealed class IdempotencyFilter : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var raw = http.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrEmpty(raw)) return await next(context);
        if (!Guid.TryParse(raw, out var key))
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Richiesta non valida",
                detail: "Idempotency-Key deve essere un UUID.");

        var actor = http.User.StaffId();
        var services = http.RequestServices;
        var db = services.GetRequiredService<HubDbContext>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var request = $"{http.Request.Method} {http.Request.Path}";

        var stored = await db.IdempotencyRecords.SingleOrDefaultAsync(r => r.StaffUserId == actor && r.Key == key, http.RequestAborted);
        if (stored is not null && !stored.IsExpired(now))
        {
            if (stored.Request != request)
                return TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Dati non validi",
                    detail: "Questa Idempotency-Key è già stata usata per un'altra richiesta.");
            http.Response.Headers["Idempotent-Replayed"] = "true";
            return stored.ResponseJson is null
                ? TypedResults.StatusCode(stored.StatusCode)
                : TypedResults.Content(stored.ResponseJson, "application/json", statusCode: stored.StatusCode);
        }

        var result = await next(context);
        if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } success)
        {
            var json = result is IValueHttpResult { Value: { } value }
                ? JsonSerializer.Serialize(value, services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions)
                : null;
            if (stored is not null) db.IdempotencyRecords.Remove(stored);
            db.IdempotencyRecords.Add(IdempotencyRecord.Create(actor, key, request, success.StatusCode!.Value, json, now));
            try
            {
                await db.SaveChangesAsync(http.RequestAborted);
            }
            catch (DbUpdateException)
            {
                // Two identical requests at the same instant: the first one stored the response, nothing to do.
            }
        }
        return result;
    }
}
