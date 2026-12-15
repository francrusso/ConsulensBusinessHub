using System.Security.Claims;
using ConsulensHub.Api.Auth;
using ConsulensHub.Api.Infrastructure;
using ConsulensHub.Api.Support;
using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Access;
using ConsulensHub.Core.Modules.Tasks;

namespace ConsulensHub.Api.Tasks;

/// <summary>
/// Attachments of cases and tasks (REQ-PRA-008, REQ-ATT-005, API §1): upload onto the case or task, list, download (always a download,
/// images previewed only when their bytes prove it), removal. The permission is that of the owner: cases.* or tasks.*.
/// </summary>
public static class WorkAttachmentEndpoints
{
    public static void MapWorkAttachmentEndpoints(this RouteGroupBuilder api)
    {
        Owner(api, "/cases/{id:long}/attachments", WorkAttachmentOwner.Case, Permissions.CasesRead, Permissions.CasesWrite);
        Owner(api, "/tasks/{id:long}/attachments", WorkAttachmentOwner.WorkTask, Permissions.TasksRead, Permissions.TasksWrite);

        api.MapGet("/work-attachments/{id:guid}", async (Guid id, bool? preview, WorkAttachmentService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            await RequireAsync(http, await service.OwnerTypeOfAsync(id, ct), write: false);
            return AttachmentHttp.Send(http, await service.OpenAsync(user.StaffId(), id, ct), preview == true);
        });
        api.MapDelete("/work-attachments/{id:guid}", async (Guid id, WorkAttachmentService service, ClaimsPrincipal user, HttpContext http,
            CancellationToken ct) =>
        {
            await RequireAsync(http, await service.OwnerTypeOfAsync(id, ct), write: true);
            await service.DeleteAsync(user.StaffId(), id, ct);
            return TypedResults.NoContent();
        });
    }

    private static void Owner(RouteGroupBuilder api, string path, WorkAttachmentOwner owner, string read, string write)
    {
        api.MapGet(path, async (long id, WorkAttachmentService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(owner, id, ct)))
            .RequirePermission(read);
        api.MapPost(path, async (long id, HttpRequest request, WorkAttachmentService service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var file = await AttachmentHttp.FileOfAsync(request, ct);
            await using var content = file.OpenReadStream();
            return TypedResults.Ok(await service.UploadAsync(user.StaffId(), owner, id, file.FileName, file.ContentType, content, ct));
        }).RequirePermission(write).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(AttachmentHttp.RequestLimit));
    }

    private static async Task RequireAsync(HttpContext http, WorkAttachmentOwner owner, bool write)
    {
        var permission = owner == WorkAttachmentOwner.Case
            ? write ? Permissions.CasesWrite : Permissions.CasesRead
            : write ? Permissions.TasksWrite : Permissions.TasksRead;
        if (!(await PermissionFilter.GetPermissionsAsync(http, http.User.StaffId())).Contains(permission))
        {
            var label = Permissions.All.Single(p => p.Code == permission).Label.ToLowerInvariant();
            throw HubException.Forbidden($"Non hai il permesso di {label}.");
        }
    }
}
