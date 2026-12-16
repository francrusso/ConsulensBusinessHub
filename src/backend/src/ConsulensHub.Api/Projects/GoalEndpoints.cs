using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Modules.Tasks;

namespace ConsulensHub.Api.Projects;

public sealed record GoalFolderRequest(string? Name, bool? Archived);
public sealed record GoalRequest(string? Name, string? Description, Guid? OwnerStaffUserId, DateOnly? DueDate, Guid? FolderId, bool? Archived);
public sealed record GoalValueRequest(decimal? Value, bool? Done, string? Note);
public sealed record RecurrenceRequest(RecurrenceUnit Unit, int Interval, int? DayOfMonth, RecurrenceMode Mode, int? LeadDays, DateOnly? EndsOn);

/// <summary>Goals, dashboards and recurring tasks (API_SPECIFICATION "Progetti completi, terzo rilascio", REQ-PRJ-307…310).</summary>
public static class GoalEndpoints
{
    public static void MapGoalEndpoints(this RouteGroupBuilder api)
    {
        var read = Permissions.ProjectsRead;
        var write = Permissions.ProjectsWrite;
        api.MapGet("/goal-folders", async (GoalService s, CancellationToken ct) => TypedResults.Ok(await s.FoldersAsync(ct))).RequirePermission(read);
        api.MapPost("/goal-folders", async (GoalFolderRequest b, GoalService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.CreateFolderAsync(u.StaffId(), b.Name, ct))).RequirePermission(write).AddEndpointFilter<IdempotencyFilter>();
        api.MapPatch("/goal-folders/{id:guid}", async (Guid id, GoalFolderRequest b, GoalService s, ClaimsPrincipal u, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(await s.UpdateFolderAsync(u.StaffId(), id, http.Request.IfMatchVersion(), b.Name, b.Archived, ct))).RequirePermission(write);

        api.MapGet("/goals", async (Guid? folderId, Guid? owner, bool? includeArchived, GoalService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ListAsync(folderId, owner, includeArchived == true, ct))).RequirePermission(read);
        api.MapGet("/goals/{id:guid}", async (Guid id, GoalService s, CancellationToken ct) => TypedResults.Ok(await s.GetAsync(id, ct))).RequirePermission(read);
        api.MapPost("/goals", async (GoalRequest b, GoalService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.CreateAsync(u.StaffId(), new GoalInput(b.Name, b.Description, b.OwnerStaffUserId, b.DueDate, b.FolderId), ct)))
            .RequirePermission(write).AddEndpointFilter<IdempotencyFilter>();
        api.MapPatch("/goals/{id:guid}", async (Guid id, GoalRequest b, GoalService s, ClaimsPrincipal u, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(await s.UpdateAsync(u.StaffId(), id, http.Request.IfMatchVersion(), new GoalInput(b.Name, b.Description, b.OwnerStaffUserId, b.DueDate, b.FolderId),
                b.Archived, ct))).RequirePermission(write);
        api.MapPost("/goals/{id:guid}/targets", async (Guid id, GoalTargetInput b, GoalService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.AddTargetAsync(u.StaffId(), id, b, ct))).RequirePermission(write);
        api.MapPatch("/goals/{id:guid}/targets/{targetId:guid}", async (Guid id, Guid targetId, GoalTargetInput b, GoalService s, ClaimsPrincipal u, HttpContext http,
            CancellationToken ct) => TypedResults.Ok(await s.UpdateTargetAsync(u.StaffId(), id, targetId, http.Request.IfMatchVersion(), b, ct))).RequirePermission(write);
        api.MapDelete("/goals/{id:guid}/targets/{targetId:guid}", async (Guid id, Guid targetId, GoalService s, ClaimsPrincipal u, CancellationToken ct) =>
            TypedResults.Ok(await s.RemoveTargetAsync(u.StaffId(), id, targetId, ct))).RequirePermission(write);
        // The value: the goal's owner or a Super Administrator (checked in the service); reading the goal is enough to reach it.
        api.MapPost("/goals/{id:guid}/targets/{targetId:guid}/value", async (Guid id, Guid targetId, GoalValueRequest b, GoalService s, ClaimsPrincipal u,
            CancellationToken ct) => TypedResults.Ok(await s.SetValueAsync(u.StaffId(), id, targetId, b.Value, b.Done, b.Note, ct))).RequirePermission(read);
        api.MapGet("/goals/{id:guid}/targets/{targetId:guid}/history", async (Guid id, Guid targetId, GoalService s, CancellationToken ct) =>
            TypedResults.Ok(await s.HistoryAsync(id, targetId, ct))).RequirePermission(read);

        api.MapGet("/spaces/{id:guid}/dashboard", async (Guid id, DateOnly? from, DateOnly? to, Guid? assignee, DashboardService s, CancellationToken ct) =>
            TypedResults.Ok(await s.SpaceAsync(id, from, to, assignee, ct))).RequirePermission(read);
        api.MapGet("/projects/{id:long}/dashboard", async (long id, DateOnly? from, DateOnly? to, Guid? assignee, DashboardService s, CancellationToken ct) =>
            TypedResults.Ok(await s.ProjectAsync(id, from, to, assignee, ct))).RequirePermission(read);

        api.MapGet("/tasks/{id:long}/recurrence", async (long id, RecurrenceService s, CancellationToken ct) =>
            TypedResults.Ok(new { recurrence = await s.GetAsync(id, ct) })).RequirePermission(Permissions.TasksRead);
        api.MapPut("/tasks/{id:long}/recurrence", async (long id, RecurrenceRequest b, RecurrenceService s, ClaimsPrincipal u, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(await s.SetAsync(u.StaffId(), id, http.Request.IfMatchVersion(),
                new RecurrenceInput(b.Unit, b.Interval, b.DayOfMonth, b.Mode, b.LeadDays, b.EndsOn), ct))).RequirePermission(Permissions.TasksWrite);
        api.MapDelete("/tasks/{id:long}/recurrence", async (long id, RecurrenceService s, ClaimsPrincipal u, CancellationToken ct) =>
        {
            await s.RemoveAsync(u.StaffId(), id, ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.TasksWrite);
    }
}
