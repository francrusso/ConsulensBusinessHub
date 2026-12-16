using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Tasks;

namespace ConsulensHub.Api.Tasks;

/// <summary>Operational tasks (API_SPECIFICATION §1 Attività, REQ-ATT-001…007).</summary>
public static class TaskEndpoints
{
    public static void MapTaskEndpoints(this RouteGroupBuilder api)
    {
        var tasks = api.MapGroup("/tasks").RequirePermission(Permissions.TasksRead);

        tasks.MapGet("", async (string? assignee, Guid? microTeamId, int? customerId, long? caseId, long? conversationId, long? opportunityId, long? projectId,
            string? status, DateOnly? dueFrom, DateOnly? dueTo, string? followedBy, bool? topLevelOnly, TaskPriority? priority, string? cursor, int? limit,
            WorkTaskService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            // "Attività che seguo" (D-138): followedBy=me lists the tasks one takes part in, whoever is responsible.
            Guid? follower = followedBy?.ToLowerInvariant() switch
            {
                null or "" => null,
                "me" => user.StaffId(),
                _ => throw HubException.Validation("followedBy accetta solo me."),
            };
            if (follower is not null && string.IsNullOrEmpty(assignee)) assignee = "anyone";
            var (filter, person) = assignee?.ToLowerInvariant() switch
            {
                null or "" => (caseId is not null || conversationId is not null || customerId is not null || opportunityId is not null || projectId is not null
                    ? TaskAssigneeFilter.Anyone : TaskAssigneeFilter.MeAndMyMicroTeams, (Guid?)null),
                "me" => (TaskAssigneeFilter.Me, null),
                "mymicroteams" => (TaskAssigneeFilter.MyMicroTeams, null),
                "anyone" => (TaskAssigneeFilter.Anyone, null),
                _ when Guid.TryParse(assignee, out var id) => (TaskAssigneeFilter.Person, id),
                _ => throw HubException.Validation("Assegnatario non valido: usa me, myMicroTeams, anyone o l'id di una persona."),
            };
            var statuses = status?.ToLowerInvariant() switch
            {
                null or "" or "open" => null,
                "done" => new HashSet<WorkTaskStatus> { WorkTaskStatus.Done },
                "all" => new HashSet<WorkTaskStatus> { WorkTaskStatus.Todo, WorkTaskStatus.InProgress, WorkTaskStatus.Done },
                _ => throw HubException.Validation("Stato non valido: usa open, done o all."),
            };
            return TypedResults.Ok(await service.ListAsync(user.StaffId(),
                new TaskQuery(filter, person, microTeamId, customerId, caseId, conversationId, statuses, dueFrom, dueTo, opportunityId, projectId, follower,
                    topLevelOnly == true, priority), cursor,
                limit ?? 100, ct));
        });

        tasks.MapGet("/{id:long}", async (long id, WorkTaskService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.GetAsync(id, ct, user.StaffId())));

        tasks.MapPost("", async (CreateTaskRequest body, WorkTaskService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.CreateAsync(user.StaffId(), new NewTask(body.Title ?? "", body.Description, body.DueDate, body.DueTime,
                body.AssigneeStaffUserId, body.AssigneeMicroTeamId, body.CustomerId, body.CaseId, body.ConversationId, body.Checklist, body.OpportunityId,
                body.ProjectId, body.ProjectStatusId, body.ParentTaskId, body.Priority ?? TaskPriority.None, body.Participants, body.StartDate,
                body.EstimateMinutes), ct)))
            .RequirePermission(Permissions.TasksWrite).AddEndpointFilter<IdempotencyFilter>();

        tasks.MapPatch("/{id:long}", async (long id, UpdateTaskRequest body, WorkTaskService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
            Versioned(http, await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), new TaskChange(body.Title, body.Description,
                body.ClearDescription == true, body.DueDate, body.DueTime, body.ClearDue == true, body.AssigneeStaffUserId, body.AssigneeMicroTeamId,
                body.ChangeAssignee == true, body.CustomerId, body.ClearCustomer == true, body.Status, body.ProjectStatusId, body.Priority,
                body.ConfirmOpenSubtasks == true, body.StartDate, body.ClearStart == true, body.EstimateMinutes, body.ClearEstimate == true,
                body.ConfirmOpenDependencies == true), ct)))
            .RequirePermission(Permissions.TasksWrite);

