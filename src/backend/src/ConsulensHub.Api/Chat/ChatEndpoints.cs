using System.Diagnostics;
using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Api.Support;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Chat;
using ConsulensHub.Core.Modules.Tasks;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Api.Chat;

public sealed record NewChannelRequest(string? Name, bool? IsPrivate, IReadOnlyList<Guid>? MemberIds);
public sealed record DirectRequest(IReadOnlyList<Guid>? StaffUserIds);
public sealed record ChannelUpdateRequest(string? Name, bool? IsPrivate, bool? Archived);
public sealed record MemberRequest(Guid StaffUserId);
public sealed record ReadRequest(long MessageId);
public sealed record MuteRequest(bool Muted);
public sealed record EditMessageRequest(string? Body);
public sealed record ToTaskRequest(string? Title, long? ProjectId, Guid? AssigneeStaffUserId);
public sealed record AuditRequest(string? Reason);

/// <summary>The internal chat (API_SPECIFICATION "Progetti completi, terzo rilascio", REQ-PRJ-301…306).</summary>
public static class ChatEndpoints
{
    public static void MapChatEndpoints(this RouteGroupBuilder api)
    {
        var chat = api.MapGroup("/chat").RequirePermission(Permissions.ProjectsRead);
        chat.MapGet("/channels", async (ChatService s, ClaimsPrincipal u, CancellationToken ct) => TypedResults.Ok(await s.MyChannelsAsync(u.StaffId(), ct)));
        chat.MapGet("/unread", async (ChatService s, ClaimsPrincipal u, CancellationToken ct) => TypedResults.Ok(new { count = await s.UnreadTotalAsync(u.StaffId(), ct) }));
        chat.MapGet("/channels/browse", async (ChatService s, ClaimsPrincipal u, CancellationToken ct) => TypedResults.Ok(await s.BrowseAsync(u.StaffId(), ct)));
        chat.MapGet("/channels/{id:guid}", async (Guid id, ChatService s, ClaimsPrincipal u, CancellationToken ct) => TypedResults.Ok(await s.ChannelAsync(u.StaffId(), id, ct)));
        chat.MapPost("/channels", async (NewChannelRequest b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.CreateFreeAsync(u.StaffId(), b.Name ?? "", b.IsPrivate == true, b.MemberIds, ct)))
            .RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
        chat.MapPost("/direct", async (DirectRequest b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.DirectAsync(u.StaffId(), b.StaffUserIds ?? [], ct)));
        chat.MapGet("/projects/{projectId:long}", async (long projectId, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.ProjectChannelAsync(u.StaffId(), projectId, ct)));
        chat.MapPatch("/channels/{id:guid}", async (Guid id, ChannelUpdateRequest b, ChatService s, ClaimsPrincipal u, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(await s.UpdateAsync(u.StaffId(), id, http.Request.IfMatchVersion() ?? 0, b.Name, b.IsPrivate, b.Archived, ct)));
        chat.MapPost("/channels/{id:guid}/members", async (Guid id, MemberRequest b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.AddMemberAsync(u.StaffId(), id, b.StaffUserId, ct)));
        chat.MapDelete("/channels/{id:guid}/members/{staffId:guid}", async (Guid id, Guid staffId, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
        {
            await s.RemoveMemberAsync(u.StaffId(), id, staffId, ct);
            return TypedResults.NoContent();
        });
        chat.MapPut("/channels/{id:guid}/read", async (Guid id, ReadRequest b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
        {
            await s.MarkReadAsync(u.StaffId(), id, b.MessageId, ct);
            return TypedResults.NoContent();
        });
        chat.MapPut("/channels/{id:guid}/mute", async (Guid id, MuteRequest b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
        {
            await s.MuteAsync(u.StaffId(), id, b.Muted, ct);
            return TypedResults.NoContent();
        });
        chat.MapGet("/channels/{id:guid}/messages", async (Guid id, long? before, long? after, long? thread, int? limit, ChatService s, ClaimsPrincipal u,
            CancellationToken ct) => TypedResults.Ok(await s.MessagesAsync(u.StaffId(), id, before, after, thread, limit ?? 50, ct)));
        chat.MapPost("/channels/{id:guid}/messages", async (Guid id, NewChatMessage b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.PostAsync(u.StaffId(), id, b, ct))).AddEndpointFilter<IdempotencyFilter>();
        chat.MapPatch("/messages/{id:long}", async (long id, EditMessageRequest b, ChatService s, ClaimsPrincipal u, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(await s.EditAsync(u.StaffId(), id, http.Request.IfMatchVersion() ?? 0, b.Body, ct)));
        chat.MapDelete("/messages/{id:long}", async (long id, ChatService s, ClaimsPrincipal u, HttpContext http, CancellationToken ct) =>
        {
            await s.DeleteAsync(u.StaffId(), id, http.Request.IfMatchVersion() ?? 0, ct);
            return TypedResults.NoContent();
        });
        chat.MapPut("/messages/{id:long}/reactions/{emoji}", async (long id, string emoji, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.ReactAsync(u.StaffId(), id, emoji, true, ct)));
        chat.MapDelete("/messages/{id:long}/reactions/{emoji}", async (long id, string emoji, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.ReactAsync(u.StaffId(), id, emoji, false, ct)));
        chat.MapGet("/channels/{id:guid}/pins", async (Guid id, ChatService s, ClaimsPrincipal u, CancellationToken ct) => TypedResults.Ok(await s.PinsAsync(u.StaffId(), id, ct)));
        chat.MapPut("/channels/{id:guid}/pins/{messageId:long}", async (Guid id, long messageId, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
        {
            await s.PinAsync(u.StaffId(), id, messageId, true, ct);
            return TypedResults.NoContent();
        });
        chat.MapDelete("/channels/{id:guid}/pins/{messageId:long}", async (Guid id, long messageId, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
        {
            await s.PinAsync(u.StaffId(), id, messageId, false, ct);
            return TypedResults.NoContent();
        });
        chat.MapPost("/messages/{id:long}/task", async (long id, ToTaskRequest b, ChatService s, WorkTaskService tasks, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(new { taskId = await s.ToTaskAsync(u.StaffId(), id, b.Title, b.ProjectId, b.AssigneeStaffUserId, tasks, ct) }))
            .RequirePermission(Permissions.TasksWrite);
        chat.MapGet("/search", async (string? q, ChatService s, ClaimsPrincipal u, CancellationToken ct) => TypedResults.Ok(await s.SearchAsync(u.StaffId(), q ?? "", ct)));

        chat.MapPost("/attachments", async (HttpRequest request, WorkAttachmentService service, ClaimsPrincipal u, CancellationToken ct) =>
        {
            var file = await AttachmentHttp.FileOfAsync(request, ct);
            await using var content = file.OpenReadStream();
            return TypedResults.Ok(await service.UploadForChatAsync(u.StaffId(), file.FileName, file.ContentType, content, ct));
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(AttachmentHttp.RequestLimit));
        chat.MapGet("/attachments/{id:guid}", async (Guid id, bool? preview, ChatService chatService, WorkAttachmentService service, ClaimsPrincipal u,
            HttpContext http, CancellationToken ct) =>
        {
            await chatService.EnsureAttachmentReadableAsync(u.StaffId(), id, ct);
            return AttachmentHttp.Send(http, await service.OpenAsync(u.StaffId(), id, ct), preview == true);
        });

        // Exceptional reading of a direct conversation (D-147): chat.audit, never implied by being Super Administrator.
        chat.MapPost("/audit/{id:guid}", async (Guid id, AuditRequest b, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.AuditOpenAsync(u.StaffId(), id, b.Reason, Activity.Current?.TraceId.ToString(), ct)))
            .RequirePermission(Permissions.ChatAudit);
        chat.MapGet("/audit/{id:guid}/messages", async (Guid id, long? before, ChatService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.AuditMessagesAsync(u.StaffId(), id, before, ct))).RequirePermission(Permissions.ChatAudit);
    }
}

/// <summary>
/// Real time of the chat: every connection joins its own person group; messages of open channels go to all connected colleagues (who can see
/// projects), those of members-only channels only to the members' groups (SECURITY §17.1).
/// </summary>
[Authorize]
public sealed class ChatHub(HubDbContext db) : Hub
{
    public const string Everyone = "chat-everyone";
    public static string PersonGroup(Guid staffId) => $"chat-person:{staffId:N}";

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext()!;
        var me = Context.User!.StaffId();
        if (!(await PermissionFilter.GetPermissionsAsync(http, me)).Contains(Permissions.ProjectsRead))
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, PersonGroup(me));
        await Groups.AddToGroupAsync(Context.ConnectionId, Everyone);
    }

    /// <summary>"Sta scrivendo": sent only to who may read the channel.</summary>
    public async Task Typing(Guid channelId)
    {
        var me = Context.User!.StaffId();
        var channel = await db.Set<ChatChannel>().AsNoTracking().Where(c => c.Id == channelId).Select(c => new { c.Kind, c.IsPrivate }).SingleOrDefaultAsync();
        if (channel is null) return;
        var name = Context.User!.FindFirst(HubClaims.DisplayName)?.Value ?? "";
        var payload = new { channelId, staffUserId = me, name };
        if (channel.Kind != ChatChannelKind.Direct && !channel.IsPrivate)
        {
            await Clients.OthersInGroup(Everyone).SendAsync("typing", payload);
            return;
        }
        var members = await db.Set<ChatMember>().AsNoTracking().Where(m => m.ChannelId == channelId).Select(m => m.StaffUserId).ToListAsync();
        if (!members.Contains(me)) return;
        await Clients.Groups(members.Where(m => m != me).Select(PersonGroup).ToList()).SendAsync("typing", payload);
    }
}

public sealed class SignalRChatRealtime(IHubContext<ChatHub> hub) : IChatRealtime
{
    public Task SendAsync(string eventName, object payload, IReadOnlyCollection<Guid>? recipients, CancellationToken ct) =>
        recipients is null
            ? hub.Clients.Group(ChatHub.Everyone).SendAsync(eventName, payload, ct)
            : recipients.Count == 0 ? Task.CompletedTask : hub.Clients.Groups(recipients.Select(ChatHub.PersonGroup).ToList()).SendAsync(eventName, payload, ct);
}
