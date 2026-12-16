using System.Security.Claims;
using System.Text;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Tasks;

namespace ConsulensHub.Api.Tasks;

/// <summary>Planning: Gantt, dependencies and time tracking (API_SPECIFICATION "Progetti completi, secondo rilascio", REQ-PRJ-201…210).</summary>
public static class PlanningEndpoints
{
    public static void MapPlanningEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/projects/{id:long}/gantt", async (long id, TaskPlanner scheduler, CancellationToken ct) =>
            TypedResults.Ok(await scheduler.GanttAsync(id, ct))).RequirePermission(Permissions.ProjectsRead);

        var tasks = api.MapGroup("/tasks").RequirePermission(Permissions.TasksRead);
        tasks.MapPost("/{id:long}/reschedule-preview", async (long id, ReschedulePreviewRequest body, WorkTaskService service, CancellationToken ct) =>
            TypedResults.Ok(await service.PreviewRescheduleAsync(id, body.StartDate, body.DueDate, ct)));
        tasks.MapPost("/{id:long}/dependencies", async (long id, DependencyRequest body, WorkTaskService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) => TaskEndpoints.Versioned(http, await service.AddDependencyAsync(user.StaffId(), id, body.DependsOnTaskId, ct)))
            .RequirePermission(Permissions.TasksWrite);
        tasks.MapDelete("/{id:long}/dependencies/{dependsOnId:long}", async (long id, long dependsOnId, WorkTaskService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) => TaskEndpoints.Versioned(http, await service.RemoveDependencyAsync(user.StaffId(), id, dependsOnId, ct)))
            .RequirePermission(Permissions.TasksWrite);

        // Time (D-142, D-143): one's own entries only; totals without persons.
        tasks.MapGet("/{id:long}/time-entries", async (long id, TimeTrackingService time, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await time.TaskTimeAsync(user.StaffId(), id, ct)));
        tasks.MapPost("/{id:long}/time-entries", async (long id, TimeEntryRequest body, TimeTrackingService time, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await time.AddAsync(user.StaffId(), id, body.Day ?? throw Core.Common.HubException.Validation("Indica il giorno."),
                body.Minutes ?? 0, body.Note, ct)))
            .RequirePermission(Permissions.TasksWrite).AddEndpointFilter<IdempotencyFilter>();
        tasks.MapPost("/{id:long}/timer/start", async (long id, TimeTrackingService time, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await time.StartAsync(user.StaffId(), id, ct))).RequirePermission(Permissions.TasksWrite);

        var entries = api.MapGroup("/time-entries").RequirePermission(Permissions.TasksWrite);
        entries.MapPatch("/{id:guid}", async (Guid id, TimeEntryRequest body, TimeTrackingService time, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var entry = await time.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Day, body.Minutes, body.Note, body.ClearNote == true, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(entry.Version);
            return TypedResults.Ok(entry);
        });
        entries.MapDelete("/{id:guid}", async (Guid id, TimeTrackingService time, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            await time.DeleteAsync(user.StaffId(), id, http.Request.IfMatchVersion(), ct);
            return TypedResults.NoContent();
        });

        api.MapGet("/timer", async (TimeTrackingService time, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(new TimerState(await time.TimerAsync(user.StaffId(), ct)))).RequirePermission(Permissions.TasksRead);
        api.MapPost("/timer/stop", async (TimeTrackingService time, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await time.StopAsync(user.StaffId(), ct) ?? [])).RequirePermission(Permissions.TasksWrite);
        api.MapGet("/me/time", async (DateOnly? from, DateOnly? to, TimeTrackingService time, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Ok(await time.MyTimeAsync(user.StaffId(), from, to, ct))).RequirePermission(Permissions.TasksRead);
        api.MapGet("/customers/{id:int}/time", async (int id, TimeTrackingService time, CancellationToken ct) =>
            TypedResults.Ok(await time.CustomerTimeAsync(id, ct))).RequirePermission(Permissions.CustomersRead);

        // Report by person (REQ-PRJ-210): "time.report" only, never implied by being a Super Administrator (SECURITY §16.2).
        api.MapGet("/reports/time", async (string month, Guid? staffUserId, int? customerId, TimeTrackingService time, ClaimsPrincipal user,
            CancellationToken ct) => TypedResults.Ok(await time.ReportAsync(user.StaffId(), month, staffUserId, customerId, ct)))
            .RequirePermission(Permissions.TimeReport);
        api.MapGet("/reports/time.csv", async (string month, Guid? staffUserId, int? customerId, TimeTrackingService time, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            var report = await time.ReportAsync(user.StaffId(), month, staffUserId, customerId, ct, export: true);
            http.Response.Headers.CacheControl = "no-store";
            return TypedResults.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(TimeTrackingService.ToCsv(report))).ToArray(),
                "text/csv; charset=utf-8", $"tempo-{report.Month}.csv");
        }).RequirePermission(Permissions.TimeReport);
    }
}

public sealed record ReschedulePreviewRequest(DateOnly? StartDate, DateOnly? DueDate);
public sealed record DependencyRequest(long DependsOnTaskId);
public sealed record TimeEntryRequest(DateOnly? Day, int? Minutes, string? Note, bool? ClearNote = null);
public sealed record TimerState(TimerView? Timer);
