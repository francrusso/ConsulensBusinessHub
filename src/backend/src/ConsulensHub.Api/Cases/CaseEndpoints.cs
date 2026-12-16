using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Cases;

namespace ConsulensHub.Api.Cases;

/// <summary>Cases (API_SPECIFICATION §1 Pratiche, REQ-PRA-001…011).</summary>
public static class CaseEndpoints
{
    public static void MapCaseEndpoints(this RouteGroupBuilder api)
    {
        var cases = api.MapGroup("/cases").RequirePermission(Permissions.CasesRead);

        cases.MapGet("/board", async (Guid? typeId, Guid? microTeamId, Guid? responsibleId, bool? mine, string? service, bool? late,
            CaseService service_, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var type = typeId ?? throw HubException.Validation("Indica il tipo di pratica (typeId).");
            return TypedResults.Ok(await service_.BoardAsync(user.StaffId(), type,
                new CaseQuery(MicroTeamId: microTeamId, ResponsibleId: responsibleId, Mine: mine == true, Service: service, LateOnly: late == true), ct));
        });

        cases.MapGet("", async (Guid? typeId, Guid? stageId, string? status, Guid? microTeamId, Guid? responsibleId, bool? mine, int? customerId,
            string? q, string? service, bool? late, string? sort, string? cursor, int? limit, CaseService service_, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var filter = new CaseQuery(typeId, stageId, ParseStatus(status), microTeamId, responsibleId, mine == true, customerId, service, q, late == true,
                sort?.ToLowerInvariant() switch
                {
                    null or "" or "opened" => CaseSort.Opened,
                    "stage" => CaseSort.StageEntered,
                    "customer" => CaseSort.Customer,
                    _ => throw HubException.Validation("Ordinamento non valido: usa opened, stage o customer."),
                });
            return TypedResults.Ok(await service_.ListAsync(user.StaffId(), filter, cursor, limit ?? 50, ct));
        });

        cases.MapGet("/{id:long}", async (long id, CaseService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            var detail = await service.GetAsync(user.StaffId(), id, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(detail.Case.Version);
            return TypedResults.Ok(detail);
        });

        cases.MapGet("/{id:long}/events", async (long id, string? cursor, int? limit, CaseService service, CancellationToken ct) =>
            TypedResults.Ok(await service.EventsAsync(id, cursor, limit ?? 100, ct)));

        cases.MapPost("", async (CreateCaseRequest body, CaseService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateManualAsync(user.StaffId(), body.CustomerId ?? throw HubException.Validation("Indica il cliente."),
                body.CaseTypeId ?? throw HubException.Validation("Indica il tipo di pratica."), body.ServiceName ?? "", body.TaxYear, ct)))
            .RequirePermission(Permissions.CasesWrite).AddEndpointFilter<IdempotencyFilter>();

        cases.MapPatch("/{id:long}", async (long id, UpdateCaseRequest body, CaseService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.ServiceName, body.ResponsibleStaffUserId,
                body.ClearResponsible == true, ct, body.CommerceSubscriptionId, body.ClearSubscription == true)))
            .RequirePermission(Permissions.CasesWrite);

        cases.MapPost("/{id:long}/stage", async (long id, ChangeStageRequest body, CaseService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
            Versioned(http, await service.ChangeStageAsync(user.StaffId(), id, http.Request.IfMatchVersion(),
                body.StageId ?? throw HubException.Validation("Indica la fase."), body.Note, ct)))
            .RequirePermission(Permissions.CasesWrite);

        cases.MapPost("/{id:long}/reassign", async (long id, ReassignCaseRequest body, CaseService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
            Versioned(http, await service.ReassignAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.MicroTeamId, ct)))
            .RequirePermission(Permissions.CasesWrite);

        cases.MapGet("/{id:long}/notes", async (long id, CaseService service, CancellationToken ct) => TypedResults.Ok(await service.NotesAsync(id, ct)));
        cases.MapPost("/{id:long}/notes", async (long id, CaseNoteRequest body, CaseService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.AddNoteAsync(user.StaffId(), id, body.Body ?? "", body.Mentions, ct)))
            .RequirePermission(Permissions.CasesWrite).AddEndpointFilter<IdempotencyFilter>();
        cases.MapPatch("/{id:long}/notes/{noteId:guid}", async (long id, Guid noteId, CaseNoteRequest body, CaseService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var note = await service.EditNoteAsync(user.StaffId(), id, noteId, http.Request.IfMatchVersion(), body.Body ?? "", body.Mentions, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(note.Version);
            return TypedResults.Ok(note);
        }).RequirePermission(Permissions.CasesWrite);
        cases.MapDelete("/{id:long}/notes/{noteId:guid}", async (long id, Guid noteId, CaseService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            await service.DeleteNoteAsync(user.StaffId(), id, noteId, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.CasesWrite);

        api.MapGet("/customers/{customerId:int}/cases", async (int customerId, string? status, CaseService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListForCustomerAsync(customerId, ParseStatus(status ?? "all"), ct)))
            .RequirePermission(Permissions.CasesRead);

        // Configuration (REQ-PRA-001, 002): everyone reads it (filters, forms); changes need cases.configure and a Super Administrator.
        var types = api.MapGroup("/case-types").RequirePermission(Permissions.CasesRead);
        types.MapGet("", async (bool? includeInactive, CaseService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListTypesAsync(includeInactive == true, ct)));
        types.MapPost("", async (CaseTypeRequest body, CaseService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateTypeAsync(user.StaffId(), body.Code ?? "", body.Name ?? "", body.Stages ?? [], ct)))
            .RequirePermission(Permissions.CasesConfigure);
        types.MapPatch("/{id:guid}", async (Guid id, CaseTypeRequest body, CaseService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            var type = await service.UpdateTypeAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Name, body.IsActive, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(type.Version);
            return TypedResults.Ok(type);
        }).RequirePermission(Permissions.CasesConfigure);
        types.MapPut("/{id:guid}/stages", async (Guid id, IReadOnlyList<StageInput> body, CaseService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var type = await service.SetStagesAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(type.Version);
            return TypedResults.Ok(type);
        }).RequirePermission(Permissions.CasesConfigure);

        var products = api.MapGroup("/case-products").RequirePermission(Permissions.CasesRead);
        products.MapGet("", async (CaseService service, CancellationToken ct) => TypedResults.Ok(await service.ListProductsAsync(ct)));
        products.MapGet("/candidates", async (CaseOrderImporter importer, CancellationToken ct) => TypedResults.Ok(await importer.CandidatesAsync(ct)));
        products.MapPost("", async (CaseProductRequest body, CaseService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateProductAsync(user.StaffId(), body.WooProductId ?? 0, body.WooVariationId,
                body.CaseTypeId ?? throw HubException.Validation("Indica il tipo di pratica."), body.ServiceName ?? "", ct)))
            .RequirePermission(Permissions.CasesConfigure);
        products.MapPatch("/{id:guid}", async (Guid id, CaseProductRequest body, CaseService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var product = await service.UpdateProductAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.CaseTypeId, body.ServiceName, body.IsActive, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(product.Version);
            return TypedResults.Ok(product);
        }).RequirePermission(Permissions.CasesConfigure);
        products.MapDelete("/{id:guid}", async (Guid id, CaseService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteProductAsync(user.StaffId(), id, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.CasesConfigure);
    }

    private static CaseSummary Versioned(HttpContext http, CaseSummary summary)
    {
        http.Response.Headers.ETag = Versioning.ETagOf(summary.Version);
        return summary;
    }

    private static CaseStatusFilter ParseStatus(string? status) => status?.ToLowerInvariant() switch
    {
        null or "" or "open" => CaseStatusFilter.Open,
        "closed" => CaseStatusFilter.Closed,
        "all" => CaseStatusFilter.All,
        _ => throw HubException.Validation("Stato non valido: usa open, closed o all."),
    };
}

public sealed record CreateCaseRequest(int? CustomerId, Guid? CaseTypeId, string? ServiceName, int? TaxYear);
public sealed record UpdateCaseRequest(string? ServiceName, Guid? ResponsibleStaffUserId, bool? ClearResponsible, long? CommerceSubscriptionId = null,
    bool? ClearSubscription = null);
public sealed record ChangeStageRequest(Guid? StageId, string? Note);
public sealed record ReassignCaseRequest(Guid? MicroTeamId);
public sealed record CaseNoteRequest(string? Body, IReadOnlyCollection<Guid>? Mentions);
public sealed record CaseTypeRequest(string? Code, string? Name, bool? IsActive, IReadOnlyList<StageInput>? Stages);
public sealed record CaseProductRequest(int? WooProductId, int? WooVariationId, Guid? CaseTypeId, string? ServiceName, bool? IsActive);
