using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Modules.Support.Email;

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
            return TypedResults.Ok(await service.PostAsync(user.StaffId(), id, isNote, body.Body ?? "", body.Mentions, body.AttachmentIds, ct));
        }).RequirePermission(Permissions.SupportReply).AddEndpointFilter<IdempotencyFilter>();

        // Attachments (REQ-SUP-015, D-094): upload first, then send them with a reply or a note.
        support.MapPost("/attachments", async (HttpRequest request, AttachmentService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var file = await AttachmentHttp.FileOfAsync(request, ct);
            await using var content = file.OpenReadStream();
            return TypedResults.Ok(await service.UploadAsync(AttachmentUploaderKind.Staff, user.StaffId().ToString(), file.FileName, file.ContentType, content, ct));
        }).RequirePermission(Permissions.SupportReply).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(AttachmentHttp.RequestLimit));
        support.MapGet("/attachments/{id:guid}", async (Guid id, bool? preview, AttachmentService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => AttachmentHttp.Send(http, await service.OpenForStaffAsync(user.StaffId(), id, ct), preview == true));

        // New ticket written by the staff, sent by email (REQ-SUP-001).
        support.MapPost("/conversations", async (CreateEmailTicketRequest body, SupportService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateEmailTicketAsync(user.StaffId(), body.MailboxId, body.ToEmail, body.ToName, body.Subject, body.Body ?? "",
                body.AttachmentIds, ct)))
            .RequirePermission(Permissions.SupportReply).AddEndpointFilter<IdempotencyFilter>();

        // Mailboxes (D-097, D-100, API_SPECIFICATION §6): everyone sees them, only a Super Administrator changes them (checked in the service).
        support.MapGet("/mailboxes", async (MailboxService service, CancellationToken ct) =>
            TypedResults.Ok(new MailboxList(service.IsConfigured, await service.ListAsync(ct))));
        support.MapPost("/mailboxes", async (CreateMailboxRequest body, MailboxService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateAsync(user.StaffId(), body.Address, body.DisplayName, ct)));
        support.MapPatch("/mailboxes/{id:guid}", async (Guid id, UpdateMailboxRequest body, MailboxService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var mailbox = await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.DisplayName, body.IsActive, body.IsDefault, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(mailbox.Version);
            return TypedResults.Ok(mailbox);
        });
        support.MapPost("/mailboxes/{id:guid}/authorize", async (Guid id, MailboxService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(new AuthorizeMailboxResponse(await service.AuthorizationUrlAsync(user.StaffId(), id, MailboxCallback(http), ct))));
        support.MapPost("/mailboxes/{id:guid}/disconnect", async (Guid id, MailboxService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.DisconnectAsync(user.StaffId(), id, ct)));
        // Return from Google: a page, not JSON. The outcome is shown in the mailbox list (never in the address).
        support.MapGet("/mailboxes/callback", async (string? state, string? code, string? error, MailboxService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            try
            {
                await service.CompleteAuthorizationAsync(user.StaffId(), state, code, error, MailboxCallback(http), ct);
                return Results.Redirect("/amministrazione/assistenza?casella=autorizzata");
            }
            catch (HubException)
            {
                return Results.Redirect("/amministrazione/assistenza?casella=errore");
            }
        });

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

        // Links (REQ-SUP-008, D-110; cases REQ-PRA-010). A delegation shows tax data, so it also needs customers.taxProfile; a case
        // needs cases.read. Removing a link only support.reply.
        support.MapGet("/conversations/{id:long}/link-options", async (long id, string? type, SupportService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var linkType = ParseLinkType(type ?? "Delegation");
            await RequireLinkPermissionAsync(http, user, linkType);
            return TypedResults.Ok(await service.LinkOptionsAsync(user.StaffId(), id, linkType, ct));
        }).RequirePermission(Permissions.SupportReply);
        support.MapPost("/conversations/{id:long}/links", async (long id, AddLinkRequest body, SupportService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var linkType = ParseLinkType(body.TargetType);
            await RequireLinkPermissionAsync(http, user, linkType);
            return TypedResults.Ok(await service.AddLinkAsync(user.StaffId(), id, linkType, body.TargetId, ct));
        }).RequirePermission(Permissions.SupportReply).AddEndpointFilter<IdempotencyFilter>();
        support.MapDelete("/conversations/{id:long}/links/{linkId:guid}", async (long id, Guid linkId, SupportService service, ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            await service.RemoveLinkAsync(user.StaffId(), id, linkId, ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.SupportReply);

        // Configuration (REQ-SUP-007): categories and tags with support.configure; tags are also created while working (support.reply).
        support.MapGet("/categories", async (SupportService service, CancellationToken ct) => TypedResults.Ok(await service.ListCategoriesAsync(ct)));
        support.MapPost("/categories", async (CategoryRequest body, SupportService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateCategoryAsync(user.StaffId(), body.Name ?? "", body.RouteToCustomerMicroTeam ?? false, body.DefaultTeamId, ct)))
            .RequirePermission(Permissions.SupportConfigure);
        support.MapPatch("/categories/{id:guid}", async (Guid id, CategoryRequest body, SupportService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var category = await service.UpdateCategoryAsync(user.StaffId(), id, http.Request.IfMatchVersion(),
                new CategoryChange(body.Name, body.RouteToCustomerMicroTeam, body.DefaultTeamId, body.ClearDefaultTeam == true, body.SortOrder, body.IsActive), ct);
            http.Response.Headers.ETag = Versioning.ETagOf(category.Version);
            return TypedResults.Ok(category);
        }).RequirePermission(Permissions.SupportConfigure);

        support.MapGet("/tags", async (bool? includeInactive, SupportService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListTagsAsync(includeInactive == true, ct)));
        support.MapPost("/tags", async (CreateTagRequest body, SupportService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateTagAsync(user.StaffId(), body.Name ?? "", ct))).RequirePermission(Permissions.SupportReply);
        support.MapPatch("/tags/{id:guid}", async (Guid id, UpdateTagRequest body, SupportService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.UpdateTagAsync(user.StaffId(), id, body.Name, body.IsActive, ct))).RequirePermission(Permissions.SupportConfigure);

        // Canned responses (REQ-SUP-009, D-102): every operator writes them.
        var canned = support.MapGroup("/canned-responses");
        canned.MapGet("", async (string? q, CannedResponseService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(q, ct)));
        canned.MapPost("", async (CannedResponseRequest body, CannedResponseService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateAsync(user.StaffId(), body.Title, body.Body, ct)))
            .RequirePermission(Permissions.SupportReply).AddEndpointFilter<IdempotencyFilter>();
        canned.MapPatch("/{id:guid}", async (Guid id, CannedResponseRequest body, CannedResponseService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var response = await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Title, body.Body, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(response.Version);
            return TypedResults.Ok(response);
        }).RequirePermission(Permissions.SupportReply);
        canned.MapDelete("/{id:guid}", async (Guid id, CannedResponseService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteAsync(user.StaffId(), id, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.SupportReply);
        canned.MapPost("/{id:guid}/render", async (Guid id, long conversationId, CannedResponseService service, CancellationToken ct) =>
            TypedResults.Ok(await service.RenderAsync(id, conversationId, ct)));

        // Statistics (REQ-SUP-011): period in office days, default the last 30.
        support.MapGet("/stats", async (DateOnly? from, DateOnly? to, SupportStatsService service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetAsync(from, to, ct)));

        // Office hours, holidays, automatic closing, SLA (REQ-SUP-003, 010): read by all, changed by a Super Administrator.
        support.MapGet("/settings", async (SupportSettingsService service, HttpContext http, CancellationToken ct) =>
        {
            var settings = await service.GetAsync(ct);
            http.Response.Headers.ETag = Versioning.ETagOf(settings.Revision);
            return TypedResults.Ok(settings);
        });
        support.MapPut("/settings", async (SupportSettingsRequest body, SupportSettingsService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            if (body.Sla is null) throw HubException.Validation("Mancano gli obiettivi SLA.");
            var settings = await service.UpdateAsync(user.StaffId(), http.Request.IfMatchVersion(),
                new SupportSettingsUpdate(body.AutoCloseDays, body.Sla, body.Hours ?? [], body.Holidays ?? []), ct);
            http.Response.Headers.ETag = Versioning.ETagOf(settings.Revision);
            return TypedResults.Ok(settings);
        }).RequirePermission(Permissions.SupportConfigure);

        api.MapGet("/customers/{customerId:int}/conversations", async (int customerId, SupportService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListForCustomerAsync(customerId, ct))).RequirePermission(Permissions.SupportRead);
    }

    private static async Task RequireLinkPermissionAsync(HttpContext http, ClaimsPrincipal user, LinkTargetType type)
    {
        var needed = type == LinkTargetType.Case ? Permissions.CasesRead : Permissions.CustomersTaxProfile;
        if (!(await PermissionFilter.GetPermissionsAsync(http, user.StaffId())).Contains(needed))
            throw HubException.Forbidden($"Non hai il permesso di {Permissions.All.Single(p => p.Code == needed).Label.ToLowerInvariant()}.");
    }

    private static LinkTargetType ParseLinkType(string? value) =>
        Enum.TryParse<LinkTargetType>(value, ignoreCase: true, out var type) && Enum.IsDefined(type) && !int.TryParse(value, out _)
            ? type
            : throw HubException.Validation("Tipo di collegamento non valido.");

    /// <summary>Address Google returns to: configured (Modules:Support:Email:RedirectUri) or this site's own; it must be among the client's redirect URIs.</summary>
    private static string MailboxCallback(HttpContext http)
    {
        var configured = http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<SupportEmailOptions>>().Value.RedirectUri;
        return string.IsNullOrWhiteSpace(configured) ? $"{http.Request.Scheme}://{http.Request.Host}/api/v1/support/mailboxes/callback" : configured;
    }
}

public sealed record CreateEmailTicketRequest(Guid? MailboxId, string? ToEmail, string? ToName, string? Subject, string? Body,
    IReadOnlyCollection<Guid>? AttachmentIds);
public sealed record MailboxList(bool Configured, IReadOnlyList<MailboxView> Items);
public sealed record CreateMailboxRequest(string? Address, string? DisplayName);
public sealed record UpdateMailboxRequest(string? DisplayName, bool? IsActive, bool? IsDefault);
public sealed record AuthorizeMailboxResponse(string Url);
public sealed record PostSupportMessageRequest(string? Kind, string? Body, IReadOnlyCollection<Guid>? Mentions, IReadOnlyCollection<Guid>? AttachmentIds);
public sealed record AssigneeRequest(Guid? StaffUserId, Guid? MicroTeamId);
public sealed record ClassificationRequest(Guid? CategoryId, string? Subject);
public sealed record UpdateConversationRequest(string? Status, AssigneeRequest? Assignee, ClassificationRequest? Classification, IReadOnlyList<Guid>? TagIds);
public sealed record CreateTagRequest(string? Name);
public sealed record AddLinkRequest(string? TargetType, string? TargetId);
public sealed record UpdateTagRequest(string? Name, bool? IsActive);
public sealed record CategoryRequest(string? Name, bool? RouteToCustomerMicroTeam, Guid? DefaultTeamId, bool? ClearDefaultTeam, int? SortOrder, bool? IsActive);
public sealed record CannedResponseRequest(string? Title, string? Body);
public sealed record SupportSettingsRequest(int AutoCloseDays, SlaTargets? Sla, IReadOnlyList<OfficeHoursView>? Hours, IReadOnlyList<HolidayView>? Holidays);
