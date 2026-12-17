using ConsulensHub.Core.Common;
using Microsoft.AspNetCore.Diagnostics;

namespace ConsulensHub.Api.Infrastructure;

/// <summary>Turns business rule refusals into RFC 9457 problems; the message is shown to the user.</summary>
public sealed class HubExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not HubException hub) return false;
        var (status, title) = hub.Kind switch
        {
            HubErrorKind.NotFound => (StatusCodes.Status404NotFound, "Non trovato"),
            HubErrorKind.Validation => (StatusCodes.Status422UnprocessableEntity, "Dati non validi"),
            HubErrorKind.Conflict => (StatusCodes.Status409Conflict, "Operazione non consentita"),
            HubErrorKind.Forbidden => (StatusCodes.Status403Forbidden, "Permesso negato"),
            HubErrorKind.PreconditionFailed => (StatusCodes.Status412PreconditionFailed, "Dato modificato"),
            HubErrorKind.PreconditionRequired => (StatusCodes.Status428PreconditionRequired, "Versione mancante"),
            HubErrorKind.Unavailable => (StatusCodes.Status503ServiceUnavailable, "Servizio non disponibile"),
            HubErrorKind.Gone => (StatusCodes.Status410Gone, "Non più disponibile"),
            _ => (StatusCodes.Status400BadRequest, "Richiesta non valida"),
        };
        context.Response.StatusCode = status;
        var problem = new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = { Status = status, Title = title, Detail = hub.Message },
        };
        if (hub.Details is { } details) problem.ProblemDetails.Extensions["problems"] = details;
        if (hub.Code is { } code) problem.ProblemDetails.Extensions["code"] = code;
        return await problems.TryWriteAsync(problem);
    }
}
