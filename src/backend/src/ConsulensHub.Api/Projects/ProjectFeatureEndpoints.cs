using System.Security.Claims;
using System.Text.Json;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Projects;
using ConsulensHub.Core.Modules.Tasks;

namespace ConsulensHub.Api.Projects;

/// <summary>Folders, custom fields, table view and templates (API §Progetti completi, primo rilascio; REQ-PRJ-101, 105…107).</summary>
public static class ProjectFeatureEndpoints
{
    public static void MapProjectFeatureEndpoints(this RouteGroupBuilder api)
    {
        // ---------------------------------------------------------------- folders
        api.MapGet("/spaces/{spaceId:guid}/folders", async (Guid spaceId, ProjectFeatureService service, CancellationToken ct) =>
            TypedResults.Ok(await service.FoldersAsync(spaceId, ct))).RequirePermission(Permissions.ProjectsRead);
        api.MapPost("/spaces/{spaceId:guid}/folders", async (Guid spaceId, FolderRequest body, ProjectFeatureService service, ClaimsPrincipal user,
            CancellationToken ct) => TypedResults.Ok(await service.CreateFolderAsync(user.StaffId(), spaceId, body.Name ?? "", ct)))
            .RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
        api.MapPatch("/folders/{id:guid}", async (Guid id, FolderRequest body, ProjectFeatureService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var folder = await service.UpdateFolderAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Name, body.SortOrder, body.IsArchived, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(folder.Version);
            return TypedResults.Ok(folder);
        }).RequirePermission(Permissions.ProjectsWrite);
        api.MapPut("/projects/{id:long}/folder", async (long id, ProjectFolderRequest body, ProjectFeatureService features, ProjectService projects,
            ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            await features.MoveProjectAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.FolderId, ct);
            var detail = await projects.GetAsync(id, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(detail.Project.Version);
            return TypedResults.Ok(detail);
        }).RequirePermission(Permissions.ProjectsWrite);

        // ---------------------------------------------------------------- custom fields
        api.MapGet("/custom-fields", async (long? projectId, Guid? spaceId, bool? includeArchived, ProjectFeatureService service, CancellationToken ct) =>
            TypedResults.Ok(await service.FieldsAsync(projectId, spaceId, includeArchived == true, ct))).RequirePermission(Permissions.ProjectsRead);
        api.MapPost("/custom-fields", async (CustomFieldRequest body, ProjectFeatureService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            if (body.Type is not { } type) throw HubException.Validation("Indica il tipo del campo.");
            return TypedResults.Ok(await service.CreateFieldAsync(user.StaffId(), new NewCustomField(body.SpaceId, body.ProjectId, body.Name ?? "", type, body.Options),
                await CanManageAsync(http), ct));
        }).RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
        api.MapPatch("/custom-fields/{id:guid}", async (Guid id, CustomFieldRequest body, ProjectFeatureService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            if (body.Type is not null) throw HubException.Validation("Il tipo di un campo non si cambia: crea un campo nuovo.");
            var field = await service.UpdateFieldAsync(user.StaffId(), id, http.Request.IfMatchVersion(),
                new CustomFieldChange(body.Name, body.Options, body.SortOrder, body.IsArchived, body.ConfirmRemovedOptions == true), await CanManageAsync(http), ct);
            http.Response.Headers.ETag = Versioning.ETagOf(field.Version);
            return TypedResults.Ok(field);
        }).RequirePermission(Permissions.ProjectsWrite);

        // ---------------------------------------------------------------- table view
        api.MapPost("/projects/{id:long}/table", async (long id, TableRequest body, string? cursor, int? limit, ProjectFeatureService features,
            WorkTaskService tasks, CancellationToken ct) =>
            TypedResults.Ok(await features.TableAsync(id, new TableQuery(body.Sort, body.Descending == true, body.Filters, body.IncludeDone ?? true), cursor,
                limit ?? 200, tasks.SummarizeAsync, ct)))
            .RequirePermission(Permissions.ProjectsRead);
        api.MapGet("/projects/{id:long}/table-view", async (long id, ProjectFeatureService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Text(await service.TableViewAsync(user.StaffId(), id, ct), "application/json")).RequirePermission(Permissions.ProjectsRead);
        api.MapPut("/projects/{id:long}/table-view", async (long id, JsonElement body, ProjectFeatureService service, ClaimsPrincipal user, CancellationToken ct) =>
            TypedResults.Text(await service.SaveTableViewAsync(user.StaffId(), id, body, ct), "application/json")).RequirePermission(Permissions.ProjectsRead);

        // ---------------------------------------------------------------- templates
        MapTemplates(api, "/task-templates", TemplateKind.Task);
        MapTemplates(api, "/project-templates", TemplateKind.Project);
        api.MapPost("/task-templates/{id:guid}/instantiate", async (Guid id, TemplateTarget body, TemplateService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            var detail = await service.InstantiateTaskAsync(user.StaffId(), id, body, ct);
            http.Response.Headers.ETag = Versioning.ETagOf(detail.Task.Version);
            return TypedResults.Ok(detail);
        }).RequirePermission(Permissions.TasksWrite).AddEndpointFilter<IdempotencyFilter>();
        api.MapPost("/project-templates/{id:guid}/instantiate", async (Guid id, ProjectRequest body, TemplateService service, ClaimsPrincipal user,
            HttpContext http, CancellationToken ct) =>
        {
            if (body.SpaceId is not { } spaceId) throw HubException.Validation("Indica lo spazio del progetto.");
            var detail = await service.InstantiateProjectAsync(user.StaffId(), id, new NewProject(spaceId, body.Name ?? "", body.Description, body.OwnerStaffUserId,
                body.StartDate, body.DueDate), ct);
            http.Response.Headers.ETag = Versioning.ETagOf(detail.Project.Version);
            return TypedResults.Ok(detail);
        }).RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
        api.MapPost("/projects/{id:long}/save-as-template", async (long id, TemplateRequest body, TemplateService service, ClaimsPrincipal user,
            CancellationToken ct) => TypedResults.Ok(await service.SaveProjectAsTemplateAsync(user.StaffId(), id, body.Name ?? "", ct)))
            .RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
    }

    private static void MapTemplates(RouteGroupBuilder api, string path, TemplateKind kind)
    {
        var group = api.MapGroup(path).RequirePermission(Permissions.ProjectsRead);
        group.MapGet("", async (Guid? spaceId, bool? includeArchived, TemplateService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ListAsync(kind, spaceId, includeArchived == true, ct)));
        group.MapGet("/{id:guid}", async (Guid id, TemplateService service, CancellationToken ct) => TypedResults.Ok(await service.GetAsync(id, ct)));
        group.MapPost("", async (TemplateRequest body, TemplateService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            if (body.Content is not { } content) throw HubException.Validation("Manca il contenuto del modello.");
            return TypedResults.Ok(await service.CreateAsync(user.StaffId(), kind, body.SpaceId, body.Name ?? "", content, await CanManageAsync(http), ct));
        }).RequirePermission(Permissions.ProjectsWrite).AddEndpointFilter<IdempotencyFilter>();
        group.MapPatch("/{id:guid}", async (Guid id, TemplateRequest body, TemplateService service, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        {
            var detail = await service.UpdateAsync(user.StaffId(), id, http.Request.IfMatchVersion(), body.Name, body.Content, body.IsArchived,
                await CanManageAsync(http), ct);
            http.Response.Headers.ETag = Versioning.ETagOf(detail.Template.Version);
            return TypedResults.Ok(detail);
        }).RequirePermission(Permissions.ProjectsWrite);
    }

    /// <summary>Space fields and templates for every space: Super Administrator only, like the spaces (SECURITY §15.1).</summary>
    private static async Task<bool> CanManageAsync(HttpContext http)
    {
        var db = http.RequestServices.GetRequiredService<ConsulensHub.Core.Persistence.HubDbContext>();
        var me = http.User.StaffId();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.StaffUsers, s => s.Id == me && s.IsActive && s.IsSuperAdmin,
            http.RequestAborted);
    }
}

public sealed record FolderRequest(string? Name, int? SortOrder, bool? IsArchived);
public sealed record ProjectFolderRequest(Guid? FolderId);
public sealed record CustomFieldRequest(Guid? SpaceId, long? ProjectId, string? Name, CustomFieldType? Type, IReadOnlyList<FieldOption>? Options,
    int? SortOrder, bool? IsArchived, bool? ConfirmRemovedOptions);
public sealed record TableRequest(string? Sort, bool? Descending, IReadOnlyList<TableFilter>? Filters, bool? IncludeDone);
public sealed record TemplateRequest(Guid? SpaceId, string? Name, JsonElement? Content, bool? IsArchived);
