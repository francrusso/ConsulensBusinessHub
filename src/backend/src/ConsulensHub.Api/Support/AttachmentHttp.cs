using ConsulensHub.Core.Common;
using ConsulensHub.Core.Modules.Support;

namespace ConsulensHub.Api.Support;

/// <summary>Upload and download of support attachments over HTTP (SECURITY §11.4).</summary>
internal static class AttachmentHttp
{
    /// <summary>Request body limit for an upload: the 25 MB file plus the multipart envelope.</summary>
    public const long RequestLimit = SupportAttachment.MaxBytes + 1024 * 1024;

    /// <summary>The single file of a multipart/form-data request, field "file".</summary>
    public static async Task<IFormFile> FileOfAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType) throw HubException.Validation("Invia il file come multipart/form-data nel campo \"file\".");
        var form = await request.ReadFormAsync(ct);
        return form.Files.GetFile("file") ?? throw HubException.Validation("Nessun file ricevuto.");
    }

    /// <summary>
    /// Always a download (attachment, octet-stream, nosniff), never opened by the browser as a page. With <paramref name="preview"/>
    /// an image whose first bytes prove it is PNG, JPEG, GIF or WebP is sent inline, sandboxed: never HTML, SVG or PDF.
    /// </summary>
    public static IResult Send(HttpContext http, AttachmentContent file, bool preview)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        if (preview && file.ImageType is { } imageType) return Results.File(file.Content, imageType, enableRangeProcessing: false);
        return Results.File(file.Content, "application/octet-stream", file.FileName);
    }
}
