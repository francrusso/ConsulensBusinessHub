using System.Security.Claims;
using System.Threading.RateLimiting;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Cases;
using ConsulensHub.Core.Modules.Crm;
using Microsoft.AspNetCore.RateLimiting;

namespace ConsulensHub.Api.Crm;

/// <summary>Sales (API_SPECIFICATION "CRM (base Fase 4)", REQ-CRM-001…009) and the public website form.</summary>
public static class CrmEndpoints
{
    public const string LeadFormLimit = "lead-form";

    public static IServiceCollection AddLeadFormRateLimit(this IServiceCollection services) =>
        services.AddRateLimiter(options => options.AddPolicy(LeadFormLimit, http => RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) })));

    public static void MapCrmEndpoints(this RouteGroupBuilder api)
    {
        var opportunities = api.MapGroup("/opportunities").RequirePermission(Permissions.CrmRead);

        opportunities.MapGet("/board", async (string? owner, string? regime, string? channel, string? campaign, string? q, CrmService service,
            ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.BoardAsync(user.StaffId(), Query(owner, null, regime, channel, campaign, q, null, null), ct)));

        opportunities.MapGet("", async (string? owner, string? stage, string? regime, string? channel, string? campaign, string? q, DateOnly? from,
            DateOnly? to, string? cursor, int? limit, CrmService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.ListAsync(user.StaffId(), Query(owner, stage, regime, channel, campaign, q, from, to), cursor, limit ?? 50, ct)));

        opportunities.MapGet("/{id:long}", async (long id, CrmService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.GetAsync(user.StaffId(), id, ct)));

        opportunities.MapGet("/{id:long}/events", async (long id, string? cursor, int? limit, CrmService service, CancellationToken ct) =>
            TypedResults.Ok(await service.EventsAsync(id, cursor, limit ?? 100, ct)));

        opportunities.MapPost("", async (CreateOpportunityRequest body, CrmService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.CreateAsync(user.StaffId(), new NewOpportunity(body.Email ?? "", body.FirstName, body.LastName, body.Phone,
                body.TaxRegime, new LeadSource(body.SourceChannel ?? LeadChannel.Manual, body.SourceCampaign, body.SourceAdSet, body.SourceAd, body.SourceForm),
                body.Value, body.OwnerStaffUserId, body.Note, body.MarketingConsent, body.MarketingConsent == true ? "Registrato a mano nel Hub" : null), ct)))
            .RequirePermission(Permissions.CrmWrite).AddEndpointFilter<IdempotencyFilter>();

        opportunities.MapPatch("/{id:long}", async (long id, UpdateOpportunityRequest body, CrmService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
            Versioned(http, await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), new OpportunityChange(body.TaxRegime,
                body.ClearTaxRegime == true, body.Value, body.ClearValue == true,
                body.SourceChannel is { } channel ? new LeadSource(channel, body.SourceCampaign, body.SourceAdSet, body.SourceAd, body.SourceForm) : null,
                body.OwnerStaffUserId, body.ChangeOwner == true, body.Stage, body.LostReason, body.LostNote, body.WonCustomerId), ct)))
            .RequirePermission(Permissions.CrmWrite);

        var contacts = api.MapGroup("/crm-contacts").RequirePermission(Permissions.CrmRead);
        contacts.MapPatch("/{id:long}", async (long id, UpdateContactRequest body, CrmService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var contact = await service.UpdateContactAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.FirstName, body.LastName, body.Phone,
                body.MarketingConsent, null, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(contact.Version);
            return TypedResults.Ok(contact);
        }).RequirePermission(Permissions.CrmWrite);
        contacts.MapGet("/{id:long}/notes", async (long id, CrmService service, CancellationToken ct) => TypedResults.Ok(await service.NotesAsync(id, ct)));
        contacts.MapPost("/{id:long}/notes", async (long id, CrmNoteRequest body, CrmService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.AddNoteAsync(user.StaffId(), id, body.OpportunityId, body.Body ?? "", body.Mentions, ct)))
            .RequirePermission(Permissions.CrmWrite).AddEndpointFilter<IdempotencyFilter>();

        var notes = api.MapGroup("/crm-notes").RequirePermission(Permissions.CrmWrite);
        notes.MapPatch("/{id:guid}", async (Guid id, CrmNoteRequest body, CrmService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            var note = await service.EditNoteAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Body ?? "", body.Mentions, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(note.Version);
            return TypedResults.Ok(note);
        });
        notes.MapDelete("/{id:guid}", async (Guid id, CrmService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteNoteAsync(user.StaffId(), id, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        });

        var crm = api.MapGroup("/crm").RequirePermission(Permissions.CrmRead);
        crm.MapGet("/sales-reps", async (CrmService service, CancellationToken ct) => TypedResults.Ok(await service.SalesRepsAsync(ct)));
        crm.MapPut("/sales-reps", async (IReadOnlyList<SalesRepInput> body, CrmService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.SetSalesRepsAsync(user.StaffId(), body, ct))).RequirePermission(Permissions.CrmConfigure);
        crm.MapGet("/stats", async (DateOnly? from, DateOnly? to, CrmService service, TimeProvider clock, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            return TypedResults.Ok(await service.StatsAsync(from ?? today.AddDays(-29), to ?? today, ct));
        });
    }

    /// <summary>
    /// The website form (SECURITY §13.3): only from the allowed origins, 16 KB, 5 a minute per IP. Always 202 once the origin is right,
    /// whatever the outcome, so the answer never says whether an email is known.
    /// </summary>
    public static void MapLeadFormEndpoints(this IEndpointRouteBuilder app)
    {
        var form = app.MapGroup("/api/public/v1/leads").AllowAnonymous();

        form.MapMethods("", ["OPTIONS"], (HttpContext http, LeadFormService service) =>
        {
            if (!service.Enabled || !Cors(http, service)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            http.Response.Headers.AccessControlAllowMethods = "POST";
            http.Response.Headers.AccessControlAllowHeaders = "Content-Type";
            http.Response.Headers.AccessControlMaxAge = "600";
            return Results.NoContent();
        });

        form.MapPost("", async (HttpContext http, LeadFormService service, CancellationToken ct) =>
        {
            if (!service.Enabled) return Results.NotFound();
            if (!Cors(http, service)) return Results.Problem(title: "Origine non ammessa.", statusCode: StatusCodes.Status403Forbidden);
            LeadFormInput? body;
            try { body = await http.Request.ReadFromJsonAsync<LeadFormInput>(ct); }
            catch (System.Text.Json.JsonException) { body = null; }
            if (body is null) return Results.Problem(title: "Richiesta non valida.", statusCode: StatusCodes.Status400BadRequest);
            await service.SubmitAsync(body, http.Connection.RemoteIpAddress?.ToString(), ct);
            return Results.Accepted();
        }).RequireRateLimiting(LeadFormLimit).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(CrmFormSubmission.MaxPayloadBytes));
    }

    private static bool Cors(HttpContext http, LeadFormService service)
    {
        var origin = http.Request.Headers.Origin.ToString();
        if (!service.IsAllowedOrigin(origin)) return false;
        http.Response.Headers.AccessControlAllowOrigin = origin;
        http.Response.Headers.Vary = "Origin";
        return true;
    }

    private static OpportunityQuery Query(string? owner, string? stage, string? regime, string? channel, string? campaign, string? q, DateOnly? from, DateOnly? to)
    {
        var (filter, person) = owner?.ToLowerInvariant() switch
        {
            null or "" or "anyone" => (OwnerFilter.Anyone, (Guid?)null),
            "me" => (OwnerFilter.Me, null),
            "unassigned" => (OwnerFilter.Unassigned, null),
            _ when Guid.TryParse(owner, out var id) => (OwnerFilter.Person, id),
            _ => throw HubException.Validation("Commerciale non valido: usa me, unassigned, anyone o l'id di una persona."),
        };
        var stages = stage?.ToLowerInvariant() switch
        {
            null or "" or "all" => null,
            "open" => new HashSet<OpportunityStage> { OpportunityStage.ToContact, OpportunityStage.InContact },
            "closed" => new HashSet<OpportunityStage> { OpportunityStage.Won, OpportunityStage.Lost },
            _ when Enum.TryParse<OpportunityStage>(stage, true, out var s) => new HashSet<OpportunityStage> { s },
            _ => throw HubException.Validation("Fase non valida."),
        };
        TaxRegime? r = string.IsNullOrEmpty(regime) ? null : Enum.TryParse<TaxRegime>(regime, true, out var rr) ? rr : throw HubException.Validation("Regime non valido.");
        LeadChannel? c = string.IsNullOrEmpty(channel) ? null : Enum.TryParse<LeadChannel>(channel, true, out var cc) ? cc : throw HubException.Validation("Canale non valido.");
        return new OpportunityQuery(filter, person, stages, r, c, campaign, q, from, to);
    }

    private static OpportunityDetail Versioned(HttpContext http, OpportunityDetail detail)
    {
        http.Response.Headers.ETag = Versioning.ETagOf(detail.Opportunity.Version);
        return detail;
    }
}

public sealed record CreateOpportunityRequest(string? Email, string? FirstName, string? LastName, string? Phone, TaxRegime? TaxRegime,
    LeadChannel? SourceChannel, string? SourceCampaign, string? SourceAdSet, string? SourceAd, string? SourceForm, decimal? Value,
    Guid? OwnerStaffUserId, string? Note, bool? MarketingConsent);

public sealed record UpdateOpportunityRequest(TaxRegime? TaxRegime, bool? ClearTaxRegime, decimal? Value, bool? ClearValue, LeadChannel? SourceChannel,
    string? SourceCampaign, string? SourceAdSet, string? SourceAd, string? SourceForm, Guid? OwnerStaffUserId, bool? ChangeOwner, OpportunityStage? Stage,
    LostReason? LostReason, string? LostNote, int? WonCustomerId);

public sealed record UpdateContactRequest(string? FirstName, string? LastName, string? Phone, bool? MarketingConsent);

public sealed record CrmNoteRequest(string? Body, IReadOnlyCollection<Guid>? Mentions, long? OpportunityId);
