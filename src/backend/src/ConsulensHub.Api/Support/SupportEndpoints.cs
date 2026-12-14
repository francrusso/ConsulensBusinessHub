using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Support;

namespace ConsulensHub.Api.Support;

/// <summary>Support for the staff (API_SPECIFICATION §1 Assistenza). Mapped only when the module is on (D-040).</summary>
public static class SupportEndpoints
{
    public static void MapSupportEndpoints(this RouteGroupBuilder api)
    {
        var support = api.MapGroup("/support").RequirePermission(Permissions.SupportRead);

        support.MapGet("/conversations", async (string? view, ConversationStatus? status, ConversationChannel? channel, string? q, string? cursor,
            int? limit, SupportService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var parsed = view?.ToLowerInvariant() switch
            {
                null or "queue" => ConversationView.Queue,
                "mine" => ConversationView.Mine,
                "all" => ConversationView.All,
                _ => throw HubException.Validation("Vista non valida: usa queue, mine o all."),
            };
            return TypedResults.Ok(await service.ListAsync(user.StaffId(), parsed, status, channel, q, cursor, limit ?? 50, ct));
        });

        support.MapGet("/conversations/{id:long}", async (long id, SupportService service, HttpContext http, CancellationToken ct) =>
        {
            var detail = await service.GetAsync(id, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(detail.Conversation.Version);
            return TypedResults.Ok(detail);
        });

        support.MapGet("/conversations/{id:long}/messages", async (long id, string? cursor, int? limit, SupportService service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetMessagesAsync(id, cursor, limit ?? 100, ct)));

        support.MapPost("/conversations/{id:long}/take", async (long id, bool? force, SupportService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var conversation = await service.TakeAsync(user.StaffId(), id, force == true, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(conversation.Version);
            return TypedResults.Ok(conversation);
        }).RequirePermission(Permissions.SupportReply);

        support.MapPost("/conversations/{id:long}/messages", async (long id, PostSupportMessageRequest body, SupportService service,
            ClaimsPrincipal user, CancellationToken ct) =>
        {
            var isNote = body.Kind?.ToLowerInvariant() switch
            {
                "reply" => false,
                "note" => true,
                _ => throw HubException.Validation("Tipo di messaggio non valido: usa reply o note."),
            };
            return TypedResults.Ok(await service.PostAsync(user.StaffId(), id, isNote, body.Body ?? "", body.Mentions, ct));
        }).RequirePermission(Permissions.SupportReply).AddEndpointFilter<IdempotencyFilter>();

        support.MapPatch("/conversations/{id:long}", async (long id, UpdateConversationRequest body, SupportService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var status = body.Status?.ToLowerInvariant() switch
            {
                null => (StatusChange?)null,
                "resolved" => StatusChange.Resolve,
                "open" => StatusChange.Reopen,
                _ => throw HubException.Validation("Stato non valido: usa resolved oppure open."),
            };
            var change = new ConversationChange(status,
                body.Assignee is null ? null : new AssigneeChange(body.Assignee.StaffUserId, body.Assignee.MicroTeamId),
                body.Classification is null ? null : new ClassificationChange(body.Classification.CategoryId, body.Classification.Subject),
                body.TagIds);
            var conversation = await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), change, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(conversation.Version);
            return TypedResults.Ok(conversation);
        }).RequirePermission(Permissions.SupportReply);

        support.MapGet("/categories", async (SupportService service, CancellationToken ct) => TypedResults.Ok(await service.ListCategoriesAsync(ct)));
        support.MapGet("/tags", async (SupportService service, CancellationToken ct) => TypedResults.Ok(await service.ListTagsAsync(ct)));
        support.MapPost("/tags", async (CreateTagRequest body, SupportService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateTagAsync(user.StaffId(), body.Name ?? "", ct))).RequirePermission(Permissions.SupportReply);

        api.MapGet("/customers/{customerId:int}/conversations", async (int customerId, SupportService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListForCustomerAsync(customerId, ct))).RequirePermission(Permissions.SupportRead);
    }
}

public sealed record PostSupportMessageRequest(string? Kind, string? Body, IReadOnlyCollection<Guid>? Mentions);
public sealed record AssigneeRequest(Guid? StaffUserId, Guid? MicroTeamId);
public sealed record ClassificationRequest(Guid? CategoryId, string? Subject);
public sealed record UpdateConversationRequest(string? Status, AssigneeRequest? Assignee, ClassificationRequest? Classification, IReadOnlyList<Guid>? TagIds);
public sealed record CreateTagRequest(string? Name);
