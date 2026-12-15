using ConsulensHub.Api.Auth;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Support;
using ConsulensHub.Core.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ConsulensHub.Api.Support;

/// <summary>Real time for the staff (API §1 Assistenza): new messages, changes, "sta rispondendo".</summary>
[Authorize]
public sealed class SupportHub(HubDbContext db) : Hub
{
    public const string StaffGroup = "support-staff";

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext()!;
        var permissions = await Infrastructure.PermissionFilter.GetPermissionsAsync(http, Context.User!.StaffId());
        if (!permissions.Contains(Permissions.SupportRead))
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, StaffGroup);
    }

    /// <summary>Someone is writing a reply: colleagues see it (avoids double answers, D-092) and so does the customer.</summary>
    public async Task Typing(long conversationId)
    {
        var name = Context.User!.FindFirst(HubClaims.DisplayName)?.Value ?? "";
        await Clients.OthersInGroup(StaffGroup).SendAsync("agentTyping", new { conversationId, staffUserId = Context.User!.StaffId(), name });
        var owner = await db.Set<SupportConversation>().AsNoTracking().Where(c => c.Id == conversationId)
            .Select(c => new { c.Channel, c.CustomerId, c.OwnerSessionId }).SingleOrDefaultAsync();
        if (owner is not null && WidgetHub.GroupOf(owner.Channel, owner.CustomerId, owner.OwnerSessionId) is { } group)
            await Clients.Group(group).SendAsync("agentTyping", new { conversationId });
    }
}

/// <summary>Real time for the widget: the bearer token comes in the query string, as SignalR does for WebSockets.</summary>
[AllowAnonymous]
public sealed class WidgetHub(WidgetService widgets) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var token = Context.GetHttpContext()?.Request.Query["access_token"].ToString();
        var session = await widgets.AuthenticateAsync(token, Context.ConnectionAborted);
        if (session is null)
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, session.Kind == WidgetSessionKind.Customer ? $"customer:{session.CustomerId}" : $"visitor:{session.Id}");
    }

    /// <summary>Who sees a conversation in the widget (same rule as WidgetService.Own).</summary>
    public static string? GroupOf(ConversationChannel channel, int? customerId, Guid? ownerSessionId) =>
        channel == ConversationChannel.WebsiteChat ? ownerSessionId is { } s ? $"visitor:{s}" : null
        : customerId is { } c ? $"customer:{c}" : null;
}

/// <summary>Pushes saved changes to the staff and, without internal notes, to the customer's widget.</summary>
public sealed class SignalRSupportRealtime(IHubContext<SupportHub> staff, IHubContext<WidgetHub> widget) : ISupportRealtime
{
    public async Task ConversationChangedAsync(ConversationSummary conversation, CancellationToken ct)
    {
        await staff.Clients.Group(SupportHub.StaffGroup).SendAsync("conversationUpdated", conversation, ct);
        if (WidgetHub.GroupOf(conversation.Channel, conversation.CustomerId, conversation.OwnerSessionId) is { } group)
            await widget.Clients.Group(group).SendAsync("conversationUpdated", new
            {
                id = conversation.Id, status = conversation.Status,
                canRate = conversation.Status == ConversationStatus.Resolved && conversation.Rating is null,
            }, ct);
    }

    public async Task MessageAddedAsync(ConversationSummary conversation, SupportMessageView message, CancellationToken ct)
    {
        await staff.Clients.Group(SupportHub.StaffGroup).SendAsync("messageAdded", new { conversation, message }, ct);
        if (!SupportMessage.IsVisibleToCustomer(message.Kind)) return; // internal notes never leave the Hub (D-034)
        if (WidgetHub.GroupOf(conversation.Channel, conversation.CustomerId, conversation.OwnerSessionId) is not { } group) return;
        await widget.Clients.Group(group).SendAsync("messageAdded", new
        {
            conversationId = conversation.Id,
            message = new WidgetMessage(message.Id,
                message.Kind switch { SupportMessageKind.Customer => "customer", SupportMessageKind.Agent => "agent", _ => "system" },
                message.Kind == SupportMessageKind.Agent ? message.AuthorName?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Consulens" : null,
                message.Body, message.CreatedAt, message.Attachments),
        }, ct);
        await widget.Clients.Group(group).SendAsync("conversationUpdated", new
        {
            id = conversation.Id, status = conversation.Status, canRate = conversation.Status == ConversationStatus.Resolved && conversation.Rating is null,
        }, ct);
    }
}