        // Participants (D-138) and custom field values (REQ-PRJ-105).
        tasks.MapPut("/{id:long}/participants", async (long id, IReadOnlyList<Guid> body, WorkTaskService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => Versioned(http, await service.SetParticipantsAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body, ct)))
            .RequirePermission(Permissions.TasksWrite);
        tasks.MapPost("/{id:long}/follow", async (long id, WorkTaskService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.FollowAsync(user.StaffId(), id, true, ct))).RequirePermission(Permissions.TasksWrite);
        tasks.MapDelete("/{id:long}/follow", async (long id, WorkTaskService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.FollowAsync(user.StaffId(), id, false, ct))).RequirePermission(Permissions.TasksWrite);
        tasks.MapPut("/{id:long}/fields/{fieldId:guid}", async (long id, Guid fieldId, FieldValueRequest body, WorkTaskService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
            Versioned(http, await service.SetFieldAsync(user.StaffId(), id, http.Request.IfMatchVersion(), fieldId, body.Value, ct)))
            .RequirePermission(Permissions.TasksWrite);

        tasks.MapDelete("/{id:long}", async (long id, WorkTaskService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteAsync(user.StaffId(), id, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.TasksWrite);

        tasks.MapPost("/{id:long}/checklist", async (long id, ChecklistRequest body, WorkTaskService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => Versioned(http, await service.AddChecklistItemAsync(user.StaffId(), id, body.Text ?? "", ct)))
            .RequirePermission(Permissions.TasksWrite);
        tasks.MapPatch("/{id:long}/checklist/{itemId:guid}", async (long id, Guid itemId, ChecklistRequest body, WorkTaskService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) => Versioned(http, await service.UpdateChecklistItemAsync(user.StaffId(), id, itemId, body.Text, body.IsDone, ct)))
            .RequirePermission(Permissions.TasksWrite);
        tasks.MapDelete("/{id:long}/checklist/{itemId:guid}", async (long id, Guid itemId, WorkTaskService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => Versioned(http, await service.RemoveChecklistItemAsync(user.StaffId(), id, itemId, ct)))
            .RequirePermission(Permissions.TasksWrite);

        tasks.MapGet("/{id:long}/comments", async (long id, WorkTaskService service, CancellationToken ct) => TypedResults.Ok(await service.CommentsAsync(id, ct)));
        tasks.MapPost("/{id:long}/comments", async (long id, TaskCommentRequest body, WorkTaskService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.AddCommentAsync(user.StaffId(), id, body.Body ?? "", body.Mentions, ct)))
            .RequirePermission(Permissions.TasksWrite).AddEndpointFilter<IdempotencyFilter>();
        tasks.MapPatch("/{id:long}/comments/{commentId:guid}", async (long id, Guid commentId, TaskCommentRequest body, WorkTaskService service,
            ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            var comment = await service.EditCommentAsync(user.StaffId(), id, commentId, http.Request.IfMatchVersion(), body.Body ?? "", body.Mentions, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(comment.Version);
            return TypedResults.Ok(comment);
        }).RequirePermission(Permissions.TasksWrite);
        tasks.MapDelete("/{id:long}/comments/{commentId:guid}", async (long id, Guid commentId, WorkTaskService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            await service.DeleteCommentAsync(user.StaffId(), id, commentId, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.TasksWrite);

        api.MapGet("/me/work-today", async (WorkTaskService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await service.WorkTodayAsync(user.StaffId(), ct))).RequirePermission(Permissions.TasksRead);
    }

    internal static TaskDetail Versioned(HttpContext http, TaskDetail detail)
    {
        http.Response.Headers.ETag = Versioning.ETagOf(detail.Task.Version);
        return detail;
    }
}

public sealed record CreateTaskRequest(string? Title, string? Description, DateOnly? DueDate, TimeOnly? DueTime, Guid? AssigneeStaffUserId,
    Guid? AssigneeMicroTeamId, int? CustomerId, long? CaseId, long? ConversationId, IReadOnlyList<string>? Checklist, long? OpportunityId = null,
    long? ProjectId = null, Guid? ProjectStatusId = null, long? ParentTaskId = null, TaskPriority? Priority = null, IReadOnlyList<Guid>? Participants = null,
    DateOnly? StartDate = null, int? EstimateMinutes = null);
public sealed record UpdateTaskRequest(string? Title, string? Description, bool? ClearDescription, DateOnly? DueDate, TimeOnly? DueTime, bool? ClearDue,
    Guid? AssigneeStaffUserId, Guid? AssigneeMicroTeamId, bool? ChangeAssignee, int? CustomerId, bool? ClearCustomer, WorkTaskStatus? Status,
    Guid? ProjectStatusId = null, TaskPriority? Priority = null, bool? ConfirmOpenSubtasks = null, DateOnly? StartDate = null, bool? ClearStart = null,
    int? EstimateMinutes = null, bool? ClearEstimate = null, bool? ConfirmOpenDependencies = null);
/// <summary>The value of a custom field: JSON null empties it.</summary>
public sealed record FieldValueRequest(System.Text.Json.JsonElement Value);
public sealed record ChecklistRequest(string? Text, bool? IsDone);
public sealed record TaskCommentRequest(string? Body, IReadOnlyCollection<Guid>? Mentions);
